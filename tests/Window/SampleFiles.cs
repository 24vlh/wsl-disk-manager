namespace WslDisks.App.Tests;

// The files on the invented disks, their backups and sets, checks and repairs, and disks that wait for a new WSL.
internal sealed partial class Sample
{
    private const long KB = 1L << 10, MB = 1L << 20;
    private static DateTimeOffset Day(int month, int day, int hour, int minute) => new(new DateTime(2026, month, day, hour, minute, 0));
    private static DiskEntry Under(string path, DateTimeOffset when) => new(path, EntryKind.Folder, 0, when);
    private static DiskEntry Doc(string path, long size, DateTimeOffset when) => new(path, EntryKind.File, size, when);

    /// <summary>What every invented disk holds.</summary>
    private static readonly DiskEntry[] tree =
    [
        Under("shop", Day(12, 24, 17, 20)), Under("website", Day(12, 22, 9, 41)), Under("invoices", Day(12, 18, 14, 5)), Under("private", Day(11, 30, 20, 12)), Doc("budget-2027.ods", 84 * KB, Day(12, 23, 11, 8)), Doc("notes.txt", 12 * KB, Day(12, 24, 17, 58)),
        new("latest", EntryKind.Link, 0, Day(12, 20, 8, 30)) { Target = "shop/releases/2026-12" },
        Under("shop/releases", Day(12, 20, 8, 30)), Under("shop/src", Day(12, 24, 17, 20)), Doc("shop/package.json", 3 * KB, Day(12, 24, 16, 2)), Doc("shop/README.md", 9 * KB, Day(12, 12, 10, 0)),
        Under("shop/releases/2026-12", Day(12, 20, 8, 30)), Doc("shop/src/cart.ts", 18 * KB, Day(12, 24, 17, 20)), Doc("shop/src/index.ts", 7 * KB, Day(12, 21, 15, 44)), Doc("shop/releases/2026-12/shop.tar.gz", 214 * MB, Day(12, 20, 8, 30)),
        Doc("website/index.html", 22 * KB, Day(12, 22, 9, 41)), Doc("website/style.css", 31 * KB, Day(12, 19, 18, 26)), Under("website/images", Day(12, 2, 13, 13)), Doc("website/images/header.webp", 640 * KB, Day(12, 2, 13, 13)),
        Doc("invoices/2026-11.pdf", 210 * KB, Day(12, 1, 9, 0)), Doc("invoices/2026-12.pdf", 198 * KB, Day(12, 18, 14, 5))
    ];
    /// <summary>What the disk has today and a backup of it has not, and the other way round.</summary>
    private static readonly string[] onlyToday = ["shop/src/cart.ts"], onlyBackup = ["invoices/2026-11.pdf"], since = ["notes.txt", "website/index.html"];

    private bool IsBackup(string path) => disks.All(disk => disk.Path != path);
    private DiskEntry[] Holds(string path) => !IsBackup(path) ? [.. tree.Where(entry => !onlyBackup.Contains(entry.Path))]
        : [.. tree.Where(entry => !onlyToday.Contains(entry.Path)).Select(entry => since.Contains(entry.Path) ? entry with { Size = entry.Size - 2 * KB, Time = Day(12, 9, 16, 30) } : entry)];
    private static string Parent(string path) => path.Contains('/') ? path[..path.LastIndexOf('/')] : "";

    /// <summary>Why nobody can look into a disk, or empty.</summary>
    public string Hides { get; set; } = "";
    /// <summary>Linux could not write the last changes to the drive before somebody looked.</summary>
    public bool IsBehind { get; init; }

    public async Task<Result> LookInside(string path, string folder, CancellationToken cancel = default)
    {
        await Task.Delay(Pace, cancel);
        if (Hides.Length > 0) return Refused(Hides);
        if (Lacking() is { } lack) return lack;
        var all = Holds(path);
        if (folder.Length > 0 && all.All(entry => entry.Path != folder)) return new(End.Refused, Codes.Gone);
        return new(End.Done) { Listing = new([.. all.Where(entry => Parent(entry.Path) == folder).Select(entry => entry.Path == "private" && !IsBackup(path) && Closes ? entry with { Kind = EntryKind.Unread } : entry)]) { IsBehind = IsBehind && !IsBackup(path) } };
    }
    /// <summary>One folder can no longer be read.</summary>
    public bool Closes { get; init; }

