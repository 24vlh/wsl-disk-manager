using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace WslDisks;

/// <summary>Disk files on local drives.</summary>
public sealed class DiskFiles : IDiskFiles
{
    private const int Part = 4 << 20;
    private const string Beside = ".json";
    private const FileOptions PastMemory = (FileOptions)0x20000000;  // Reads from the drive itself, not from what Windows still has in memory.

    public string Marker(Guid distribution) => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WslDataDisks", $"session-{distribution:D}.vhdx");

    /// <summary>
    /// After a power cut Windows still has to finish its last writes in the file. It does so for a connection, but refuses the file to someone who only looks.
    /// That says nothing about the rights of this account. So the file itself is asked, and null with its facts comes back.
    /// The same when Windows says that this account may not: only a file that this account cannot read either belongs to somebody else.
    /// </summary>
    /// <param name="windows">How Windows opens it. A test gives its own answer.</param>
    internal static SafeFileHandle? Open(string path, Func<string, SafeFileHandle> windows, out Volumes.Facts? facts)
    {
        facts = null;
        try { return windows(path); }
        catch (Win32Exception refused)
        {
            try { facts = Volumes.Read(path); }
            catch (Exception error) when (refused.NativeErrorCode != Native.Denied && error is IOException or UnauthorizedAccessException or InvalidDataException) { }
            if (refused.NativeErrorCode == Native.Denied) return null;
            if (facts is not { IsUnfinished: true }) throw;
            return null;
        }
    }

    public DiskFile Read(string path)
    {
        var file = new DiskFile(path);
        try
        {
            CheckPlace(path);
            var (id, standard) = Native.Identity(path);
            var info = new FileInfo(path);
            file = file with { FileId = id, Length = standard.End, Allocated = standard.Allocation, Modified = info.LastWriteTimeUtc };
            file = file with { IsProtected = File.Exists(path + Beside) || File.Exists(path + ".sha256") || File.Exists(Path.Combine(Path.GetDirectoryName(path)!, "inventory.json")) };
            if (!Native.IsAlone(path, standard)) return file with { Fault = Codes.Linked };
            if (OldBackup.IsZip(path))
            {
                using var zip = File.OpenRead(path);
                return OldBackup.Read(zip) is { } old ? file with { Image = old.Note.Image, Capacity = old.Note.Capacity, Length = old.Note.Bytes, Offset = old.Offset, InUse = false, IsProtected = true } : file with { Fault = Codes.NoBackup };
            }
            using var disk = Open(path, Native.OpenDisk, out var facts);
            if (disk is null) file = file with { Image = facts!.Image, Capacity = facts.Capacity, IsFixedSize = facts.IsFixedSize, InUse = false, Volume = facts.Volume, Fault = facts.HasParent ? Codes.HasParent : null };
            else
            {
                uint kind = Native.Kind(disk);
                if (kind is not (2 or 3)) return file with { Fault = kind == 4 ? Codes.HasParent : Codes.NoDisk };
                file = file with { Image = Native.Image(disk), Capacity = Native.Capacity(disk), IsFixedSize = kind == 2, InUse = Native.IsLoaded(disk) };
            }
            if (file.Fault is not null) return file;
            if (file.Image == Guid.Empty || file.Capacity <= 0) return file with { Fault = Codes.Damaged };
            if (disk is not null && file.InUse == false) file = file with { Volume = Volumes.Read(path).Volume };
            // Everything above belongs together only if the file is still the same one.
            var now = Native.Identity(path);
            return now.Id == id && (disk is null || Native.IsLoaded(disk) == file.InUse) ? file : new(path, Codes.Changed);
        }
        catch (Exception error) when (error is Refusal or Win32Exception or InvalidDataException or UnauthorizedAccessException or IOException) { return file with { Fault = Fault(error, file.Length) }; }
    }

