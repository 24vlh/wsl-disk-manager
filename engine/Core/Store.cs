using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace WslDisks;

/// <summary>
/// One JSON file in the Data folder. It is replaced as a whole and flushed, so a power cut leaves the old or the new content and never a part of both.
/// A file that makes no sense is kept under another name.
/// </summary>
internal sealed class Store<T>(string folder, string name, Func<T> empty, Func<T, bool> valid, JsonSerializerOptions options, Action? before = null)
{
    private const int Limit = 8 << 20;
    private readonly string file = Path.Combine(folder, name);

    /// <summary>The new name of a file that could not be read.</summary>
    public string? Kept { get; private set; }

    public T Read() => Load(false).Value;

    /// <summary>
    /// The content and its bytes, or null when there is no file. A file that makes no sense is put aside only by the one who has the lock, and only after a second look.
    /// Otherwise two readers would both move it, and the slower one would move the good file that was written meanwhile.
    /// </summary>
    private (T Value, byte[]? Bytes) Load(bool isGuarded)
    {
        var bytes = Bytes();
        if (bytes is null) return (empty(), null);
        try
        {
            if (bytes.Length <= Limit && JsonSerializer.Deserialize<T>(bytes, options) is { } value && valid(value)) return (value, bytes);
        }
        catch (JsonException) { }
        if (!isGuarded)
        {
            using var guard = Guard();
            return Load(true);
        }
        string aside = $"{Path.GetFileNameWithoutExtension(name)}-unreadable-{DateTime.Now:yyyyMMdd-HHmmss-fff}.json";
        try { InTurn.Move(file, Path.Combine(folder, aside), false); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { throw new Refusal(Codes.List, error.Message, ("file", name)); }
        Kept = aside;
        return (empty(), null);
    }

    /// <summary>Changes the newest content. Another program that writes at the same moment is waited for, and its change stays.</summary>
    public T Change(Func<T, T> change)
    {
        Directory.CreateDirectory(folder);
        using var guard = Guard();
        var (value, known) = Load(true);
        var next = change(value);
        var bytes = JsonSerializer.SerializeToUtf8Bytes(next, options);
        if (known is not null && bytes.AsSpan().SequenceEqual(known)) return next;
        before?.Invoke();
        string pending = Path.Combine(folder, $"{name}.{Guid.NewGuid():N}.new");
        try
        {
            using (var stream = new FileStream(pending, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                stream.Write(bytes);
                stream.Flush(true);
            }
            InTurn.Move(pending, file, true);
        }
        finally { File.Delete(pending); }
        return next;
    }

    private byte[]? Bytes()
    {
        try { return InTurn.Read(() => File.ReadAllBytes(file)); }
        catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException) { return null; }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { throw new Refusal(Codes.List, error.Message, ("file", name)); }
    }

    private FileStream Guard()
    {
        try { return Lock.Take(Lock.Place(folder, name), TimeSpan.FromSeconds(5)); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { throw new Refusal(Codes.List, error.Message, ("file", name)); }
    }
}

/// <summary>
/// Windows lets nobody replace a file while somebody has it open, not even to read it, and a reader is turned away while it is being replaced.
/// Both take milliseconds, also when a scanner looks at the file, so each waits for the other. Otherwise a look at the list could end a job in the middle.
/// </summary>
public static class InTurn
{
    public static void Move(string from, string to, bool over) => Change(() => File.Move(from, to, over));

    public static void Change(Action change) => Wait(() => { change(); return true; }, TimeSpan.FromSeconds(5));

    /// <summary>A file that this account may never open is refused in the same way, so nobody waits long for it.</summary>
    public static T Read<T>(Func<T> read) => Wait(read, TimeSpan.FromMilliseconds(500));

    private static T Wait<T>(Func<T> work, TimeSpan patience)
    {
        for (var end = DateTime.UtcNow + patience; ; Thread.Sleep(5))
        {
            try { return work(); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException && error is not (FileNotFoundException or DirectoryNotFoundException) && DateTime.UtcNow < end) { }
        }
    }
}

/// <summary>
/// A lock between programs. The open file is the lock, not its existence. Windows closes it when a program ends, however it ends,
/// but only some milliseconds later. The empty file stays, so no program ever meets one that is just being deleted.
/// </summary>
internal static class Lock
{
    public static string Place(string folder, string name) => Path.Combine(folder, "locks", name + ".lock");

    public static FileStream Take(string file, TimeSpan patience)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        for (var end = DateTime.UtcNow + patience; ; Thread.Sleep(10))
        {
            try { return new(file, FileMode.OpenOrCreate, FileAccess.Write, FileShare.None, 1); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException && DateTime.UtcNow < end) { }
        }
    }

    public static bool IsTaken(string file)
    {
        try { new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read).Dispose(); return false; }
        catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException or UnauthorizedAccessException) { return false; }
        catch (IOException) { return true; }
    }
}

