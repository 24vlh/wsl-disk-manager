using System.Buffers.Binary;
using System.ComponentModel;
using System.Diagnostics;
using System.Security.AccessControl;
using System.Security.Principal;
using static WslDisks.Tests.World;

namespace WslDisks.Tests;

/// <summary>The parts of the Windows side that need no Windows: codes of WSL, the first block of a disk file and the conversation with Linux.</summary>
internal sealed class PlatformTests
{
    public void The_code_of_WSL_is_read_and_its_sentences_are_not()
    {
        foreach (var (code, exit, text) in new[]
        {
            ("E_ACCESSDENIED", -1, "Zugriff verweigert\r\nFehlercode: Wsl/Service/AttachDisk/E_ACCESSDENIED\r\n"),
            ("ERROR_SHARING_VIOLATION", -1, "Error code: Wsl/Service/AttachDisk/MountVhd/HCS/ERROR_SHARING_VIOLATION"),
            ("WSL_E_USER_VHD_ALREADY_ATTACHED", -1, "Error code: Wsl/Service/AttachDisk/0x80040312"),
            ("LINUX_16", -1, "The disk failed to detach: Linux error 16. For more details run dmesg."),
            ("0XFFFFFFFF", -1, $"The file {On('C', @"Wsl\E_ACCESSDENIED\a.vhdx")} has a problem."),
            ("CONFLICTING_WSL_ERRORS", -1, "x: Wsl/Service/E_ACCESSDENIED\ny: Wsl/Service/E_FAIL"),
            ("0X00000001", 1, "")
        })
            Same(code, WslError.Read(exit, text).Code);
        True(WslError.Read(-1, "Wsl/Service/WSL_E_ELEVATION_NEEDED_TO_MOUNT_DISK").IsDenied, "A missing right was not noticed.");
    }

    [OnlyInLinux]
    public async Task A_program_that_gets_no_text_gets_no_input()
    {
        // A mark of three bytes in front of nothing was enough for WSL to call a start failed that had worked.
        foreach (bool utf8 in new[] { true, false })
        {
            var (code, text) = await Wsl.Finish(["-c", "wc -c | tr '0-9' 'a-j' | iconv -t " + (utf8 ? "UTF-8" : "UTF-16LE")], 10, utf8, program: "/bin/sh");
            Same((0, "a"), (code, text.Trim()));
        }
        // And one that gets text gets exactly this text.
        using var process = Wsl.Start(["-c"], program: "/usr/bin/wc");
        await process.StandardInput.WriteAsync("größe\n");
        process.StandardInput.Close();
        Same("8", (await process.StandardOutput.ReadToEndAsync()).Trim());
    }

    private const string Own = "WSL (212 - Relay) ERROR: CreateProcessCommon:903: Create process failed";

    public async Task A_disk_is_never_made_smaller()
    {
        var file = new DiskFile(On('C', @"Disks\work.vhdx")) { Capacity = 8L << 30 };
        foreach (long size in new[] { 4L << 30, 8L << 30 })
            try { await new DiskFiles().Enlarge(file, size, (_, _) => { }, default); throw new InvalidOperationException("It was not refused."); }
            catch (Refusal refusal) { Same(Codes.Size, refusal.Code); }
    }

