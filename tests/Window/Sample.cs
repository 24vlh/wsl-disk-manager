namespace WslDisks.App.Tests;

/// <summary>An invented PC that answers the window. It changes like a real one, and each test can make it slow, busy, refusing or broken.</summary>
internal sealed partial class Sample : IDiskWork
{
    private const long GB = 1L << 30;
    public static readonly Distribution Ubuntu = new(Guid.Parse("11111111-1111-4111-8111-111111111111"), "Ubuntu-24.04", IsDefault: true, Running: true);
    public static readonly Distribution CentOS = new(Guid.Parse("22222222-2222-4222-8222-222222222222"), "CentOS-10", Running: true);

    /// <summary>It was removed from this PC, and a disk still belongs to it.</summary>
    public static readonly Distribution Debian = new(Guid.Parse("33333333-3333-4333-8333-333333333333"), "Debian-12");
    /// <summary>When WSL started today. A disk that was connected before that came back by itself.</summary>
    public static readonly DateTimeOffset Began = new(new DateTime(2026, 12, 25, 8, 12, 0));

    /// <param name="Folder">Where it is in Linux now, or was the last time.</param>
    private sealed record Disk(string Name, string Drive, string Folder, long Capacity, long Free, long OnWindows, bool Connected, bool External = false, bool Missing = false, string? Title = null, bool Lost = false, bool Broken = false, State? Is = null, string Code = "", Kind? Half = null, long Room = 0)
    {
        public string Path => At ?? $@"{Drive}:\Disks\{Name}.vhdx";
        /// <summary>Its file, when that lies in another folder.</summary>
        public string? At { get; init; }
        /// <summary>The disk whose files a copy left here halfway.</summary>
        public Guid? Rest { get; init; }
        public string Called => Title ?? Name;
        public Guid Image { get; init; } = Guid.NewGuid();
        public Guid Linux { get; init; } = Ubuntu.Id;
        /// <summary>What Connect uses, when that is another place than the present one.</summary>
        public Home? Choice { get; init; }
        public Home Home => Choice ?? new(Linux, Folder);
        public bool? Returns { get; init; }
        public bool IsOnce { get; init; }
        /// <summary>Something else connected it.</summary>
        public bool IsForeign { get; init; }
        /// <summary>Linux let go of it, and WSL still has its file.</summary>
        public bool IsStuck { get; init; }
        /// <summary>What Linux noted when it could not bring it back.</summary>
        public string? NotBack { get; init; }
        public DateTimeOffset? Last { get; init; } = Began.AddDays(-1);
    }

    /// <summary>Their numbers stay the same, so two pictures of one screen are the same too.</summary>
    private readonly Steady<Disk> disks =
    [
        new("projects", "D", "/projects", 100 * GB, 57 * GB, 61 * GB, true) { Returns = true, Image = Guid.Parse("5f0c2a7e-81d4-4b36-9c1e-7a24d0b86e53") },
        new("photos", "E", "/photos", 500 * GB, 212 * GB, 301 * GB, true, External: true) { Returns = true, Image = Guid.Parse("b83e61d9-2c4f-47a5-8e70-1d9f5c3a6b28") },
        new("archive", "E", "/archive", 400 * GB, 310 * GB, 90 * GB, false, External: true) { Image = Guid.Parse("0d97b4c6-6e1a-4f82-b35d-c4e8207f9a1b") }
    ];
    private readonly List<Distribution> systems = [Ubuntu, CentOS];
    /// <summary>Disks in Linux that are not in the list, and their files. Null when the file lies in no folder that the app knows.</summary>
    private readonly Steady<(Distribution Linux, LinuxDisk Disk, string? File)> others = [];
    private Pause pause = new();
    private readonly SteadyMap<string, Holder[]> holders = new() { ["projects"] = [new(599, 1, "node", "/projects/shop", DateTime.Today.AddMinutes(492)), new(731, 2, "bash", "/projects", DateTime.Today.AddMinutes(542), HolderKind.Terminal)] };
    private OldName[] old =
    [
        new(CentOS, new("/data2", "left", Removable: true, By: "unknown", Why: "empty", Owner: "root", Born: At(10, 12))),
        new(CentOS, new("/backup_old", "files", Why: "files", Count: 214, Size: 1_181_116_006)),
        new(Ubuntu, new("/music", "left", Sure: true, By: "tool", Removable: true, Why: "ours", Born: At(11, 3)), "music")
    ];
    private Work? open;
    private readonly SteadyMap<string, Work> left = new();
    /// <summary>What the person wanted to see in the Explorer.</summary>
    public List<string> Shown { get; } = [];
    public void ShowFile(string path) => Shown.Add(path);
    public void ShowFolder(string linux, string folder) => Shown.Add(linux + ":" + folder);
    public void ShowTerminal(string linux, string folder) => Shown.Add(linux + ">" + folder);

    private static long At(int month, int day) => new DateTimeOffset(new DateTime(2026, month, day, 12, 0, 0, DateTimeKind.Local)).ToUnixTimeSeconds();

    /// <summary>How long one step of a long work takes. A picture of running work stops at a chosen place.</summary>
    public TimeSpan Pace { get; init; } = TimeSpan.Zero;
    public double? HoldAt { get; init; }
    private readonly TaskCompletionSource free = new(TaskCreationOptions.RunContinuationsAsynchronously);
    /// <summary>What <see cref="HoldAt"/> holds goes on to its end. A window refuses to close before, so a test that ends earlier leaves it to the next one.</summary>
    public void LetGo() => free.TrySetResult();
    private Task Hold(bool here, CancellationToken cancel) => here ? free.Task.WaitAsync(cancel) : Task.Delay(Pace, cancel);
    public bool HasOldNames { get; init; } = true;
    /// <summary>Programs that do not end when they are asked.</summary>
    public HashSet<string> Stubborn { get; init; } = [];

    public Sample WithoutPrograms() { holders.Clear(); return this; }
    public Sample WithoutDrive(string drive) { for (int i = 0; i < disks.Count; i++) if (disks[i].Drive == drive) disks[i] = disks[i] with { Missing = true }; return this; }
    /// <summary>A terminal connects it, and the app hears nothing of it.</summary>
    public void ConnectOutside(string name) => Set(disks.First(disk => disk.Name == name).Path, disk => disk with { Connected = true });
    /// <summary>Nothing is connected on the drive E.</summary>
    public Sample WithFreeDrive() { disks[1] = disks[1] with { Connected = false }; return this; }
    /// <summary>A third disk on the drive E, of which nobody can say whether something holds it.</summary>
    public Sample WithSilentDisk() { disks.Add(new("music", "E", "/music", 200 * GB, 80 * GB, 120 * GB, false, External: true, Is: State.Unknown, Code: Codes.InUse)); return WithFreeDrive(); }
    /// <summary>The copy of a stopped move had finished, so it stays when the move is undone.</summary>
    public bool IsCopied { get; init; }
    public Sample WithEmptyDisk() { disks.Add(new("scratch", "D", "/scratch", 200 * GB, 200 * GB, GB / 4, false)); return this; }
    public Sample Stopped()
    {
        var disk = disks[0] = disks[0] with { Connected = false };
        holders.Clear();
        open = Half(disk, On("D", @"Disks\scratch.vhdx"), 61);
        return this;
    }

    private static Work Half(Disk disk, string to, long percent) => new(Guid.NewGuid(), Kind.MoveAll, "files", DateTimeOffset.Now, disk.Image, disk.Path, disk.Capacity) { To = to, Copied = percent, Length = 100 };

    private DiskView View(Disk disk)
    {
        string? name = disk.Home.Distribution is not { } home ? null : systems.FirstOrDefault(system => system.Id == home)?.Name ?? (KnowsGone ? new[] { Ubuntu, Debian }.First(system => system.Id == home).Name : null);
        return Now(disk) with { Returns = disk.Returns, Plan = plans.GetValueOrDefault(disk.Path), Home = disk.Home, LinuxName = name, IsOnce = disk.IsOnce };
    }