    private static bool IsPicked(string[]? picks, string path) => picks is null || picks.Any(pick => path == pick || path.StartsWith(pick + "/", StringComparison.Ordinal));
    public async Task<Result> CountInside(string path, string[]? picks, CancellationToken cancel = default)
    {
        await Task.Delay(Pace, CancellationToken.None);
        if (Hides.Length > 0) return Refused(Hides);
        if (Lacking() is { } lack) return lack;
        if (picks is null) return new(End.Done) { Amount = new(214_806, 43 * GB) };
        var some = Holds(path).Where(entry => entry.Kind != EntryKind.Folder && IsPicked(picks, entry.Path)).ToArray();
        return new(End.Done) { Amount = new(some.Length, some.Sum(entry => entry.Size)) };
    }

    /// <summary>What the account of the person could not do on a connected disk.</summary>
    public (string Read, string Write) Barred { get; init; } = ("", "");
    public async Task<Result> Try(string path, CancellationToken cancel = default)
    {
        await Task.Delay(Pace, cancel);
        return new(End.Done) { Trial = new(Barred.Read, Barred.Write, "ana", "root", One(path).Folder) };
    }

    // Files on their way

    /// <summary>What did not come along to Windows, and what a copy could not read.</summary>
    public bool HasLoss { get; init; }
    public async Task<Result> TakeOut(string path, string[]? picks, string folder, Action<Progress>? progress = null, CancellationToken cancel = default)
    {
        if (await Walk(progress, cancel, "files") is { } bad) return bad;
        var amount = (await CountInside(path, picks, cancel)).Amount!;
        var done = new CopiedFiles(amount.Files, amount.Bytes, folder);
        return new(End.Done) { Copied = !HasLoss ? done : done with
        {
            Files = Math.Max(1, amount.Files - 1), Unread = ["shop/src/cart.ts"], UnreadCount = 1, Left = [new("latest", "link"), new("private/agent.sock", "other")], LeftCount = 2, Renamed = [new("notes: old.txt", "notes_ old.txt")], RenamedCount = 1
        } };
    }

    /// <summary>Names that the other disk has already. A copy asks about them first.</summary>
    public SameName[] Taken { get; init; } = [];
    public static readonly SameName[] Two =
    [
        new("projects/notes.txt", new(EntryKind.File, 12 * KB, Day(12, 24, 17, 58).ToUnixTimeSeconds()), new(EntryKind.File, 9 * KB, Day(11, 2, 10, 15).ToUnixTimeSeconds())),
        new("projects/website/index.html", new(EntryKind.File, 22 * KB, Day(12, 22, 9, 41).ToUnixTimeSeconds()), new(EntryKind.File, 24 * KB, Day(12, 23, 8, 0).ToUnixTimeSeconds()))
    ];

    public async Task<Result> CopyFiles(string from, string to, CopyChoice choice, Guid? linux = null, Action<Progress>? progress = null, CancellationToken cancel = default)
    {
        if (!HasWorker(to, linux) && disks.Find(disk => disk.Path == from)?.Connected != true) return Nobody;
        if (Taken.Length > 0 && choice.Names == Clash.Ask) return new(End.Refused, Codes.Names) { Clashes = new(Taken, 0, 1204) };
        var work = new Work(Guid.NewGuid(), Kind.CopyFiles, "files", new DateTime(2026, 12, 25, 9, 30, 0), One(to).Image, from, One(to).Capacity) { To = to, Folder = choice.Folder, Picks = choice.Picks, Names = choice.Names, Answers = choice.Answers?.ToDictionary() };
        if (await Walk(progress, cancel, "files", "compare", "names") is { } bad)
        {
            left[to] = work;
            if (!IsBackup(from)) left[from] = work;
            return bad with { Unfinished = work.Id };
        }
        return Copied(work);
    }

    private Result Copied(Work work)
    {
        var amount = CountInside(work.Path, work.Picks).Result.Amount!;
        var kind = work.Answers?.Values.ToArray() ?? [];
        string[] names = [.. Taken.Select(name => name.Path)];
        Clash Of(string name) => work.Answers?.GetValueOrDefault(name) is { } own and not Clash.Refuse ? own : work.Names;
        string[] both = [.. names.Where(name => Of(name) == Clash.Both)], put = [.. names.Where(name => Of(name) == Clash.Replace)];
        int skipped = names.Count(name => Of(name) == Clash.Skip);
        return new(End.Done) { Copied = new(amount.Files - skipped - (HasLoss ? 1 : 0), amount.Bytes, work.Folder ?? "")
        {
            Skipped = skipped, Same = Taken.Length > 0 ? 1204 : 0, Both = both, BothCount = both.Length, Stamp = both.Length > 0 ? "2026-12-25" : null, Replaced = put, ReplacedCount = put.Length, Aside = put.Length > 0 ? "replaced-2026-12-25" : null,
            Unread = HasLoss ? ["shop/src/cart.ts"] : [], UnreadCount = HasLoss ? 1 : 0
        } };
    }

