using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;

namespace WslDisks.App;

/// <summary>
/// Answers the window with the real disks. It puts together what belongs to one row and to one press of a button. What may be done, and how, only the engine decides.
/// It uses no control, so the tests of the engine run it on their model of a PC.
/// </summary>
/// <param name="usual">What counts until the person chooses something else. Asked for only when it is needed, because it looks at the drives.</param>
/// <param name="chosen">Puts what the person chose on earlier days over it.</param>
/// <param name="keep">Saves what the person chose. It gets the preferences before and after.</param>
/// <param name="log">Gets every operation that did not end well, with the words of Windows or Linux.</param>
public sealed class EngineWork(Engine engine, IDiskFiles files, Func<Preferences> usual, Func<Func<Preferences>, Preferences> chosen, Action<Preferences, Preferences> keep, Action<string> log) : IDiskWork
{
    private const long NewSize = 100L << 30;
    /// <summary>How long the number of old folder names counts. Nothing in the app changes it without asking again.</summary>
    private static readonly TimeSpan Fresh = TimeSpan.FromMinutes(5);

    private Preferences? preferences;
    private Overview? seen;
    private readonly object order = new();
    private int looks, newest;
    private Findings? findings;
    private FoundDisk[] found = [];
    private (DateTime Until, int Count) names;

    public Preferences Preferences
    {
        get => preferences ??= chosen(() => First);
        set
        {
            var before = Preferences;
            keep(before, preferences = value);
        }
    }

    public Preferences First => first ??= usual();
    private Preferences? first;

    /// <summary>The folder for new disks and the one for backups on a PC where nobody has chosen yet.</summary>
    /// <param name="home">The folder of the person on Windows. Not Documents, because Windows may copy that one into the cloud while a disk changes.</param>
    public static Preferences Usual(IDiskFiles files, string home)
    {
        string disks = Rules.Join(home, "WSL Disks");
        var own = files.Room(disks);
        // A backup beside its disk is lost together with it. A drive that can be unplugged is no place that the app chooses by itself.
        var apart = files.Drives().Where(drive => drive is { Fault: null, IsRemovable: false } && drive.SharesDriveWith(own) == false).MaxBy(drive => drive.Free);
        return new(disks, Rules.Join(apart?.Folder[..2] ?? home, "WSL Backups"));
    }

    // Looking

    public async Task<Seen> Look(CancellationToken cancel = default)
    {
        int number = Interlocked.Increment(ref looks);
        var backups = Task.Run(() => engine.Backups(), cancel);
        var overview = await engine.Look(cancel);
        var open = await Task.Run(() => Open(overview), cancel);
        overview = overview with { Disks = [.. overview.Disks, .. open] };
        // Looks overlap, and one that waited for Linux can end after one that began later. What it saw is older, so it does not count.
        lock (order) if (number > newest) (newest, seen) = (number, overview);
        var backed = (await backups).Where(view => view is { Code: "", Record.Verified: not null }).ToLookup(view => view.Record.Image, view => view.Record.Started);
        var state = overview.Wsl switch { WslState.Missing => Wsl.Missing, WslState.TooOld => Wsl.TooOld, WslState.NeedsRestart => Wsl.NeedsRestart, _ => Systems.Length == 0 ? Wsl.NoLinux : Wsl.Ready };
        return new(overview, await CountNames(cancel), state)
        {
            PutAside = engine.KeptFiles,
            Backed = overview.Disks.Where(view => backed.Contains(view.Disk.Image)).DistinctBy(view => view.Disk.Path, Rules.Paths).ToDictionary(view => view.Disk.Path, view => backed[view.Disk.Image].Max())
        };
    }

    /// <summary>Work that stopped before its disk came into the list, for example a new disk. Without a row nobody could finish or undo it.</summary>
    private DiskView[] Open(Overview overview)
    {
        bool IsThere(string? path) => path is not null && overview.Disks.Any(view => Rules.Paths.Equals(view.Disk.Path, path));
        // A backup only gives its files. The person waits for the disk that is made of them, so the row has its place and its name.
        string At(Work work) => work is { Kind: Kind.PutBack or Kind.Clone, To: { } to } ? to : work.Path;
        return [.. engine.Unfinished.Where(work => !work.IsDone && !IsThere(work.Path) && !IsThere(work.To) && !IsThere(work.Source)).Select(work => new DiskView(
            new(At(work), work.FileId ?? "", work.Image, work.Capacity, null, work.Uuid, work.Distribution, work.Folder, work.Title), files.Read(At(work)), State.Unfinished,
            Distribution: overview.Distributions.Select(view => view.Distribution).FirstOrDefault(linux => linux.Id == work.Distribution), Unfinished: work, Room: files.Room(Rules.Folder(At(work)))))];
    }

    private Distribution[] Systems => [.. seen?.Distributions.Select(view => view.Distribution).Where(linux => linux.Version == 2) ?? []];
    private DiskView? View(string path) => seen?.Disks.FirstOrDefault(view => Rules.Paths.Equals(view.Disk.Path, path));
    private static string Title(SavedDisk disk) => disk.Title is { Length: > 0 } title ? title : Path.GetFileNameWithoutExtension(Rules.File(disk.Path));

    public Task<Holder[]> Holders(string path, CancellationToken cancel = default) => engine.Disks.Any(disk => Rules.Paths.Equals(disk.Path, path)) ? engine.Holders(path, cancel) : Task.FromResult<Holder[]>([]);
    public Task<Holder[]> EndHolders(string path, IReadOnlyCollection<Holder> programs, bool byForce, CancellationToken cancel = default) => engine.EndHolders(path, programs, byForce, cancel);
    public async Task<Holder?> EndPodman(string path, Holder podman, CancellationToken cancel = default)
    {
        var (left, said) = await engine.EndPodman(path, podman, cancel);
        if (left is not null) log($"Podman of {podman.Account} still runs. {said}");
        return left;
    }