    private DiskView Now(Disk disk)
    {
        var linux = systems.FirstOrDefault(system => system.Id == disk.Linux);
        bool isKnown = disk.Folder.Length > 0;
        var saved = new SavedDisk(disk.Path, disk.Image.ToString("N"), disk.Image, disk.Capacity, null, disk.Image, isKnown ? disk.Linux : null, isKnown ? disk.Folder : null, disk.Called, LastConnected: disk.Last, Connected: disk is { Connected: true, IsForeign: false }) with { Group = groups.GetValueOrDefault(disk.Path), Opens = opens.Contains(disk.Path) };
        var room = new Room($@"{disk.Drive}:\Disks", (disk.Drive == "E" ? 540 : 400) * GB, (disk.Drive == "E" ? 2000 : 1000) * GB, disk.External);
        if (disk.Missing) return new(saved, new DiskFile(disk.Path, Codes.DriveMissing), State.DriveMissing, Codes.DriveMissing, Distribution: linux);
        if (disk.Lost) return new(saved, new DiskFile(disk.Path, Codes.FileMissing), State.FileMissing, Codes.FileMissing, Distribution: linux, Room: room);
        if (disk.Room > 0) room = room with { Free = disk.Room };
        var file = new DiskFile(disk.Path) { Image = disk.Image, Capacity = disk.Capacity, Allocated = disk.OnWindows, Length = disk.OnWindows, InUse = false };
        if (disk.Half is { } kind)
            return new(saved, file with { InUse = disk.IsStuck }, State.Unfinished, Distribution: linux, Room: room, Unfinished: new Work(disk.Image, kind, disk.IsStuck ? "detach" : "copy", DateTimeOffset.Now, disk.Image, disk.Path, disk.Capacity) { Code = Hopeless });
        var seen = new LinuxDisk(disk.Image, "connected", disk.Folder, disk.IsForeign ? null : disk.Folder, Auto: disk is { Returns: true, IsOnce: false, IsForeign: false } && pause.Since is null, Access: disk.Broken && !stillWrites ? "read" : "write", Total: disk.Capacity, Available: disk.Free, Filesystem: "ext4", Uuid: new Guid([.. disk.Image.ToByteArray().Reverse()]).ToString(), Used: disk.Capacity - disk.Free) { Name = "/dev/sdd" };
        seen = seen with { Given = given.ContainsKey(disk.Path) };
        if (disk.Rest is { } rest) seen = seen with { Partial = [new(rest, "projects")] };
        if (disk.Is is { } state)
        {
            string? access = state switch { State.ReadOnly => "read", State.Closed => "none", State.Unsure => "unknown", _ => null };
            return new(saved, file with { Fault = state is State.NotAllowed or State.Unusable or State.Unknown && disk.Code is not (Codes.Changed or Codes.CutOff) ? disk.Code : null,
                InUse = state switch { State.NotAllowed or State.Unknown => null, State.Held or State.OpenInWindows => true, _ => access is not null } }, state, disk.Code, Linux: access is null ? null : seen with { Access = access }, Distribution: linux, Room: room);
        }
        if (disk.Connected && linux?.Running != true) return new(saved, file, State.Asleep, Distribution: linux, Room: room);
        if (disk.Connected && SilentLinux.Contains(linux!.Name)) return new(saved, file with { InUse = true }, State.Unknown, Codes.Timeout, Distribution: linux, Room: room);
        if (!disk.Connected) file = file with { Volume = new("ext4", Total: disk.Capacity, Available: disk.Free) };
        if (!disk.Connected && disk.Home.Distribution is { } home && systems.All(system => system.Id != home)) return new(saved, file, State.LinuxGone, Room: room);
        if (left.GetValueOrDefault(disk.Path) is { Kind: Kind.CopyFiles } halfway)
            return new(saved, file with { InUse = disk.Connected }, State.Unfinished, Linux: disk.Connected ? seen : null, Distribution: linux, Unfinished: halfway, Room: room);
        return new(saved, file with { InUse = disk.Connected }, disk.Broken ? State.HasErrors : disk.Connected ? State.Connected : State.Off, Linux: disk.Connected ? seen : disk.NotBack is { } why && linux?.Running == true ? new(disk.Image, "detached", Rule: disk.Folder, Auto: true, Problem: why) : null, Distribution: linux,
            Unfinished: open?.Path == disk.Path || open?.To == disk.Path ? open : left.GetValueOrDefault(disk.Path), Room: room) { Holders = disk.Connected ? holders.GetValueOrDefault(disk.Name) ?? [] : [] };
    }

    /// <summary>A place on a drive of the invented PC.</summary>
    public static string On(string drive, string path = "") => drive + ":\\" + path;

    private Disk One(string path) => disks.First(disk => disk.Path == path);
    private void Set(string path, Func<Disk, Disk> change) { int at = disks.FindIndex(disk => disk.Path == path); disks[at] = change(disks[at]); }

    private Overview All => new([.. disks.Select(View)], [.. systems.Select(system => SilentLinux.Contains(system.Name) ? new DistributionView(system, false, Codes.Timeout) : system.Running == true && Lacking(system.Id) is { Code: Codes.Python } lack ? new(system, false, lack.Code, Facts: lack.Facts) : new(system, true, Login: "ana"))], [.. others.Select(other => (other.Linux, other.Disk))])
    {
        Pause = pause, Started = systems.Any(system => system.Running == true) ? Began : null
    };

    /// <summary>A PC that is still looking for its disks.</summary>
    public bool IsSlow { get; init; }
    /// <summary>The next look sees everything as it is now, and its answer comes only when this ends.</summary>
    public Task? Held { get; set; }
    /// <summary>Only the first look gets an answer.</summary>
    public bool AnswersOnce { get; init; }
    public int Looked { get; private set; }
    public async Task<Seen> Look(CancellationToken cancel = default)
    {
        var (now, late) = (Now(), Held);
        Held = null;
        if (Looked++ > 0 && AnswersOnce) await new TaskCompletionSource().Task;
        if (late is not null) await late;
        return await now;
    }

    /// <summary>How far WSL comes when somebody asks for it. Null when it fails.</summary>
    public Wsl? Gets { get; init; } = Wsl.NeedsRestart;
    public TaskCompletionSource Got { get; } = new();
    public async Task<Result> GetWsl()
    {
        await Got.Task;
        Wsl = Gets ?? Wsl;
        return Gets is null ? new(End.Refused, Codes.NoWslCame) : new(End.Done);
    }

    private Task<Seen> Now() => IsSlow ? new TaskCompletionSource<Seen>().Task : Task.FromResult(new Seen(All, HasOldNames ? old.Count(name => name.Name.Removable && !name.IsLeft) : 0, Wsl) { PutAside = PutAside, Backed = backups.Where(one => disks.Any(disk => disk.Name == one.Key)).ToDictionary(one => disks.First(disk => disk.Name == one.Key).Path, one => one.Value[0].When) });

    public Task<Holder[]> Holders(string path, CancellationToken cancel = default) => Task.FromResult(disks.FirstOrDefault(disk => disk.Path == path) is { } disk && holders.TryGetValue(disk.Name, out var found) ? found : []);

    public async Task<Holder[]> EndHolders(string path, IReadOnlyCollection<Holder> programs, bool byForce, CancellationToken cancel = default)
    {
        await Task.Delay(Pace, cancel);
        string name = One(path).Name;
        holders[name] = [.. holders[name].Where(holder => !programs.Contains(holder) || !byForce && Stubborn.Contains(holder.Name))];
        return holders[name];
    }

    public async Task<Holder?> EndPodman(string path, Holder podman, CancellationToken cancel = default)
    {
        await Task.Delay(Pace, cancel);
        string name = One(path).Name;
        if (holders[name].First(holder => holder.Id == podman.Id) is var now && (Stubborn.Contains(now.Name) || !now.Equals(podman))) return now;
        holders[name] = [.. holders[name].Where(holder => holder.Kind == HolderKind.Podman && holder.Id != podman.Id)];
        return null;
    }