    /// <summary>A copy to the archive that was left halfway, on another day.</summary>
    public Sample CopyLeft()
    {
        holders.Clear();
        left[disks[0].Path] = left[disks[2].Path] = new(Guid.NewGuid(), Kind.CopyFiles, "files", new DateTime(2026, 12, 25, 9, 30, 0), disks[2].Image, disks[0].Path, disks[2].Capacity) { To = disks[2].Path, Folder = "projects" };
        return this;
    }
    /// <summary>What a copy left on the disk that nobody can go on with.</summary>
    public Sample WithRest() { disks[1] = disks[1] with { Rest = disks[0].Image }; return this; }
    public Task<Result> DropRest(string path, OpenCopy rest, Action<Progress>? progress = null) { Set(path, disk => disk with { Rest = null }); return Task.FromResult(new Result(End.Done)); }

    /// <summary>Steps that count something. A picture stops them at <see cref="HoldAt"/>.</summary>
    private async Task<Result?> Walk(Action<Progress>? progress, CancellationToken cancel, params string[] steps)
    {
        progress?.Invoke(new("linux"));
        if (Lacking() is { } lack) return lack;
        foreach (string step in steps)
            for (int part = 0; part <= 100; part += 10)
            {
                progress?.Invoke(new(step, 43 * GB / 100 * part, 43 * GB));
                if (part == 60 && Fails is { } fault && fault.Step == step)
                {
                    Fails = null;
                    return new(End.Refused, fault.Code);
                }
                try { await Hold(step == steps[0] && part / 100d >= HoldAt, cancel); }
                catch (OperationCanceledException) { return new(End.Stopped, Codes.Cancelled); }
            }
        return null;
    }

    // Disks

    public async Task<Result> MakeDisk(string from, string place, string name, Guid? linux = null, Action<Progress>? progress = null, CancellationToken cancel = default)
    {
        string path = EngineWork.FileOf(place, name);
        if (disks.Any(disk => disk.Path == path)) return new(End.Refused, Codes.Exists);
        if (disks.Any(disk => disk.Path == from) && !HasWorker(from, linux)) return Nobody;
        if (await Steps(progress, cancel, "attach", "copy", "compare", "identity", "connect") is { } bad) return bad;
        disks.Add(new(name, place[..1], "", 100 * GB, 57 * GB, 61 * GB, false) { At = path, Choice = new(), Last = null });
        return new(End.Done) { Disk = View(disks[^1]).Disk };
    }

    public Task<Result> Rename(string path, string name)
    {
        if (Refuses.Length > 0) return Task.FromResult(new Result(End.Refused, Refuses));
        Set(path, disk => disk with { Title = name });
        return Task.FromResult(new Result(End.Done) { Disk = View(One(path)).Disk });
    }

    // Look first, and back again

    /// <summary>What was written since the copy was made, or since the new disk took over.</summary>
    public Changes Written { get; init; } = new(0, 0, []);
    public string Unseen { get; init; } = "";
    public async Task<Result> Since(Guid work, CancellationToken cancel = default)
    {
        await Task.Delay(Pace, CancellationToken.None);
        return Lacking() is { } lack ? lack : Unseen.Length > 0 ? new(End.Refused, Unseen) : new(End.Done) { Changes = Written };
    }

    /// <summary>The copy is complete and waits for the word of the person.</summary>
    private Result Ready(string path, Destination to)
    {
        string file = to.Path;
        if (to.Way == Way.NewDisk)
        {
            file = Rules.Join(to.Place ?? Preferences.Disks, to.Name + ".vhdx");
            disks.Add(new(to.Name, file[..1], "", to.Capacity, to.Capacity - 43 * GB, 44 * GB, false) { At = file, Choice = new(), Last = null });
        }
        var from = One(path);
        var work = left[path] = left[file] = new(Guid.NewGuid(), Kind.MoveAll, "look", new DateTime(2026, 12, 25, 9, 30, 0), from.Image, path, from.Capacity) { To = file, IsLook = true, IsNewDisk = to.Way == Way.NewDisk, Folder = from.Folder, Title = to.OldName, Copied = 100, Length = 100 };
        return new(End.Done, Unfinished: work.Id) { Copied = new(214_806, 43 * GB) };
    }
    public Sample Copied()
    {
        holders.Clear();
        Ready(disks[0].Path, new(Way.NewDisk, "", "projects2", 0, "/projects", Capacity: 200 * GB) { OldName = "projects, old" });
        return this;
    }