    // Changing

    /// <summary>Every change can take a folder name or give one back, so they are counted again afterwards.</summary>
    private async Task<Result> Do(string what, string path, Func<Task<Result>> work)
    {
        Result result;
        try { result = await work(); }
        catch (Refusal refusal) { result = Result.Of(refusal, false); }
        names = default;
        if (result.End is End.Refused or End.Unknown || result.Lost) log($"{what} {path}: {result.End}, {result.Code}. {result.Detail}{string.Concat(result.Facts?.Select(fact => $" {fact.Key}={fact.Value}") ?? [])}");
        return result;
    }

    /// <summary>
    /// A person who stops this work, or whose drive is too full for it, wants everything as it was before. The engine keeps a record of what was begun, and this undoes it at once.
    /// Only when that cannot be done the record stays, and the row of the disk offers it.
    /// </summary>
    private Task<Result> OrBefore(string what, string path, Func<Task<Result>> work) => Do(what, path, async () =>
    {
        var result = await work();
        // The refusal "unfinished" names earlier work. That one is not undone in silence.
        if (result is not { End: End.Stopped or End.Refused, Code: not Codes.Unfinished, Unfinished: { } open } || engine.Unfinished.FirstOrDefault(item => item.Id == open) is not { } record) return result;
        if (!Engine.CanUndo(record)) return result.End == End.Stopped ? await engine.Continue(open) : result;
        var back = await engine.Undo(open);
        return back.Ok ? result with { Unfinished = null, Lost = result.Lost || back.Lost } : back;
    });

    public async Task<Result> Create(Plan plan, Action<Progress>? progress = null, CancellationToken cancel = default)
    {
        string path = FileOf(plan.Place, plan.Name);
        // A disk that only comes into the list has no place yet. The first Connect asks for it.
        var result = await OrBefore("Create", path, () => engine.Create(new(path, plan.Capacity, plan.Linux.Id, plan.Folder, plan.Connects && plan.Returns, plan.Connects, IsChosen: plan.Connects) { Title = Named(plan.Name) }, progress, cancel));
        if (result.Ok && Preferences.Connects != plan.Connects) Preferences = Preferences with { Connects = plan.Connects };
        return result;
    }

    public Task<Plan> Plan(string? name = null)
    {
        var linux = Default() ?? throw new Refusal(Codes.NoLinux);
        return Task.Run(() =>
        {
            string place = Place(), plain = name ?? Unused(place);
            return new Plan(plain, place, NewSize, linux, "/" + Plain(plain), Preferences.Returns, Preferences.Connects);
        });
    }

    /// <summary>What a list of Linux begins with. The person sees it and can take another one.</summary>
    private Distribution? Default() => Systems.FirstOrDefault(linux => linux.IsDefault) ?? Systems.FirstOrDefault();

    /// <summary>A name that neither a file nor a disk of the list has, and no folder that one of them uses in Linux.</summary>
    private string Unused(string place)
    {
        var disks = engine.Disks;
        return Enumerable.Range(1, 9999).Select(number => number == 1 ? "disk" : $"disk-{number}").First(name => files.Read(Rules.Join(place, name + ".vhdx")).Fault is Codes.FileMissing or Codes.DriveMissing
            && !disks.Any(disk => Title(disk).Equals(name, StringComparison.OrdinalIgnoreCase) || disk.Mount == "/" + name || engine.HomeOf(disk).Folder == "/" + name));
    }

    /// <summary>The folder for new disks. While its drive is away, the same folder on the drive with the most room.</summary>
    private string Place()
    {
        string wanted = Preferences.Disks;
        return files.Room(wanted).Fault != Codes.DriveMissing || files.Drives().Where(drive => drive.Fault is null).MaxBy(drive => drive.Free) is not { } other ? wanted : On(other.Folder);
    }

    private string On(string drive) => Rules.Join(drive[..2], Rules.File(Preferences.Disks));

    private SavedDisk Saved(string path) => engine.Disks.FirstOrDefault(disk => Rules.Paths.Equals(disk.Path, path)) ?? throw new Refusal(Codes.FileMissing, facts: ("path", path));

    public Task<Result> Connect(string path, LinuxPlace? place = null, Action<Progress>? progress = null, CancellationToken cancel = default) => Do("Connect", path, async () =>
    {
        if (place is not null) return await engine.Connect(path, place.Linux, place.Folder, place.Returns, progress, cancel, place.IsOnce, isMoved: true, isAgain: true);
        var home = engine.HomeOf(Saved(path));
        // The app chooses no Linux and no folder in place of the person.
        Refusal.Unless(home.IsMade, Codes.NoChoice, facts: ("path", path));
        return await engine.Connect(path, home.Distribution!.Value, home.Folder!, null, progress, cancel, isMoved: true, isAgain: true);
    });

    public Task<Result> Choose(string path, LinuxPlace place) => Do("Choose", path, () => engine.Choose(path, place.Linux, place.Folder, place.Returns ?? View(path)?.Returns ?? false));

    public async Task<FolderAnswer> CheckFolder(string? path, Guid linux, string folder, CancellationToken cancel = default)
    {
        try { Rules.CheckLinuxFolder(folder); }
        catch (Refusal) { return new(FolderState.Wrong); }
        bool IsMine(SavedDisk? disk) => path is not null && disk is not null && Rules.Paths.Equals(disk.Path, path);
        if (seen?.Disks.FirstOrDefault(view => view.Linux is { IsConnected: true } && view.Linux.Folder == folder && view.Distribution?.Id == linux) is { } there)
            return IsMine(there.Disk) ? new(FolderState.Own) : new(FolderState.Disk, Title(there.Disk));
        var saved = engine.Disks.FirstOrDefault(disk => !IsMine(disk) && engine.HomeOf(disk) is var home && home.Distribution == linux && home.Folder == folder);
        FolderAnswer free = saved is null ? new(FolderState.Free) : new(FolderState.Saved, Title(saved));
        if (Systems.FirstOrDefault(system => system.Id == linux) is not { Running: true }) return saved is null ? new(FolderState.Sleeping) : free;
        FolderName? name;
        try { name = (await engine.Names(linux, [folder], cancel)).FirstOrDefault(name => name.Folder == folder); }
        catch (Refusal refusal) { return new(FolderState.Unknown, Why: Result.Of(refusal, false)); }
        return name switch
        {
            { State: "used" } => new(FolderState.Disk, name.Path is { Length: > 0 } file ? Plain(Path.GetFileNameWithoutExtension(Rules.File(file))) : null),
            { State: "files" } => new(FolderState.Files, Files: name.Count),
            { State: "line" or "refused" } => new(FolderState.Refused),
            { State: "unknown" } => new(FolderState.Unknown),
            _ => free
        };
    }