public enum Kind { Create, Connect, Disconnect, Move, Check, Repair, Enlarge, Compact, Backup, PutBack, Clone, CopyFiles, MoveAll, TakeOut, Verify, Allow, Replace, Compare }

/// <summary>
/// An operation that is not finished. It is written before each step, so after any stop the engine knows what it wanted. What is really there decides how it goes on.
/// </summary>
/// <param name="Step">The step that was about to be done.</param>
public sealed record Work(Guid Id, Kind Kind, string Step, DateTimeOffset Began, Guid Image, string Path, long Capacity)
{
    public string? FileId { get; init; }
    public Guid? Uuid { get; init; }
    public Guid? Distribution { get; init; }
    public string? DistributionName { get; init; }
    /// <summary>The folder in Linux.</summary>
    public string? Folder { get; init; }
    public bool? Auto { get; init; }
    /// <summary>The disk is to be connected at the end.</summary>
    public bool Connect { get; init; }
    /// <summary>Connect: true for this one time, so the saved choice stays as it is. False makes this place the saved choice. Null leaves it as it was, for a disk that only went away for a moment.</summary>
    public bool? Once { get; init; }
    /// <summary>Connect: it may be somewhere else now and leaves that place first.</summary>
    public bool IsMoved { get; init; }
    /// <summary>Its drive was away, and Linux lets go of what is left of it first.</summary>
    public bool IsAgain { get; init; }
    /// <summary>Connect: where it was before, once it has left that place.</summary>
    public Stand? From { get; init; }
    /// <summary>Connect once: the saved choice that stays.</summary>
    public Home? Saved { get; init; }
    /// <summary>Move, back up and put back: the place of the new file.</summary>
    public string? To { get; init; }
    /// <summary>Enlarge and compact: the change is made in a copy. Otherwise it is made in the file itself.</summary>
    public bool OnCopy { get; init; }
    /// <summary>Enlarge: the new size of the disk.</summary>
    public long Wanted { get; init; }
    /// <summary>A copy: this many bytes of it are safe on the drive.</summary>
    public long Copied { get; init; }
    /// <summary>The old file when the copy began. Another date or length means that somebody used it since.</summary>
    public long Length { get; init; }
    public DateTime Modified { get; init; }
    /// <summary>Clone: the IDs of the new disk, chosen before it exists.</summary>
    public Guid? NewImage { get; init; }
    public Guid? NewUuid { get; init; }
    /// <summary>The ID inside the new file once it is complete.</summary>
    internal Guid Made => NewImage ?? Image;
    /// <summary>Move everything: the new folder on the other disk. Empty when that one is empty and takes the place of the old disk.</summary>
    public string? Place { get; init; }
    /// <summary>Move everything: where the other disk was before.</summary>
    public string? ToFolder { get; init; }
    public Guid? ToDistribution { get; init; }
    public bool ToConnected { get; init; }
    /// <summary>Move everything: the name that the other disk takes over. Title is the new name of the old one, and ToTitle what the other one was called before.</summary>
    public string? NewTitle { get; init; }
    public string? ToTitle { get; init; }
    /// <summary>Copy files and move everything: it is undone, but the copy had finished and stays on the other disk.</summary>
    public bool IsLeft { get; init; }
    /// <summary>Copy files and move everything: where the files go on the other disk.</summary>
    internal string Inner => (Kind == Kind.MoveAll ? Place : Folder) ?? "";
    internal CopyChoice Choice => new(Inner, Picks, Names, Answers);
    /// <summary>Move everything: the other disk stands in Linux where the old one was, or would have been after the next start.</summary>
    internal bool Takes => Inner == "" && Folder is not null && (Connect || Auto == true);
    /// <summary>Copy files: disk files that WSL has only for this work. They go back to Windows at the end.</summary>
    public string[] Lent { get; init; } = [];
    /// <summary>Copy files: everything is copied and compared, and this is what it was.</summary>
    public CopiedFiles? Copy { get; init; }
    /// <summary>Copy files and take out: what the person chose. Null means everything.</summary>
    public string[]? Picks { get; init; }
    public Clash Names { get; init; }
    public Dictionary<string, Clash>? Answers { get; init; }
    /// <summary>Copy files: the source is a backup or a file that is in no list. WSL never gets it, the app reads it itself.</summary>
    public bool IsRead { get; init; }
    /// <summary>Move everything: the old disk stays connected until the person has looked at the new one and says so.</summary>
    public bool IsLook { get; init; }
    /// <summary>Move everything: the person said so, and now the disks change places.</summary>
    public bool IsSwitching { get; init; }
    /// <summary>Move everything: the other disk was made for this work and holds nothing else.</summary>
    public bool IsNewDisk { get; init; }
    /// <summary>When the copy was complete, or when the new disk took over, in seconds since 1970.</summary>
    public long Moment { get; init; }
    /// <summary>Back up: what follows a good backup.</summary>
    public Next Next { get; init; }
    /// <summary>Back up: the disk only leaves Linux and waits until the others have done so too.</summary>
    public bool IsHeld { get; init; }
    /// <summary>A backup that nobody pressed a button for.</summary>
    public bool IsPlanned { get; init; }
    public BackupSet? Set { get; init; }
    /// <summary>Repair: the backup that was made for it.</summary>
    public Guid? Backup { get; init; }
    /// <summary>Going back: where the disk file lies that gets its place again.</summary>
    public string? Aside { get; init; }
    /// <summary>Going back: the question as it stood before. It stands again when going back is refused.</summary>
    public Work? Asked { get; init; }
    /// <summary>The person went back to the old file, so the one that waits for an answer is the newer one.</summary>
    public bool IsBack { get; init; }
    /// <summary>What the whole copy must have.</summary>
    public string? Sha256 { get; init; }
    /// <summary>Put back over a disk that is still there: the backup.</summary>
    public string? Source { get; init; }
    public string? SourceId { get; init; }
    /// <summary>Create, put back and clone: the name of the disk in the list.</summary>
    public string? Title { get; init; }
    /// <summary>The complete copy. With another date somebody has used it since.</summary>
    public string? NewId { get; init; }
    public DateTime NewModified { get; init; }
    public string Code { get; init; } = "";
    public string Detail { get; init; } = "";