    public async Task<Result> Switch(Guid work, Action<Progress>? progress = null, CancellationToken cancel = default)
    {
        var open = left.Values.First(one => one.Id == work);
        if (await Steps(progress, cancel, "detach", "files", "compare", "connect") is { } bad) return bad;
        var old = One(open.Path);
        Set(open.To!, disk => disk with { Connected = true, Folder = old.Folder, Linux = old.Linux, Choice = null, Returns = old.Returns, Title = old.Called });
        Set(open.Path, disk => disk with { Connected = false, Title = open.Title });
        left[open.Path] = left[open.To!] = open with { Step = "old", Length = old.OnWindows };
        return new(End.Done, Unfinished: open.Id) { Copied = new(214_808, 43 * GB), Disk = View(One(open.To!)).Disk };
    }

    public Task<Result> EndLook(Guid work, bool delete, Action<Progress>? progress = null)
    {
        var open = left.Values.First(one => one.Id == work);
        left.Remove(open.Path);
        left.Remove(open.To!);
        if (delete) disks.Remove(One(open.To!));
        return Task.FromResult(new Result(End.Done));
    }

    public async Task<Result> GoBack(Guid work, Action<Progress>? progress = null, CancellationToken cancel = default)
    {
        var open = left.Values.FirstOrDefault(one => one.Id == work) ?? throw new Refusal(Codes.NotAsked);
        if (await Steps(progress, cancel, "detach", "connect") is { } bad) return bad;
        if (open.Kind != Kind.MoveAll)
        {
            left[open.Path] = open with { IsBack = true };
            return new(End.Done, Unfinished: open.Id);
        }
        var newer = One(open.To!);
        Set(open.Path, disk => disk with { Connected = true, Title = newer.Called });
        Set(open.To!, disk => disk with { Connected = false, Title = newer.Called + "2" });
        left[open.Path] = left[open.To!] = open with { Path = open.To!, To = open.Path, IsBack = true };
        return new(End.Done, Unfinished: open.Id);
    }

    // Backups

    /// <summary>What a comparison of a disk with its backup says.</summary>
    public Compared Differs { get; init; } = new(true);
    public static readonly Compared Other = new(false) { Changed = ["notes.txt", "website/index.html"], ChangedCount = 2, Added = ["shop/src/cart.ts"], AddedCount = 1, Gone = ["invoices/2026-11.pdf"], GoneCount = 1 };
    public async Task<Result> Compare(string path, string backup, Action<Progress>? progress = null, CancellationToken cancel = default) => await Steps(progress, cancel, "attach", "compare", "names", "connect") ?? new(End.Done) { Compared = Differs };

    /// <summary>The newest backup is exactly the disk of today.</summary>
    public bool IsSafe { get; init; }
    public Task<bool> IsCovered(string path) => Task.FromResult(IsSafe && backups.ContainsKey(One(path).Name));

    private readonly Steady<(BackupSet Set, Guid[] Later)> sets = [];
    /// <summary>Backups of a disk that is not in the list any more.</summary>
    public Sample WithLeft() { backups["letters"] = [new(On("E", @"Backups\letters-20261130-190000.zip"), new DateTime(2026, 11, 30, 19, 0, 0), 7 * GB, true, true) { Checked = Day(11, 30, 19, 4) }]; return this; }
    /// <summary>A set in which one of the disks is missing, or none.</summary>
    public Sample WithSet(bool isWhole)
    {
        WithBackups();
        var set = new BackupSet(Guid.NewGuid(), "Before the update", Day(12, 24, 18, 2), [.. disks.Take(2).Select(disk => new SetMember(disk.Image, disk.Called, disk.Folder))]);
        sets.Add((set, []));
        backups["projects"][0] = backups["projects"][0] with { Set = set };
        if (isWhole) backups["photos"] = [new(On("D", @"Backups\photos-20261224-180200.vhdx"), new DateTime(2026, 12, 24, 18, 2, 0), 301 * GB, true, true) { Checked = Day(12, 24, 19, 44), Set = set }];
        return this;
    }