    public void A_ZIP_backup_of_an_earlier_version_is_read_where_it_lies()
    {
        var image = Guid.NewGuid();
        var uuid = Guid.NewGuid();
        byte[] disk = [.. Enumerable.Range(0, 70000).Select(i => (byte)(i * 7))];
        string sum = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(disk));
        // The names and the order are those that the earlier version wrote.
        string set = System.Text.Json.JsonSerializer.Serialize(new { Id = Guid.NewGuid(), Members = new[] { new { Image = Guid.NewGuid(), Uuid = uuid, Title = "Other", Mount = "/other" }, new { Image = image, Uuid = uuid, Title = "Work", Mount = "/data" } } });
        byte[] Pack(int version = 2, string first = "disk.vhdx", bool isPacked = false, long? bytes = null)
        {
            using var file = new MemoryStream();
            using (var zip = new System.IO.Compression.ZipArchive(file, System.IO.Compression.ZipArchiveMode.Create, true))
            {
                using (var entry = zip.CreateEntry(first, isPacked ? System.IO.Compression.CompressionLevel.Fastest : System.IO.Compression.CompressionLevel.NoCompression).Open()) entry.Write(disk);
                using var note = zip.CreateEntry("disk.json", System.IO.Compression.CompressionLevel.NoCompression).Open();
                System.Text.Json.JsonSerializer.Serialize(note, new { Version = version, Created = DateTimeOffset.UtcNow, Image = image, Uuid = uuid, Capacity = 8L << 30, Bytes = bytes ?? disk.Length, Sha256 = sum, Companion = false, Inventory = set });
            }
            return file.ToArray();
        }
        var right = Pack();
        var old = OldBackup.Read(new MemoryStream(right))!;
        Same((image, uuid, 8L << 30, (long)disk.Length, sum, "Work", "/data"), (old.Note.Image, old.Note.Uuid!.Value, old.Note.Capacity, old.Note.Bytes, old.Note.Sha256, old.Note.Title, old.Note.Folder));
        True(right.AsSpan((int)old.Offset, disk.Length).SequenceEqual(disk), "The disk does not begin where it was said.");
        Same(old.Note.Id, OldBackup.Read(new MemoryStream(right))!.Note.Id);
        Same(old.Note.Sha256, BackupNote.Read(old.Note.Text())!.Sha256);
        foreach (var wrong in new[] { Pack(version: 1), Pack(first: "other.vhdx"), Pack(isPacked: true), Pack(bytes: 5), right[..^40], right[100..], [] })
            True(OldBackup.Read(new MemoryStream(wrong)) is null, "Something else was taken for a backup.");
    }

    public void A_backup_in_one_file_can_be_larger_than_a_ZIP_was_once()
    {
        // From 4 GB on a ZIP writes its sizes in another way. A disk is usually larger than that.
        const long large = (4L << 30) + 70001;
        byte[] first = [.. Enumerable.Range(1, 5000).Select(i => (byte)i)], none = new byte[1 << 20];
        var note = new BackupNote(BackupNote.Format, Guid.NewGuid(), DateTimeOffset.UtcNow, Guid.NewGuid(), Guid.NewGuid(), 8L << 30, large, "", "Work", "/data", default);
        using var file = new Hollow();
        _ = OldBackup.Write(file, note, disk =>
        {
            disk.Write(first);
            for (long left = large - first.Length; left > 0; left -= none.Length) disk.Write(none, 0, (int)Math.Min(left, none.Length));
            return new string('a', 64);
        });
        True(file.Length > large, "Something is missing.");
        var read = OldBackup.Read(file)!;
        Same((note.Image, note.Uuid, large, "Work", "/data"), (read.Note.Image, read.Note.Uuid, read.Note.Bytes, read.Note.Title, read.Note.Folder));
        byte[] begins = new byte[first.Length];
        file.Position = read.Offset;
        file.ReadExactly(begins);
        True(begins.AsSpan().SequenceEqual(first), "The disk does not begin where it was said.");
    }

    /// <summary>A file in memory that keeps only the parts with content.</summary>
    private sealed class Hollow : Stream
    {
        private const int Part = 1 << 16;
        private readonly Dictionary<long, byte[]> parts = [];
        private long length;

        public override bool CanRead => true;
        public override bool CanSeek => true;
        public override bool CanWrite => true;
        public override long Length => length;
        public override long Position { get; set; }
        public override void Flush() { }
        public override void SetLength(long value) => length = value;
        public override long Seek(long offset, SeekOrigin origin) => Position = offset + (origin == SeekOrigin.Begin ? 0 : origin == SeekOrigin.End ? length : Position);
        public override void Write(byte[] buffer, int offset, int count) => Write(buffer.AsSpan(offset, count));
        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

        public override void Write(ReadOnlySpan<byte> data)
        {
            while (data.Length > 0)
            {
                var (at, place) = Math.DivRem(Position, Part);
                var piece = data[..(int)Math.Min(Part - place, data.Length)];
                if (parts.TryGetValue(at, out byte[]? part) || piece.ContainsAnyExcept((byte)0)) piece.CopyTo((part ?? (parts[at] = new byte[Part])).AsSpan((int)place));
                Position += piece.Length;
                length = Math.Max(length, Position);
                data = data[piece.Length..];
            }
        }

        public override int Read(Span<byte> data)
        {
            var (at, place) = Math.DivRem(Position, Part);
            int count = (int)Math.Min(Math.Min(Part - place, data.Length), length - Position);
            if (count <= 0) return 0;
            if (parts.TryGetValue(at, out byte[]? part)) part.AsSpan((int)place, count).CopyTo(data); else data[..count].Clear();
            Position += count;
            return count;
        }
    }

    public void A_search_finds_disks_and_backups_and_follows_no_link()
    {
        string root = Directory.CreateTempSubdirectory("find-").FullName;
        string At(string name) { string path = Path.Combine(root, name); Directory.CreateDirectory(Path.GetDirectoryName(path)!); return path; }
        string closed = At("closed/inside.vhdx");
        try
        {
            foreach (string name in new[] { "one.vhdx", "deep/er/TWO.VHDX", "deep/one.vhd", "deep/notes.txt", "deep/$Recycle.Bin/three.vhdx", "$Recycle.Bin/four.vhdx", "System Volume Information/five.vhdx", "closed/inside.vhdx" }) File.WriteAllText(At(name), "x");
            byte[] head = [0x50, 0x4b, 3, 4, .. new byte[22], 9, 0, 0, 0, .. "disk.vhdx"u8];
            File.WriteAllBytes(At("old.zip"), head);
            File.WriteAllBytes(At("other.zip"), [.. head[..30], .. "disk.vhd0"u8]);
            File.WriteAllText(At("short.zip"), "PK");
            try
            {
                Directory.CreateSymbolicLink(At("loop"), root);
                File.CreateSymbolicLink(At("link.vhdx"), At("one.vhdx"));
            }
            catch (IOException error) when (error.HResult == unchecked((int)0x80070522)) { Console.WriteLine("Windows lets this account make no links, so the search was tried without them."); }
            Close(Path.GetDirectoryName(closed)!, true);
            var found = new List<string>();
            var looked = new List<string>();
            // A closed folder is counted and stops nothing. The bin and the folder of Windows for its own things are left out only at the top of a drive.
            var walk = DiskFiles.Walk([root], found.Add, (folder, _) => looked.Add(folder), default);
            Same((4, 1, 0), (walk.Folders, walk.Closed, walk.Left.Length));
            Same("deep/$Recycle.Bin/three.vhdx deep/er/TWO.VHDX old.zip one.vhdx", string.Join(' ', found.Select(path => Path.GetRelativePath(root, path).Replace(Path.DirectorySeparatorChar, '/')).Order(StringComparer.Ordinal)));
            True(looked.Count > 0, "Nobody was told where it is.");
            Same(1, DiskFiles.Walk([At("none/none")[..^5] + "x"], found.Add, (_, _) => { }, default).Closed);

            // A stop leaves the folders that were not finished, and the search goes on with them.
            using var stop = new CancellationTokenSource();
            found.Clear();
            walk = DiskFiles.Walk([root], path => { found.Add(path); if (path.EndsWith("one.vhdx")) stop.Cancel(); }, (_, _) => { }, stop.Token);
            True(walk.Left.Length > 0 && walk.Left.All(folder => folder.StartsWith(root)), $"Left: {string.Join(' ', walk.Left)}");
            DiskFiles.Walk(walk.Left, found.Add, (_, _) => { }, default);
            Same(4, found.Distinct().Count());
            Same(root, DiskFiles.Walk([root], found.Add, (_, _) => { }, stop.Token).Left.Single());
        }
        finally
        {
            Close(Path.GetDirectoryName(closed)!, false);
            Directory.Delete(root, true);
        }

        // Nobody can look into the folder while it is closed.
        static void Close(string folder, bool on)
        {
            if (!OperatingSystem.IsWindows())
            {
                File.SetUnixFileMode(folder, on ? 0 : UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
                return;
            }
            var info = new DirectoryInfo(folder);
            var rights = info.GetAccessControl();
            var rule = new FileSystemAccessRule(WindowsIdentity.GetCurrent().User!, FileSystemRights.ListDirectory, AccessControlType.Deny);
            if (on) rights.AddAccessRule(rule); else rights.RemoveAccessRule(rule);
            info.SetAccessControl(rights);
        }
    }

    public void The_own_lines_of_WSL_are_the_reason_only_when_nothing_else_is_said()
    {
        Same(Own, Wsl.Reason($"<3>{Own}\r\n"));
        Same($"{Own} WSL (212) ERROR: second", Wsl.Reason($"\n<3>{Own}\n<3>WSL (212) ERROR: second\n"));
        Same("There is no such file.", Wsl.Reason($"<3>{Own}\r\nThere is no such file.\r\n<4>WSL (212) WARNING: more\r\n"));
        Same("Bad.", Wsl.Reason("Bad.\r\nIf this error was unexpected, please consider filing a new issue.\r\n"));
        Same(Own, Wsl.Reason($"<3>{Own}\nIf this error was unexpected, please consider filing a new issue."));
        Same("", Wsl.Reason("\r\n \0"));
    }

    // A small disk file, built from the published format
    internal static byte[] Image(Action<byte[]>? change = null, ulong entry = (3UL << 20) | 6)
    {
        var file = new byte[4 << 20];
        "vhdxfile"u8.CopyTo(file);
        void Seal(int at, int length)
        {
            var part = file.AsSpan(at, length);
            part.Slice(4, 4).Clear();
            uint sum = uint.MaxValue;
            foreach (byte value in part)
            {
                sum ^= value;
                for (int i = 0; i < 8; i++) sum = (sum >> 1) ^ ((sum & 1) != 0 ? 0x82f63b78u : 0u);
            }
            BinaryPrimitives.WriteUInt32LittleEndian(part[4..], ~sum);
        }
        foreach (var (at, number) in new[] { (65536, 1UL), (131072, 2UL) })
        {
            "head"u8.CopyTo(file.AsSpan(at));
            BinaryPrimitives.WriteUInt64LittleEndian(file.AsSpan(at + 8), number);
        }
        "regi"u8.CopyTo(file.AsSpan(196608));
        BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(196616), 2);
        new Guid("2dc27766-f623-4200-9d64-115e9bfd4a08").TryWriteBytes(file.AsSpan(196624));
        BinaryPrimitives.WriteUInt64LittleEndian(file.AsSpan(196640), 1 << 20);
        BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(196648), 1 << 20);
        new Guid("8b7ca206-4790-4b9a-b8fe-575f050f886e").TryWriteBytes(file.AsSpan(196656));
        BinaryPrimitives.WriteUInt64LittleEndian(file.AsSpan(196672), 2 << 20);
        BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(196680), 1 << 20);
        var list = file.AsSpan(2 << 20, 1 << 20);
        "metadata"u8.CopyTo(list);
        list[10] = 4;
        foreach (var (row, id, at, length) in new[] { (0, "caa16737-fa36-4d43-b3b6-33f0aa44e76b", 65536, 8), (1, "2fa54224-cd1b-4876-b211-5dbed83bf4b8", 65544, 8), (2, "beca12ab-b2e6-4523-93ef-c309e000c746", 65552, 16), (3, "8141bf1d-a96f-4709-ba47-f233a8faab5f", 65568, 4) })
        {
            new Guid(id).TryWriteBytes(list[(32 + 32 * row)..]);
            BinaryPrimitives.WriteInt32LittleEndian(list[(48 + 32 * row)..], at);
            BinaryPrimitives.WriteInt32LittleEndian(list[(52 + 32 * row)..], length);
        }
        BinaryPrimitives.WriteInt32LittleEndian(list[65536..], 32 << 20);
        BinaryPrimitives.WriteInt64LittleEndian(list[65544..], 64L << 30);
        Disk.TryWriteBytes(list[65552..]);
        BinaryPrimitives.WriteInt32LittleEndian(list[65568..], 512);
        BinaryPrimitives.WriteUInt64LittleEndian(file.AsSpan(1 << 20), entry);
        var super = file.AsSpan((3 << 20) + 1024);
        BinaryPrimitives.WriteUInt32LittleEndian(super[4..], 1000);
        BinaryPrimitives.WriteUInt32LittleEndian(super[24..], 2);
        (super[56], super[57]) = (0x53, 0xef);
        BinaryPrimitives.WriteUInt32LittleEndian(super[96..], 0x40);
        new Guid("11111111-2222-3333-4444-555555555555").TryWriteBytes(super[104..], true, out _);
        "work"u8.CopyTo(super[120..]);
        change?.Invoke(file);
        foreach (int at in new[] { 65536, 131072 }) Seal(at, 4096);
        Seal(196608, 65536);
        return file;
    }

    private static readonly Guid Disk = new("99999999-8888-7777-6666-555555555555");

    private static Volumes.Facts Facts(byte[] file) => Volumes.Read(new MemoryStream(file));
    private static Volume Probe(byte[] file) => Facts(file).Volume!;

    /// <summary>After a power cut the lists of Windows are unfinished, but the disk is the same one. Taking it for a damaged or forbidden file kept it from being connected.</summary>
    public void A_disk_file_after_a_power_cut_is_still_known()
    {
        static void Cut(byte[] file) => file[65536 + 48] = file[131072 + 48] = 1;
        Same(new Volumes.Facts(false, Disk, 64L << 30, false, false, Probe(Image())), Facts(Image()));
        Same(new Volumes.Facts(true, Disk, 64L << 30, false, false, Probe(Image())), Facts(Image(Cut)));
        // What is not plainly there may still come with the last writes. So nothing is said about it.
        foreach (ulong entry in new[] { 0UL, (1UL << 20) | 6, (900UL << 20) | 6 }) Same(new Volumes.Facts(true, Disk, 64L << 30, false, false, null), Facts(Image(Cut, entry)));
        Same((true, true), (Facts(Image(file => file[(2 << 20) + 65540] = 3)).IsFixedSize, Facts(Image(file => file[(2 << 20) + 65540] = 3)).HasParent));
    }

    /// <summary>Windows refused the own disk for a moment after a restart, and the app said that it belongs to an administrator.</summary>
    public void Only_a_file_that_this_account_cannot_read_belongs_to_somebody_else()
    {
        string path = Path.GetTempFileName();
        try
        {
            File.WriteAllBytes(path, Image());
            string Refused(int code)
            {
                try { return DiskFiles.Open(path, _ => throw new Win32Exception(code), out var facts) is null && facts is not null ? "" : "nothing"; }
                catch (Exception error) { return DiskFiles.Fault(error, 4 << 20); }
            }
            const int denied = 5, sharing = 32, corrupt = 1392, away = 1167;
            Same("", Refused(denied));  // This account can read it, so the refusal says nothing about its rights.
            Same((Codes.Damaged, Codes.InUse, Codes.DriveMissing), (Refused(corrupt), Refused(sharing), Refused(away)));
            using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None)) True(Refused(denied) is Codes.InUse or Codes.Other, "A file that a program holds is said to belong to an administrator.");
            File.WriteAllBytes(path, Image(file => file[65536 + 48] = file[131072 + 48] = 1));
            Same("", Refused(corrupt));  // Only the last writes are missing.
            File.WriteAllBytes(path, new byte[4 << 20]);
            Same(Codes.Damaged, Refused(denied));
            if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(path, UnixFileMode.None);
            if (!OperatingSystem.IsWindows()) Same(Codes.Access, Refused(denied));
        }
        finally { File.Delete(path); }
    }

    public void A_free_disk_file_tells_its_filesystem()
    {
        Same(new Volume("ext4", new("11111111-2222-3333-4444-555555555555"), "work", 1000 * 4096), Probe(Image()));
        Same("empty", Probe(Image(entry: 0)).Type);
        // Linux writes down that it found an error, as a mark, as a number or both.
        foreach (int at in new[] { 58, 404 }) Same(true, Probe(Image(file => file[(3 << 20) + 1024 + at] = 3)).HasErrors);
        Same("partitioned", Probe(Image(file => (file[(3 << 20) + 510], file[(3 << 20) + 511]) = (0x55, 0xaa))).Type);
        Same("other", Probe(Image(file => file[(3 << 20) + 1024 + 56] = 0)).Type);
    }

    /// <summary>The numbers are those of dumpe2fs, and the answer is the one of df: without the filesystem's own blocks, and without what only root may fill.</summary>
    public void A_free_disk_file_tells_the_room_as_Linux_does()
    {
        static Volume With(uint open = 0, uint own = 26, uint free = 700) => Probe(Image(file =>
        {
            void Write(int at, uint value) => BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan((3 << 20) + 1024 + at), value);
            Write(0x08, 50); Write(0x0c, free); Write(0x248, own);
            Write(0x60, BinaryPrimitives.ReadUInt32LittleEndian(file.AsSpan((3 << 20) + 1024 + 0x60)) | open);
        }));
        Same((974L * 4096, 630L * 4096, 274L * 4096), (With().Total!.Value, With().Available!.Value, With().Used!.Value));  // What only root may fill is not used.
        Same(0L, With(free: 60).Available!.Value);  // Only root could still write.
        foreach (var unsure in new[] { With(open: 4), With(own: 0), With(free: 990) }) Same((null, null, null), (unsure.Total, unsure.Available, unsure.Used));
    }

    /// <summary>What tells two copies of one disk apart: when Linux last wrote, how many files there are and where it was connected.</summary>
    public void A_free_disk_file_tells_its_last_moment_its_files_and_its_folder()
    {
        static Volume With(uint written = 0, byte century = 0, uint files = 0, uint free = 0, uint open = 0, string folder = "") => Probe(Image(file =>
        {
            void Write(int at, uint value) => BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan((3 << 20) + 1024 + at), value);
            Write(0x00, files); Write(0x10, free); Write(0x30, written); Write(0x0c, 700); Write(0x248, 26);
            Write(0x60, BinaryPrimitives.ReadUInt32LittleEndian(file.AsSpan((3 << 20) + 1024 + 0x60)) | open);
            file[(3 << 20) + 1024 + 0x274] = century;
            System.Text.Encoding.UTF8.GetBytes(folder).CopyTo(file, (3 << 20) + 1024 + 0x88);
        }));
        var day = new DateTimeOffset(2026, 12, 24, 18, 2, 0, TimeSpan.Zero);
        var known = With((uint)day.ToUnixTimeSeconds(), files: 1000, free: 900, folder: "/projects");
        Same((day, 89L, "/projects"), (known.Written!.Value, known.Files!.Value, known.LastFolder!));
        // Ext4 counts on after 2106 in a byte of its own.
        Same(new DateTimeOffset(2106, 2, 7, 6, 28, 16, TimeSpan.Zero), With(century: 1).Written!.Value);
        Same((null, (string?)null), (With().Written, With().LastFolder));
        // A disk that was not let go still counts as it did at the beginning, so nobody says a number. The same for numbers that cannot be.
        foreach (var unsure in new[] { With(files: 1000, free: 900, open: 4), With(files: 10, free: 900) }) Same(null, unsure.Files);
        Same(0L, With(files: 11, free: 0).Files!.Value);
        // A name that nobody could write on a line, or that is no folder, is not shown.
        foreach (string strange in new[] { "projects", "/", "/pro\njects" }) Same(null, With(folder: strange).LastFolder);
    }

    public void A_damaged_disk_file_is_not_guessed()
    {
        foreach (var file in new[]
        {
            Image(file => file[2 << 20] = 0), Image(file => BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan((2 << 20) + 48), 2 << 20)), Image(entry: (1UL << 20) | 6), Image(entry: (900UL << 20) | 6),
            Image(file => BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan((3 << 20) + 1024 + 4), uint.MaxValue)), new byte[4 << 20]
        })
            try { Probe(file); throw new InvalidOperationException("It was read as a disk."); }
            catch (InvalidDataException) { }
    }

    // A stand-in for Linux: it takes both programs as the real one does and then answers by the script
    private static async Task<LinuxHelper> Linux(string script, int seconds = 5)
    {
        string text = "import sys, json, time\nf = sys.stdin.buffer\nfor _ in (1, 2): f.read(int(f.readline()))\ndef say(value): print(json.dumps(value), flush=True)\n" + script;
        var start = new ProcessStartInfo("python3", ["-I", "-B", "-c", text]) { RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true };
        return await LinuxHelper.Greet(new(Guid.NewGuid(), "Test"), Process.Start(start)!, () => Task.FromResult("apt"), _ => { }, default, seconds);
    }

    private const string Hello = "say(dict(uid=1000, login='me', boot='b', devices=[]))\n";

    private static async Task<Refusal> Fails(Func<Task> work)
    {
        try { await work(); }
        catch (Refusal refusal) { return refusal; }
        throw new InvalidOperationException("Nothing was refused.");
    }

    [OnlyInLinux]
    public async Task Linux_answers_requests_in_its_own_words()
    {
        await using var linux = await Linux(Hello + """
            for line in f:
                request = json.loads(line)
                if request['do'] == 'disk' and request['args'][0] == 'names':
                    say(dict(result=dict(names=[dict(folder=request['args'][1], state='left', sure=False, by='earlier', removable=True, why='locked', message='It is empty.', image=None, path=None,
                        locked=True, owner='root', born=1700000000, files=[], count=0, folders=0, size=0, complete=True, line=None)], now=dict(disks=[], boot='b', login='me'))))
                elif request['do'] == 'disk':
                    say(dict(error='busy', message='In use by ' + ' '.join(request['args'])))
                elif request['do'] == 'missing':
                    say(dict(result=dict(names=['mkfs.ext4', 'fstrim'])))
                else:
                    say(dict(stage='Checking the filesystem', done=1, total=4))
                    say(dict(result=dict(outcome='checked', total=5, free=3, available=2)))
            """);
        var name = (await linux.Names(["/data"])).Single();
        Same("/data left earlier locked True", $"{name.Folder} {name.State} {name.By} {name.Why} {name.Locked}");
        Same("mkfs.ext4", string.Join(' ', await linux.MissingTools()));
        var refusal = await Fails(() => linux.Disconnect(new("11111111-2222-3333-4444-555555555555"), 7));
        Same("busy In use by disconnect 11111111-2222-3333-4444-555555555555 7", $"{refusal.Code} {refusal.Detail}");
        var steps = new List<Progress>();
        Same(new Health("checked", 5, 3, 2), await linux.Maintain(Guid.NewGuid(), 1, null, "health", steps.Add, default));
        Same(new Progress("Checking the filesystem", 1, 4), steps.Single());
    }

    [OnlyInLinux]
    public async Task A_Linux_that_does_not_start_says_why()
    {
        Same(Codes.Start, (await Fails(() => Linux("print('There is no distribution with the supplied name.')"))).Code);
        var without = await Fails(() => Linux("sys.exit('nsenter: failed to execute /usr/bin/python3: No such file')"));
        Same($"{Codes.Python} Test apt True", $"{without.Code} {without.Facts["name"]} {without.Facts["manager"]} {Guid.TryParse(without.Facts["linux"], out _)}");
        Same(Codes.Start, (await Fails(() => Linux("time.sleep(20)", 1))).Code);
        // WSL itself could not begin the program. Its log is the only place with the reason.
        var refusal = await Fails(() => Linux($"sys.exit('<3>{Own}')"));
        Same($"{Codes.Start} 1 {Own}", $"{refusal.Code} {refusal.Facts["exit"]} {refusal.Detail}");
        Same("sh: not found", (await Fails(() => Linux($"print('<3>{Own}')\nsys.exit('sh: not found')"))).Detail);
    }

    // wsl.exe ends with an error of its own when Linux ends before it has read everything. In Windows that hid the missing Python about once in 45 times.
    [OnlyInLinux]
    public async Task A_Linux_without_Python_reads_everything_before_it_says_so()
    {
        Process Begin(string python)
        {
            string[] words = LinuxHelper.Command(1000, python);
            return Process.Start(new ProcessStartInfo(words[0], words[1..]) { RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true })!;
        }
        using var without = Begin("/nowhere/python3");
        // More than a pipe holds, so this fails when nobody reads it.
        await without.StandardInput.WriteAsync(LinuxHelper.Programs());
        await without.StandardInput.FlushAsync();
        await without.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(10));
        Same("127 /nowhere/python3 is not there", $"{without.ExitCode} {(await without.StandardError.ReadToEndAsync()).Trim()}");
        Same(Codes.Python, (await Fails(() => LinuxHelper.Greet(new(Guid.NewGuid(), "Test"), Begin("/nowhere/python3"), () => Task.FromResult("apt"), _ => { }, default))).Code);
        // The real helper starts through the same door. This account may not be able to serve, but both programs arrive there and run.
        await using var linux = await LinuxHelper.Greet(new(Guid.NewGuid(), "Test"), Begin("/usr/bin/python3"), () => Task.FromResult("apt"), _ => { }, default, 20);
        await linux.MissingTools();
    }

    [OnlyInLinux]
    public async Task A_request_that_lacks_a_program_says_how_it_can_be_installed()
    {
        await using var linux = await Linux(Hello + "f.readline()\nsay(dict(error='tools', message='Install e2fsck in this distribution first.'))\nf.readline()");
        var refusal = await Fails(() => linux.Connect(Guid.NewGuid(), 1, "/data", null, null, On('C', @"Disks\a.vhdx")));
        Same($"{Codes.Tools} Test apt True", $"{refusal.Code} {refusal.Facts["name"]} {refusal.Facts["manager"]} {Guid.TryParse(refusal.Facts["linux"], out _)}");
    }

    // The installation: another script in the place of the real one, which linux/install-real.py runs in containers. It would change this Linux.
    private static Task<(string Word, string Text)> Installs(string script, string[] words, int seconds = 5, CancellationToken cancel = default) => Installer.Run(new(Guid.NewGuid(), "Test"), words, seconds, cancel, arguments =>
        Process.Start(new ProcessStartInfo(arguments[0], arguments[1..]) { RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true })!, script);

    [OnlyInLinux]
    public async Task The_installer_is_read_as_a_whole_and_gets_its_words()
    {
        // Longer than what a shell reads at once, with quotes, a text over several lines and letters of more than one byte.
        string script = string.Concat(Enumerable.Range(0, 2000).Select(number => $"# Zeile {number} mit ä, \"$1\" und '*'\n")) + "words='two\nlines'\necho \"$words\"\nprintf '%s|' \"$@\"\necho\necho '= ok'\n";
        var (word, text) = await Installs(script, ["fetch", "python"]);
        Same("ok two\nlines\nfetch|python|", $"{word} {text}");
    }

    [OnlyInLinux]
    public async Task The_installer_hears_a_stop_and_cleans_up_first()
    {
        using var stop = new CancellationTokenSource(300);
        string mark = Path.Combine(Directory.CreateTempSubdirectory("installer-").FullName, "stopped");
        var clock = Stopwatch.StartNew();
        try { await Installs($"while read -r line; do :; done\necho > '{mark}'\necho '= stopped'\n", ["fetch", "python"], cancel: stop.Token); throw new InvalidOperationException("It was not stopped."); }
        catch (OperationCanceledException) { }
        Same(true, File.Exists(mark) && clock.Elapsed.TotalSeconds < 10);
        Directory.Delete(Path.GetDirectoryName(mark)!, true);
    }

    [OnlyInLinux]
    public async Task An_installer_that_ends_in_the_middle_leaves_the_result_open()
    {
        var refusal = await Fails(() => Installs("echo 'Unpacking python3'\nexit 1\n", ["install", "python"]));
        Same($"{Codes.Stopped} True Unpacking python3", $"{refusal.Code} {refusal.IsUncertain} {refusal.Detail}");
        refusal = await Fails(() => Installs("echo 'There is no distribution with the supplied name.' >&2\nexit 1\n", ["fetch", "python"]));
        Same($"{Codes.Start} False There is no distribution with the supplied name.", $"{refusal.Code} {refusal.IsUncertain} {refusal.Detail}");
        // Too long. Whether an installation came to its end then, nobody knows.
        foreach (string word in new[] { "fetch", "install" })
        {
            refusal = await Fails(() => Installs("read -r line\n", [word, "python"], 1));
            Same($"{Codes.Timeout} {word == "install"}", $"{refusal.Code} {refusal.IsUncertain}");
        }
    }

    public void Every_word_of_the_installer_is_a_reason()
    {
        using var script = new StreamReader(typeof(Installer).Assembly.GetManifestResourceStream("install.sh")!);
        var words = System.Text.RegularExpressions.Regex.Matches(script.ReadToEnd(), @"(?m)^[^#\n]*?\bend (\w+)").Select(match => match.Groups[1].Value).Distinct().ToArray();
        Same("busy half offline ok other readonly room source stopped unknown", string.Join(' ', words.Order()));
        Installer.Check(new(Guid.NewGuid(), "Test"), ("ok", ""));
        string[] codes = [.. words.Where(word => word != "ok").Select(word => { try { Installer.Check(new(Guid.NewGuid(), "Test"), (word, "")); return ""; } catch (Refusal refusal) { return refusal.Code; } })];
        Same(words.Length - 1, codes.Distinct().Count(code => code.Length > 0));
        Same(1, codes.Count(code => code == Codes.NotInstalled));  // Only "other" has no reason of its own.
    }

    [OnlyInLinux]
    public async Task A_Linux_that_ends_in_the_middle_leaves_the_result_open()
    {
        await using var linux = await Linux(Hello + "f.readline()\nsys.exit('killed')");
        var refusal = await Fails(() => linux.Connect(Guid.NewGuid(), 1, "/data", null, null, On('C', @"Disks\a.vhdx")));
        Same(Codes.Stopped, refusal.Code);
        Same(true, refusal.IsUncertain);
        Same(Codes.Stopped, (await Fails(() => linux.Ready(Guid.NewGuid()))).Code);
    }

    [OnlyInLinux]
    public async Task When_the_window_fails_Linux_is_heard_to_its_end_and_answers_the_next_question()
    {
        await using var linux = await Linux(Hello + "f.readline()\nsay(dict(stage='check', done=1, total=4))\nassert f.readline() == b'cancel\\n'\nsay(dict(stage='check', done=2, total=4))\nsay(dict(error='cancelled', message='Cancelled.'))\n"
            + "assert json.loads(f.readline())['do'] == 'missing'\nsay(dict(result=dict(names=['e2fsck'])))\nf.readline()");
        int told = 0;
        try { await linux.Maintain(Guid.NewGuid(), 1, null, "health", _ => { told++; throw new NotSupportedException(); }, default); throw new InvalidOperationException("Nobody heard it."); }
        catch (NotSupportedException) { }
        Same(1, told);
        Same("e2fsck", (await linux.MissingTools()).Single());
    }

    [OnlyInLinux]
    public async Task Stop_reaches_Linux_and_waits_for_its_answer()
    {
        await using var linux = await Linux(Hello + "f.readline()\nsay({})\nassert f.readline() == b'cancel\\n'\nsay(dict(error='cancelled', message='Cancelled.'))\nf.readline()");
        using var stop = new CancellationTokenSource(200);
        try { await linux.Maintain(Guid.NewGuid(), 1, null, "health", _ => { }, stop.Token); throw new InvalidOperationException("It was not stopped."); }
        catch (OperationCanceledException) { }
    }

    private sealed class NoTasks : ITasks
    {
        public readonly Dictionary<string, string> All = [];
        public int Wrote;
        public string Person => "S-1-5-21-1";
        public bool Has(string name) => All.ContainsKey(name);
        public void Write(string name, string xml) { All[name] = xml; Wrote++; }
        public void Remove(string name) => All.Remove(name);
    }

    public void Windows_has_one_task_as_long_as_there_are_automatic_backups()
    {
        string folder = Directory.CreateTempSubdirectory("task-").FullName;
        try
        {
            var (tasks, day) = (new NoTasks(), new DateTime(2027, 1, 4));
            var hourly = new Hourly(tasks, folder);
            hourly.Keep(false, On('C', @"App\app.exe"), day);
            Same(0, tasks.Wrote);
            hourly.Keep(true, On('C', @"App\app.exe"), day);
            hourly.Keep(true, On('C', @"App\app.exe"), day.AddDays(9));
            Same((1, 1), (tasks.All.Count, tasks.Wrote));
            True(tasks.All.Values.Single() is var said && said.Contains("PT1H") && said.Contains("LeastPrivilege") && said.Contains("--backups"), "The task is another one.");
            // The folder of the program moved, and somebody deleted the task.
            hourly.Keep(true, On('D', @"App\app.exe"), day);
            tasks.All.Clear();
            hourly.Keep(true, On('D', @"App\app.exe"), day);
            Same((1, 3), (tasks.All.Count, tasks.Wrote));
            hourly.Keep(false, On('D', @"App\app.exe"), day);
            Same((0, 0), (tasks.All.Count, Directory.GetFiles(folder).Length));
        }
        finally { Directory.Delete(folder, true); }
    }

    public void A_file_gets_a_second_name_each_time_and_keeps_its_first_one()
    {
        string folder = Directory.CreateTempSubdirectory("ways-").FullName;
        try
        {
            string file = Path.Combine(folder, "work.vhdx"), other = Path.Combine(folder, "other.vhdx"), place = Path.Combine(folder, Ways.FolderName);
            File.WriteAllText(file, "work");
            File.WriteAllText(other, "other");
            // The length stands for the file behind a name.
            var ways = new Ways((name, of) => File.Copy(of, name), name => File.Exists(name) ? new FileInfo(name).Length.ToString() : null);
            Same(0, ways.Of(file).Length);
            string first = ways.Next(file), second = ways.Next(file), apart = ways.Next(other);
            True(first != second && first.EndsWith(".vhdx"), "It is the same name again.");
            Same((2, apart), (ways.Of(file).Length, ways.Of(other).Single()));
            using (new FileStream(second, FileMode.Open, FileAccess.Read, FileShare.None)) ways.Forget(file);
            Same(second, ways.Of(file).Single());
            ways.Forget(file);
            Same((0, "work"), (ways.Of(file).Length, File.ReadAllText(file)));
            // Without the first name the second one is the last copy. Nobody may take it.
            File.Delete(other);
            ways.Forget(other);
            True(File.Exists(apart), "The last name of a file was deleted.");
            File.WriteAllText(other, "another file");
            ways.Forget(other);
            True(File.Exists(apart), "The name of another file was deleted.");
            File.WriteAllText(other, "other");
            ways.Forget(other);
            True(!Directory.Exists(place), "The empty folder stays.");
            bool isRefused = false;
            try { new Ways((_, _) => throw new IOException(), _ => "1").Next(file); } catch (IOException) { isRefused = true; }
            True(isRefused, "A drive that cannot do it says nothing.");
            True(!Directory.Exists(place), "A drive that cannot do it keeps an empty folder.");
        }
        finally { Directory.Delete(folder, true); }
    }

    public void What_this_PC_lacks_is_named_and_asked_for()
    {
        foreach (var (version, hasLinux, hasPlatform, isAsked, state, words) in new[]
        {
            ("2.6.1.0", true, false, false, WslState.Ready, "--install --distribution Ubuntu"), ("2.6.1.0", false, true, false, WslState.Ready, "--install --distribution Ubuntu"),
            ("2.6.1.0", false, false, false, WslState.Missing, "--install"), ("2.6.1.0", false, false, true, WslState.NeedsRestart, "--install"), ((string?)null, false, false, true, WslState.NeedsRestart, "--install"),
            (null, false, false, false, WslState.Missing, "--install"), (null, true, true, true, WslState.TooOld, "--update")
        })
            Same((state, words), (Wsl.StateOf(version, hasLinux, () => hasPlatform, isAsked), string.Join(' ', Wsl.Wanted(Wsl.StateOf(version, hasLinux, () => hasPlatform, isAsked)))));
    }
}
