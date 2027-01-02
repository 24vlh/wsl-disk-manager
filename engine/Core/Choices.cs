namespace WslDisks;

/// <summary>Where Connect puts a disk with one click. Both are null while nobody has chosen yet.</summary>
public sealed record Home(Guid? Distribution = null, string? Folder = null)
{
    public bool IsMade => Distribution is not null && Folder is not null;
}

/// <param name="Since">Null while nothing is paused.</param>
/// <param name="Silent">Every Linux that did not answer. What it brings back by itself is not paused there.</param>
public sealed record Pause(DateTimeOffset? Since = null, string[]? Silent = null);

/// <param name="Disks">What happened to every disk that should come back, with the reason when it did not.</param>
public sealed record Returned((SavedDisk Disk, Result Result)[] Disks);

/// <summary>Who still has a disk that cannot be disconnected. Every line says what was seen, and a null that nobody could see it.</summary>
/// <param name="Programs">In every Linux that answered.</param>
/// <param name="Elsewhere">Every other Linux that shows the disk in a folder.</param>
/// <param name="Device">The name that WSL gives the disk now, for example sdd. Null when WSL does not show it.</param>
/// <param name="Since">When WSL started. It cannot have had the disk before.</param>
/// <param name="InUse">Whether Windows says that somebody has the file open.</param>
/// <param name="Silent">Every Linux that did not answer.</param>
public sealed record Held(Holder[] Programs, (string Linux, string Folder)[] Elsewhere, string? Device, DateTimeOffset? Since, bool? InUse, string[] Silent)
{
    public bool IsFree => InUse == false;
}

public sealed partial class Engine
{
    public Home HomeOf(SavedDisk disk) => data.HomeOf(disk);

    /// <summary>
    /// Saves the Linux and the folder that Connect uses from now on, and whether the disk comes back after a restart. It connects nothing.
    /// A disk that is connected somewhere else stays there until it is disconnected.
    /// </summary>
    public Task<Result> Choose(string path, Guid distribution, string folder, bool returns, Action<Progress>? progress = null, CancellationToken cancel = default) => Begin(path, null, () =>
    {
        Rules.CheckLinuxFolder(folder);
        var saved = data.Disk(path) ?? throw new Refusal(Codes.FileMissing, facts: ("path", path));
        return new(Guid.NewGuid(), Kind.Connect, "auto", DateTimeOffset.UtcNow, saved.Image, path, saved.Capacity) { Distribution = distribution, Folder = folder };
    }, async run =>
    {
        var target = await Target(distribution, run.Cancel);
        var saved = data.Disk(path)!;
        data.NameLinux(target);
        if (!saved.Connected)
        {
            data.Save(saved with { DistributionId = distribution, Mount = folder });
            data.SetReturns(saved.Image, returns);
            return new(End.Done) { Disk = data.Disk(path), Folder = folder, Distribution = distribution, Returns = returns };
        }
        bool isThere = saved.DistributionId == distribution && saved.Mount == folder;
        data.SetReturns(saved.Image, returns);
        // Linux may bring the disk back only where it is meant to be. So it learns the wish only for that place.
        data.SetOnce(saved.Image, isThere ? null : new(distribution, folder));
        await Hand(run, saved, isThere && returns && data.Pause.Since is null);
        return new(End.Done) { Disk = data.Disk(path), Folder = folder, Distribution = distribution, Returns = returns };
    }, progress, cancel);

    /// <summary>Tells the Linux that has the disk now whether to bring it back. A Linux that was removed has nothing to forget.</summary>
    private async Task Hand(Run run, SavedDisk saved, bool on)
    {
        if ((await wsl.Distributions(run.Cancel)).FirstOrDefault(item => item.Id == saved.DistributionId && item.Version == 2) is not { } home) return;
        await using var linux = await wsl.Open(home, run.Tell, run.Cancel);
        using var gate = await wsl.Gate(run.Tell, run.Cancel);
        run.Hear(await linux.Auto(saved.Image, on, saved.Path));
        if (on) data.SetReturns(saved.Image, null);  // From now on Linux knows it.
    }