    /// <summary>What an error says about a disk file. Only an answer about its content makes it damaged.</summary>
    internal static string Fault(Exception error, long length) => error switch
    {
        Refusal refusal => refusal.Code, UnauthorizedAccessException => Codes.Access, InvalidDataException => Codes.Damaged,
        Win32Exception windows => Unread(windows.NativeErrorCode) ?? (length > 0 ? Codes.Damaged : Codes.NoDisk), _ => Unread(error.HResult & 0xffff) ?? Codes.Other
    };

    /// <summary>Why nobody could look into a file, or null when the number of Windows speaks of something else.</summary>
    private static string? Unread(int code) => code switch
    {
        Native.MissingFile or Native.MissingFolder => Codes.FileMissing, Native.Denied => Codes.Access, Native.Sharing or Native.Locked => Codes.InUse,
        Native.NotReady or Native.NoSuchDevice or Native.NoMedia or Native.NotConnected => Codes.DriveMissing, _ => null
    };

    /// <summary>Every new file gets its place in the same way: the folder may be new, but it lies on a drive of this PC and behind no link.</summary>
    private static void MakePlace(string file)
    {
        string folder = Path.GetDirectoryName(file)!;
        Directory.CreateDirectory(folder);
        CheckPlace(folder);
    }

    /// <summary>Only plain files on a drive of this PC. A link could lead somewhere else, and a file in the cloud may not be here.</summary>
    private static void CheckPlace(string path)
    {
        Refusal.Unless(Rules.IsPlace(path), Codes.NotLocal);
        CheckDrive(path);
        for (int i = 3; i <= path.Length; i++)
            if (i == path.Length || path[i] == '\\')
                Refusal.Unless((File.GetAttributes(path[..i]) & (FileAttributes.ReparsePoint | FileAttributes.Offline)) == 0, Codes.NotLocal);
    }

    private static void CheckDrive(string path)
    {
        var kind = new DriveInfo(path[..3]).DriveType;
        Refusal.Unless(kind != DriveType.NoRootDirectory, Codes.DriveMissing);
        Refusal.Unless(kind is DriveType.Fixed or DriveType.Removable, Codes.NotLocal);
    }

    public Room Room(string folder)
    {
        try
        {
            Refusal.Unless(Rules.IsPlace(folder), Codes.NotLocal);
            if (folder.Length == 2) folder += "\\";
            var drive = new DriveInfo(folder[..3]);
            Refusal.Unless(drive.DriveType != DriveType.NoRootDirectory && drive.IsReady, Codes.DriveMissing);
            bool there = Directory.Exists(folder);
            // A folder that is not there yet is made with the first file in it. What it will lie in has to be there, a folder or the drive itself.
            string known = there ? folder : Path.GetDirectoryName(folder)!;
            Refusal.Unless(Directory.Exists(known), Codes.Folder);
            CheckDrive(folder);
            if (known.Length > 3) CheckPlace(known);
            // An app or Windows keeps backups here with their own list. A disk in use does not belong between them.
            Refusal.Unless(!File.Exists(Path.Combine(folder, "inventory.json")), Codes.Protected);
            return Space(folder, drive, there);
        }
        catch (Refusal refusal) { return new(folder, 0, 0, Exists: false, Fault: refusal.Code); }
        catch (FileNotFoundException) { return new(folder, 0, 0, Exists: false, Fault: Codes.Folder); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return new(folder, 0, 0, Exists: false, Fault: error is IOException ? Codes.DriveMissing : Codes.Access); }
    }

    public Room[] Drives()
    {
        var all = new List<Room>();
        foreach (var drive in DriveInfo.GetDrives())
        {
            // The first folder itself is no place for a disk file, so the rules for a folder do not fit here.
            try { if (drive.DriveType is DriveType.Fixed or DriveType.Removable && drive.IsReady) all.Add(Space(drive.Name, drive, true)); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }  // It went away meanwhile.
        }
        return [.. all];
    }

    private static Room Space(string folder, DriveInfo drive, bool isThere) =>
        new(folder, drive.AvailableFreeSpace, drive.TotalSize, drive.DriveType == DriveType.Removable || Native.IsExternal(drive.Name), Native.Drives(drive.Name), isThere);

