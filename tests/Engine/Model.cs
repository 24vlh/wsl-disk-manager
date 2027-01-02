namespace WslDisks.Tests;

/// <summary>The app or the whole PC stopped here. Nothing after this reaches the disk.</summary>
internal sealed class Cut : Exception;

/// <summary>
/// A PC with Windows, WSL and distributions in memory. It counts every action and can stop at any of them, before the effect, in the middle or after it.
/// </summary>
internal sealed class Pc : IDiskFiles, IWsl
{
    internal sealed class Disk
    {
        public required string Id;
        public Guid Image;
        public long Capacity;
        /// <summary>What the file holds, one number for each GiB. -1 is what a power cut leaves.</summary>
        public int[] Blocks = [];
        public Guid? Uuid;
        public bool Broken, Blank = true, Denied, Unreadable, Errors, NeedsDecision, Trimmed, Guarded;
        /// <summary>Linux found an error while the disk was used.</summary>
        public bool Marked;
        /// <summary>The size of the filesystem, when it is smaller than the disk.</summary>
        public long? Filesystem;
        public DateTime Modified;
        /// <summary>Empty when Windows did not finish the file, so that nobody can tell.</summary>
        public string Type = "ext4";
        /// <summary>Files on the disk, copies that are not complete and finished ones that Linux still remembers.</summary>
        public HashSet<string> Entries = [];
        public Dictionary<(Guid Source, string Folder), int> Open = [];
        public Dictionary<(Guid Source, string Folder), (Guid Work, CopiedFiles Copy)> Noted = [];
        /// <summary>What is in a file, when it is not simply "text of" and its name.</summary>
        public Dictionary<string, string> Texts = [], Links = [], Twins = [];
        public Dictionary<string, long> Changed = [];
        public Dictionary<string, int> Modes = [];
        /// <summary>Files that the disk does not give back.</summary>
        public HashSet<string> Bad = [];
        /// <summary>Something stopped before the last writes were finished.</summary>
        public bool Behind;
        public string? Label;
        public string Text(string name) => Texts.GetValueOrDefault(name) ?? "text of " + Twins.GetValueOrDefault(name, name);
        /// <summary>Null deletes the file.</summary>
        public void Write(string name, string? text, long? when = null)
        {
            if (text is null) Entries.Remove(name);
            else
            {
                Entries.Add(name);
                (Texts[name], Changed[name]) = (text, when ?? Tree.Now);
            }
        }
        /// <summary>A person or a program changes a file, so the disk file is another one than before.</summary>
        public void Use(string name, string? text, long? when = null)
        {
            Write(name, text, when);
            Blocks = [.. Blocks[..^1], Math.Abs(Blocks[^1]) + 100];
            Modified = Modified.AddMinutes(1);
        }
        public Disk Copy(string id) => new() { Id = id, Image = Image, Capacity = Capacity, Blocks = [.. Blocks], Uuid = Uuid, Broken = Broken, Blank = Blank, Modified = Modified, Errors = Errors, Marked = Marked, Guarded = Guarded, Trimmed = Trimmed, Filesystem = Filesystem, Entries = [.. Entries], Open = new(Open), Noted = new(Noted), Texts = new(Texts), Links = new(Links), Twins = new(Twins), Changed = new(Changed), Modes = new(Modes), Bad = [.. Bad], Behind = Behind, Label = Label };
    }

    internal sealed class Linux(Guid id, string name)
    {
        public Distribution Info = new(id, name);
        public bool Running, Dead;
        public Dictionary<Guid, string> Rules = [], Mounts = [], Names = [], Auto = [], AutoFolders = [];
        public HashSet<Guid> Paused = [];
        /// <summary>What the default account may do on a disk. Without an entry it may write.</summary>
        public Dictionary<Guid, string> Access = [];
        /// <summary>Disks whose files the default account may use because the app gave it the right, with what it could do before.</summary>
        public Dictionary<Guid, string> Given = [];
        public Dictionary<string, string[]> Folders = [];
        public HashSet<string> Others = [];
        public string? Busy;
        /// <summary>What it noted at its start about disks that it could not bring back.</summary>
        public Dictionary<Guid, string> Problems = [];
        /// <summary>The containers of Podman, which keeps every connected disk. Null while it does not run.</summary>
        public string[]? Podman;
        /// <summary>The program does not listen when it is asked to end.</summary>
        public bool Stubborn;
        /// <summary>What it says instead when somebody asks whether anything is behind a disk that it shows.</summary>
        public Func<string>? Reaches;
        public bool RefusesHalfway;
        public Queue<string[]> LostWrites = [];
        /// <summary>The disks that somebody asked it to write out.</summary>
        public readonly List<Guid> Flushed = [];
        /// <summary>Of this disk it does not say whether everything is written.</summary>
        public Guid? Mute;
        public string[] MissingTools = [], SeldomMissing = [];
        /// <summary>It has no Python 3, so no helper starts there.</summary>
        public bool NoPython;
        public string Manager = "apt";
        /// <summary>Why the next attempts to download or to install fail, one after the other.</summary>
        public Queue<string> FetchFaults = [], InstallFaults = [];
        /// <summary>The package manager says that all went well, and Python still does not start.</summary>
        public bool InstallsNothing;
        /// <summary>A download that takes until this ends or somebody stops it.</summary>
        public Task? Fetching;
    }

    public readonly Dictionary<string, Disk> Files = new(WslDisks.Rules.Paths);
    public readonly HashSet<string> Attached = new(WslDisks.Rules.Paths), OpenInWindows = new(WslDisks.Rules.Paths), Taken = new(WslDisks.Rules.Paths), Stuck = new(WslDisks.Rules.Paths), KeepsItsRight = new(WslDisks.Rules.Paths), StillCounted = new(WslDisks.Rules.Paths);
    /// <summary>
    /// What WSL had when a drive went away, by its path. Linux shows the disk ID all that time and can read nothing on it, while Windows calls the file free as soon as the drive is back.
    /// A real WSL keeps such a connection until it ends. Asked to give it back, it takes the folder away and refuses with "Operation not permitted", and Linux keeps showing the disk.
    /// </summary>
    public readonly Dictionary<string, Disk> CutOff = new(WslDisks.Rules.Paths);
    public readonly List<Linux> Systems = [];
    public readonly List<string> Did = [];
    public readonly Dictionary<char, long> Free = new() { ['C'] = 900L << 30, ['D'] = 900L << 30 };
    /// <summary>Drives on a cable.</summary>
    public readonly HashSet<char> External = [];
    public int Actions, CutAt = -1;
    public bool WrongSum;
    public bool Stopped, AnswerNo;
    /// <summary>The drive writes something else than it was given, once.</summary>
    public bool BadCopy;
    /// <summary>Windows does not change the size of a file.</summary>
    public bool RefusesSize;
    private int ids;
    private readonly SemaphoreSlim gate = new(1);