    public Task<BackedUp[]> AllBackups(CancellationToken cancel = default) => Task.FromResult<BackedUp[]>([.. disks.Select(disk => new BackedUp(disk.Called, disk.Path, backups.GetValueOrDefault(disk.Name) ?? [])),
        .. backups.Where(one => disks.All(disk => disk.Name != one.Key)).Select(one => new BackedUp(one.Key, null, one.Value))]);
    /// <summary>What another folder holds.</summary>
    public int Elsewhere { get; init; }
    public Task<int> FindBackups(string folder)
    {
        if (Elsewhere > 0) backups["letters"] = [.. Enumerable.Range(1, Elsewhere).Select(day => new Backup($@"{folder}\letters-202611{day:00}-190000.vhdx", new DateTime(2026, 11, day, 19, 0, 0), 7 * GB, false, true, Codes.Unverified))];
        return Task.FromResult(Elsewhere);
    }

    public Task<SetView[]> Sets() => Task.FromResult<SetView[]>([.. sets.Select(one => new SetView(one.Set, [.. one.Set.Disks.Select(member =>
    {
        var backup = backups.Values.SelectMany(all => all).FirstOrDefault(backup => backup.Set == one.Set && backup.Path.Contains(@"\" + Named(member.Image) + "-"));
        return new SetPart(member, backup is null ? null : new(new(Guid.NewGuid(), Guid.Empty, backup.When, Named(member.Image), member.Image, Guid.Empty, backup.Path, Bytes: backup.Bytes), backup.Code, null), one.Later.Contains(member.Image));
    })]))]);
    private string Named(Guid image) => disks.FirstOrDefault(disk => disk.Image == image)?.Name ?? "letters";

    public async Task<SetResult> BackUpSet(string[] paths, string name, BackupTo to, Action<string, Progress>? progress = null, Func<string, bool>? isLeft = null, CancellationToken cancel = default)
    {
        var set = new BackupSet(Guid.NewGuid(), name, Day(12, 25, 9, 30), [.. paths.Select(path => new SetMember(One(path).Image, One(path).Called, One(path).Folder))]);
        var ends = new List<DiskResult>();
        foreach (string path in paths) progress?.Invoke(path, new("detach"));
        bool isOver = false;
        foreach (string path in paths)
        {
            if (isOver || isLeft?.Invoke(path) == true) { ends.Add(new(path, new(End.Stopped, Codes.Cancelled))); continue; }
            // A picture of the running work stands at the second disk.
            var tell = (Progress step) => progress?.Invoke(path, step);
            if (await (HoldAt is not null && ends.Count == 1 ? Walk(tell, cancel, "copy", "compare") : Steps(tell, cancel, "copy", "compare")) is { } bad) { ends.Add(new(path, bad)); isOver = bad.End == End.Stopped; continue; }
            var made = await BackUp(path, to);
            string own = One(path).Name;
            backups[own][0] = backups[own][0] with { Set = set };
            ends.Add(new(path, made));
        }
        if (ends.Any(end => end.Result.Ok)) sets.Insert(0, (set, []));
        return new(set, ends);
    }

    public async Task<Result> BackUpMissing(Guid set, string path, Action<Progress>? progress = null, CancellationToken cancel = default)
    {
        int at = sets.FindIndex(one => one.Set.Id == set);
        var result = await BackUp(path, null, false, progress, cancel);
        if (!result.Ok) return result;
        string own = One(path).Name;
        backups[own][0] = backups[own][0] with { Set = sets[at].Set };
        sets[at] = (sets[at].Set, [.. sets[at].Later, One(path).Image]);
        return result;
    }

    // Before and after a new WSL

    public DiskList? Waiting { get; private set; }
    public void EndWaiting() => Waiting = null;
    private DiskList List(IEnumerable<Disk> some) => new(Day(12, 25, 9, 30), [.. some.Select(disk => new ListedDisk(disk.Path, disk.Image, disk.Image, disk.Called, disk.Linux, systems.FirstOrDefault(system => system.Id == disk.Linux)?.Name ?? Debian.Name, disk.Folder, disk.Returns == true) { IsThere = disk is { Missing: false, Lost: false } })]);

    public async Task<SetResult> Prepare(string[] paths, string list, string name, BackupTo? to = null, Action<string, Progress>? progress = null, CancellationToken cancel = default)
    {
        var ends = new List<DiskResult>();
        SetResult? made = null;
        if (to is not null && !(made = await BackUpSet(paths, name, to, progress, null, cancel)).Ok) return made;
        var disks = List(paths.Select(One));
        foreach (string path in paths)
        {
            if (await Steps(step => progress?.Invoke(path, step), cancel, "disconnect") is { } bad) { ends.Add(new(path, bad)); break; }
            Set(path, disk => disk with { Connected = false });
            holders.Remove(One(path).Name);
            ends.Add(new(path, new(End.Done)));
        }
        if (ends.All(end => end.Result.Ok)) Waiting = disks;
        return new(made?.Set ?? new(Guid.NewGuid(), name, Day(12, 25, 9, 30), []), ends);
    }

    /// <summary>All disks have left Linux and wait. The Linux that they had can be another one now, and one file can be gone.</summary>
    public Sample Rebuilt(bool isOther = false, bool isLost = false)
    {
        holders.Clear();
        for (int at = 0; at < disks.Count; at++) disks[at] = disks[at] with { Connected = false, Lost = isLost && at == 1 };
        Waiting = List(disks);
        if (isOther) systems.RemoveAll(system => system.Id == Ubuntu.Id);
        return this;
    }

    public async Task<DiskList> OpenList(string file)
    {
        await Task.Delay(Pace);
        if (!file.Contains("disks", StringComparison.OrdinalIgnoreCase)) throw new Refusal(Codes.List);
        return Waiting = List(disks);
    }

    // Checks and repairs

    /// <summary>What a check finds. A disk that is broken has faults without it.</summary>
    public Health? Finds { get; init; }
    public async Task<Result> Check(string path, Guid? linux = null, Action<Progress>? progress = null, CancellationToken cancel = default)
    {
        if (!HasWorker(path, linux)) return Nobody;
        if (await Steps(progress, cancel, "detach", "check") is { } bad) return bad;
        try { await Hold(HoldAt > 0, cancel); }
        catch (OperationCanceledException) { return new(End.Stopped, Codes.Cancelled); }
        var disk = One(path);
        var health = Finds ?? new(disk.Broken ? "damaged" : "healthy", disk.Capacity, disk.Free + 5 * GB, disk.Free)
        {
            Faults = disk.Broken ? 3 : 0, Noted = disk.Broken ? 2 : 0, Files = disk.Broken ? ["shop/src/cart.ts"] : [], Report = disk.Broken ? "Pass 1: Checking inodes, blocks, and sizes\nInode 131 has illegal block(s).  Clear? no\nPass 2: Checking directory structure" : "projects: 214806/6553600 files, 11272192/26214400 blocks"
        };
        if (health.IsDamaged) Set(path, one => one with { Connected = false, Broken = true });
        else if (disk.Connected)
        {
            if (await Steps(progress, cancel, "connect") is { } late) return late;
            Wake(disk.Linux);
        }
        return new(End.Done) { Health = health };
    }

    public async Task<Result> Repair(string path, BackupTo? to, bool isAccepted = false, Guid? linux = null, Action<Progress>? progress = null, CancellationToken cancel = default)
    {
        if (to is null && !isAccepted && !IsSafe) return new(End.Refused, Codes.NeedsBackup);
        if (!HasWorker(path, linux)) return Nobody;
        BackupRecord? made = null;
        if (await Steps(progress, cancel, to is null ? ["detach"] : ["detach", "copy", "compare"]) is { } early) return early;
        if (to is not null)
        {
            var result = await BackUp(path, to);
            if (!result.Ok) return result;
            made = result.Backup;
        }
        if (await Steps(progress, cancel, "check") is { } stopped) return stopped;
        // From here on Linux writes to the disk, and nobody can stop it.
        progress?.Invoke(new("repair", 0, 0, CanStop: false));
        if (HoldAt == .5) await Hold(true, CancellationToken.None);
        bool wasBroken = One(path).Broken;
        if (await Steps(null, HoldAt == 0.5 ? cancel : default, "repair", "verify", "connect") is { } bad) return bad;
        Set(path, disk => disk with { Broken = false, Connected = disk.Home.IsMade && systems.Any(system => system.Id == disk.Home.Distribution) });
        return new(End.Done) { Backup = made, Health = new(wasBroken ? "repaired" : "clean", One(path).Capacity, One(path).Free, One(path).Free) };
    }
}