    /// <summary>The file while it is made. The name belongs to this work alone.</summary>
    internal string Part => Aside ?? Rules.Join(Rules.Folder(To ?? Path), $"~{Id:N}{(IsPortable ? Rules.Zip : ".vhdx")}");
    /// <summary>The same for a folder with files on Windows.</summary>
    internal string Bag => Rules.Join(Rules.Folder(To ?? Path), $"~{Id:N}");
    /// <summary>Back up: disk and description in one file.</summary>
    internal bool IsPortable => Kind == Kind.Backup && Rules.IsZip(To!);
    /// <summary>Everything is done, and only the answer of the person is missing.</summary>
    public bool IsQuestion => Step is "old" or "look";
    /// <summary>Enlarge, compact and a backup in place of the disk: the old file beside the new one, until the person decides.</summary>
    public string Kept => Rules.Kept(Path, Began);
    /// <summary>The file that the person is asked about at the end, and the one that took its place.</summary>
    internal (string Old, string New) Pair => To is not null ? (Path, To) : (Kept, Path);
    /// <summary>Only a question or a name in Linux is left. The disk itself is whole and can be used.</summary>
    public bool IsDone => IsQuestion || Kind == Kind.Disconnect && Step == "names";
    internal bool IsAsked => Kind == Kind.Move || OnCopy;
    internal bool IsResize => Kind is Kind.Enlarge or Kind.Compact;
    /// <summary>A new file takes the name of the disk, and the old one steps aside.</summary>
    internal bool IsSwap => IsResize || Kind == Kind.Replace;
}

/// <summary>A place in Linux where a disk was, with everything that belonged to it.</summary>
public sealed record Stand(Guid Distribution, string Folder, bool Auto, bool Once);

/// <summary>The files that the engine keeps.</summary>
internal sealed class Data
{
    private const int Most = 256;
    private readonly Store<SavedDisk[]> disks;
    private readonly Store<Work[]> works;
    private readonly Store<Dictionary<Guid, string[]>> names;
    private readonly Store<Dictionary<Guid, BackupPlan>> plans;
    private readonly Store<BackupRecord[]> backups;
    private readonly Store<Dictionary<Guid, bool>> returns;
    private readonly Store<Dictionary<Guid, Home>> once;
    private readonly Store<Dictionary<Guid, string>> systems;
    private readonly Store<Pause> pause;
    private readonly Store<DiskList> list;
    private readonly string folder;
    /// <summary>For tests: runs right before a disk is taken.</summary>
    internal Action? OnHold;