    public Wsl Wsl { get; set; }
    /// <summary>Lists of the app that could not be read.</summary>
    public string[] PutAside { get; init; } = [];
    /// <summary>A Linux that runs and does not answer, whatever it is asked.</summary>
    public string[] SilentLinux { get; init; } = [];
    /// <summary>The disk is free, but its Linux did not start, so the folder name is still reserved.</summary>
    public Sample WithWaitingName()
    {
        var disk = disks[2];
        left[disk.Path] = new(Guid.NewGuid(), Kind.Disconnect, "names", new DateTime(2026, 12, 25, 9, 30, 0), disk.Image, disk.Path, disk.Capacity) { Folder = disk.Folder, DistributionName = Ubuntu.Name };
        return this;
    }
    /// <summary>"Go on" was tried and could not do it.</summary>
    public string Hopeless { get; init; } = "";
    public Preferences Preferences { get; set; } = new(On("D", @"Disks"), On("E", @"Backups"));
    public Preferences First { get; } = new(On("D", @"Disks"), On("E", @"Backups"));
    private readonly SteadyMap<string, Backup[]> backups = new();
    public Sample WithBackups(string name = "projects", bool isApart = true)
    {
        string folder = isApart == (disks.First(disk => disk.Name == name).Drive == "D") ? On("E", @"Backups") : On("D", @"Backups");
        Preferences = Preferences with { Backups = folder };
        backups[name] = [new($@"{folder}\{name}-20261224-180200.vhdx", new DateTime(2026, 12, 24, 18, 2, 0), 60 * GB, true, isApart) { Checked = Day(12, 24, 18, 31) }, new($@"{folder}\{name}-20261210-174000.vhdx", new DateTime(2026, 12, 10, 17, 40, 0), 52 * GB, true, isApart) { Checked = Day(12, 10, 18, 4) }];
        return this;
    }
    /// <summary>What a backup can be besides right: found again and not compared, held by another program, and changed.</summary>
    public Sample WithBackupsToCheck()
    {
        var all = WithBackups().backups["projects"];
        backups["projects"] = [all[0], all[1] with { IsChecked = false, Checked = null, Code = Codes.Unverified }, new(On("E", @"Backups\projects-20261126-090500.vhdx"), new DateTime(2026, 11, 26, 9, 5, 0), 49 * GB, true, true, Codes.InUse) { Checked = Day(11, 26, 9, 30) },
            new(On("E", @"Backups\projects-20261112-201000.vhdx"), new DateTime(2026, 11, 12, 20, 10, 0), 47 * GB, false, true, Codes.Changed) { Checked = Day(11, 12, 20, 33) }];
        return this;
    }
    /// <summary>The first disk is not connected, and nothing is wrong with it.</summary>
    public Sample NotConnected() { holders.Clear(); disks[0] = disks[0] with { Connected = false }; return this; }
    public Sample Lost() { holders.Clear(); disks[0] = disks[0] with { Lost = true, Connected = false }; return this; }
    /// <summary>A container serves files of the disk under a folder of its own.</summary>
    public Sample WithContainer() { holders["projects"] = [new(2210, 1, "nginx", "/usr/share/nginx/html", DateTime.Today.AddMinutes(492), HolderKind.Container)]; return this; }
    /// <summary>Podman keeps the disk, also without a container.</summary>
    public Sample WithPodman(params string[] containers) { holders["photos"] = holders["projects"] = [new(1067, 1, "Podman", "/projects", DateTime.Today.AddMinutes(492), HolderKind.Podman) { Containers = containers, Account = "ana" }]; return this; }
    /// <summary>Another account of the same Linux uses Podman too.</summary>
    public Sample AndPodmanOf(string account, params string[] containers) { holders["projects"] = [.. holders["projects"], new(2380, 1, "Podman", "/projects", DateTime.Today.AddMinutes(551), HolderKind.Podman) { Containers = containers, Account = account }]; return this; }
    /// <summary>Every state of a disk that is rare. The list says of each what is true, and what helps.</summary>
    public Sample WithRareStates()
    {
        holders.Clear();
        disks.Clear();
        disks.AddRange([new("projects", "D", "/projects", 100 * GB, 57 * GB, 61 * GB, true), new("music", "D", "/music", 200 * GB, 80 * GB, 120 * GB, false, Is: State.Asleep), new("photos", "D", "/photos", 500 * GB, 212 * GB, 301 * GB, false, Is: State.OpenInWindows),
            new("videos", "D", "/videos", 500 * GB, 90 * GB, 410 * GB, false, Is: State.Held), new("archive", "D", "/archive", 400 * GB, 310 * GB, 90 * GB, false, Is: State.NotAllowed, Code: Codes.Access),
            new("projects-copy", "D", "/projects-copy", 100 * GB, 57 * GB, 61 * GB, false, Is: State.Twin, Code: Codes.Twin), new("notes", "D", "/notes", 20 * GB, 12 * GB, 8 * GB, false, Is: State.Unusable, Code: Codes.Changed),
            new("letters", "D", "/letters", 40 * GB, 31 * GB, 9 * GB, false, Is: State.Unknown, Code: Codes.InUse),
            new("mail", "D", "/mail", 60 * GB, 41 * GB, 19 * GB, true, Is: State.Closed), new("films", "D", "/films", 300 * GB, 80 * GB, 220 * GB, true, Is: State.Unsure), new("scans", "D", "/scans", 50 * GB, 20 * GB, 30 * GB, true, Is: State.ReadOnly)]);
        for (int at = 1; at < disks.Count; at++) disks[at] = disks[at] with { Returns = true, Linux = disks[at].Name == "music" ? CentOS.Id : Ubuntu.Id };
        return this;
    }

    /// <summary>Its Linux was removed. Two disks belonged to it.</summary>
    public Sample WithoutTheirLinux()
    {
        disks[2] = disks[2] with { Linux = Debian.Id, Returns = true };
        disks.Add(new("music", "D", "/music", 200 * GB, 80 * GB, 120 * GB, false) { Linux = Debian.Id });
        return this;
    }
    /// <summary>Whether the name of the Linux that was removed is still known.</summary>
    public bool KnowsGone { get; init; } = true;
    public Sample WithOneLinux() { systems.RemoveAll(system => system.Id != Ubuntu.Id); return this; }
    /// <summary>A Linux that works on a disk for a while. The engine takes nobody in silence, so the window has to name one.</summary>
    private bool HasWorker(string path, Guid? linux) => (disks.Find(disk => disk.Path == path)?.Connected == true ? One(path).Home.Distribution : linux ?? disks.Find(disk => disk.Path == path)?.Home.Distribution) is { } worker && systems.Any(system => system.Id == worker);
    private static readonly Result Nobody = new(End.Refused, Codes.NoLinux);
    /// <summary>One disk that nobody has chosen a place for yet.</summary>
    public Sample WithoutChoice() { disks[2] = disks[2] with { Folder = "", Choice = new(), Last = null }; return this; }
    /// <summary>The person chose earlier that the disk returns after a restart.</summary>
    public Sample WithRestart() { disks[2] = disks[2] with { Returns = true }; return this; }
    /// <summary>The disk is somewhere else for one time, and its own place stays saved.</summary>
    public Sample Once() { holders.Clear(); disks[0] = disks[0] with { Folder = "/projects-test", IsOnce = true, Choice = new(Ubuntu.Id, "/projects"), Last = Began.AddHours(1) }; return this; }
    /// <summary>Something else connected a disk of the list.</summary>
    public Sample Borrowed() { disks[1] = disks[1] with { Folder = Loose("photos"), IsForeign = true, Choice = new(), Returns = null }; return this; }
    /// <summary>Two disks in Linux that are not in the list. The file of the second one is nowhere that the app knows.</summary>
    public Sample WithStrangers()
    {
        others.Add((Ubuntu, new(Guid.NewGuid(), "connected", Loose("music"), Label: "music", Access: "write", Total: 200 * GB, Available: 80 * GB), On("D", @"Disks\music.vhdx")));
        others.Add((CentOS, new(Guid.NewGuid(), "connected", "/media/backup-disk", Auto: true, Access: "write", Total: 900 * GB, Available: 400 * GB), null));
        return this;
    }
    /// <summary>A folder of WSL itself. It goes with every restart.</summary>
    private static string Loose(string name) => string.Join('/', "", "mnt", "wsl", name);
    /// <summary>Work with a disk starts its Linux.</summary>
    private void Wake(Guid linux) { int at = systems.FindIndex(system => system.Id == linux); if (at >= 0) systems[at] = systems[at] with { Running = true }; }
    public Sample Sleeping(string linux) { int at = systems.FindIndex(system => system.Name == linux); systems[at] = systems[at] with { Running = false }; return this; }
    /// <summary>What a test can ask: how often somebody looked for disks.</summary>
    public int Searches { get; private set; }
    /// <summary>A Linux of the first WSL. It cannot use a disk file.</summary>
    public Sample WithOldLinux() { systems.Add(new(Guid.Parse("44444444-4444-4444-8444-444444444444"), "Ubuntu-18.04", Version: 1, Running: false)); return this; }
    public Sample Resumed() { pause = new(); return this; }
    public Sample Paused() { pause = new(Began.AddHours(1), SilentLinux.Length > 0 ? SilentLinux : null); return this; }
    /// <summary>It should have come back after the restart, and did not.</summary>
    public Sample Late() { disks[2] = disks[2] with { Returns = true, NotBack = $"WSL could not attach {disks[2].Path}. The file is being used by another process." }; return this; }
    /// <summary>The drive with two disks went away and came back while WSL ran. The list still has both as connected. Of the second one Linux does not say whether it still reaches it.</summary>
    public Sample CutOff(bool isAll = false)
    {
        for (int at = 1; at < 3; at++) disks[at] = disks[at] with { Connected = true, Returns = true, Is = at == 1 || isAll ? State.CutOff : State.Unknown, Code = Codes.CutOff };
        return this;
    }
    /// <summary>Linux does not let go of a disk whose drive was away.</summary>
    public bool Keeps { get; init; }
    /// <summary>Nothing is left of the connection from before its drive was away.</summary>
    private static Disk Whole(Disk disk) => disk.Code == Codes.CutOff ? disk with { Is = null, Code = "" } : disk;
    /// <summary>How many tries WSL still keeps the file of the next disk that is disconnected.</summary>
    public int HoldsFor { get; set; }
    public Sample Stuck(int tries = int.MaxValue) { holders.Clear(); HoldsFor = tries; disks[0] = disks[0] with { Half = Kind.Disconnect, IsStuck = true, Connected = false }; return this; }
    /// <summary>Who has the disk that does not become free.</summary>
    public Held Because { get; init; } = new([], [], "/dev/sdd", Began, true, []);
    public async Task<Held> Why(string path, CancellationToken cancel = default) { await Task.Delay(Pace, cancel); return Because; }