    public void Create(string path, Guid image, long capacity) => Try(path, () =>
    {
        MakePlace(path);
        Native.CreateDisk(path, image, capacity);
        return true;
    });

    public bool Rename(DiskFile file, string path) => Try(path, () =>
    {
        MakePlace(path);
        Ways.Usual.Forget(file.Path);
        return Native.Rename(file.Path, file.FileId, path);
    });

    public void Renumber(DiskFile file, Guid image) => Try(file.Path, () =>
    {
        Native.Renumber(file.Path, file.FileId, file.Image!.Value, image);
        return true;
    });

    public void Delete(DiskFile file) => Try(file.Path, () =>
    {
        Ways.Usual.Forget(file.Path);  // With another name the file would stay and keep its room.
        Native.Delete(file.Path, file.FileId);
        return true;
    });

    /// <summary>Makes a detached disk larger. Its filesystem keeps its size until Linux grows it.</summary>
    public Task Enlarge(DiskFile file, long capacity, Action<long, long> progress, CancellationToken cancel)
    {
        // Windows would refuse a smaller size too, but only with a sentence about partitions.
        Refusal.Unless(capacity > file.Capacity, Codes.Size, facts: [("path", file.Path), ("capacity", file.Capacity)]);
        return Reshape(file, capacity, progress, cancel);
    }

    /// <summary>Gives the room back that Linux marked as unused. The disk itself keeps its size.</summary>
    public Task Compact(DiskFile file, Action<long, long> progress, CancellationToken cancel) => Reshape(file, null, progress, cancel);

    private static Task Reshape(DiskFile file, long? capacity, Action<long, long> progress, CancellationToken cancel) => Task.Run(() => Try(file.Path, () =>
    {
        Refusal.Unless(!Wsl.Registered().Any(item => Rules.Paths.Equals(item.File, file.Path)), Codes.SystemDisk, facts: ("path", file.Path));
        CheckPlace(file.Path);
        Native.Reshape(file.Path, file.FileId, file.Image!.Value, file.Capacity, capacity, progress, cancel);
        return true;
    }), CancellationToken.None);

    private static T Try<T>(string path, Func<T> work)
    {
        try { return work(); }
        catch (Win32Exception error) { throw Explain(error.NativeErrorCode, error.Message, path); }
        catch (IOException error) { throw Explain(error.HResult & 0xffff, error.Message, path); }
        catch (UnauthorizedAccessException error) { throw new Refusal(Codes.Access, error.Message, ("path", path)); }
    }

    private static Refusal Explain(int code, string words, string path) => new(code switch
    {
        Native.Denied => Codes.Access, Native.DiskFull or Native.HandleFull => Codes.NoRoom, Native.FileExists or Native.AlreadyExists => Codes.Exists,
        Native.MissingFile or Native.MissingFolder => Codes.FileMissing, Native.Sharing or Native.Locked => Codes.InUse, _ => Codes.Other
    }, $"{words} ({code})", ("path", path), ("windows", code));

    /// <summary>Nobody can write to the source or attach it while it is open like this.</summary>
    private static SafeFileHandle Source(DiskFile file, FileOptions options)
    {
        var source = File.OpenHandle(Native.Exact(file.Path), FileMode.Open, FileAccess.Read, FileShare.Read, options);
        long length = RandomAccess.GetLength(source);
        if (Native.Identity(source) == file.FileId && (length == file.Length || file.Offset > 0 && length > file.Offset + file.Length)) return source;
        source.Dispose();
        throw new Refusal(Codes.Changed, facts: ("path", file.Path));
    }