    /// <param name="before">For tests: runs right before a file is replaced.</param>
    public Data(string folder, Action? before = null)
    {
        this.folder = folder;
        disks = new(folder, "disks.json", () => [], Valid, JsonSerializerOptions.Default, before);
        works = new(folder, "jobs.json", () => [], list => list.All(work => work is { Path.Length: > 0, Step: not null }), JsonSerializerOptions.Web, before);
        backups = new(folder, "backups.json", () => [], list => list.All(row => row is { Source: not null, Output: not null }), JsonSerializerOptions.Web, before);
        returns = new(folder, "returns.json", () => [], _ => true, JsonSerializerOptions.Web, before);
        once = new(folder, "once.json", () => [], list => list.Values.All(choice => choice is not null), JsonSerializerOptions.Web, before);
        systems = new(folder, "linux-names.json", () => [], list => list.Values.All(name => name is { Length: > 0 }), JsonSerializerOptions.Web, before);
        pause = new(folder, "pause.json", () => new(), _ => true, JsonSerializerOptions.Web, before);
        list = new(folder, "rebuild.json", () => new(DateTimeOffset.MinValue, []), found => found.Disks is not null, JsonSerializerOptions.Web, before);
        plans = new(folder, "plans.json", () => [], list => list.Values.All(plan => plan is { Folder.Length: > 0, Days: > 0, Keep: > 0, Made: not null }), JsonSerializerOptions.Web, before);
        names = new(folder, "kept-names.json", () => [], list => list.Values.All(folders => folders is not null), JsonSerializerOptions.Web, before);
    }

    private static bool Valid(SavedDisk[] list) => list.Length <= Most
        && list.All(disk => disk is { FileId.Length: 49, Capacity: > 0 } && disk.Image != Guid.Empty && Rules.IsLocal(disk.Path) && Rules.IsImage(disk.Path))
        && list.DistinctBy(disk => disk.Path, Rules.Paths).Count() == list.Length;

    public string[] Kept => [.. new[] { disks.Kept, works.Kept, names.Kept, backups.Kept, returns.Kept, once.Kept, systems.Kept, pause.Kept, list.Kept, plans.Kept }.OfType<string>()];
    public SavedDisk[] Disks => disks.Read();
    public SavedDisk? Disk(string path) => Disks.FirstOrDefault(disk => Rules.Paths.Equals(disk.Path, path));

    /// <summary>Saves an entry. instead is the old path of a disk that moved.</summary>
    public void Save(SavedDisk disk, string? instead = null) => disks.Change(list =>
    {
        int place = Array.FindIndex(list, other => Rules.Paths.Equals(other.Path, instead ?? disk.Path));
        var rest = list.Where(other => !Rules.Paths.Equals(other.Path, disk.Path) && !Rules.Paths.Equals(other.Path, instead)).ToList();
        rest.Insert(place < 0 ? rest.Count : Math.Min(place, rest.Count), disk);
        return [.. rest];
    });

    /// <summary>Changes one entry as it is at this moment, so a change of something else in it stays.</summary>
    public void Change(string path, Func<SavedDisk, SavedDisk> change) => disks.Change(list => [.. list.Select(disk => Rules.Paths.Equals(disk.Path, path) ? change(disk) : disk)]);

    public void Forget(string path) => disks.Change(list => [.. list.Where(disk => !Rules.Paths.Equals(disk.Path, path))]);