    /// <summary>More disks than the window shows at once, some with a long name.</summary>
    public Sample WithMany()
    {
        string[] names = ["customer-projects-archive-2019-2024", "photos-and-videos-of-the-family", "build-cache", "containers", "databases", "downloads", "experiments", "machine-learning-datasets", "mail-archive", "music", "notes", "virtual-machines"];
        disks.AddRange(names.Select((name, at) => new Disk(name, at % 2 == 0 ? "D" : "E", "/" + name, (100 + 50 * at) * GB, (20 + 13 * at) * GB, (60 + 20 * at) * GB, at % 3 == 0, External: at % 2 == 1)));
        return this;
    }

    /// <summary>The disks in the order of the list.</summary>
    public IEnumerable<string> Titles => disks.Select(disk => disk.Title ?? disk.Name);

    /// <summary>The PC was turned off in the middle of this work.</summary>
    public Sample Halfway(Kind kind) { holders.Clear(); disks[0] = disks[0] with { Half = kind, Connected = false }; return this; }
    public Sample NearlyFull() { disks[0] = disks[0] with { Room = 3 * GB }; return this; }
    /// <param name="writes">The disk was connected again after Linux found the errors, so Linux writes to it as before.</param>
    public Sample Broken(bool writes = false) { holders.Clear(); disks[0] = disks[0] with { Broken = true }; stillWrites = writes; return this; }
    private bool stillWrites;

    public Task<Backup[]> Backups(string path, CancellationToken cancel = default) => Task.FromResult(backups.GetValueOrDefault(One(path).Name) ?? []);
    private readonly SteadyMap<string, string> own = new(), groups = new();
    private readonly HashSet<string> opens = [];
    public Task<Result> SetOpens(string path, bool on)
    {
        if (on) opens.Add(path);
        else opens.Remove(path);
        return Task.FromResult(new Result(End.Done));
    }
    public string CommandLine(string words) => $"& \"{On("C", @"Apps\WSL Disk Manager\WSL Disk Manager.exe")}\" {words}";
    public Task<bool> MakeShortcut(string name, string words)
    {
        if (name == "Taken") return Task.FromResult(false);
        Shown.Add(name + ">" + words);
        return Task.FromResult(true);
    }
    public bool HasBegun { get; set; }
    /// <summary>What a shortcut asks for.</summary>
    public StartOrder? Order { get; set; }
    public StartOrder? Asked()
    {
        var order = Order;
        Order = null;
        return order;
    }
    private readonly Dictionary<string, State> given = [];
    /// <summary>Files that Linux protects from every change.</summary>
    public int Protected { get; init; }
    public async Task<Result> Share(string path, bool on, Action<Progress>? progress = null, CancellationToken cancel = default)
    {
        for (int part = 1; part <= 10; part++)
        {
            progress?.Invoke(new(on ? "give" : "ungive", 4120 * part, 41200));
            try { await Task.Delay(Pace, cancel); }
            catch (OperationCanceledException) { return new(End.Stopped); }
        }
        int at = disks.FindIndex(disk => disk.Path == path);
        if (on && disks[at].Is is { } state) (given[path], disks[at]) = (state, disks[at] with { Is = null });
        else if (given.Remove(path, out var before)) disks[at] = disks[at] with { Is = before };
        return new(End.Done) { Shared = new(41200, Protected) };
    }
    private readonly Dictionary<string, BackupPlan> plans = [];
    public Sample WithPlan(int at, BackupPlan plan) { plans[disks[at].Path] = plan; return this; }
    public BackupPlan? PlanOf(string name) => plans.GetValueOrDefault(disks.Find(disk => disk.Name == name)!.Path);
    public Task<Result> SetPlan(string path, string? folder, int days, int keep)
    {
        if (Fails?.Step == "plan") return Task.FromResult(new Result(End.Refused, Fails.Value.Code));
        if (folder is null) plans.Remove(path);
        else plans[path] = (plans.GetValueOrDefault(path) ?? new(folder, days, keep, Began)) with { Folder = folder, Days = days, Keep = keep, Code = "", WaitsSince = null };
        return Task.FromResult(new Result(End.Done));
    }
    public Task<Result> SetGroup(string path, string? name)
    {
        if (name is null) groups.Remove(path);
        else groups[path] = name;
        return Task.FromResult(new Result(End.Done));
    }
    /// <summary>Disks of the list that belong together.</summary>
    public Sample WithGroup(string name, params int[] places) { foreach (int at in places) groups[disks[at].Path] = name; return this; }
    public string BackupsOf(string path) => own.GetValueOrDefault(path) ?? Preferences.Backups;
    public Task<Result> SetBackupsOf(string path, string? folder)
    {
        if (folder is null) own.Remove(path);
        else own[path] = folder;
        return Task.FromResult(new Result(End.Done));
    }
    public async Task<Result> BackUp(string path, BackupTo? to = null, bool leaves = false, Action<Progress>? progress = null, CancellationToken cancel = default)
    {
        if (await Steps(progress, cancel, "check") is { } early) return early;
        // Only the picture of a running backup holds here. A repair makes its copy without telling, and holds later.
        if (await (HoldAt > 0 && progress is not null ? Walk(progress, cancel, "copy", "compare") : Steps(progress, cancel, "copy", "compare")) is { } half) return half;
        if (await Steps(progress, cancel, leaves ? "disconnect" : "connect") is { } bad) return bad;
        string name = One(path).Name;
        var when = new DateTime(2026, 12, 25, 9, 30, 0);
        var made = new Backup($@"{to?.Folder ?? BackupsOf(path)}\{name}-20261225-093000.{(to?.IsPortable == true ? "zip" : "vhdx")}", when, 61 * GB, true, true) { Checked = when, IsToday = true };
        backups[name] = [made, .. backups.GetValueOrDefault(name) ?? []];
        var image = One(path).Image;
        if (leaves) disks.Remove(One(path));
        return new(End.Done) { Backup = new(Guid.NewGuid(), Guid.Empty, made.When, path, image, Guid.Empty, made.Path, Bytes: made.Bytes) };
    }
    /// <summary>A backup whose drive has forgotten something.</summary>
    public bool HasBadBackup { get; init; }
    public async Task<Result> CheckBackup(Backup backup, Action<Progress>? progress = null, CancellationToken cancel = default)
    {
        for (int part = 0; part <= 100; part += 10)
        {
            progress?.Invoke(new("read", backup.Bytes / 100 * part, backup.Bytes));
            await Task.Delay(Pace, cancel);
        }
        return HasBadBackup ? new(End.Refused, Codes.Different) : new(End.Done);
    }
    public Task<Result> DeleteBackup(Backup backup)
    {
        foreach (string name in backups.Keys.ToArray()) backups[name] = [.. backups[name].Where(one => one != backup)];
        return Task.FromResult(new Result(End.Done));
    }
    public async Task<Result> PutBack(string path, Backup backup, string? place = null, Action<Progress>? progress = null, CancellationToken cancel = default)
    {
        if (await Steps(progress, cancel, "check", "copy", "compare", "connect") is { } bad) return bad;
        if (disks.All(disk => disk.Path != path)) disks.Add(new(System.IO.Path.GetFileNameWithoutExtension(path), path[..1], "/" + System.IO.Path.GetFileNameWithoutExtension(path), 100 * GB, 57 * GB, backup.Bytes, false) { Choice = new(null, "/" + System.IO.Path.GetFileNameWithoutExtension(path)) });  // The backup knows the folder, and no Linux.
        bool isBeside = One(path) is { Lost: false, Missing: false } && backups.ContainsKey(One(path).Name);
        Set(path, disk => disk with { Lost = false, Missing = false, Connected = isBeside });  // A file that was missing waits until the person connects it.
        return isBeside ? Beside(path, Kind.Replace) : new(End.Done);
    }
    public async Task<Result> Enlarge(string path, long capacity, Manner? how = null, Action<Progress>? progress = null, CancellationToken cancel = default)
    {
        if (!HasWorker(path, how?.Linux)) return Nobody;
        if (await Resize(how, progress, cancel, "enlarge") is { } bad) return bad;
        Set(path, disk => disk with { Free = disk.Free + capacity - disk.Capacity, Capacity = capacity });
        return how?.OnCopy == false ? new(End.Done) : Beside(path, Kind.Enlarge);
    }
    public async Task<Result> GiveBack(string path, Manner? how = null, Action<Progress>? progress = null, CancellationToken cancel = default)
    {
        if (!HasWorker(path, how?.Linux)) return Nobody;
        if (await Resize(how, progress, cancel, "compact") is { } bad) return bad;
        Set(path, disk => disk with { OnWindows = disk.Capacity - disk.Free });
        return how?.OnCopy == false ? new(End.Done) : Beside(path, Kind.Compact);
    }
    /// <summary>A copy comes first where there is one. A disk that grows cannot be stopped once Windows has begun with it.</summary>
    private async Task<Result?> Resize(Manner? how, Action<Progress>? progress, CancellationToken cancel, string change)
    {
        if (how is { OnCopy: false, IsAccepted: false } && !IsSafe) return new(End.Refused, Codes.NeedsBackup);
        if (await Steps(progress, cancel, how?.OnCopy == false ? ["detach"] : ["detach", "copy", "compare"]) is { } bad) return bad;
        if (change == "enlarge") progress?.Invoke(new(change, 0, 0, CanStop: false));
        else progress?.Invoke(new(change));
        return await Steps(null, change == "enlarge" ? default : cancel, change, "connect");
    }
    public Task<Result> SetReturns(string path, bool on)
    {
        if (!One(path).Home.IsMade) return Task.FromResult(new Result(End.Refused, Codes.NoChoice));
        Set(path, disk => disk with { Returns = on });
        return Task.FromResult(new Result(End.Done));
    }
    public Task<Result> Forget(string path) { disks.Remove(One(path)); return Task.FromResult(new Result(End.Done)); }
    public Task<Result> Settle(Guid work) => Undo(work);
    /// <summary>What a Linux lacks, by its name. Every operation that needs that Linux is refused until it is installed.</summary>
    public SteadyMap<string, string> Lacks { get; init; } = new();
    /// <summary>The program that installs others in every Linux here. Empty when the app knows none.</summary>
    public string Manager { get; init; } = "apt";
    /// <summary>What was installed, in its order.</summary>
    public Steady<(string Linux, Kit Kit)> Installed { get; } = [];
    /// <summary>Why the next installations fail, one after the other.</summary>
    public Steady<string> InstallFails { get; init; } = [];
    /// <summary>A refusal as the engine gives it: with the Linux and its package manager when something is missing there.</summary>
    private Result Refused(string code, Guid? linux = null)
    {
        if (code is not (Codes.Python or Codes.Tools)) return new(End.Refused, code);
        var system = systems.FirstOrDefault(one => one.Id == linux) ?? systems.First(one => one.IsDefault);
        return new(End.Refused, code, Facts: new Dictionary<string, string> { ["name"] = system.Name, ["linux"] = system.Id.ToString(), ["manager"] = Manager });
    }
    private Result? Lacking(Guid? linux = null) => (systems.FirstOrDefault(one => one.Id == linux) ?? systems.FirstOrDefault(one => one.IsDefault)) is { } system && Lacks.GetValueOrDefault(system.Name) is { Length: > 0 } code ? Refused(code, system.Id) : null;
    public async Task<Result> Install(Guid linux, Kit kit, Action<Progress>? progress = null, CancellationToken cancel = default)
    {
        var (system, code) = (systems.First(one => one.Id == linux), kit == Kit.Python ? Codes.Python : Codes.Tools);
        foreach (string step in new[] { "linux", "fetch", "install", "check" })
        {
            bool canStop = step is "linux" or "fetch";
            progress?.Invoke(new(step, CanStop: canStop));
            try { await Hold(HoldAt == (canStop ? 0.1 : 0.2) && step is "fetch" or "install", canStop ? cancel : default); }
            catch (OperationCanceledException) { return new(End.Stopped, Codes.Cancelled); }
            if (step != "fetch" || InstallFails.FirstOrDefault() is not { } fault) continue;
            InstallFails.Remove(fault);
            return new(fault == Codes.Timeout ? End.Unknown : End.Refused, fault);
        }
        Installed.Add((system.Name, kit));
        Lacks.Remove(system.Name);
        if (Refuses == code) Refuses = "";
        if (Hides == code) Hides = "";
        return new(End.Done) { Distribution = linux };
    }
    /// <summary>The step at which the next long work fails, and why. The try after it works.</summary>
    public (string Step, string Code)? Fails { get; set; }
    /// <returns>Why it failed, or null.</returns>
    private async Task<Result?> Steps(Action<Progress>? progress, CancellationToken cancel, params string[] steps)
    {
        // The engine has begun with the disk before it learns that its Linux lacks something.
        if (Lacking() is { } lack)
        {
            progress?.Invoke(new(steps[0]));
            return lack;
        }
        foreach (string step in steps)
        {
            progress?.Invoke(new(step));
            try { await Hold(HoldAt == 0 || HoldAt == .3 && step == steps[^1], cancel); }  // At the first step or at the last one.
            catch (OperationCanceledException) { return new(End.Stopped, Codes.Cancelled); }
            if (Fails is not { } fault || fault.Step != step) continue;
            Fails = null;
            return Refused(fault.Code);
        }
        return null;
    }