    /// <summary>
    /// The disk is to be somewhere else than now, so it leaves its present place first. A program that uses it keeps it there, and then nothing changes.
    /// True when it left a place. From then on it is the work of this app that the file is with WSL.
    /// </summary>
    private async Task<bool> Loosen(Run run, Distribution[] all, ILinux target)
    {
        var work = run.Work;
        var saved = data.Disk(work.Path);
        bool isLoose = false;
        await NotCutOff(target, work.Path, work.Image);
        foreach (var system in all.Where(item => item.Version == 2 && (item.Running == true || item.Id == target.Target.Id || saved is { Connected: true } && item.Id == saved.DistributionId)))
        {
            ILinux linux;
            try { linux = system.Id == target.Target.Id ? target : await wsl.Open(system, run.Tell, run.Cancel); }
            catch (Refusal refusal) when (refusal.Code is Codes.Python or Codes.Start && system.Id != saved?.DistributionId) { continue; }
            try
            {
                var before = await Standing(linux, work.Image);
                // Here Linux keeps no wish that belongs to another place.
                if (before.Auto && (run.Work.Once == true || data.Pause.Since is not null)) data.SetReturns(work.Image, true);
                else if (before.Auto && run.Work.Auto is null) run.Work = run.Work with { Auto = true };
                if (linux == target && (before.Folder ?? before.Rule ?? work.Folder) == work.Folder) continue;
                if (before is { Folder: null, Rule: null, Auto: false }) continue;
                if (!isLoose)
                    foreach (var name in await target.Names([work.Folder!]))
                        if (name.Folder == work.Folder && name.Image != work.Image) Free(name);
                run.Tell("flush");
                Hear(run, await linux.Flush(work.Image, run.Tell, run.Cancel));
                run.Cancel.ThrowIfCancellationRequested();
                if (run.Work.From is null) Step(run, "attach", old => old with { From = new(system.Id, before.Folder ?? before.Rule ?? "", before.Auto, data.Once(work.Image) is not null) });
                run.Tell("disconnect");
                var answer = await linux.Disconnect(work.Image, work.Capacity);
                isLoose = true;
                Hear(run, answer);
                if (answer.Auto) await linux.Auto(work.Image, false, work.Path);
                Remember(run.Work, files.Read(work.Path), false);
            }
            finally { if (linux != target) await linux.DisposeAsync(); }
        }
        return isLoose;
    }

    /// <summary>
    /// Keeps a disk that something else connected and that is not in the list yet. It comes into the list and stays connected.
    /// In another folder than now it leaves the present one for a moment, and only when no program uses it.
    /// </summary>
    /// <param name="image">What Linux showed. The file must be this disk.</param>
    public async Task<Result> Keep(string path, Guid image, Guid distribution, string folder, bool returns, Action<Progress>? progress = null, CancellationToken cancel = default)
    {
        bool isNew = false;
        try
        {
            Rules.CheckLinuxFolder(folder);
            await Away(() => { var file = Usable(path); Refusal.Unless(file.Image == image, Codes.Changed, facts: ("path", path)); isNew = data.Disk(path) is null; Add(path); return Task.FromResult(0); });
        }
        catch (Exception error) { return Result.Of(error, false); }
        var result = await Connect(path, distribution, folder, returns, progress, cancel, isMoved: true);
        // Nothing was changed, so the disk is not in the list either.
        if (!result.Ok && isNew && result.Unfinished is null && data.Disk(path) is { Connected: false })
        {
            try { data.Forget(path); }
            catch (Exception) { }  // It is in the list then, and that harms nothing.
        }
        return result;
    }

    // After a restart

    public Pause Paused => data.Pause;

    /// <summary>
    /// After a restart nothing comes back by itself until <see cref="GoOn"/>. What is connected now stays, and so do the wishes of the person. They wait here meanwhile.
    /// It can be repeated, for example after a stop or when a Linux did not answer.
    /// </summary>
    public Task<Result> PauseAll(Action<Progress>? progress = null, CancellationToken cancel = default) => Everywhere(async run =>
    {
        // From here on every new connection leaves its wish here. So nothing is added behind this.
        data.SetPause(new(data.Pause.Since ?? DateTimeOffset.UtcNow, []));
        List<string> silent = [];
        foreach (var home in await Homes(run.Cancel))
        {
            try
            {
                await using var linux = await wsl.Open(home, run.Tell, run.Cancel);
                using var gate = await wsl.Gate(run.Tell, run.Cancel);
                foreach (var disk in (await linux.Look([.. data.Disks.Select(disk => disk.Image)])).Disks.Where(disk => disk.Auto))
                {
                    if (data.Disks.FirstOrDefault(saved => saved.Image == disk.Image) is not { } saved) continue;  // Another list has this disk, and its wish.
                    data.SetReturns(disk.Image, true);
                    await linux.Auto(disk.Image, false, saved.Path);
                }
            }
            catch (Refusal refusal) { silent.Add(home.Name); run.Notes.Add($"{home.Name}: {refusal.Code}. {refusal.Detail}"); }
        }
        data.SetPause(data.Pause with { Silent = [.. silent] });
        return new(End.Done);
    }, progress, cancel);