    public async Task Copy(DiskFile file, string copy, long start, Action<long> saved, Action<long> progress, CancellationToken cancel) => await Task.Run(() => Try(copy, () =>
    {
        using var source = Source(file, FileOptions.SequentialScan);
        MakePlace(copy);
        using var target = File.OpenHandle(Native.Exact(copy), start == 0 ? FileMode.CreateNew : FileMode.Open, FileAccess.ReadWrite, FileShare.None, FileOptions.SequentialScan);
        // Takes all the room now, so a full drive says so before hours of work.
        if (RandomAccess.GetLength(target) != file.Length) RandomAccess.SetLength(target, file.Length);
        byte[] one = GC.AllocateUninitializedArray<byte>(Part), other = GC.AllocateUninitializedArray<byte>(Part);
        long done = start, safe = start;
        int count = Fill(source, file, one, done);
        while (count > 0)
        {
            cancel.ThrowIfCancellationRequested();
            long at = done;
            int length = count;
            var write = Task.Run(() => RandomAccess.Write(target, one.AsSpan(0, length), at), CancellationToken.None);
            try { count = Fill(source, file, other, done + length); }
            finally { write.GetAwaiter().GetResult(); }
            (one, other) = (other, one);
            done += length;
            progress(done);
            if (done - safe < Rules.GiB && count > 0) continue;
            RandomAccess.FlushToDisk(target);
            safe = done;
            saved(done);
        }
        Refusal.Unless(done == file.Length, Codes.Changed, facts: ("path", file.Path));
        return true;
    }), CancellationToken.None);

    private static int Fill(SafeFileHandle source, DiskFile file, Span<byte> buffer, long at)
    {
        int total = 0;
        buffer = buffer[..(int)Math.Clamp(file.Length - at, 0, buffer.Length)];
        while (total < buffer.Length)
        {
            int read = RandomAccess.Read(source, buffer[total..], file.Offset + at + total);
            if (read == 0) break;
            total += read;
        }
        return total;
    }

    public Task<string?> Same(DiskFile file, string copy, Action<long> progress, CancellationToken cancel) => Task.Run(() => Try(copy, () => Compare(file, copy, progress, cancel)), CancellationToken.None);

    public Task<string> Digest(DiskFile file, Action<long> progress, CancellationToken cancel) => Task.Run(() => Try(file.Path, () => Compare(file, null, progress, cancel)!), CancellationToken.None);

    public void Describe(string path, string? text)
    {
        if (text is not null) Write(path + Beside, text);
        else Try(path, () => { File.Delete(path + Beside); return true; });
    }