    /// <summary>A folder in the usual Linux that holds files.</summary>
    public string Full { get; init; } = "";
    /// <summary>Why the next connection of any disk fails, or empty.</summary>
    public string Refuses { get; set; } = "";
    /// <summary>What a search finds, when it looks at the right place.</summary>
    public Found[] OnThisPc { get; init; } = [];
    public Lost[] OnlyBackups { get; init; } = [];
    public Unclear[] Unclear { get; init; } = [];
    public Rest[] Rests { get; set; } = [];
    public Task<Result> DeleteRest(Rest rest)
    {
        Rests = [.. Rests.Where(other => other != rest)];
        return Task.FromResult(new Result(End.Done));
    }
    public Sample Empty() { disks.Clear(); holders.Clear(); old = []; return this; }

    public async Task<Result> Allow(string path)
    {
        await Task.Delay(Pace);
        Refuses = "";
        return new(End.Done);
    }

    /// <summary>A disk that does not come back, and one of a Linux that did not answer.</summary>
    public string? Away { get; init; }
    public string? Silent { get; init; }
    public async Task<Restarted> RestartWsl(Action<Progress>? progress = null)
    {
        // Linux can write nothing to a disk whose drive was away or is away.
        var lost = disks.Where(disk => disk.Code == Codes.CutOff || disk is { Missing: true, Connected: true } || disk.Connected && (disk.Title ?? disk.Name) == Silent).Select(disk => disk.Path).ToHashSet();
        foreach (string step in (string[])["look", "write", .. lost.Count > 0 ? ["unsure"] : Array.Empty<string>(), "stop", "back"])
        {
            progress?.Invoke(new(step));
            await Task.Delay(Pace);
        }
        Refuses = "";
        holders.Clear();  // Every program ended with WSL.
        HoldsFor = 0;
        var freed = (await Look()).Overview.Disks.Where(Rows.IsStuck).Select(view => view.Disk).ToArray();
        foreach (var disk in freed) Set(disk.Path, Freed);
        foreach (string path in disks.Where(disk => disk.Code == Codes.CutOff).Select(disk => disk.Path).ToArray()) Set(path, Whole);
        var saved = (await Look()).Overview.Disks.Where(view => view.Disk.Connected).Select(view => view.Disk).ToArray();
        if (Away is { } name) Set(disks.First(disk => disk.Name == name).Path, disk => disk with { Connected = false, Is = State.OpenInWindows });
        return new(new(End.Done), [.. saved.Select(disk => (disk, One(disk.Path).Missing ? new Result(End.Refused, Codes.DriveMissing) : new Result(disk.Title == Away ? End.Refused : End.Done, disk.Title == Away ? Codes.OpenInWindows : "")))], [.. saved.Where(disk => lost.Contains(disk.Path))]) { Freed = [.. freed.Select(disk => (disk, new Result(End.Done)))] };
    }