    /// <summary>Everything comes back again that did before the pause. A Linux that does not answer leaves the pause as it is.</summary>
    public Task<Result> GoOn(Action<Progress>? progress = null, CancellationToken cancel = default) => Everywhere(async run =>
    {
        foreach (var home in await Homes(run.Cancel))
        {
            var here = data.Disks.Where(disk => disk.Connected && disk.DistributionId == home.Id && data.Returns(disk.Image) == true && data.Once(disk.Image) is null).ToArray();
            if (here.Length == 0) continue;
            await using var linux = await wsl.Open(home, run.Tell, run.Cancel);
            using var gate = await wsl.Gate(run.Tell, run.Cancel);
            var known = (await linux.Look([.. here.Select(disk => disk.Image)])).Disks;
            foreach (var disk in here.Where(disk => known.Any(seen => seen.Image == disk.Image && (seen.Rule ?? seen.Folder) is not null))) await linux.Auto(disk.Image, true, disk.Path);
        }
        // Only when every Linux knows its wishes again. Until then they are here too, so this can be repeated.
        var linuxKnows = data.Disks.Where(disk => disk.Connected && data.Once(disk.Image) is null).Select(disk => disk.Image).ToArray();
        data.SetPause(new());
        foreach (var image in linuxKnows) data.SetReturns(image, null);
        return new(End.Done);
    }, progress, cancel);

    /// <summary>Every Linux where a disk of the list is, was or shall be.</summary>
    private async Task<Distribution[]> Homes(CancellationToken cancel)
    {
        var wanted = data.Disks.SelectMany(disk => new[] { disk.DistributionId, data.HomeOf(disk).Distribution }).ToHashSet();
        return [.. (await wsl.Distributions(cancel)).Where(item => item.Version == 2 && (item.Running == true || wanted.Contains(item.Id)))];
    }

    /// <summary>One operation for the whole list. It has all disks for itself, so it meets no half-made connection.</summary>
    private Task<Result> Everywhere(Func<Run, Task<Result>> operation, Action<Progress>? progress, CancellationToken cancel) => Away(async () =>
    {
        try
        {
            var paths = data.Disks.Select(disk => disk.Path).ToArray();
            using var held = data.Hold(paths) ?? throw new Refusal(Codes.Working, facts: ("path", paths.FirstOrDefault(data.IsHeld)));
            var run = new Run(new(Guid.NewGuid(), Kind.Connect, "auto", DateTimeOffset.UtcNow, Guid.Empty, "", 0), progress ?? (_ => { }), cancel);
            return await operation(run) with { Notes = [.. run.Notes] };
        }
        catch (Exception error) { return Result.Of(error, cancel.IsCancellationRequested); }
    });

    /// <summary>Connects every disk now that comes back after a restart and is not connected. Each one gets an answer of its own.</summary>
    public async Task<Returned> BringBack(Action<Progress>? progress = null, CancellationToken cancel = default)
    {
        List<(SavedDisk, Result)> ends = [];
        // A Linux that sleeps since the restart brings its disks back when it starts, and only it knows which ones these are.
        var sleeping = data.Disks.Where(disk => disk.Connected).Select(disk => disk.DistributionId).ToHashSet();
        foreach (var home in (await wsl.Distributions(cancel)).Where(item => item is { Version: 2, Running: not true } && sleeping.Contains(item.Id)))
        {
            try { await using var linux = await wsl.Open(home, progress ?? (_ => { }), cancel); }
            catch (Refusal) { }  // Its disks say so themselves below.
        }
        foreach (var view in (await Look(cancel)).Disks.Where(view => view is { Returns: true, Linux: not { IsConnected: true } }))
        {
            if (cancel.IsCancellationRequested) break;
            ends.Add((view.Disk, await ConnectAtHome(view, progress, cancel)));
        }
        return new([.. ends]);
    }

    private Task<Result> ConnectAtHome(DiskView view, Action<Progress>? progress = null, CancellationToken cancel = default) => view.Home.IsMade
        ? Connect(view.Disk.Path, view.Home.Distribution!.Value, view.Home.Folder!, progress: progress, cancel: cancel, isMoved: true) : Task.FromResult(new Result(End.Refused, Codes.NoChoice));

    /// <summary>Connects these disks at their saved places, one after another, and starts their Linux for it. One that fails does not stop the next. One that is connected already counts as done and nothing happens to it.</summary>
    public async Task<Returned> ConnectThese(Func<SavedDisk, bool> chosen)
    {
        List<(SavedDisk, Result)> ends = [];
        foreach (var disk in data.Disks.Where(chosen))
        {
            // A disk before it can have started the Linux that brings this one back. So each is looked at right before its turn.
            if ((await Look()).Disks.FirstOrDefault(view => Rules.Paths.Equals(view.Disk.Path, disk.Path)) is not { } now) continue;
            ends.Add((now.Disk, now.Linux is { IsConnected: true } there ? new(End.Done) { Disk = now.Disk, Folder = there.Folder, Distribution = now.Distribution?.Id } : await ConnectAtHome(now)));
        }
        return new([.. ends]);
    }