    /// <summary>
    /// The disks at these places belong to one operation until the answer is disposed, also when the app runs twice. Null when another operation has one of them.
    /// </summary>
    public IDisposable? Hold(params string?[] paths)
    {
        OnHold?.Invoke();
        var held = new Held();
        try
        {
            // A short patience, because IsHeld opens the same file for a moment.
            foreach (string path in paths.OfType<string>().Distinct(Rules.Paths)) held.Locks.Add(Lock.Take(Place(path), TimeSpan.FromMilliseconds(100)));
            return held;
        }
        catch (Exception error)
        {
            held.Dispose();
            if (error is IOException && paths.OfType<string>().Any(IsHeld)) return null;
            throw new Refusal(Codes.List, error.Message, ("file", "lock"));
        }
    }
    public bool IsHeld(string path) => Lock.IsTaken(Place(path));
    private string Place(string path) => Lock.Place(folder, "disk-" + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(path.ToUpperInvariant())), 0, 8));

    private sealed class Held : IDisposable
    {
        public readonly List<FileStream> Locks = [];
        public void Dispose() => Locks.ForEach(item => item.Dispose());
    }

    public Work[] Works => works.Read();
    /// <summary>What is recorded for the disk at one of these places, open work first.</summary>
    public Work? WorkAt(params string?[] paths) => Works.Where(work => paths.OfType<string>().Any(path => Rules.Paths.Equals(work.Path, path) || Rules.Paths.Equals(work.To, path) || Rules.Paths.Equals(work.Source, path))).OrderBy(work => work.IsDone).FirstOrDefault();
    public Work? Work(Guid id) => Works.FirstOrDefault(work => work.Id == id);
    public Work Write(Work work)
    {
        works.Change(list => [.. list.Where(other => other.Id != work.Id), work]);
        return work;
    }
    /// <summary>The disk is connected there again, so its name is in use and not left over.</summary>
    public void FinishNames(Guid image, Guid distribution) => works.Change(list => [.. list.Where(work => !(work is { Kind: Kind.Disconnect, Step: "names" } && work.Image == image && work.Distribution == distribution))]);
    public void Finish(Guid id) => works.Change(list => [.. list.Where(work => work.Id != id)]);

    public BackupRecord[] Backups => backups.Read();
    /// <summary>The newest one stands first.</summary>
    public void Save(BackupRecord row) => backups.Change(list => [.. list.Where(other => other.Id != row.Id && !Rules.Paths.Equals(other.Output, row.Output)).Append(row).OrderByDescending(item => item.Started)]);
    public void Remove(BackupRecord row) => backups.Change(list => [.. list.Where(other => other.Id != row.Id)]);

    /// <summary>
    /// Whether a disk that is not connected shall come back after a restart once it is connected again. Linux forgets that together with the folder, so it is kept here until then.
    /// While the disk is connected only Linux knows it. Null when nobody has said anything yet.
    /// </summary>
    public bool? Returns(Guid image) => returns.Read().TryGetValue(image, out bool wish) ? wish : null;
    public void SetReturns(Guid image, bool? wish)
    {
        if (Returns(image) == wish) return;
        returns.Change(all =>
        {
            var next = new Dictionary<Guid, bool>(all);
            if (wish is { } on) next[image] = on; else next.Remove(image);
            return next;
        });
    }

    /// <summary>
    /// The saved choice of a disk that is connected only this once. The list says where it is now, and this where it goes the next time. Null when both are the same.
    /// </summary>
    public Home? Once(Guid image) => once.Read().GetValueOrDefault(image);
    public void SetOnce(Guid image, Home? saved)
    {
        if (Once(image) == saved) return;
        once.Change(all =>
        {
            var next = new Dictionary<Guid, Home>(all);
            if (saved is not null) next[image] = saved; else next.Remove(image);
            return next;
        });
    }
    public Home HomeOf(SavedDisk disk) => Once(disk.Image) ?? new(disk.DistributionId, disk.Mount);

    /// <summary>The name of a Linux when it was chosen. After somebody removed it, nothing else knows what it was called.</summary>
    public string? LinuxName(Guid? distribution) => distribution is { } id ? systems.Read().GetValueOrDefault(id) : null;
    public void NameLinux(Distribution linux)
    {
        if (linux.Name.Length > 0 && LinuxName(linux.Id) != linux.Name) systems.Change(all => new(all) { [linux.Id] = linux.Name });
    }

    /// <summary>While everything is paused, Linux brings nothing back, and every wish is in <see cref="Returns"/>.</summary>
    public Pause Pause => pause.Read();
    public void SetPause(Pause next) => pause.Change(_ => next);

    /// <summary>The disks that were prepared for a new WSL and are not all back yet. Null when there are none.</summary>
    public DiskList? Waiting => list.Read() is { Disks.Length: > 0 } found ? found : null;
    public void Wait(DiskList? next) => list.Change(_ => next ?? new(DateTimeOffset.MinValue, []));

    public Dictionary<Guid, BackupPlan> Plans => plans.Read();
    public void SetPlan(Guid image, Func<BackupPlan?, BackupPlan?> change) => plans.Change(all =>
    {
        var next = new Dictionary<Guid, BackupPlan>(all);
        if (change(all.GetValueOrDefault(image)) is { } plan) next[image] = plan;
        else next.Remove(image);
        return next;
    });

    public string[] KeptNames(Guid distribution) => names.Read().GetValueOrDefault(distribution, []);
    public void KeepName(Guid distribution, string folder, bool keep) => names.Change(all =>
    {
        var rest = all.GetValueOrDefault(distribution, []).Where(other => other != folder);
        return new(all) { [distribution] = [.. keep ? rest.Append(folder) : rest] };
    });
}