    public Task<Result> Install(Guid linux, Kit kit, Action<Progress>? progress = null, CancellationToken cancel = default) => Do("Install", $"{kit} in {linux}", () => engine.Install(linux, kit, progress, cancel));

    public Task<Held> Why(string path, CancellationToken cancel = default) => engine.Why(path, cancel);
    public Task<Result> Start(Guid linux, CancellationToken cancel = default) => Do("Start Linux", "", () => engine.Start(linux, cancel: cancel));
    public Task<Result> Pause(bool on, Action<Progress>? progress = null, CancellationToken cancel = default) => Do(on ? "Pause all" : "Go on after a pause", "", () => on ? engine.PauseAll(progress, cancel) : engine.GoOn(progress, cancel));

    public async Task<Returned> BringBack(Action<Progress>? progress = null, CancellationToken cancel = default)
    {
        var back = await engine.BringBack(progress, cancel);
        names = default;
        foreach (var (disk, result) in back.Disks.Where(item => !item.Result.Ok)) log($"Connect now {disk.Path}: {result.End}, {result.Code}. {result.Detail}");
        return back;
    }

    public Task<Result> GetWsl() => Do("Install WSL", "", async () =>
    {
        var result = await engine.GetWsl();
        // The person comes back to the same place after the restart.
        if (result.Ok && Program is { } program && (await engine.Look()).Wsl == WslState.NeedsRestart) NextStart.Open(program);
        return result;
    });
    /// <summary>The program that Windows opens again after its restart. Nothing in a test.</summary>
    public string? Program { get; init; }