    public string NewId() => $"{1:X16}:{++ids:X32}";

    /// <summary>Somebody pulls the cable and puts it in again. WSL goes on all that time, because a program runs in Linux.</summary>
    public void Replug(char drive)
    {
        Unplug(drive, out long free);
        Free[drive] = free;
    }

    public void Unplug(char drive, out long free)
    {
        Free.Remove(drive, out free);
        foreach (var path in Attached.Where(path => char.ToUpperInvariant(path[0]) == drive).ToArray())
        {
            Attached.Remove(path);
            CutOff[path] = Files[path];
        }
    }

    /// <summary>One moment at which everything can stop.</summary>
    public void Tick(string what)
    {
        Threads[Environment.CurrentManagedThreadId] = true;
        if (Stopped) throw new Cut();
        if (Actions++ == CutAt)
        {
            Stopped = true;
            throw new Cut();
        }
        if (what.Length > 0) Did.Add(what);
    }

    /// <summary>The next start of the app. After a power cut Windows and WSL start again too.</summary>
    public void Start(bool power)
    {
        (Stopped, CutAt) = (false, -1);
        gate.Dispose2();
        if (power) StopWsl();
    }

    public Task Stop()
    {
        if (RefusesStop) throw new Refusal(Codes.NotStopped);
        Tick("stop WSL");
        StopWsl();
        Tick("");
        return Task.CompletedTask;
    }
    public bool RefusesStop;

    public void StopWsl()
    {
        Attached.Clear();
        CutOff.Clear();
        StillCounted.Clear();
        foreach (var system in Systems)
        {
            system.Running = false;
            system.Mounts.Clear();
            system.Paused.Clear();
        }
    }

    /// <summary>Nobody used WSL for a while, so it ended by itself. It attaches its disks again at the next start, and Linux mounts those that have a line in /etc/fstab. What something else mounted by hand is gone.</summary>
    public void Idle()
    {
        foreach (var (path, disk) in CutOff) if (Free.ContainsKey(char.ToUpperInvariant(path[0])) && Files.GetValueOrDefault(path) == disk) Attached.Add(path);
        CutOff.Clear();
        foreach (var system in Systems)
        {
            system.Running = false;
            system.Mounts.Clear();
        }
    }

    public void Open(Linux system)
    {
        if (system.Running) return;
        system.Running = true;
        foreach (var (image, folder) in system.Rules) if (Seen(image) is not null && !IsCutOff(image) && !system.Paused.Contains(image)) system.Mounts[image] = folder;
        foreach (var (image, path) in system.Auto)
        {
            if (system.Paused.Contains(image) || CutOff.ContainsKey(path) || !Free.ContainsKey(char.ToUpperInvariant(path[0])) || !Files.TryGetValue(path, out var disk) || disk.Image != image) continue;
            Attached.Add(path);
            system.Mounts[image] = system.Rules[image] = system.AutoFolders[image];
        }
    }

    // IDiskFiles

    /// <summary>Every thread that looked at a file or changed anything.</summary>
    public readonly System.Collections.Concurrent.ConcurrentDictionary<int, bool> Threads = [];

    public DiskFile Read(string path)
    {
        Threads[Environment.CurrentManagedThreadId] = true;
        if (Stopped) throw new Cut();
        if (!Free.ContainsKey(char.ToUpperInvariant(path[0]))) return new(path, Codes.DriveMissing);
        if (Plain.ContainsKey(path)) return new(path, Codes.NoDisk);
        if (!Files.TryGetValue(path, out var disk)) return new(path, Codes.FileMissing);
        long length = (long)disk.Blocks.Length << 30;
        if (Taken.Contains(path)) return new(path, Codes.InUse) { FileId = disk.Id, Length = length, Modified = disk.Modified };
        if (disk.Unreadable) return new(path, Codes.Access) { FileId = disk.Id, Length = length, Modified = disk.Modified };
        if (disk.Broken || disk.Blocks.Contains(-1)) return new(path, Codes.Damaged) { FileId = disk.Id, Length = length, Modified = disk.Modified };
        bool used = Attached.Contains(path) || OpenInWindows.Contains(path);
        return new(path)
        {
            FileId = disk.Id, Image = disk.Image, Capacity = disk.Capacity, Length = length, Allocated = length, Modified = disk.Modified, InUse = used, IsProtected = Texts.ContainsKey(path), Offset = path.EndsWith(".zip") ? 39 : 0,
            Volume = used || disk.Type == "" ? null : disk.Blank ? new("empty") : new(disk.Type, disk.Uuid, Size: disk.Filesystem ?? disk.Capacity, HasErrors: disk.Marked)
        };
    }

    public Room Room(string folder) => !Rules.IsPlace(folder) ? new(folder, 0, 0, Exists: false, Fault: Codes.NotLocal) : Free.TryGetValue(char.ToUpperInvariant(folder[0]), out long free) ? new(folder, free, 1L << 40, External.Contains(char.ToUpperInvariant(folder[0])), [folder[0]]) : new(folder, 0, 0, Fault: Codes.DriveMissing);