    /// <summary>What a disconnection leaves. A place that was only for once is forgotten.</summary>
    private static Disk Freed(Disk disk) => disk with
    {
        Half = null, Connected = false, IsStuck = false, IsOnce = false, IsForeign = false, Linux = disk.Home.Distribution ?? disk.Linux, Folder = disk.Home.Folder ?? "", Choice = disk.Home.IsMade ? null : disk.Home
    };

    public Task<Plan> Plan(string? name = null)
    {
        name ??= Enumerable.Range(1, 99).Select(number => number == 1 ? "disk" : $"disk-{number}").First(free => disks.All(disk => disk.Name != free));
        return Task.FromResult(new Plan(name, disks.Any(disk => disk is { Drive: "D", Missing: true }) ? On("E", @"Disks") : Preferences.Disks, 100 * GB, Ubuntu, "/" + EngineWork.Plain(name), Preferences.Returns, Preferences.Connects));
    }

    public async Task<Result> Create(Plan plan, Action<Progress>? progress = null, CancellationToken cancel = default)
    {
        if (disks.Any(disk => disk.Name == plan.Name)) return new(End.Refused, Codes.Exists);
        if (plan.Connects && plan.Folder == Full) return new(End.Refused, Codes.FolderFiles);
        if (await Steps(progress, cancel, plan.Connects ? ["create", "format", "connect"] : ["create", "format"]) is { } bad) return bad;
        if (plan.Connects) old = [.. old.Where(name => name.Name.Folder != plan.Folder)];  // The name is used again.
        disks.Add(new(plan.Name, plan.Place[..1], plan.Connects ? plan.Folder : "", plan.Capacity, plan.Capacity, GB / 4, plan.Connects)
        {
            Linux = plan.Linux.Id, Choice = plan.Connects ? null : new(), Returns = plan.Connects ? plan.Returns : null, Last = plan.Connects ? Began.AddHours(1) : null
        });
        Preferences = Preferences with { Connects = plan.Connects };
        return new(End.Done) { Disk = View(disks[^1]).Disk, Folder = plan.Folder, Distribution = plan.Linux.Id };
    }

    /// <summary>A drive that is there and does not answer.</summary>
    public string SilentDrive { get; init; } = "";
    public Task<Room[]> Drives() => Task.FromResult<Room[]>([.. new[] { ("C", 12, 500), ("D", 400, 1000), ("E", 540, 2000) }.Where(drive => !disks.Any(disk => disk.Missing && disk.Drive == drive.Item1))
        .Select(drive => new Room(On(drive.Item1), drive.Item2 * GB, drive.Item3 * GB, drive.Item1 == "E", Fault: drive.Item1 == SilentDrive ? Codes.Other : null))]);

    /// <summary>Backups that a search finds of disks that are in the list or were found too.</summary>
    public FoundBackup[] Spare { get; init; } = [];
    /// <summary>Folders that nobody may open.</summary>
    public int Closed { get; init; }
    /// <summary>A search waits when it has done so many places, so that a picture shows it and a person can stop it.</summary>
    public int? SearchHolds { get; init; }
    private Finds findings = new([], [], []);
    public async Task<Finds> Find(Scope scope, bool goesOn = false, Action<Looking>? looking = null, CancellationToken cancel = default)
    {
        string[] places = goesOn ? findings.Left : scope.Places ?? [.. (await Drives()).Select(drive => drive.Folder)];
        Searches++;
        if (!goesOn) findings = new([], [], [], Closed);
        if (!(await Drives()).Any(drive => drive.Fault is null && places.Any(place => place.StartsWith(drive.Folder, StringComparison.OrdinalIgnoreCase)))) throw new Refusal(Codes.DriveMissing);
        for (int at = 0; at < places.Length; at++)
        {
            bool IsHere(string path) => path.StartsWith(places[at], StringComparison.OrdinalIgnoreCase);
            var before = findings;
            looking?.Invoke(new(places[at], before.Folders + 1, before.Disks.Length, before.Backups.Length + before.Lost.Length));
            try { await Hold(!goesOn && at >= SearchHolds, cancel); }
            catch (OperationCanceledException) { return findings = before with { IsStopped = true, Left = places[at..] }; }
            findings = before with
            {
                IsStopped = false, Left = [], Folders = before.Folders + 214,
                Disks = [.. before.Disks, .. OnThisPc.Where(disk => scope.Disks && IsHere(disk.Path) && disks.All(other => other.Path != disk.Path))],
                Backups = [.. before.Backups, .. Spare.Where(backup => scope.Backups && IsHere(backup.Path))],
                Lost = [.. before.Lost, .. OnlyBackups.Where(disk => scope.Backups && IsHere(disk.Newest.Path))],
                Unclear = [.. before.Unclear, .. Unclear.Where(file => IsHere(file.Path))], Rests = [.. before.Rests ?? [], .. Rests.Where(rest => scope.Disks && IsHere(rest.Path))]
            };
            foreach (string path in findings.Disks.Except(before.Disks).Select(disk => disk.Path).Concat(findings.Backups.Except(before.Backups).Select(backup => backup.Path)))
                looking?.Invoke(new(places[at], findings.Folders, findings.Disks.Length, findings.Backups.Length + findings.Lost.Length, path));
        }
        return findings;
    }

    public Task<Result> Add(IReadOnlyCollection<Found> found, IReadOnlyCollection<FoundBackup>? kept = null)
    {
        foreach (var one in found)
        {
            disks.RemoveAll(disk => disk.Path == one.Was);
            string folder = one.Folder ?? "";
            disks.Add(new(one.Name, one.Path[..1], folder, 500 * GB, 200 * GB, one.FileBytes, one.IsConnected, one.Path[0] == 'E') { Choice = one.IsConnected ? null : new(null, one.Folder) });
        }
        foreach (var one in kept ?? []) backups[one.Name] = [.. backups.GetValueOrDefault(one.Name) ?? [], new(one.Path, one.When, one.Bytes, false, true)];
        return Task.FromResult(new Result(End.Done));
    }

    /// <summary>What a chosen file is follows from its name: locked, open, gone, windows, empty and text stand for themselves, and a second "-later" file is the same disk at another time.</summary>
    private FileFacts Facts(string path)
    {
        string name = System.IO.Path.GetFileNameWithoutExtension(path);
        if (path.StartsWith(@"\\")) return new(new(path, Codes.NotLocal), Role.Disk, null, null, null, null, 0);
        if (path.EndsWith(".json", StringComparison.Ordinal)) return new(new(path, Codes.NoDisk), Role.Disk, null, null, null, null, 0);
        var known = disks.FirstOrDefault(disk => disk.Path.Equals(path, StringComparison.OrdinalIgnoreCase));
        var file = new DiskFile(path, name switch { "locked" => Codes.Access, "open" => Codes.InUse, "gone" => Codes.FileMissing, "text" => Codes.NoDisk, _ => null }) { Capacity = 200 * GB, Allocated = 120 * GB, Length = 121 * GB, Modified = new DateTime(2026, 12, 20, 18, 0, 0) };
        if (file.Fault is not null) return new(file, Role.Disk, known is null ? null : View(known).Disk, null, null, null, 0);
        if (known is not null) return new(file with { Image = known.Image, Capacity = known.Capacity, Allocated = known.OnWindows, InUse = known.Connected }, Role.Disk, View(known).Disk, null, known.Home.Folder, View(known).LinuxName, backups.GetValueOrDefault(known.Name)?.Length ?? 0);
        string plain = System.Text.RegularExpressions.Regex.Replace(name, "-(later|[0-9]{8}-[0-9]{6})$", "");
        if (!images.TryGetValue(plain, out var image)) images[plain] = image = disks.FirstOrDefault(disk => disk.Name == plain)?.Image ?? Guid.NewGuid();
        file = file with { Image = image };
        var listed = disks.FirstOrDefault(disk => disk.Image == image);
        if (plain != name && !name.EndsWith("later"))
            return new(file with { IsProtected = true }, Role.Backup, listed is null ? null : View(listed).Disk, new(3, Guid.NewGuid(), new DateTime(2026, 12, 24, 18, 2, 0), image, image, file.Capacity, file.Length, "", plain, "/" + plain, file.Modified), "/" + plain, null, 1);
        if (name is "windows" or "empty") return new(file with { Volume = new(name == "windows" ? "partitioned" : "empty") }, Role.Disk, null, null, null, null, 0);
        var written = new DateTimeOffset(new DateTime(2026, 12, name == plain ? 18 : 21, 21, 40, 0));
        return new(file with { Volume = new("ext4", image, plain, 200 * GB, Total: 200 * GB, Available: 80 * GB) { Written = written, LastFolder = "/" + plain, Files = name == plain ? 48_120 : 48_377 } }, Role.Disk, listed is null ? null : View(listed).Disk, null, "/" + plain, null, 0) { IsMoved = listed?.Lost == true };
    }
    private readonly SteadyMap<string, Guid> images = new();