    public string? Text(string path)
    {
        try { return new FileInfo(path) is { Exists: true, Length: < 1 << 20 } file ? InTurn.Read(() => File.ReadAllText(file.FullName)) : null; }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return null; }
    }

    public void Write(string path, string text) => Try(path, () =>
    {
        MakePlace(path);
        string pending = $"{path}.{Guid.NewGuid():N}.new";
        try
        {
            using (var stream = new FileStream(pending, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                stream.Write(Encoding.UTF8.GetBytes(text));
                stream.Flush(true);
            }
            InTurn.Move(pending, path, true);
        }
        finally { File.Delete(pending); }
        return true;
    });

    public string? Description(string path)
    {
        try
        {
            if (OldBackup.IsZip(path))
            {
                using var zip = File.OpenRead(path);
                return OldBackup.Read(zip)?.Note.Text();
            }
            return Text(path + Beside);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return null; }
    }

    public Task<Walk> Find(string[]? places, Action<string> found, Action<string, int> looking, CancellationToken cancel) => Task.Run(() =>
        Walk(places ?? [.. DriveInfo.GetDrives().Where(drive => drive.DriveType is DriveType.Fixed or DriveType.Removable && drive.IsReady).Select(drive => drive.Name)], found, looking, cancel), CancellationToken.None);

    /// <summary>A drive that is locked or goes away counts as a closed folder, and the others are still searched. Each folder of a place is a part of its own, so after a stop the search can go on with the rest.</summary>
    internal static Walk Walk(string[] places, Action<string> found, Action<string, int> looking, CancellationToken cancel)
    {
        int folders = 0, closed = 0;
        long told = 0;
        var left = new List<string>();
        foreach (string place in places)
        {
            // "E:" alone would be the folder where a program stands on that drive.
            if (Part(place is [_, ':'] ? place + "\\" : place, false) is not { } inside) { left.Add(place); continue; }
            foreach (string part in inside)
                if (Part(part, true) is null) left.Add(part);
        }
        return new(folders, closed, [.. left]);

        // Null when somebody stopped it, so this part counts as not done.
        List<string>? Part(string folder, bool isDeep)
        {
            if (cancel.IsCancellationRequested) return null;
            try
            {
                using var walk = new Finder(folder, looking, cancel, folders, isDeep) { Told = told };
                try { while (walk.MoveNext()) found(walk.Current); }
                finally { (folders, closed, told) = (folders + walk.Folders, closed + walk.Closed, walk.Told); }
                return walk.Inside;
            }
            catch (OperationCanceledException) { return null; }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                closed++;
                return [];
            }
        }
    }

    public string[] Backups(string folder) => Try(folder, () =>
    {
        CheckPlace(folder);
        var options = new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 8, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint | FileAttributes.Offline };
        return Directory.EnumerateFiles(folder, "*.vhdx" + Beside, options).Select(path => path[..^Beside.Length]).Where(File.Exists)
            .Concat(Directory.EnumerateFiles(folder, "*.zip", options).Where(path => Description(path) is not null)).Take(1000).ToArray();
    });

    /// <summary>Reads one file, or two at the same time, and gives the SHA-256. Null when the second one differs.</summary>
    private static unsafe string? Compare(DiskFile file, string? copy, Action<long> progress, CancellationToken cancel)
    {
        using var source = Source(file, PastMemory);
        using var target = copy is null ? null : File.OpenHandle(Native.Exact(copy), FileMode.Open, FileAccess.Read, FileShare.Read, PastMemory);
        if (target is not null && RandomAccess.GetLength(target) != file.Length) return null;
        using var sum = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        // Reading past the memory of Windows needs whole sectors, also for the address.
        // A disk inside a ZIP begins anywhere, so a little more is read around it.
        byte* one = (byte*)NativeMemory.AlignedAlloc(Part + 4096, 4096), other = (byte*)NativeMemory.AlignedAlloc(Part, 4096);
        try
        {
            for (long at = 0; at < file.Length; at += Part)
            {
                cancel.ThrowIfCancellationRequested();
                long place = at;
                var second = target is null ? null : Task.Run(() => RandomAccess.Read(target, new Span<byte>(other, Part), place), CancellationToken.None);
                int count, compared;
                long from = file.Offset + at;
                int before = (int)(from % 4096);
                try { count = (int)Math.Min(Math.Min(RandomAccess.Read(source, new Span<byte>(one, before == 0 ? Part : Part + 4096), from - before) - before, Part), file.Length - at); }
                finally { compared = second?.GetAwaiter().GetResult() ?? -1; }
                Refusal.Unless(count > 0, Codes.Changed, facts: ("path", file.Path));
                if (second is not null && (count != compared || !new Span<byte>(one + before, count).SequenceEqual(new Span<byte>(other, count)))) return null;
                sum.AppendData(new ReadOnlySpan<byte>(one + before, count));
                progress(Math.Min(at + Part, file.Length));
            }
            return Convert.ToHexStringLower(sum.GetHashAndReset());
        }
        finally
        {
            NativeMemory.AlignedFree(one);
            NativeMemory.AlignedFree(other);
        }
    }

    public IDiskReader Open(DiskFile file) => Try(file.Path, () =>
    {
        var stream = new FileStream(Source(file, FileOptions.RandomAccess), FileAccess.Read, 0);
        try { return new DiskReader(stream, file.Offset, file.Length); }
        catch
        {
            stream.Dispose();
            throw;
        }
    });

    public Task<string> Pack(DiskFile file, string zip, BackupNote note, Action<long> progress, CancellationToken cancel) => Task.Run(() => Try(zip, () =>
    {
        using var source = Source(file, FileOptions.SequentialScan);
        MakePlace(zip);
        using var target = new FileStream(Native.Exact(zip), FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None);
        string sum = OldBackup.Write(target, note, disk =>
        {
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            byte[] buffer = GC.AllocateUninitializedArray<byte>(Part);
            for (long done = 0; Fill(source, file, buffer, done) is > 0 and var count; progress(done))
            {
                cancel.ThrowIfCancellationRequested();
                disk.Write(buffer, 0, count);
                hash.AppendData(buffer, 0, count);
                done += count;
            }
            return Convert.ToHexStringLower(hash.GetHashAndReset());
        });
        target.Flush(true);
        return sum;
    }), CancellationToken.None);

    public bool Exists(string path) => File.Exists(path) || Directory.Exists(path);

    public void MakeFolder(string path) => Try(path, () =>
    {
        MakePlace(path);
        Refusal.Unless(!Exists(path), Codes.Exists, facts: ("path", path));
        Directory.CreateDirectory(path);
        return true;
    });

    public void NameFolder(string from, string to) => Try(to, () =>
    {
        Directory.Move(from, to);
        return true;
    });

    public void DeleteFolder(string path) => Try(path, () =>
    {
        Refusal.Unless(Rules.IsBag(path), Codes.Path, facts: ("path", path));
        if (Directory.Exists(path)) Directory.Delete(path, true);
        return true;
    });

    public INewFile NewFile(string path) => Try(path, () => new Fresh(path, File.OpenHandle(Native.Exact(path), FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None)));

    private sealed class Fresh(string path, SafeFileHandle file) : INewFile
    {
        private bool isSealed;

        public void Write(long at, ReadOnlyMemory<byte> part) => Try(path, () =>
        {
            RandomAccess.Write(file, part.Span, at);
            return true;
        });

        public string Seal(long length, DateTimeOffset time) => Try(path, () =>
        {
            if (RandomAccess.GetLength(file) != length) RandomAccess.SetLength(file, length);
            RandomAccess.FlushToDisk(file);
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            byte[] buffer = GC.AllocateUninitializedArray<byte>((int)Math.Clamp(length, 1, 1 << 20));
            for (long at = 0; RandomAccess.Read(file, buffer, at) is > 0 and var count; at += count) hash.AppendData(buffer, 0, count);
            // Windows counts from 1601. An older time stays what it is now.
            if (time.Year > 1601) File.SetLastWriteTimeUtc(file, time.UtcDateTime);
            isSealed = true;
            return Convert.ToHexStringLower(hash.GetHashAndReset());
        });

        public void Dispose()
        {
            if (file.IsClosed) return;
            file.Dispose();
            if (!isSealed) File.Delete(path);
        }
    }

    /// <summary>
    /// WSL adds its virtual machine to the permissions of the file, and that needs full control for this account. The signed icacls of Windows gives it, for this one file.
    /// It is the only thing that ever runs with administrator rights. With /L it never follows a link, should somebody put one there while Windows asks.
    /// </summary>
    public async Task<bool> Permit(DiskFile file)
    {
        using var me = WindowsIdentity.GetCurrent();
        bool administrator = new WindowsPrincipal(me).IsInRole(WindowsBuiltInRole.Administrator);
        var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "icacls.exe"))
        {
            WorkingDirectory = Environment.SystemDirectory, UseShellExecute = !administrator, Verb = administrator ? "" : "runas", CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden
        };
        foreach (var argument in new[] { file.Path, "/grant", $"*{me.User!.Value}:F", "/L" }) start.ArgumentList.Add(argument);
        try
        {
            using var process = Process.Start(start) ?? throw new Refusal(Codes.Access);
            await process.WaitForExitAsync().WaitAsync(TimeSpan.FromMinutes(2));
        }
        catch (Win32Exception error) when (error.NativeErrorCode == 1223) { return false; }  // The person said no.
        catch (TimeoutException) { throw new Refusal(Codes.Timeout) { IsUncertain = true }; }
        Refusal.Unless(Controls(file.Path, me.User!), Codes.Access, facts: ("path", file.Path));
        return true;
    }

    private static bool Controls(string path, SecurityIdentifier user)
    {
        try
        {
            return new FileInfo(path).GetAccessControl().GetAccessRules(true, true, typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>()
                .Any(rule => user.Equals(rule.IdentityReference) && rule.AccessControlType == AccessControlType.Allow && rule.FileSystemRights.HasFlag(FileSystemRights.FullControl));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or SystemException) { return false; }
    }
}