    public bool? KeepsRunning => engine.KeepsRunning;
    public Task<Result> SetKeepsRunning(bool on) => Do("Keep WSL running", "", () => engine.SetKeepsRunning(on));
    public Limits? Limits => engine.Limits;
    public string SettingsFile => engine.SettingsFile;
    public Task<Result> SetLimits(Limits seen, Limits wanted) => Do("Change the limits of WSL", "", () => engine.SetLimits(seen, wanted));
    public (int Memory, int Processors) Pc => ((int)Math.Round(GC.GetGCMemoryInfo().TotalAvailableMemoryBytes / (double)(1L << 30)), Environment.ProcessorCount);
    public Task<string?> NewerVersion(string mine, CancellationToken cancel) => Versions.Newer(mine, cancel);
    public void OpenSettings() => Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "notepad.exe"), [engine.SettingsFile]) { UseShellExecute = false })?.Dispose();

    // Disks that something else connected

    /// <summary>It looks for a moment, and only where disks of the list lie. A whole drive is no such place.</summary>
    public async Task<string?> FileOf(LinuxDisk disk, CancellationToken cancel = default)
    {
        // Linux notes the file of a disk that comes back. The note can be old, so the file itself says which disk it is.
        if (Rules.IsLocal(disk.Path) && await Task.Run(() => files.Read(disk.Path!), cancel) is { Fault: null } noted && noted.Image == disk.Image) return noted.Path;
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        limit.CancelAfter(TimeSpan.FromSeconds(5));
        string[] places = [.. engine.Disks.Select(saved => Rules.Folder(saved.Path)).Append(Preferences.Disks).Where(folder => folder.TrimEnd('\\').Length > 2 && files.Room(folder).Exists).Distinct(Rules.Paths)];
        if (places.Length == 0) return null;
        var result = await engine.Search(places, cancel: limit.Token);
        cancel.ThrowIfCancellationRequested();
        return result.Findings?.Disks.SelectMany(found => found.Files).FirstOrDefault(file => file.Role == Role.Disk && file.File.Image == disk.Image)?.File.Path;
    }

    public Task<Result> Keep(string path, LinuxDisk disk, LinuxPlace place, Action<Progress>? progress = null, CancellationToken cancel = default) =>
        Do("Keep", path, () => engine.Keep(path, disk.Image, place.Linux, place.Folder, place.Returns == true, progress, cancel));

    /// <summary>A name that Windows takes for a file and Linux for a folder. A person can call a disk anything, and "Poze părinți" becomes "Poze-parinti".</summary>
    internal static string Plain(string title)
    {
        string plain = string.Concat(title.Normalize(NormalizationForm.FormD).Where(letter => char.GetUnicodeCategory(letter) != UnicodeCategory.NonSpacingMark)
            .Select(letter => char.IsAsciiLetterOrDigit(letter) || letter is '_' or '-' ? letter : '-'));
        while (plain.Contains("--")) plain = plain.Replace("--", "-");
        plain = plain[..Math.Min(plain.Length, 60)].Trim('-');
        return plain.Length == 0 ? "disk" : Rules.IsDevice(plain) ? plain + "-disk" : plain;
    }

    /// <summary>The file of a new disk with this name.</summary>
    internal static string FileOf(string place, string name) => Rules.Join(place, Plain(name) + ".vhdx");
    /// <summary>What the list calls it, when the file cannot say it.</summary>
    private static string? Named(string name) => Plain(name) == name ? null : name;

    public Task<Result> Allow(string path) => Do("Allow", path, () => engine.Allow(path));
    public Task<Result> Disconnect(string path, Action<Progress>? progress = null, CancellationToken cancel = default) => Do("Disconnect", path, () => engine.Disconnect(path, true, progress, cancel));
    public Task<Result> SetReturns(string path, bool on) => Do("Returns", path, () => engine.SetAuto(path, on));
    public Task<Result> Old(Guid work, bool delete) => Do(delete ? "Delete the old file" : "Keep the old file", "", () => engine.Old(work, delete));
    public Task<Result> Continue(Guid work, Action<Progress>? progress = null, CancellationToken cancel = default) => Do("Go on", "", () => engine.Continue(work, progress, cancel));
    public Task<Result> Undo(Guid work, Action<Progress>? progress = null) => Do("Undo", "", () => engine.Undo(work, progress));
    public Task<Result> Settle(Guid work) => Do("Settle", "", () => engine.Settle(work));
    public Task<Result> Enlarge(string path, long capacity, Manner? how = null, Action<Progress>? progress = null, CancellationToken cancel = default) =>
        OrBefore("Enlarge", path, () => engine.Enlarge(path, capacity, how?.OnCopy, how?.IsAccepted == true, how?.Linux, progress, cancel));
    public Task<Result> GiveBack(string path, Manner? how = null, Action<Progress>? progress = null, CancellationToken cancel = default) =>
        OrBefore("Give back", path, () => engine.Compact(path, how?.OnCopy, how?.IsAccepted == true, how?.Linux, progress, cancel));
    public Task<Result> Check(string path, Guid? linux = null, Action<Progress>? progress = null, CancellationToken cancel = default) => OrBefore("Check", path, () => engine.Check(path, linux, progress, cancel));
    public Task<Result> Share(string path, bool on, Action<Progress>? progress = null, CancellationToken cancel = default) => Do("Access", path, () => engine.Share(path, on, progress, cancel));
    public Task<Result> Repair(string path, BackupTo? to, bool isAccepted = false, Guid? linux = null, Action<Progress>? progress = null, CancellationToken cancel = default) =>
        OrBefore("Repair", path, () => engine.Repair(path, to is null ? null : to.Folder ?? BackupsOf(path), to?.IsPortable == true, isAccepted, linux, progress, cancel));
    public Task<Result> Rename(string path, string name) => Do("Rename", path, () => Task.Run(() => new Result(End.Done) { Disk = engine.Rename(path, name) }));

    public async Task<Restarted> RestartWsl(Action<Progress>? progress = null)
    {
        var back = await engine.Restart(progress);
        names = default;
        foreach (var (disk, result) in back.Disks.Concat(back.Freed).Where(item => !item.Result.Ok)) log($"After the restart {disk.Path}: {result.End}, {result.Code}. {result.Detail}");
        if (!back.Result.Ok) log($"Restart WSL: {back.Result.End}, {back.Result.Code}. {back.Result.Detail}");
        return back;
    }

    /// <summary>A disk whose file is gone may still have its folder name in Linux. That goes first, otherwise nobody could free it later.</summary>
    public Task<Result> Forget(string path) => Do("Forget", path, async () =>
    {
        if (engine.Disks.FirstOrDefault(disk => Rules.Paths.Equals(disk.Path, path)) is { Connected: true } && files.Read(path).Fault is Codes.FileMissing or Codes.DriveMissing
            && await engine.Disconnect(path, true) is { Ok: false } refused) return refused;
        await Task.Run(() => engine.Forget(path));
        return new(End.Done);
    });

    // Moving

    public async Task<Places> Places(string path, CancellationToken cancel = default)
    {
        var from = await engine.Places(path, cancel);
        var saved = engine.Disks.First(disk => Rules.Paths.Equals(disk.Path, path));
        string name = Title(saved), folder = saved.Mount ?? "/" + Plain(name);
        var all = from.All.Select(place => place.Disk is not { } disk ? new Destination(Way.Drive, On(place.Path), "", place.Free, folder, place.Missing)
            : place.IsEmpty ? new Destination(Way.EmptyDisk, place.Path, Title(disk.Disk), place.Free, folder, place.Missing, disk.File.Capacity)
            : new Destination(Way.UsedDisk, place.Path, Title(disk.Disk), place.Free, $"{disk.Linux!.Folder}/{Plain(name)}", place.Missing)).ToList();
        // A new disk needs room for the files, not for the whole old file.
        var room = await Task.Run(() => files.Room(Place()), cancel);
        long needed = (from.Bytes ?? from.FileBytes) + Rules.NewDisk + Rules.Reserve;
        all.AddRange((seen?.Disks ?? []).Where(view => view.State is State.Off or State.Asleep && !Rules.Paths.Equals(view.Disk.Path, path)).Select(view => new Destination(Way.UsedDisk, view.Disk.Path, Title(view.Disk), 0, "") { IsOff = true }));
        all.Add(new(Way.NewDisk, "", "", room.Free, folder, Math.Max(0, needed - room.Free), saved.Capacity) { Place = Place() });
        return new(from.Files, from.Bytes, from.FileBytes, [.. all]);
    }

    public Task<Result> MoveAll(string path, Destination to, bool look = false, Action<Progress>? progress = null, CancellationToken cancel = default) => Do("Move", path, async () =>
    {
        var saved = engine.Disks.First(disk => Rules.Paths.Equals(disk.Path, path));
        // An older file of this name may lie there, for example the one that the person kept after a move the other way.
        if (to.Way == Way.Drive) return await engine.Move(path, await Task.Run(() => Unused(to.Path, Path.GetFileNameWithoutExtension(Rules.File(path)))), progress, cancel);
        string file = to.Path;
        if (to.Way == Way.NewDisk)
        {
            // The disk stays with its Linux. When that one is gone, the person chooses another one first.
            var home = (saved.DistributionId is { } own ? Systems.FirstOrDefault(linux => linux.Id == own) : Default()) ?? throw new Refusal(Codes.NoLinux);
            file = FileOf(to.Place ?? Place(), to.Name);
            var made = await engine.Create(new(file, to.Capacity, home.Id, "/" + Plain(to.Name), Connect: false) { Title = Named(to.Name) }, progress, cancel);
            if (!made.Ok) return made;
        }
        // On a disk with files everything goes into one new folder of it.
        string inside = to.Way == Way.UsedDisk ? to.Folder[(to.Folder.LastIndexOf('/') + 1)..] : "";
        return await engine.MoveAll(path, file, inside, to.OldName, look && inside == "", to.Way == Way.NewDisk, progress, cancel);
    });

    public Task<Result> Switch(Guid work, Action<Progress>? progress = null, CancellationToken cancel = default) => Do("Switch to the new disk", "", () => engine.Switch(work, progress, cancel));
    public Task<Result> EndLook(Guid work, bool delete, Action<Progress>? progress = null) => Do("Keep the old disk", "", () => engine.EndLook(work, delete, progress));
    public Task<Result> Since(Guid work, CancellationToken cancel = default) => engine.Since(work, cancel);
    public Task<Result> GoBack(Guid work, Action<Progress>? progress = null, CancellationToken cancel = default) => Do("Go back", "", () => engine.GoBack(work, progress, cancel));

    // What is on a disk

    public Task<Result> LookInside(string path, string folder, CancellationToken cancel = default) => engine.LookInside(path, folder, cancel);
    public Task<Result> CountInside(string path, string[]? picks, CancellationToken cancel = default) => engine.CountInside(path, picks, cancel);
    public Task<Result> Try(string path, CancellationToken cancel = default) => engine.Try(path, cancel);
    public Task<Result> TakeOut(string path, string[]? picks, string folder, Action<Progress>? progress = null, CancellationToken cancel = default) => OrBefore("Take out", path, () => engine.TakeOut(path, picks, folder, progress, cancel));
    /// <summary>A copy that stops stays open, because a large one goes on where it was. The person can remove it as well.</summary>
    public Task<Result> CopyFiles(string from, string to, CopyChoice choice, Guid? linux = null, Action<Progress>? progress = null, CancellationToken cancel = default) => Do("Copy files", from, () => engine.CopyFiles(from, to, choice, linux, progress, cancel));
    public Task<Result> DropRest(string path, OpenCopy rest, Action<Progress>? progress = null) => Do("Remove the unfinished copy", path, () => engine.DropRest(path, rest, progress));

    public Task<Result> MakeDisk(string from, string place, string name, Guid? linux = null, Action<Progress>? progress = null, CancellationToken cancel = default) => OrBefore("Make a disk", from, async () =>
    {
        name = Rules.CheckTitle(name);  // Before hours of work, not after them.
        string to = FileOf(place, name);
        var image = await Task.Run(() => files.Read(from).Image, cancel);
        // Two disks with the same identifiers cannot be connected together. So only a disk that nothing in the list stands for comes back as itself.
        if (engine.Disks.FirstOrDefault(disk => disk.Image == image) is { } own) return await engine.Clone(from, to, name, linux ?? own.DistributionId, progress, cancel);
        var result = await engine.PutBack(from, to, progress, cancel);
        return result.Ok ? result with { Disk = await Task.Run(() => engine.Rename(to, name)) } : result;
    });

    // Backups

    public Task<Backup[]> Backups(string path, CancellationToken cancel = default) => Task.Run(() =>
    {
        var saved = engine.Disks.FirstOrDefault(disk => Rules.Paths.Equals(disk.Path, path));
        var own = files.Room(Rules.Folder(path));
        return engine.Backups(saved?.Image ?? Guid.Empty).Where(view => view.Code != Codes.FileMissing).OrderByDescending(view => view.Record.Started).Select(view =>
        {
            var file = files.Read(view.Record.Output);
            return Backup(view, file.Length, files.Room(Rules.Folder(view.Record.Output)).SharesDriveWith(own) != true);
        }).ToArray();
    }, cancel);

    private static Backup Backup(BackupView view, long bytes, bool isApart) => new(view.Record.Output, view.Record.Started, bytes, view is { Code: "", Record.Verified: not null }, isApart, view.Code)
        { Checked = view.Record.LastVerified ?? view.Record.Verified, IsToday = view.Covers, Set = view.Record.Set };

    public Task<BackedUp[]> AllBackups(CancellationToken cancel = default) => Task.Run(() =>
    {
        var disks = engine.Disks;
        var all = engine.Backups().OrderByDescending(view => view.Record.Started).ToLookup(view => view.Record.Image);
        Backup[] Of(Guid image, Room? own) => [.. all[image].Select(view => Backup(view, view.Record.Bytes ?? 0, own is null || files.Room(Rules.Folder(view.Record.Output)).SharesDriveWith(own) != true))];
        return (BackedUp[])[.. disks.Select(disk => new BackedUp(Title(disk), disk.Path, Of(disk.Image, files.Room(Rules.Folder(disk.Path))))),
            .. all.Where(group => disks.All(disk => disk.Image != group.Key)).Select(group => new BackedUp(group.First().Record is var last && last.Title is { Length: > 0 } title ? title : Path.GetFileNameWithoutExtension(Rules.File(last.Output)), null, Of(group.Key, null)))];
    }, cancel);

    public Task<int> FindBackups(string folder) => Task.Run(() => engine.FindBackups(folder).Length);

    public Task<Result> BackUp(string path, BackupTo? to = null, bool leaves = false, Action<Progress>? progress = null, CancellationToken cancel = default) =>
        OrBefore("Back up", path, () => engine.Backup(path, to?.Folder ?? BackupsOf(path), to?.IsPortable == true, leaves ? Next.Forget : Next.Return, null, progress, cancel));
    public Task<bool> IsCovered(string path) => Task.Run(() => engine.IsCovered(path));
    public Task<Result> Compare(string path, string backup, Action<Progress>? progress = null, CancellationToken cancel = default) => OrBefore("Compare", path, () => engine.Compare(path, backup, progress, cancel));

    public Task<SetResult> BackUpSet(string[] paths, string name, BackupTo to, Action<string, Progress>? progress = null, Func<string, bool>? isLeft = null, CancellationToken cancel = default) =>
        Each("Back up", () => engine.BackUpSet(paths, to.Folder ?? Preferences.Backups, name, to.IsPortable, Next.Return, progress, isLeft, cancel));
    public Task<Result> BackUpMissing(Guid set, string path, Action<Progress>? progress = null, CancellationToken cancel = default) => OrBefore("Back up", path, () => engine.BackUpMissing(set, path, progress, cancel));
    public Task<SetView[]> Sets() => Task.Run(() => (SetView[])[.. engine.Sets().OrderByDescending(view => view.Set.Moment)]);

    /// <summary>Several disks, each with an answer of its own.</summary>
    private async Task<SetResult> Each(string what, Func<Task<SetResult>> work)
    {
        var result = await work();
        names = default;
        foreach (var (path, one) in result.Disks.Where(disk => !disk.Result.Ok)) log($"{what} {path}: {one.End}, {one.Code}. {one.Detail}");
        return result;
    }

    // Before and after a new WSL

    public async Task<SetResult> Prepare(string[] paths, string list, string name, BackupTo? to = null, Action<string, Progress>? progress = null, CancellationToken cancel = default)
    {
        if (to is not null)
        {
            // A disk that is backed up stays out of Linux, because nothing may be written to it any more.
            var backed = await Each("Back up", () => engine.BackUpSet(paths, to.Folder ?? Preferences.Backups, name, to.IsPortable, Next.Leave, progress, null, cancel));
            if (!backed.Ok) return backed;
        }
        return await Each("Prepare", () => engine.PrepareRebuild(paths, list, progress, cancel));
    }
    public DiskList? Waiting => engine.Waiting;
    public void EndWaiting() => engine.EndWaiting();
    public Task<DiskList> OpenList(string file) => Task.Run(() => engine.OpenList(file));

    public Task<Result> SetOpens(string path, bool on) => Do("Connect when the app opens", path, () => Task.Run(() => { engine.SetOpens(path, on); return new Result(End.Done); }));
    public string CommandLine(string words) => $"& \"{Environment.ProcessPath}\" {words}";
    public Task<bool> MakeShortcut(string name, string words) => Task.Run(() => Shortcuts.Make(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), name, Environment.ProcessPath!, words));
    public bool HasBegun { get; set; }
    public Func<StartOrder?> Orders { get; init; } = () => null;
    public StartOrder? Asked() => Orders();
    /// <summary>For a start without a window.</summary>
    public async Task<(string[] Unknown, Returned Ends)> Connect(StartOrder order)
    {
        var (disks, unknown) = order.Pick(engine.Disks);
        // With a name that fits nothing the order is not what somebody meant, so nothing of it is done.
        var ends = unknown.Length > 0 ? new Returned([]) : await engine.ConnectThese(disk => disks.Any(one => one.Path == disk.Path));
        foreach (var (disk, result) in ends.Disks.Where(item => !item.Result.Ok)) log($"Connect from a shortcut {disk.Path}: {result.End}, {result.Code}. {result.Detail}");
        return (unknown, ends);
    }
    public Task<Result> SetGroup(string path, string? name) => Do("Group", path, () => Task.Run(() => { engine.SetGroup(path, name); return new Result(End.Done); }));
    public string BackupsOf(string path) => engine.Disks.FirstOrDefault(disk => Rules.Paths.Equals(disk.Path, path))?.BackupFolder ?? Preferences.Backups;
    public Task<Result> SetBackupsOf(string path, string? folder) => Do("Folder for backups", path, () => Task.Run(() => { engine.SetBackupFolder(path, folder); return new Result(End.Done); }));

    public Task<Result> CheckBackup(Backup backup, Action<Progress>? progress = null, CancellationToken cancel = default) => Do("Check the backup", backup.Path, () => engine.Verify(backup.Path, progress, cancel));

    public Task<Result> DeleteRest(Rest rest) => Do("Delete the unfinished file", rest.Path, () => engine.DeleteRest(rest.Path, rest.FileId, rest.Whole, accepted: true));
    /// <summary>The task of Windows that makes automatic backups. Null where nothing may be written into the scheduler.</summary>
    public Hourly? Hourly { get; init; }

    public Task<Result> SetPlan(string path, string? folder, int days, int keep) => Do("Automatic backups", path, () => Task.Run(() =>
    {
        var before = engine.PlanOf(path);
        if (folder is null) engine.EndPlan(path);
        else engine.SetPlan(path, folder, days, keep, DateTimeOffset.Now);
        try { Hourly?.Keep(engine.HasPlans, Environment.ProcessPath!, DateTime.Now); }
        catch (Refusal) when (folder is not null && before is null)
        {
            // Without the task nothing would ever be made, so it is not called on.
            engine.EndPlan(path);
            throw;
        }
        return new Result(End.Done);
    }));

    public void KeepTask()
    {
        try { Hourly?.Keep(engine.HasPlans, Environment.ProcessPath!, DateTime.Now); }
        catch (Exception error) when (error is Refusal or IOException or UnauthorizedAccessException) { log("The task for automatic backups: " + error.Message); }
    }

    public Task RunPlans() => engine.RunPlans(DateTimeOffset.Now);

    public Task<Result> DeleteBackup(Backup backup) => Do("Delete the backup", backup.Path, () => engine.DeleteBackup(backup.Path));

    public Task<Result> PutBack(string path, Backup backup, string? place = null, Action<Progress>? progress = null, CancellationToken cancel = default) =>
        OrBefore("Put back", path, async () =>
        {
            // It can come from a search or from a file that the person chose. From now on the disk knows it.
            await Task.Run(() => engine.AddBackups([backup.Path]), cancel);
            return await engine.PutBack(backup.Path, place is null ? path : Rules.Join(place, Rules.File(path)), progress, cancel);
        });

    // Finding

    public Task<Room[]> Drives() => Task.Run(files.Drives);

    public async Task<Finds> Find(Scope scope, bool goesOn = false, Action<Looking>? looking = null, CancellationToken cancel = default)
    {
        var result = goesOn && findings is { Left.Length: > 0 } before ? await engine.Search(before.Left, before, looking, cancel) : await engine.Search(scope.Places, null, looking, cancel);
        if (result.Findings is not { } all || !result.Ok && result.End != End.Stopped)
        {
            log($"Find: {result.End}, {result.Code}. {result.Detail}");
            throw new Refusal(result.Code, result.Detail);
        }
        findings = all;
        // A stop ends only the walk. What was found until then is still put together.
        return await Task.Run(() =>
        {
            found = [.. all.Disks.Where(disk => scope.Disks && disk.Files.Any(file => file.Role == Role.Disk) && !IsInPlace(disk.Listed))];
            var known = engine.Backups().Select(view => view.Record.Output).ToHashSet(Rules.Paths);
            var left = all.Disks.Where(disk => disk.Listed is null && disk.Files.All(file => file.Role != Role.Disk)).ToArray();
            var lost = scope.Backups ? left.Select(Lost).OfType<Lost>().ToArray() : [];
            FoundBackup[] backups = !scope.Backups ? [] : [.. all.Disks.Except(left).SelectMany(disk => disk.Files.Where(file => file.Note is not null && !known.Contains(file.File.Path)).Select(file =>
                new FoundBackup(file.File.Path, disk.Listed is { } listed ? Title(listed) : disk.Title ?? file.Note!.Title ?? Path.GetFileNameWithoutExtension(Rules.File(file.File.Path)), file.Note!.Created, file.File.Length, disk.Listed is not null)))
                .OrderByDescending(backup => backup.When)];
            Unclear[] unclear = [.. all.Unclear.Select(file => new Unclear(file.Path, file.Fault ?? Codes.InUse)),
                // A copy without a description can be a backup from elsewhere. Nobody can say what it holds, so it is named and not hidden.
                .. scope.Backups ? all.Disks.SelectMany(disk => disk.Files).Where(file => file is { Role: Role.Backup, Note: null }).Select(file => new Unclear(file.File.Path, Codes.NoBackup)) : []];
            Rest[] rests = !scope.Disks ? [] : [.. all.Disks.SelectMany(disk => disk.Files.Where(file => file.Role == Role.Rest && file.File is { InUse: not true, IsUnread: false }).Select(file => Rest(disk, file.File)))];
            return new Finds([.. found.Select(Found)], lost, unclear, all.Closed, rests) { Backups = backups, Folders = all.Folders, Left = all.Left, IsStopped = result.End == End.Stopped };
        });

        static Rest Rest(FoundDisk disk, DiskFile file) => new(file.Path, file.Allocated, file.FileId ?? "", disk.Files.FirstOrDefault(other => other.Role != Role.Rest && other.IsUsable && other.File.Image == file.Image)?.File.Path, file.Image is not null);

        Found Found(FoundDisk disk)
        {
            var file = Best(disk);
            return new Found(file.Path, disk.Title ?? Path.GetFileNameWithoutExtension(Rules.File(file.Path)), file.Length, disk.Folder ?? file.Volume?.LastFolder, disk.Linux?.IsConnected == true, disk.Files.Count(other => other.Role == Role.Disk) - 1, disk.Listed?.Path,
                seen?.Distributions.FirstOrDefault(view => view.Distribution.Id == disk.Distribution)?.Distribution.Name);
        }
    }

    /// <summary>The disk file of this name in this folder, or the next one with a number when a file or a disk of the list has it already.</summary>
    private string Unused(string place, string name) => Enumerable.Range(1, 9999).Select(number => Rules.Join(place, name + (number == 1 ? "" : $"-{number}") + ".vhdx"))
        .First(path => files.Read(path).Fault is Codes.FileMissing or Codes.DriveMissing && !engine.Disks.Any(disk => Rules.Paths.Equals(disk.Path, path)));

    public Task<FileFacts[]> Inspect(IReadOnlyCollection<string> paths) => engine.Inspect(paths);

    /// <summary>Only a backup of this disk is left. Null when its files have no description, because then nobody can say what they were.</summary>
    private Lost? Lost(FoundDisk disk)
    {
        if (disk.Files.Where(file => file.Note is not null).MaxBy(file => file.Note!.Created) is not { Note: { } note, File: var file }) return null;
        return Lost(disk.Title, note.Title, new(file.Path, note.Created, file.Length, false, true));
    }

    private Lost Lost(string? title, string? noted, Backup backup)
    {
        string name = Plain(title ?? noted ?? Path.GetFileNameWithoutExtension(Rules.File(backup.Path))), place = Place();
        return new(title ?? name, Unused(place, name), backup);
    }

    /// <summary>A disk of the list whose file was moved by hand is missing at its old place. A drive that is away is no such case, because the file may come back with it.</summary>
    private bool IsInPlace(SavedDisk? listed) => listed is not null && files.Read(listed.Path) is var file && (file.Fault == Codes.DriveMissing || file.Fault is null && file.Image == listed.Image);

    /// <summary>The file to begin with. Exact copies of the same date hold the same, so then it is the first one.</summary>
    private static DiskFile Best(FoundDisk disk) => (disk.Files.FirstOrDefault(file => file.Role == Role.Disk && file.File.Path == disk.Best) ?? disk.Files.First(file => file.Role == Role.Disk)).File;

    /// <summary>Adds as many as possible. The answer is the first refusal, if there was one.</summary>
    public async Task<Result> Add(IReadOnlyCollection<Found> disks, IReadOnlyCollection<FoundBackup>? backups = null)
    {
        var result = new Result(End.Done);
        foreach (var disk in disks)
        {
            var known = found.FirstOrDefault(item => Best(item).Path == disk.Path);
            var one = await Do("Add", disk.Path, () => Task.Run(() => new Result(End.Done) { Disk = engine.Add(disk.Path, known) }));
            if (result.Ok) result = one;
        }
        foreach (var backup in backups ?? [])
        {
            var one = await Do("Add the backup", backup.Path, () => Task.Run(() =>
            {
                engine.AddBackups([backup.Path]);
                // It can be gone or changed since the search.
                Refusal.Unless(engine.Backups().Any(view => Rules.Paths.Equals(view.Record.Output, backup.Path)), Codes.NoBackup, facts: ("path", backup.Path));
                return new Result(End.Done);
            }));
            if (result.Ok) result = one;
        }
        return result;
    }

    public async Task<(string Path, Result Result)[]> AddFiles(IReadOnlyCollection<string> paths)
    {
        var answers = new List<(string, Result)>();
        foreach (string path in paths) answers.Add((path, await Do("Add", path, () => Task.Run(() => new Result(End.Done) { Disk = engine.Add(path) }))));
        return [.. answers];
    }

    // Old names in Linux

    /// <summary>What the first page says. It asks only a Linux that runs, and only when something may have changed.</summary>
    private async Task<int> CountNames(CancellationToken cancel)
    {
        if (DateTime.UtcNow < names.Until) return names.Count;
        var (all, _) = await Ask(Systems.Where(linux => linux.Running == true), cancel);
        names = (DateTime.UtcNow + Fresh, all.Count(old => old.Name.Removable && !old.IsLeft));
        return names.Count;
    }

    /// <summary>The person asks, so every Linux of this PC answers, also one that has to start for it.</summary>
    public async Task<Leftovers> OldNames(CancellationToken cancel = default)
    {
        var (all, silent) = await Ask(Systems, cancel);
        return new(all, silent);
    }

    private async Task<(OldName[] Names, string[] Silent)> Ask(IEnumerable<Distribution> systems, CancellationToken cancel)
    {
        var disks = engine.Disks;
        var answers = await Task.WhenAll(systems.Select(async linux =>
        {
            try { return (Linux: linux, Names: (FolderName[]?)await engine.Names(linux.Id, cancel: cancel)); }
            catch (Refusal refusal)
            {
                log($"Old names in {linux.Name}: {refusal.Code}. {refusal.Detail}");
                return (Linux: linux, Names: null);
            }
        }));
        return ([.. answers.Where(answer => answer.Names is not null).SelectMany(answer => answer.Names!.Where(name => IsOld(name, disks)).Select(name => Old(answer.Linux, name, disks)))],
            [.. answers.Where(answer => answer.Names is null).Select(answer => answer.Linux.Name)]);
    }

    /// <summary>A name that belongs to a disk of the list is no old one, also while that disk only waits for the next start.</summary>
    private static bool IsOld(FolderName name, SavedDisk[] disks) => name.State is "left" or "files" or "unfinished" or "returns" && !(name.State == "returns" && disks.Any(disk => disk.Image == name.Image));

    private static OldName Old(Distribution linux, FolderName name, SavedDisk[] disks) =>
        new(linux, name, disks.FirstOrDefault(disk => disk.Image == name.Image) is { } disk ? Title(disk) : name.Path is { Length: > 0 } path ? Path.GetFileNameWithoutExtension(Rules.File(path)) : null, name.IsKept);

    public async Task<OldName> OldName(Distribution linux, string folder, CancellationToken cancel = default)
    {
        string wanted = "/" + string.Join('/', folder.Split('/', StringSplitOptions.RemoveEmptyEntries));
        var name = (await engine.Names(linux.Id, [wanted], cancel)).FirstOrDefault(name => name.Folder == wanted) ?? new(wanted, "missing");
        return Old(linux, name, engine.Disks);
    }

    public Task LeaveNames(IReadOnlyCollection<OldName> folders) => Task.Run(() =>
    {
        foreach (var old in folders) engine.KeepName(old.Linux.Id, old.Name.Folder);
        names = default;
    });

    public async Task<OldName[]> FreeNames(IReadOnlyCollection<OldName> folders, CancellationToken cancel = default)
    {
        var done = new List<OldName>();
        foreach (var some in folders.GroupBy(old => old.Linux))
        {
            FolderName[] answers;
            try { answers = await engine.FreeNames(some.Key.Id, [.. some.Select(old => old.Name.Folder)], cancel); }
            catch (Refusal refusal) { answers = [.. some.Select(old => old.Name with { State = "unknown", Why = refusal.Code, Message = refusal.Detail })]; }
            foreach (var answer in answers.Where(answer => answer.State != "free")) log($"Free {answer.Folder} in {some.Key.Name}: {answer.State}, {answer.Why}. {answer.Message}");
            done.AddRange(answers.Select(answer => some.First(old => old.Name.Folder == answer.Folder) with { Name = answer }));
        }
        names = default;
        return [.. done];
    }

    // Showing

    public void ShowFile(string path) => Explorer($"/select,\"{path}\"");
    public void ShowFolder(string linux, string folder) => Explorer($"\"{Path.Join(@"\\wsl.localhost", linux, folder.Replace('/', '\\'))}\"");
    public void ShowTerminal(string linux, string folder)
    {
        // Without Windows Terminal the window of wsl.exe itself. Each value is one argument of its own, so no name can become an option.
        var start = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "wsl.exe")) { UseShellExecute = true };
        foreach (string word in new[] { "--distribution", linux, "--cd", folder }) start.ArgumentList.Add(word);
        Process.Start(start)?.Dispose();
    }
    private static void Explorer(string what) => Process.Start(new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"), what))?.Dispose();
}