    public async Task<FileFacts[]> Inspect(IReadOnlyCollection<string> paths) { await Task.Delay(Pace); return [.. paths.Select(Facts)]; }

    public Task<(string Path, Result Result)[]> AddFiles(IReadOnlyCollection<string> paths) => Task.FromResult<(string, Result)[]>([.. paths.Select(path =>
    {
        var facts = Facts(path);
        if (facts.IsListed) return (path, new Result(End.Done) { Disk = facts.Listed });
        if (!facts.IsDisk) return (path, new Result(End.Refused, facts.File.Fault ?? (facts.Role == Role.Backup ? Codes.Protected : Codes.NotExt4)));
        if (facts.IsMoved && disks.FindIndex(disk => disk.Image == facts.File.Image) is var place and >= 0)
        {
            disks[place] = disks[place] with { Drive = path[..1], Lost = false };
            return (path, new Result(End.Done) { Disk = View(disks[place]).Disk });
        }
        // Two files of one disk cannot both be in the list.
        if (disks.Any(disk => disk.Image == facts.File.Image)) return (path, new Result(End.Refused, Codes.Twin));
        disks.Add(new(System.IO.Path.GetFileNameWithoutExtension(path), path[..1], facts.Folder ?? "", facts.File.Capacity, 80 * GB, facts.File.Allocated, false, path[0] == 'E') { Image = facts.File.Image!.Value, Choice = new(null, facts.Folder), Last = null });
        return (path, new Result(End.Done) { Disk = View(disks[^1]).Disk });
    })]);

    /// <summary>A folder in the usual Linux that a line in fstab uses.</summary>
    public string Line { get; init; } = "";
    public async Task<FolderAnswer> CheckFolder(string? path, Guid linux, string folder, CancellationToken cancel = default)
    {
        await Task.Delay(Pace, cancel);
        if (!Rules.IsLinuxFolder(folder)) return new(FolderState.Wrong);
        if (disks.FirstOrDefault(disk => disk.Linux == linux && disk.Folder == folder && Rows.IsShown(View(disk))) is { } there) return there.Path == path ? new(FolderState.Own) : new(FolderState.Disk, there.Called);
        var saved = disks.FirstOrDefault(disk => disk.Path != path && disk.Home.Distribution == linux && disk.Home.Folder == folder);
        if (systems.FirstOrDefault(system => system.Id == linux) is not { Running: true } system) return saved is null ? new(FolderState.Sleeping) : new(FolderState.Saved, saved.Called);
        if (SilentLinux.Contains(system.Name)) return new(FolderState.Unknown);
        if (Lacking(linux) is { } lack) return new(FolderState.Unknown, Why: lack);
        if (system.IsDefault && folder == Full) return new(FolderState.Files, Files: 12);
        if (system.IsDefault && folder == Line) return new(FolderState.Refused);
        return saved is null ? new(FolderState.Free) : new(FolderState.Saved, saved.Called);
    }

    public Task<Result> Choose(string path, LinuxPlace place)
    {
        if (!Rules.IsLinuxFolder(place.Folder)) return Task.FromResult(new Result(End.Refused, Codes.Path));
        if (systems.All(system => system.Id != place.Linux)) return Task.FromResult(new Result(End.Refused, Codes.NoLinux));
        Set(path, disk => disk.Connected && (disk.Linux, disk.Folder) != (place.Linux, place.Folder)
            ? disk with { IsOnce = true, Choice = new(place.Linux, place.Folder), Returns = place.Returns ?? disk.Returns ?? false }
            : disk with { IsOnce = false, Choice = null, Linux = place.Linux, Folder = place.Folder, Returns = place.Returns ?? disk.Returns ?? false });
        return Task.FromResult(new Result(End.Done) { Disk = View(One(path)).Disk });
    }

    public async Task<Result> Connect(string path, LinuxPlace? place = null, Action<Progress>? progress = null, CancellationToken cancel = default)
    {
        await Task.Delay(Pace, cancel);
        var disk = One(path);
        if (disk.Missing) return new(End.Refused, Codes.DriveMissing);
        if (disk.Code == Codes.CutOff && (disk.Is != State.CutOff || Keeps)) return new(End.Refused, Codes.CutOff);
        if (disk.Code == Codes.CutOff) Set(path, Whole);
        disk = One(path);
        if (place is null && !disk.Home.IsMade) return new(End.Refused, Codes.NoChoice);
        var (linux, folder) = place is null ? (disk.Home.Distribution!.Value, disk.Home.Folder!) : (place.Linux, place.Folder);
        if (systems.All(system => system.Id != linux)) return new(End.Refused, Codes.NoLinux);
        // A folder that is taken says nothing about another one. Every other reason stays.
        if (Refuses.Length > 0 && (folder == disk.Home.Folder || Refuses is not (Codes.Occupied or Codes.FolderFiles or Codes.FolderLine))) return Refused(Refuses, linux);
        if (Lacking(linux) is { } lack) return lack;
        int at = systems.FindIndex(system => system.Id == linux);
        systems[at] = systems[at] with { Running = true };
        bool isOnce = place?.IsOnce == true;
        Set(path, one => one with { Connected = true, NotBack = null, IsForeign = false, Linux = linux, Folder = folder, IsOnce = isOnce, Choice = isOnce ? one.Home : null, Returns = isOnce ? one.Returns : place?.Returns ?? one.Returns, Last = Began.AddHours(1) });
        return new(End.Done) { Folder = folder, Distribution = linux };
    }

    public async Task<Result> Start(Guid linux, CancellationToken cancel = default)
    {
        await Task.Delay(Pace, cancel);
        int at = systems.FindIndex(system => system.Id == linux);
        if (SilentLinux.Contains(systems[at].Name)) return new(End.Unknown, Codes.Start);
        if (Lacking(linux) is { } lack) return lack;
        systems[at] = systems[at] with { Running = true };
        return new(End.Done);
    }

    public async Task<Result> Pause(bool on, Action<Progress>? progress = null, CancellationToken cancel = default)
    {
        if (await Steps(progress, cancel, "pause") is { } bad) return bad;
        pause = on ? new(DateTimeOffset.Now, SilentLinux.Length > 0 ? SilentLinux : null) : new();
        return new(End.Done);
    }

    public async Task<Returned> BringBack(Action<Progress>? progress = null, CancellationToken cancel = default)
    {
        var ends = new List<(SavedDisk, Result)>();
        foreach (var view in All.Disks.Where(Rows.IsMissed)) ends.Add((view.Disk, view.Code.Length > 0 ? new(End.Refused, view.Code) : await Connect(view.Disk.Path, null, progress, cancel)));
        return new([.. ends]);
    }

    public bool? KeepsRunning { get; set; } = false;
    public async Task<Result> SetKeepsRunning(bool on)
    {
        if (await Steps(null, default, "awake") is { } bad) return bad;
        KeepsRunning = on;
        return new(End.Done);
    }

    public Limits? Limits { get; set; } = new("8GB");
    public string SettingsFile => On("C", @"Users\me\.wslconfig");
    public (int Memory, int Processors) Pc => (32, 16);
    public int Opened;
    public void OpenSettings() => Opened++;
    /// <summary>What GitHub says: a version, nothing newer, or no answer at all.</summary>
    public string? Newer;
    public bool HasInternet = true;
    public int VersionLooks;
    public Task<string?> NewerVersion(string mine, CancellationToken cancel)
    {
        VersionLooks++;
        return HasInternet ? Task.FromResult(Newer) : Task.FromException<string?>(new System.Net.Http.HttpRequestException("no internet"));
    }
    public async Task<Result> SetLimits(Limits seen, Limits wanted)
    {
        if (await Steps(null, default, "limits") is { } bad) return bad;
        Limits = wanted;
        return new(End.Done);
    }

    public async Task<string?> FileOf(LinuxDisk disk, CancellationToken cancel = default) { await Task.Delay(Pace, cancel); return others.FirstOrDefault(other => other.Disk.Image == disk.Image).File; }