    /// <summary>Whether it is connected when somebody opens the app.</summary>
    public void SetOpens(string path, bool on)
    {
        using var held = data.Hold(path) ?? throw new Refusal(Codes.Working, facts: ("path", path));
        var saved = data.Disk(path) ?? throw new Refusal(Codes.FileMissing, facts: ("path", path));
        data.Save(saved with { Opens = on });
    }

    /// <summary>Starts one Linux because the person asked for it. It brings its disks back then, and the next look says which.</summary>
    public Task<Result> Start(Guid distribution, Action<Progress>? progress = null, CancellationToken cancel = default) => Away(async () =>
    {
        try
        {
            await using var linux = await wsl.Open(await Target(distribution, cancel), progress ?? (_ => { }), cancel);
            return new Result(End.Done) { Distribution = distribution };
        }
        catch (Exception error) { return Result.Of(error, cancel.IsCancellationRequested); }
    });

    /// <summary>The folder for the backups of this one disk. Null follows the folder for all of them.</summary>
    public void SetBackupFolder(string path, string? folder)
    {
        using var held = data.Hold(path) ?? throw new Refusal(Codes.Working, facts: ("path", path));
        var saved = data.Disk(path) ?? throw new Refusal(Codes.FileMissing, facts: ("path", path));
        data.Save(saved with { BackupFolder = folder });
    }

    /// <summary>The disks that belong together share a name. Null takes this one out of its group.</summary>
    public void SetGroup(string path, string? name)
    {
        using var held = data.Hold(path) ?? throw new Refusal(Codes.Working, facts: ("path", path));
        var saved = data.Disk(path) ?? throw new Refusal(Codes.FileMissing, facts: ("path", path));
        data.Save(saved with { Group = string.IsNullOrWhiteSpace(name) ? null : name.Trim() });
    }

    /// <summary>Whether WSL keeps running while nothing uses it. Null when nobody can say it.</summary>
    public bool? KeepsRunning => wsl.KeepsRunning;
    /// <summary>There is one such setting for the whole PC. It counts from the next start of WSL.</summary>
    public Task<Result> SetKeepsRunning(bool on) => Away(() =>
    {
        try { wsl.SetKeepsRunning(on); return Task.FromResult(new Result(End.Done)); }
        catch (Exception error) { return Task.FromResult(Result.Of(error, false)); }
    });

    /// <summary>Installs what this PC lacks for its first disk. Afterwards a look says how far it came.</summary>
    public Task<Result> GetWsl() => Away(async () =>
    {
        try { return await wsl.Get() ? new Result(End.Done) : new(End.Refused, Codes.NoWslCame); }
        catch (Exception error) { return Result.Of(error, false); }
    });

    /// <summary>What WSL may take of this PC. Null when the file cannot be read.</summary>
    public Limits? Limits => wsl.Limits;
    public string SettingsFile => wsl.SettingsFile;
    /// <summary>Only what the person changed is written, and never over what another program wrote since.</summary>
    public Task<Result> SetLimits(Limits seen, Limits wanted) => Away(() =>
    {
        try { wsl.SetLimits(seen, wanted); return Task.FromResult(new Result(End.Done)); }
        catch (Exception error) { return Task.FromResult(Result.Of(error, false)); }
    });

    // A disk that is not free

    /// <summary>Looks who still has a disk. It starts no Linux and changes nothing.</summary>
    public Task<Held> Why(string path, CancellationToken cancel = default) => Away(async () =>
    {
        var saved = data.Disk(path) ?? throw new Refusal(Codes.FileMissing, facts: ("path", path));
        List<Holder> programs = [];
        List<(string, string)> places = [];
        List<string> silent = [];
        string? device = null;
        DateTimeOffset? since = null;
        foreach (var system in (await wsl.Distributions(cancel)).Where(item => item is { Version: 2, Running: true }))
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            limit.CancelAfter(Patience);
            try
            {
                await using var linux = await wsl.Open(system, _ => { }, limit.Token).WaitAsync(limit.Token);
                var state = await linux.Look([saved.Image]).WaitAsync(limit.Token);
                since ??= state.Started;
                if (state.Disks.FirstOrDefault(disk => disk.Image == saved.Image) is not { IsAttached: true } seen) continue;
                device ??= seen.Name?.Split('/')[^1];
                if (seen is { IsConnected: true, Folder: { } folder }) places.Add((system.Name, folder));
                programs.AddRange(await linux.Holders(saved.Image).WaitAsync(limit.Token));
            }
            catch (Refusal) { silent.Add(system.Name); }
            catch (OperationCanceledException) when (!cancel.IsCancellationRequested) { silent.Add(system.Name); }
        }
        return new Held([.. programs], [.. places], device, since, files.Read(path).InUse, [.. silent]);
    });
}