    public Room[] Drives() => [.. Free.Keys.Order().Select(letter => Room(letter + @":\"))];

    public void Create(string path, Guid image, long capacity)
    {
        Tick("");
        if (Files.ContainsKey(path)) throw new Refusal(Codes.Exists);
        var disk = Files[path] = new() { Id = NewId(), Image = image, Capacity = capacity, Broken = true, Blocks = [0] };
        Tick("create " + path);
        disk.Broken = false;
        Tick("");
    }

    public bool Rename(DiskFile file, string path)
    {
        Tick("");
        if (char.ToUpperInvariant(file.Path[0]) != char.ToUpperInvariant(path[0])) return false;
        if (Files.ContainsKey(path)) throw new Refusal(Codes.Exists);
        Check(file);
        Files.Remove(file.Path, out var disk);
        Files[path] = disk!;
        if (path.EndsWith(".zip") && Texts.Remove(file.Path, out var inside)) Texts[path] = inside;  // It is in the file.
        Tick($"rename {file.Path} {path}");
        return true;
    }

    public void Renumber(DiskFile file, Guid image)
    {
        Tick("");
        var disk = Check(file);
        (disk.Image, disk.Modified) = (image, disk.Modified.AddSeconds(1));
        Tick("renumber " + file.Path);
    }

    private Disk Check(DiskFile file)
    {
        if (!Files.TryGetValue(file.Path, out var disk) || disk.Id != file.FileId) throw new Refusal(Codes.Changed);
        if (Attached.Contains(file.Path) || OpenInWindows.Contains(file.Path)) throw new Refusal(Codes.InUse);
        return disk;
    }

    public void Delete(DiskFile file)
    {
        Tick("");
        Check(file);
        Files.Remove(file.Path);
        Tick("delete " + file.Path);
    }

    public async Task Copy(DiskFile file, string copy, long start, Action<long> saved, Action<long> progress, CancellationToken cancel)
    {
        await Task.Yield();
        Tick("");
        var from = Check(file);
        if (!Files.TryGetValue(copy, out var to)) (to = Files[copy] = from.Copy(NewId())).Blocks = [];
        int first = (int)(start >> 30);
        to.Blocks = [.. to.Blocks.Take(first), .. Enumerable.Repeat(-1, from.Blocks.Length - first)];
        Did.Add($"copy from {first}");
        for (int i = first; i < from.Blocks.Length; i++)
        {
            Tick("");
            cancel.ThrowIfCancellationRequested();
            to.Blocks[i] = from.Blocks[i];
            progress((long)(i + 1) << 30);
            if (i % 2 == 1) saved((long)(i + 1) << 30);
        }
        to.Modified = from.Modified;
        if (BadCopy) (to.Blocks[3], BadCopy) = (77, false);
    }

    public async Task<string?> Same(DiskFile file, string copy, Action<long> progress, CancellationToken cancel)
    {
        await Task.Yield();
        Tick("compare");
        progress(1);
        cancel.ThrowIfCancellationRequested();
        return Check(file).Blocks.SequenceEqual(Files[copy].Blocks) ? Sum(Files[copy]) : null;
    }

    public async Task<string> Digest(DiskFile file, Action<long> progress, CancellationToken cancel)
    {
        await Task.Yield();
        progress(1);
        cancel.ThrowIfCancellationRequested();
        return Sum(Check(file));
    }

    public static string Sum(Disk disk) => Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(string.Join(' ', disk.Blocks))));

    /// <summary>The descriptions beside backups.</summary>
    public readonly Dictionary<string, string> Texts = new(WslDisks.Rules.Paths);
    public void Describe(string path, string? text)
    {
        Tick("");
        if (text is null) Texts.Remove(path); else Texts[path] = text;
        Tick("describe " + path);
    }
    public string? Description(string path) => Texts.GetValueOrDefault(path);
    /// <summary>Folders that this account may not open.</summary>
    public int Closed;
    public async Task<Walk> Find(string[]? places, Action<string> found, Action<string, int> looking, CancellationToken cancel)
    {
        await Task.Yield();
        var folders = Files.Keys.Where(path => Free.ContainsKey(char.ToUpperInvariant(path[0])) && (places is null || places.Any(place => path.StartsWith(place.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase))))
            .GroupBy(path => path[..path.LastIndexOf('\\')]).ToArray();
        for (int done = 0; done < folders.Length; done++)
        {
            looking(folders[done].Key, done + 1);
            foreach (string path in folders[done])
            {
                if (cancel.IsCancellationRequested) return new(done, Closed, [.. folders[done..].Select(folder => folder.Key)]);
                found(path);
            }
        }
        return new(folders.Length, Closed, []);
    }

    public string[] Backups(string folder) => [.. Texts.Keys.Where(path => path.StartsWith(folder, StringComparison.OrdinalIgnoreCase) && Files.ContainsKey(path))];

    public Task Enlarge(DiskFile file, long capacity, Action<long, long> progress, CancellationToken cancel)
    {
        Tick("");
        var disk = Check(file);
        if (RefusesSize) throw new Refusal(Codes.Other, "Windows said no.");
        if (capacity <= disk.Capacity) throw new Refusal(Codes.Size);
        disk.Filesystem ??= disk.Capacity;
        (disk.Capacity, disk.Modified) = (capacity, disk.Modified.AddSeconds(1));
        Tick("enlarge " + file.Path);
        return Task.CompletedTask;
    }

    public Task Compact(DiskFile file, Action<long, long> progress, CancellationToken cancel)
    {
        Tick("");
        cancel.ThrowIfCancellationRequested();
        var disk = Check(file);
        if (RefusesSize) throw new Refusal(Codes.Other, "Windows said no.");
        if (disk.Trimmed) disk.Blocks = [.. disk.Blocks.Where(block => block != 0)];  // 0 is room that Linux does not use.
        disk.Modified = disk.Modified.AddSeconds(1);
        Tick("compact " + file.Path);
        return Task.CompletedTask;
    }

    /// <summary>Ordinary files on Windows, with their text.</summary>
    public Dictionary<string, string> Plain = [];

    /// <summary>Folders on Windows that something made.</summary>
    public readonly HashSet<string> Folders = new(WslDisks.Rules.Paths);

    public IDiskReader Open(DiskFile file) => new Tree(Check(file), this);

    public async Task<string> Pack(DiskFile file, string zip, BackupNote note, Action<long> progress, CancellationToken cancel)
    {
        await Task.Yield();
        Tick("");
        var from = Check(file);
        var to = Files[zip] = from.Copy(NewId());
        to.Blocks = [.. Enumerable.Repeat(-1, from.Blocks.Length)];
        for (int i = 0; i < from.Blocks.Length; i++)
        {
            Tick("");
            cancel.ThrowIfCancellationRequested();
            to.Blocks[i] = from.Blocks[i];
            progress((long)(i + 1) << 30);
        }
        string sum = Sum(to);
        Texts[zip] = (note with { Id = BackupNote.Number(sum), Sha256 = sum }).Text();
        if (BadCopy) (to.Blocks[3], BadCopy) = (77, false);
        Tick("pack " + zip);
        return sum;
    }

    public bool Exists(string path) => Files.ContainsKey(path) || Plain.ContainsKey(path) || Folders.Contains(path);
    public void MakeFolder(string path)
    {
        Tick("");
        // Windows would say nothing about a folder that is there. The real port refuses it, because its files would mix with the new ones.
        Refusal.Unless(!Exists(path), Codes.Exists, facts: ("path", path));
        Folders.Add(path);
    }
    public INewFile NewFile(string path)
    {
        if (!Folders.Contains(WslDisks.Rules.Folder(path))) throw new DirectoryNotFoundException(path);
        return Exists(path) ? throw new IOException("There is a file already.") : new NewText(this, path);
    }
    public void NameFolder(string from, string to)
    {
        Tick("");
        if (Exists(to)) throw new Refusal(Codes.Exists);
        foreach (var path in Plain.Keys.Where(path => path.StartsWith(from + @"\")).ToArray()) if (Plain.Remove(path, out var text)) Plain[to + path[from.Length..]] = text;
        foreach (var path in Folders.Where(path => path == from || path.StartsWith(from + @"\")).ToArray()) if (Folders.Remove(path)) Folders.Add(to + path[from.Length..]);
        Tick("name " + to);
    }
    public void DeleteFolder(string path)
    {
        if (!WslDisks.Rules.IsBag(path)) throw new InvalidOperationException("This folder belongs to the person.");
        Tick("");
        foreach (var file in Plain.Keys.Where(file => file.StartsWith(path + @"\")).ToArray()) Plain.Remove(file);
        Folders.RemoveWhere(folder => folder == path || folder.StartsWith(path + @"\"));
        Tick("");
    }
    public void Write(string path, string text)
    {
        Tick("");
        if (Room(path).Fault is { } fault) throw new Refusal(fault);
        Plain[path] = text;
        Tick("write " + path);
    }
    public string? Text(string path) => Plain.GetValueOrDefault(path);

    public Task<bool> Permit(DiskFile file)
    {
        Tick("permit " + file.Path);
        if (AnswerNo) return Task.FromResult(false);
        Files[file.Path].Denied = Files[file.Path].Unreadable = false;
        return Task.FromResult(true);
    }

    public string Marker(Guid distribution) => On('C', $@"Local\session-{distribution}.vhdx");

    // IWsl

    public WslState State { get; set; }
    /// <summary>How far WSL comes when somebody asks for it. Null when it fails.</summary>
    public WslState? Gets = WslState.NeedsRestart;
    public Task<bool> Get()
    {
        Tick("get WSL");
        State = Gets ?? State;
        return Task.FromResult(Gets is not null);
    }
    /// <summary>The setting of the PC, which other programs change too. Null when its file cannot be read.</summary>
    public bool? KeepsRunning { get; set; } = false;
    public Limits? Limits { get; set; } = new();
    public string SettingsFile => "settings of WSL";
    public void SetLimits(Limits seen, Limits wanted) => Limits = wanted;
    public void SetKeepsRunning(bool on)
    {
        Tick("");
        if (KeepsRunning is null) throw new Refusal(Codes.Settings);
        KeepsRunning = on;
        Tick("keep WSL running " + on);
    }
    public long? Began = 1_798_000_000;

    /// <summary>The next question about the distributions is answered only when this ends.</summary>
    public Task? Held { get; set; }

    public async Task<Distribution[]> Distributions(CancellationToken cancel)
    {
        if (Stopped) throw new Cut();
        var held = Held;
        Held = null;
        if (held is not null) await held;
        return [.. Systems.Select(system => system.Info with { Running = system.Running })];
    }

    public Task<ILinux> Open(Distribution target, Action<Progress> progress, CancellationToken cancel)
    {
        Tick("");
        var system = Systems.First(item => item.Info.Id == target.Id);
        if (system.Dead) throw new Refusal(Codes.Start, "It does not start.");
        Open(system);
        if (system.NoPython) throw new Refusal(Codes.Python, "/usr/bin/python3: No such file or directory", ("name", system.Info.Name), ("linux", system.Info.Id), ("manager", system.Manager));
        return Task.FromResult<ILinux>(new Helper(this, system));
    }

    public Task<string> Manager(Distribution target, CancellationToken cancel) => Task.FromResult(Systems.First(item => item.Info.Id == target.Id).Manager);

    public async Task Fetch(Distribution target, Kit kit, CancellationToken cancel)
    {
        Tick("");
        var system = Systems.First(item => item.Info.Id == target.Id);
        if (system.Fetching is { } fetching) await fetching.WaitAsync(cancel);
        if (system.FetchFaults.TryDequeue(out string? fault)) throw new Refusal(fault, "E: The words of the package manager");
        Tick($"fetch {kit} {system.Info.Name}");
    }

    public Task Install(Distribution target, Kit kit)
    {
        Tick("");
        var system = Systems.First(item => item.Info.Id == target.Id);
        if (gate.CurrentCount > 0) throw new InvalidOperationException("WSL could be ended in the middle of this.");
        if (system.InstallFaults.TryDequeue(out string? fault)) throw new Refusal(fault, "E: The words of the package manager");
        if (!system.InstallsNothing)
        {
            if (kit == Kit.Python) system.NoPython = false;
            else (system.MissingTools, system.SeldomMissing) = ([], []);
        }
        Tick($"install {kit} {system.Info.Name}");
        return Task.CompletedTask;
    }

    public Task Attach(string path)
    {
        Tick("");
        if (!Files.TryGetValue(path, out var disk)) throw new Refusal(Codes.FileMissing);
        if (StillCounted.Contains(path)) throw new Refusal(Codes.Held);
        if (disk.Denied) throw new Refusal(Codes.Access);
        if (CutOff.ContainsKey(path)) throw new Refusal(Codes.Held);
        if (Seen(disk.Image) is not null) throw new Refusal(Codes.Attach, "Two disks with one ID.");
        Attached.Add(path);
        disk.Modified = disk.Modified.AddSeconds(1);
        Tick("attach " + path);
        return Task.CompletedTask;
    }

    public Task Detach(string path)
    {
        Tick("");
        if (CutOff.TryGetValue(path, out var dead))
        {
            foreach (var system in Systems) system.Mounts.Remove(dead.Image);
            throw new Refusal(Codes.Detach, "The disk failed to detach: Operation not permitted.");
        }
        if (Files.TryGetValue(path, out var disk) && Systems.Any(system => system.Mounts.ContainsKey(disk.Image))) throw new Refusal(Codes.Busy, "Detached while mounted.");
        if (Stuck.Contains(path) && Attached.Contains(path)) throw new Refusal(Codes.Held);
        // It answers for the path that it was given. Another file with the same ID stays as it is.
        if (!Attached.Remove(path)) throw new Refusal(Codes.FileMissing);
        Tick("detach " + path);
        if (!KeepsItsRight.Contains(path)) return Task.CompletedTask;
        StillCounted.Add(path);  // As WSL 3.0.5 does when Windows does not let it take its right from the file.
        throw new Refusal(Codes.Held);
    }

    public async Task<IDisposable> Gate(Action<Progress> progress, CancellationToken cancel)
    {
        if (Stopped) throw new Cut();
        if (!gate.Wait(0)) await gate.WaitAsync(cancel);  // Like the real one, it hears a stop only while it waits.
        return new Leave(gate);
    }

    private sealed class Leave(SemaphoreSlim gate) : IDisposable
    {
        public void Dispose() => gate.Dispose2();
    }

    public Disk? Seen(Guid image) => Attached.Select(path => Files.GetValueOrDefault(path)).Concat(CutOff.Values).FirstOrDefault(disk => disk?.Image == image);
    /// <summary>Linux shows it, and nothing is behind it any more.</summary>
    public bool IsCutOff(Guid image) => !Attached.Any(path => Files.GetValueOrDefault(path)?.Image == image) && CutOff.Values.Any(disk => disk.Image == image);
}

internal static class Gates
{
    /// <summary>Opens the gate if it is closed.</summary>
    internal static void Dispose2(this SemaphoreSlim gate) { if (gate.CurrentCount == 0) gate.Release(); }
}

/// <summary>What wsl-disk.py and disk-tasks.py do, as far as the engine can see it. Their own stops are tested with the real files.</summary>
internal sealed class Helper(Pc pc, Pc.Linux linux) : ILinux
{
    public Distribution Target => linux.Info with { Running = true };
    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    public Task<string[]> MissingTools(bool all = false) => Task.FromResult(all ? [.. linux.MissingTools, .. linux.SeldomMissing] : linux.MissingTools);

    public Task<LinuxState> Look(IReadOnlyCollection<Guid> images)
    {
        if (pc.Stopped) throw new Cut();
        var all = images.Concat(linux.Rules.Keys).Concat(linux.Mounts.Keys).Distinct();
        return Task.FromResult(new LinuxState([.. all.Select(image => new LinuxDisk(image, pc.Seen(image) is null ? "detached" : linux.Mounts.ContainsKey(image) ? "connected" : "attached",
            linux.Mounts.GetValueOrDefault(image), linux.Rules.GetValueOrDefault(image), Auto: linux.Auto.ContainsKey(image), Problem: linux.Mounts.ContainsKey(image) ? null : linux.Problems.GetValueOrDefault(image), Access: linux.Access.GetValueOrDefault(image, "write"), Given: linux.Given.ContainsKey(image), Errors: pc.Seen(image)?.Marked == true ? 1 : 0,
            Used: (long)(pc.Seen(image)?.Blocks.Length ?? 0) << 30, Available: (pc.Seen(image)?.Capacity ?? 0) - ((long)(pc.Seen(image)?.Blocks.Length ?? 0) << 30)) { Path = linux.Auto.GetValueOrDefault(image), Name = pc.Seen(image) is null ? null : "/dev/sd" + (char)('d' + pc.Attached.Order().ToList().FindIndex(path => pc.Files.GetValueOrDefault(path)?.Image == image)), Files = pc.Seen(image)?.Entries.Count, Empty = pc.Seen(image)?.Entries.Count == 0 })], Began: pc.Began));
    }

    private Pc.Disk Need(Guid image) => pc.IsCutOff(image) ? throw new Refusal("filesystem") : pc.Seen(image) ?? throw new Refusal("missing");
    public Task Wait(Guid image) { if (pc.Stopped) throw new Cut(); _ = pc.Seen(image) ?? throw new Refusal("missing"); return Task.CompletedTask; }
    public Task<string> Reach(Guid image)
    {
        if (pc.Stopped) throw new Cut();
        return Task.FromResult(pc.Seen(image) is null ? "detached" : linux.Reaches is { } says ? says() : pc.IsCutOff(image) ? LinuxDisk.CutOff : "attached");
    }
    public Task LetGo(Guid image)
    {
        pc.Tick("");
        if (linux.Stubborn) throw new Refusal(Codes.Busy);
        if (!pc.IsCutOff(image)) throw new Refusal("connected");
        foreach (var system in pc.Systems) system.Mounts.Remove(image);
        foreach (string path in pc.CutOff.Where(item => item.Value.Image == image).Select(item => item.Key).ToArray()) pc.CutOff.Remove(path);
        pc.Tick("let go");
        return Task.CompletedTask;
    }
    public Task Ready(Guid image) => linux.Mounts.ContainsKey(image) ? throw new Refusal(Codes.Busy) : Task.CompletedTask;

    public Task<Answer> Flush(Guid image, Action<Progress> progress, CancellationToken cancel)
    {
        pc.Tick("");
        linux.Flushed.Add(image);
        if (linux.Mute == image) throw new Refusal("timeout");
        if (pc.IsCutOff(image)) return Task.FromResult(new Answer(Notes: ["Input/output error"]));
        return Task.FromResult(new Answer(Notes: linux.LostWrites.TryDequeue(out var lost) ? lost : null));
    }

    public Task<Holder[]> Holders(Guid image)
    {
        if (!linux.Mounts.TryGetValue(image, out var folder)) return Task.FromResult<Holder[]>([]);
        Holder[] programs = linux.Busy is { } program ? [new(321, 5, program, folder, DateTimeOffset.UnixEpoch, Distribution: linux.Info.Id), new(0, 0, "Windows", "", DateTimeOffset.UnixEpoch, HolderKind.Windows, linux.Info.Id)] : [];
        return Task.FromResult<Holder[]>(linux.Podman is { } containers ? [.. programs, new(1067, 7, "Podman", folder, DateTimeOffset.UnixEpoch, HolderKind.Podman, linux.Info.Id) { Containers = containers, Account = "ana" }] : programs);
    }

    public async Task<(Holder? Left, string Said)> EndPodman(Guid image, Holder podman)
    {
        Holder? now = (await Holders(image)).FirstOrDefault(program => program.Kind == HolderKind.Podman);
        if (now is null || !now.Equals(podman)) return (now, "");
        if (linux.Stubborn) return (now, "cannot stop web");
        linux.Podman = null;
        return (null, "");
    }

    public async Task<Holder[]> End(Guid image, IReadOnlyCollection<Holder> programs, bool byForce)
    {
        if (programs.Any(program => !program.CanEnd)) throw new InvalidOperationException("Linux may not end this one.");
        if (byForce || !linux.Stubborn) linux.Busy = null;
        return [.. (await Holders(image)).Where(programs.Contains)];
    }

    public Task Guard(DiskPart disk)
    {
        pc.Tick("");
        var guarded = Need(disk.Image);
        if (disk.Uuid is not null && disk.Uuid != guarded.Uuid || disk.Capacity != guarded.Capacity) throw new Refusal("identity");
        if (!linux.Mounts.ContainsKey(disk.Image)) guarded.Guarded = true;
        pc.Tick("guard");
        return Task.CompletedTask;
    }

    public Task Format(Guid image, long capacity, string folder, Guid uuid, string? label)
    {
        pc.Tick("");
        var disk = Need(image);
        disk.Label = label;
        if (linux.Mounts.ContainsKey(image)) throw new Refusal(Codes.Busy, "The disk is already in use.");
        if (!disk.Blank)
        {
            if (disk.Uuid != uuid) throw new Refusal("content", "It has data.");
            return Task.CompletedTask;
        }
        (disk.Blank, disk.Uuid) = (false, null);
        pc.Tick("format");  // Cut here leaves half a filesystem.
        disk.Uuid = uuid;
        pc.Tick("");
        return Task.CompletedTask;
    }

    private FolderName Name(string folder)
    {
        var owner = linux.Mounts.FirstOrDefault(item => item.Value == folder).Key;
        if (owner != Guid.Empty) return new(folder, "used", true, "tool", Image: owner);
        if (linux.Folders.TryGetValue(folder, out var files) && files.Length > 0) return new(folder, "files", Files: files, Count: files.Length);
        if (linux.Rules.ContainsValue(folder) || linux.Names.ContainsValue(folder)) return new(folder, "unfinished", true, "tool", true);
        return linux.Others.Contains(folder) ? new(folder, "left", false, "unknown", true) : new(folder, "free");
    }

    public Task<Answer> Connect(Guid image, long capacity, string folder, Guid? uuid, bool? auto, string path)
    {
        pc.Tick("");
        var disk = Need(image);
        if (disk.Uuid is null || uuid is not null && disk.Uuid != uuid) throw new Refusal("ext4");
        if (Name(folder) is { State: "used" } used && used.Image != image) throw new Refusal(Codes.Occupied, "Another disk is there.", ("folder", folder));
        if (Name(folder).State == "files") throw new Refusal(Codes.FolderFiles, "It has files.", ("folder", folder));
        if (linux.Mounts.TryGetValue(image, out var now) && now != folder) throw new Refusal(Codes.Elsewhere);
        if (!disk.Guarded && !linux.Mounts.ContainsKey(image)) throw new InvalidOperationException("The disk would go on writing after an error.");
        linux.Names[image] = folder;
        pc.Tick("");
        linux.Mounts[image] = folder;
        pc.Tick("");
        linux.Rules[image] = folder;
        linux.Names.Remove(image);
        if (auto == true || linux.Auto.ContainsKey(image) && auto != false) (linux.Auto[image], linux.AutoFolders[image]) = (path, folder);
        else linux.Auto.Remove(image);
        linux.Paused.Remove(image);
        pc.Tick("mount " + folder);
        return Task.FromResult(new Answer("connected", folder, disk.Uuid, linux.Auto.ContainsKey(image)));
    }

    public Task<Answer> Disconnect(Guid image, long capacity)
    {
        pc.Tick("");
        string? folder = linux.Mounts.GetValueOrDefault(image) ?? linux.Rules.GetValueOrDefault(image) ?? linux.Names.GetValueOrDefault(image);
        if (linux.Busy is { } program && linux.Mounts.ContainsKey(image)) throw new Refusal(Codes.Busy, $"In use by {program}.", ("programs", program));
        linux.Mounts.Remove(image);
        pc.Tick("");
        // The folder is gone, and then the script cannot open the disk to see whether it is free. Its line stays.
        if (pc.IsCutOff(image)) throw new Refusal("linux", "Linux reported a problem: [Errno 6] No such device or address: '/dev/sdf'");
        if (linux.RefusesHalfway) throw new Refusal("other", "The disk is unmounted, but a file could not be written.");
        linux.Rules.Remove(image);
        linux.Names.Remove(image);
        if (linux.Auto.ContainsKey(image)) linux.Paused.Add(image);
        pc.Tick("unmount " + folder);
        bool shared = pc.Systems.Any(system => system.Mounts.ContainsKey(image));
        return Task.FromResult(new Answer(pc.Seen(image) is null ? "detached" : shared ? "shared" : "attached", folder, Auto: linux.Auto.ContainsKey(image),
            Names: folder is null ? [] : [Name(folder)]));
    }

    public Task<Answer> Auto(Guid image, bool on, string path)
    {
        pc.Tick("");
        // The real one writes its line for a disk that something else mounted, too.
        if (on && linux.Mounts.TryGetValue(image, out var folder)) (linux.Auto[image], linux.AutoFolders[image], linux.Rules[image]) = (path, folder, folder);
        else if (on) linux.Auto[image] = linux.Auto.ContainsKey(image) ? path : throw new Refusal("missing", "Connect the disk first. Auto-mount needs to know its folder.");
        else linux.Auto.Remove(image);
        pc.Tick("auto " + on);
        return Task.FromResult(new Answer(Auto: on));
    }

    public Task<Shared> Share(DiskPart disk, bool on, Action<Progress> progress, CancellationToken cancel)
    {
        pc.Tick("share " + on);
        Need(disk.Image);
        progress(new(on ? "give" : "ungive", 1, 2));
        cancel.ThrowIfCancellationRequested();
        if (on) { linux.Given.TryAdd(disk.Image, linux.Access.GetValueOrDefault(disk.Image, "write")); linux.Access[disk.Image] = "write"; }
        else if (linux.Given.Remove(disk.Image, out var before)) linux.Access[disk.Image] = before;
        return Task.FromResult(new Shared(2, 0));
    }

    public Task Witness(Guid image) { pc.Tick(""); Need(image); return Task.CompletedTask; }

    public Task<Health> Maintain(Guid image, long capacity, Guid? uuid, string action, Action<Progress> progress, CancellationToken cancel)
    {
        pc.Tick(action);
        progress(new(action));
        cancel.ThrowIfCancellationRequested();
        var disk = Need(image);
        if (linux.Mounts.ContainsKey(image)) throw new Refusal(Codes.Busy);
        if (capacity != disk.Capacity) throw new Refusal("identity", $"{capacity} instead of {disk.Capacity}");
        if (action == "examine")
        {
            bool isDamaged = disk.Errors || disk.Marked;
            return Task.FromResult(new Health(isDamaged ? "damaged" : "healthy", disk.Filesystem ?? capacity, 1, 1) { Faults = disk.Errors ? 2 : 0, Noted = disk.Marked ? 3 : 0, Files = [.. disk.Bad], Report = "Pass 1: Checking inodes" });
        }
        if ((disk.Errors || disk.Marked) && action != "repair") throw new Refusal(Codes.Unhealthy);
        if (disk.Errors && disk.NeedsDecision) throw new Refusal(Codes.Manual);
        if (action == "expand")
        {
            disk.Errors = true;  // What a power cut leaves here is half a change.
            pc.Tick("");
            (disk.Errors, disk.Filesystem) = (false, null);
        }
        if (action == "compact") disk.Trimmed = true;
        if (action is "expand" or "compact")
        {
            pc.Tick("");
            return Task.FromResult(new Health(action == "expand" ? "expanded" : "trimmed", disk.Filesystem ?? capacity, 1, 1));
        }
        bool repaired = disk.Errors || disk.Marked;
        disk.Errors = disk.Marked = false;
        pc.Tick("");
        return Task.FromResult(new Health(action == "health" ? "checked" : repaired ? "repaired" : "clean", disk.Filesystem ?? capacity, 1, 1));
    }

    public Task Renew(Guid image, long capacity, Guid uuid, Guid fresh, Action<Progress> progress)
    {
        pc.Tick("");
        var disk = Need(image);
        if (disk.Uuid != uuid) throw new Refusal("identity");
        if (linux.Mounts.ContainsKey(image)) throw new Refusal(Codes.Busy);
        if (disk.Errors) throw new Refusal(Codes.Unhealthy);
        disk.Uuid = fresh;
        pc.Tick("renew");
        return Task.CompletedTask;
    }

    /// <summary>Files get their place all at once here. The real helper first copies them into a hidden folder.</summary>
    private CopiedFiles Put(Pc.Disk to, (Guid, string) key, Guid work, (string Name, string Text, string? Link)[] all, CopyChoice choice, NamePlan? plan, Action<Progress> progress, CancellationToken cancel)
    {
        string stamp = plan?.Stamp ?? "2026-12-29 14.20.00";
        List<string> both = [], replaced = [];
        long same = plan?.Same ?? 0, skipped = plan?.Skipped ?? 0;
        var places = new List<(string Name, string Text, string? Link)>();
        foreach (var file in all)
        {
            if (!to.Entries.Contains(file.Name)) { places.Add(file); continue; }
            string source = choice.Folder == "" ? file.Name : file.Name[(choice.Folder.Length + 1)..];
            var answer = plan is not null ? plan.Decided.TryGetValue(source, out var said) ? Enum.Parse<Clash>(said, true) : Clash.Refuse
                : to.Text(file.Name) == file.Text && choice.Names != Clash.Refuse ? Clash.Skip : choice.Answers?.GetValueOrDefault(source, choice.Names) ?? choice.Names;
            if (answer is Clash.Refuse or Clash.Ask) throw new Refusal(Codes.Conflict, file.Name);
            if (answer == Clash.Skip) { if (to.Text(file.Name) == file.Text) same++; else skipped++; continue; }
            if (answer == Clash.Replace)
            {
                replaced.Add(file.Name);
                to.Write($".replaced/{stamp}/{file.Name}", to.Text(file.Name));
                places.Add(file);
            }
            else
            {
                both.Add($"{file.Name} ({stamp})");
                places.Add(file with { Name = $"{file.Name} ({stamp})" });
            }
        }
        to.Modified = to.Modified.AddSeconds(1);
        to.Open.TryAdd(key, 0);
        pc.Tick("begin to copy files");
        while (to.Open[key] < places.Count)
        {
            cancel.ThrowIfCancellationRequested();
            to.Open[key]++;
            pc.Tick($"copy file {to.Open[key]}");
            progress(new("files", to.Open[key], places.Count));
        }
        foreach (var (name, text, link) in places)
        {
            to.Write(name, text);
            if (link is not null) to.Links[name] = link;
        }
        to.Open.Remove(key);
        to.Noted[key] = (work, new(places.Count, places.Sum(file => file.Text.Length), choice.Folder)
        {
            Same = same, Skipped = skipped, Both = [.. both], BothCount = both.Count, Stamp = stamp, Replaced = [.. replaced], ReplacedCount = replaced.Count, Aside = replaced.Count > 0 ? ".replaced/" + stamp : null
        });
        pc.Tick("copied all files");
        return to.Noted[key].Copy;
    }

    public Task<CopiedFiles> Transfer(DiskPart source, DiskPart dest, CopyChoice choice, long room, Guid work, Action<Progress> progress, CancellationToken cancel)
    {
        pc.Tick("");
        var (from, to, key) = (Need(source.Image), Find(dest), (source.Image, choice.Folder));
        if (from.Uuid != source.Uuid) throw new Refusal("identity");
        if (to.Noted.TryGetValue(key, out var known) && known.Work == work) return Task.FromResult(known.Copy with { Earlier = 1 });
        to.Noted.Remove(key);
        if (room is > 0 and < 1L << 20) throw new Refusal("hostspace");
        return Task.FromResult(Put(to, key, work, [.. new Tree(from).Wanted(choice).Select(file => (file.To, from.Text(file.From), from.Links.GetValueOrDefault(file.From)))], choice, null, progress, cancel));
    }

    public Task<CopiedFiles> Receive(Guid source, DiskPart dest, CopyChoice choice, NamePlan? plan, long bytes, long room, Guid work, Action<IGiver> give, Action<Progress> progress, CancellationToken cancel)
    {
        pc.Tick("");
        var (to, key) = (Find(dest), (source, choice.Folder));
        if (to.Noted.TryGetValue(key, out var known) && known.Work == work) return Task.FromResult(known.Copy with { Earlier = 1 });
        to.Noted.Remove(key);
        to.Open.Remove(key);  // The files come from the beginning again.
        if (room is > 0 and < 1L << 20) throw new Refusal("hostspace");
        var taken = new Arrived();
        give(taken);
        if (choice.Picks is null != taken.HasRoot) throw new InvalidOperationException("The top of the disk belongs to a copy of everything and to no other.");
        var copy = Put(to, key, work, [.. taken.Files.Select(file => (Picked.Join(choice.Folder, file.Key), file.Value, taken.Links.GetValueOrDefault(file.Key)))], choice, plan, progress, cancel);
        to.Noted[key] = (work, copy = copy with { Unread = [.. taken.Bad], UnreadCount = taken.Bad.Count });
        return Task.FromResult(copy);
    }

    public Task<Clashes> Clashes(DiskPart source, DiskPart dest, CopyChoice choice, Action<Progress> progress, CancellationToken cancel)
    {
        pc.Tick("");
        var (from, to) = (Find(source), Find(dest));
        var met = new Tree(from).Wanted(choice).Where(file => to.Entries.Contains(file.To)).ToLookup(file => to.Text(file.To) == from.Text(file.From));
        return Task.FromResult(new Clashes([.. met[false].Select(file => new SameName(choice.Folder == "" ? file.To : file.To[(choice.Folder.Length + 1)..], Facts(from, file.From), Facts(to, file.To)))], 0, met[true].Count()));
    }

    private static EntryFacts Facts(Pc.Disk disk, string name) => new(EntryKind.File, disk.Text(name).Length, disk.Changed.GetValueOrDefault(name));

    public Task<Met[]> Meets(DiskPart dest, string folder, IReadOnlyList<DiskEntry> entries, Action<Progress> progress, CancellationToken cancel)
    {
        pc.Tick("");
        var to = Find(dest);
        return Task.FromResult(entries.Where(entry => entry.Kind != EntryKind.Folder && to.Entries.Contains(Picked.Join(folder, entry.Path))).Select(entry =>
        {
            string name = Picked.Join(folder, entry.Path);
            return new Met(entry.Path, Facts(to, name), entry.Size == to.Text(name).Length ? Tree.Sum(to.Text(name)) : null, to.Links.GetValueOrDefault(name));
        }).ToArray());
    }

    public Task<CopiedFiles> Refresh(DiskPart source, DiskPart dest, long moment, Action<Progress> progress, CancellationToken cancel)
    {
        pc.Tick("");
        var (from, to) = (Find(source), Find(dest));
        if (moment != 0 && Later(to, moment).FirstOrDefault() is { } used) throw new Refusal(Codes.Used, used);
        foreach (var name in to.Entries.Except(from.Entries).ToArray()) to.Write(name, null);
        foreach (var name in from.Entries.Where(name => !to.Entries.Contains(name) || to.Text(name) != from.Text(name)).ToArray())
        {
            cancel.ThrowIfCancellationRequested();
            to.Write(name, from.Text(name), from.Changed.GetValueOrDefault(name));  // The copy keeps the time of the file, as in Linux.
            pc.Tick("refresh " + name);
        }
        return Task.FromResult(new CopiedFiles(to.Entries.Count, to.Entries.Sum(name => (long)to.Text(name).Length)));
    }

    private static IEnumerable<string> Later(Pc.Disk disk, long moment) => disk.Entries.Where(name => disk.Changed.GetValueOrDefault(name) > moment).Order(StringComparer.Ordinal);
    public Task<Changes> Since(DiskPart disk, long moment, CancellationToken cancel)
    {
        pc.Tick("");
        string[] names = [.. Later(Find(disk), moment)];
        return Task.FromResult(new Changes(names.Length, 0, names));
    }

    public Task<Listing> List(DiskPart disk, string folder, CancellationToken cancel)
    {
        if (pc.Stopped) throw new Cut();
        return Task.FromResult(new Listing(new Tree(Find(disk)).List(folder)));
    }

    public Task<Amount> Count(DiskPart disk, string[]? picks, CancellationToken cancel)
    {
        var found = Find(disk);
        var all = new Tree(found).Wanted(new(Picks: picks));
        return Task.FromResult(new Amount(all.Length, all.Sum(file => (long)found.Text(file.From).Length)));
    }

    public Task Take(DiskPart disk, string[]? picks, ITaker taker, Action<Progress> progress, CancellationToken cancel)
    {
        pc.Tick("");
        var found = Find(disk);
        var folders = new HashSet<string>();
        foreach (var (from, to) in new Tree(found).Wanted(new("x", picks)).Select(file => (file.From, file.To[2..])))
        {
            for (int end = to.IndexOf('/'); end > 0; end = to.IndexOf('/', end + 1)) if (folders.Add(to[..end])) taker.Folder(to[..end]);
            cancel.ThrowIfCancellationRequested();
            if (found.Links.ContainsKey(from)) { taker.Left(to, "link"); continue; }
            var text = System.Text.Encoding.UTF8.GetBytes(found.Text(from));
            taker.File(to, text.Length, DateTimeOffset.UnixEpoch);
            taker.Data(0, text.AsMemory(0, 4));
            progress(new("files", 4, text.Length));
            pc.Tick("half of " + from);
            if (found.Bad.Contains(from)) { taker.Left(to, "unread"); continue; }
            taker.Data(4, text.AsMemory(4));
            taker.End(Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(text)), text.Length);
        }
        return Task.CompletedTask;
    }

    public Task<Trial> Try(Guid image)
    {
        if (!linux.Mounts.TryGetValue(image, out var folder)) throw new Refusal("missing", "The disk is not connected.");
        string access = linux.Access.GetValueOrDefault(image, "write");
        return Task.FromResult(new Trial(access == "none" ? "rights" : "", access == "write" ? "" : Need(image).Marked ? "readonly" : "rights", "ana", "root", folder));
    }

    private Pc.Disk Find(DiskPart part) => Need(part.Image) is { } disk && disk.Uuid == part.Uuid && disk.Capacity == part.Capacity ? disk : throw new Refusal("identity");

    public Task<long> CloseCopy(Guid source, DiskPart dest, string folder)
    {
        pc.Tick("");
        Find(dest).Noted.Remove((source, folder));
        pc.Tick("close the copy");
        return Task.FromResult(Tree.Now);
    }

    public Task<bool> DropCopy(Guid source, DiskPart dest, string folder, Action<Progress> progress)
    {
        pc.Tick("");
        Find(dest).Open.Remove((source, folder));
        bool stays = Find(dest).Noted.ContainsKey((source, folder));
        pc.Tick("drop the copy");
        return Task.FromResult(stays);
    }

    public Task<bool> IsEmpty(DiskPart disk)
    {
        pc.Tick("");
        return Task.FromResult(Find(disk).Entries.Count == 0);
    }

    public Task<OpenCopy[]> OpenCopies(DiskPart disk)
    {
        if (pc.Stopped) throw new Cut();
        return Task.FromResult(Find(disk).Open.Keys.Select(key => new OpenCopy(key.Source, key.Folder)).ToArray());
    }

    public Task<FolderName[]> Names(IReadOnlyCollection<string> folders)
    {
        if (pc.Stopped) throw new Cut();
        return Task.FromResult(linux.Mounts.Values.Concat(linux.Rules.Values).Concat(linux.Names.Values).Concat(linux.Others).Distinct().Union(folders).Select(Name).ToArray());
    }

    public Task<FolderName[]> FinishNames(IReadOnlyCollection<string> folders) => Names(folders);
    public Task<FolderName> FreeName(string folder)
    {
        pc.Tick("free " + folder);
        var name = Name(folder);
        if (name.State == "used") throw new Refusal(Codes.Busy, "Disconnect it first.");
        if (!name.Removable) return Task.FromResult(name);
        linux.Others.Remove(folder);
        foreach (var image in linux.Rules.Concat(linux.Names).Where(item => item.Value == folder).Select(item => item.Key).ToArray()) { linux.Rules.Remove(image); linux.Names.Remove(image); }
        return Task.FromResult(Name(folder));
    }
}