    public async Task<Result> Keep(string path, LinuxDisk disk, LinuxPlace place, Action<Progress>? progress = null, CancellationToken cancel = default)
    {
        await Task.Delay(Pace, cancel);
        if (Refuses.Length > 0) return Refused(Refuses, place.Linux);
        if (Lacking(place.Linux) is { } lack) return lack;
        var other = others.FirstOrDefault(one => one.Disk.Image == disk.Image);
        if (other.Disk is not null)
        {
            // Only the file with the number that Linux showed is this disk.
            if (other.File is { } file ? file != path : !path.Contains("backup")) return new(End.Refused, Codes.Changed);
            others.Remove(other);
            disks.Add(new(System.IO.Path.GetFileNameWithoutExtension(path), path[..1], "", disk.Total ?? 0, disk.Available ?? 0, 120 * GB, true) { Image = disk.Image });
        }
        string at = disks.First(one => one.Image == disk.Image).Path;
        Set(at, one => one with { IsForeign = false, Linux = place.Linux, Folder = place.Folder, Choice = null, Returns = place.Returns ?? false, Last = Began.AddHours(1) });
        return new(End.Done) { Disk = View(One(at)).Disk, Folder = place.Folder, Distribution = place.Linux };
    }

    public async Task<Result> Disconnect(string path, Action<Progress>? progress = null, CancellationToken cancel = default)
    {
        if (Lacking(One(path).Home.Distribution) is { } lack) return lack;
        foreach (string step in new[] { "linux", "flush", "disconnect", "detach", "save" })
        {
            progress?.Invoke(new(step));
            await Task.Delay(Pace, cancel);
        }
        bool isBroken = One(path).Broken;
        if (HoldsFor > 0)
        {
            Set(path, disk => disk with { Half = Kind.Disconnect, IsStuck = true, Connected = false });
            return new(End.Refused, Codes.Held, Unfinished: One(path).Image);
        }
        Set(path, Freed);
        // After an error Linux cannot write the last changes any more.
        return new(End.Done, Lost: isBroken);
    }

    public Task<Places> Places(string path, CancellationToken cancel = default)
    {
        var from = One(path);
        var all = new List<Destination> { new(Way.Drive, On("F", @"Disks"), "", (long)(99.6 * GB), from.Folder) };
        all.AddRange(disks.Where(disk => disk != from && disk is { Missing: false, Lost: false, Connected: false, Name: not "scratch" }).Select(disk => new Destination(Way.UsedDisk, disk.Path, disk.Title ?? disk.Name, 0, "") { IsOff = true }));
        foreach (var disk in disks.Where(disk => disk != from && !disk.Missing && (disk.Connected || disk.Name == "scratch")))
            all.Add(disk.Name == "scratch" ? new(Way.EmptyDisk, disk.Path, disk.Name, disk.Free, from.Folder, Capacity: disk.Capacity) : new(Way.UsedDisk, disk.Path, disk.Name, disk.Free, $"{disk.Folder}/{from.Name}"));
        all.Add(new(Way.NewDisk, "", "", 400 * GB, from.Folder, Capacity: from.Capacity) { Place = Preferences.Disks });
        all.Add(new(Way.Drive, On("C", @"Disks"), "", 12 * GB, from.Folder, Missing: 49 * GB));
        return Task.FromResult(new Places(214_806, 43 * GB, from.OnWindows, [.. all]));
    }

    public async Task<Result> MoveAll(string path, Destination to, bool look = false, Action<Progress>? progress = null, CancellationToken cancel = default)
    {
        progress?.Invoke(new("linux"));
        // The disk stays in use while its copy is made to look at first.
        if (!look) Set(path, disk => disk with { Connected = false });
        foreach (string step in new[] { "files", "compare" })
            for (int part = 0; part <= 100; part += 2)
            {
                progress?.Invoke(new(step, (43 * GB * part + 99) / 100, 43 * GB));
                if (part == 62 && Fails is { } fault && fault.Step == step)
                {
                    Fails = null;
                    open = Half(One(path), to.Way == Way.NewDisk ? Rules.Join(to.Place ?? Preferences.Disks, to.Name + ".vhdx") : to.Path, part) with { IsLook = look, IsNewDisk = to.Way == Way.NewDisk };
                    return new(End.Refused, fault.Code, Unfinished: open.Id);
                }
                try { await Hold(step == "files" && part / 100d >= HoldAt, cancel); }
                catch (OperationCanceledException)
                {
                    open = Half(One(path), to.Way == Way.NewDisk ? Rules.Join(to.Place ?? Preferences.Disks, to.Name + ".vhdx") : to.Path, part) with { IsLook = look, IsNewDisk = to.Way == Way.NewDisk };
                    return new(End.Stopped, Codes.Cancelled, Unfinished: open.Id);
                }
            }
        open = null;
        if (look) return Ready(path, to);
        progress?.Invoke(new("connect"));
        string name = One(path).Title ?? One(path).Name;
        // The name goes along, so the disk with the files is called as before.
        if (to.Way == Way.EmptyDisk)
        {
            Set(to.Path, disk => disk with { Connected = true, Folder = One(path).Folder, Free = disk.Capacity - 43 * GB, Title = name });
            Set(path, disk => disk with { Title = to.OldName });
        }
        open = null;
        var place = to.Way == Way.EmptyDisk ? One(to.Path) : One(path);
        return new(End.Done, Unfinished: Guid.NewGuid()) { Copied = new(214_806, 43 * GB), Disk = View(place).Disk with { Path = to.Way == Way.Drive ? $@"{to.Path}\{One(path).Name}.vhdx" : place.Path } };
    }

    public Task<Result> Old(Guid work, bool delete)
    {
        foreach (string path in left.Where(one => one.Value.Id == work).Select(one => one.Key).ToArray()) left.Remove(path);
        return Task.FromResult(new Result(End.Done));
    }
    /// <summary>The new file is in place, and the old one waits beside it.</summary>
    private Result Beside(string path, Kind kind)
    {
        var disk = One(path);
        var work = left[path] = new(Guid.NewGuid(), kind, "old", new DateTime(2026, 12, 25, 9, 30, 0), disk.Image, path, disk.Capacity) { OnCopy = true, Length = 61 * GB };
        return new(End.Done) { Unfinished = work.Id };
    }
    public Task<Result> Continue(Guid work, Action<Progress>? progress = null, CancellationToken cancel = default) => Ended(work) ?? MoveAll(open!.Path, new(open.To is { Length: > 0 } ? Way.EmptyDisk : Way.NewDisk, open.To ?? "", "scratch", 0, "/projects", Capacity: 200 * GB), open.IsLook, progress, cancel);
    /// <summary>Work other than a move that was left halfway. Afterwards the disk is connected as before.</summary>
    private Task<Result>? Ended(Guid work, bool goesOn = true)
    {
        if (left.Values.FirstOrDefault(one => one.Id == work) is { Kind: Kind.CopyFiles } copy)
        {
            left.Remove(copy.Path);
            left.Remove(copy.To!);
            return Task.FromResult(goesOn ? Copied(copy) : new Result(End.Done));
        }
        if (disks.FirstOrDefault(disk => disk.Half is not null && disk.Image == work) is not { } half) return null;
        if (half.IsStuck) return LetGo(half);
        Set(half.Path, disk => disk with { Half = null, Connected = true });
        return Task.FromResult(new Result(End.Done));
    }

    private async Task<Result> LetGo(Disk disk)
    {
        await Task.Delay(Pace);
        if (HoldsFor > 0) HoldsFor--;
        if (HoldsFor > 0) return new(End.Refused, Codes.Held, Unfinished: disk.Image);
        Set(disk.Path, Freed);
        return new(End.Done);
    }

    public Task<Result> Undo(Guid work, Action<Progress>? progress = null) { if (Ended(work, false) is { } half) return half; Set(open!.Path, disk => disk with { Connected = true }); string? to = open.To; open = null; return Task.FromResult(new Result(End.Done) { CopyOn = IsCopied ? View(One(to!)).Disk : null }); }

    public Task<Leftovers> OldNames(CancellationToken cancel = default) => Task.FromResult(new Leftovers(old, SilentLinux));
    public Task<OldName> OldName(Distribution linux, string folder, CancellationToken cancel = default) => Task.FromResult(new OldName(linux, disks.Any(disk => disk.Connected && disk.Folder == folder)
        ? new(folder, "used") : folder == Full ? new(folder, "files", Why: "files", Count: 12, Size: 84_000_000) : new(folder, "left", Removable: true, By: "unknown", Why: "empty", Owner: "root", Born: At(12, 1))));
    public Task LeaveNames(IReadOnlyCollection<OldName> names)
    {
        old = [.. old.Select(name => names.Contains(name) ? name with { IsLeft = true } : name)];
        return Task.CompletedTask;
    }

    public Task<OldName[]> FreeNames(IReadOnlyCollection<OldName> names, CancellationToken cancel = default)
    {
        old = [.. old.Except(names)];
        return Task.FromResult<OldName[]>([.. names.Select(name => name with { Name = name.Name with { State = "free" } })]);
    }
}
