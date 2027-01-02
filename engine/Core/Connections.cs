namespace WslDisks;

public sealed partial class Engine
{
    /// <summary>Puts a file into the list without connecting it.</summary>
    /// <param name="found">What Search found out about the disk. Its name, its folder and the Linux that has it now come into the list too.</param>
    public SavedDisk Add(string path, FoundDisk? found = null)
    {
        Rules.CheckFile(path);
        var file = Usable(path);
        Refusal.Unless(!file.IsProtected, Codes.Protected, facts: ("path", path));
        Refusal.Unless(file.Volume is null or { Type: "ext4" }, Codes.NotExt4, facts: ("type", file.Volume?.Type));
        if (data.Disk(path) is { } old && old.Image == file.Image && old.FileId == file.FileId) return old;
        if (Follow(file) is { } moved) return moved;
        Guid? uuid = file.Volume?.Uuid ?? (Guid.TryParse(found?.Linux?.Uuid, out var said) ? said : null);
        var saved = new SavedDisk(path, file.FileId!, file.Image!.Value, file.Capacity, null, uuid, found?.Distribution, found?.Folder, found?.Title, Connected: found?.Linux?.Rule is not null);
        data.Save(saved);
        return saved;
    }

    /// <summary>
    /// For a file that this account may not read, for example one of the account before a reinstall of Windows. Windows asks the person, and only this one file changes.
    /// What the file is, can be seen only afterwards. So nothing else is done with it here.
    /// </summary>
    public Task<Result> Allow(string path, Action<Progress>? progress = null, CancellationToken cancel = default) => Begin(path, null, () =>
    {
        Rules.CheckFile(path);
        return new(Guid.NewGuid(), Kind.Allow, "permit", DateTimeOffset.UtcNow, Guid.Empty, path, 0);
    }, async run =>
    {
        NotSystem(await wsl.Distributions(run.Cancel), path);
        var file = files.Read(path);
        if (file.Fault == Codes.Access)
        {
            run.Tell("permit");
            Refusal.Unless(await files.Permit(file), Codes.Refused, facts: ("path", path));
        }
        Usable(path);  // Now it says what is wrong with the file, if anything is.
        return new(End.Done) { Disk = data.Disk(path) };
    }, progress, cancel);

    /// <summary>The name of a disk in the list and in the descriptions of its next backups. Its file and its folder in Linux keep theirs.</summary>
    public SavedDisk Rename(string path, string title)
    {
        title = Rules.CheckTitle(title);
        Refusal.Unless(data.Disk(path) is not null, Codes.FileMissing, facts: ("path", path));
        data.Change(path, disk => disk with { Title = title });
        return data.Disk(path)!;
    }

    /// <summary>Takes a disk out of the list. The file stays. A connected one is disconnected first, because its folder name is still reserved in Linux.</summary>
    public void Forget(string path)
    {
        Refusal.Unless(data.Disk(path) is not { Connected: true }, Codes.Busy, facts: ("path", path));
        using var held = data.Hold(path) ?? throw new Refusal(Codes.Working, facts: ("path", path));
        Refusal.Unless(data.WorkAt(path) is null, Codes.Unfinished, facts: ("path", path));
        if (data.Disk(path) is { } gone)
        {
            data.SetReturns(gone.Image, null);
            data.SetOnce(gone.Image, null);
        }
        data.Forget(path);
    }

    /// <param name="auto">Whether it comes back after a restart. Null keeps what was said about this disk before.</param>
    /// <param name="isOnce">Only until it is disconnected or WSL restarts. The saved choice stays as it is, with its wish.</param>
    /// <param name="isMoved">When it is connected somewhere else, it leaves that place first. Otherwise that is a refusal.</param>
    /// <param name="isAgain">Its drive was away. Linux lets go of what is left of it first, and WSL goes on. Otherwise that is a refusal.</param>
    public Task<Result> Connect(string path, Guid distribution, string folder, bool? auto = null, Action<Progress>? progress = null, CancellationToken cancel = default, bool isOnce = false, bool isMoved = false, bool isAgain = false) => Begin(path, null, () =>
    {
        Rules.CheckFile(path);
        Rules.CheckLinuxFolder(folder);
        var file = Usable(path);
        Refusal.Unless(!file.IsProtected, Codes.Protected, facts: ("path", path));
        var saved = data.Disk(path) ?? Follow(file);
        Refusal.Unless(saved is null || saved.Image == file.Image && saved.FileId == file.FileId, Codes.Changed, facts: ("path", path));
        // The rule that brings a disk back stays in its distribution until it is disconnected there.
        Refusal.Unless(isMoved || saved is not { Connected: true } || saved.DistributionId == distribution, Codes.Elsewhere, facts: ("distribution", saved?.DistributionId));
        return new(Guid.NewGuid(), Kind.Connect, "check", DateTimeOffset.UtcNow, file.Image!.Value, path, file.Capacity)
        {
            FileId = file.FileId, Uuid = file.Volume?.Uuid ?? saved?.Uuid, Distribution = distribution, Folder = folder, Auto = auto ?? data.Returns(file.Image.Value), Connect = true,
            Once = isOnce, Saved = saved is null ? null : data.HomeOf(saved), IsMoved = isMoved, IsAgain = isAgain
        };
    }, Connect, progress, cancel);

    private async Task<Result> Connect(Run run)
    {
        var work = run.Work;
        var file = Expect(work.Path, work.Image, work.FileId);
        Refusal.Unless(file.Volume is null or { Type: "ext4" }, Codes.NotExt4, facts: ("type", file.Volume?.Type));
        NoTwin(file);
        run.Tell("linux");
        var all = await wsl.Distributions(run.Cancel);
        NotSystem(all, work.Path);
        var target = await Target(work.Distribution!.Value, run.Cancel);
        await using var linux = await wsl.Open(target, run.Tell, run.Cancel);
        run.Cancel.ThrowIfCancellationRequested();
        using (await wsl.Gate(run.Tell, run.Cancel))
        {
            Step(run, "attach", old => old with { DistributionName = target.Name });
            bool ours = false;
            try
            {
                if (work.IsAgain && files.Read(work.Path).InUse != true && await linux.Reach(work.Image) == LinuxDisk.CutOff)
                {
                    run.Tell("letGo");
                    await linux.LetGo(work.Image);
                }
                if (work.IsMoved) ours = await Loosen(run, all, linux);
                ours |= await Attach(run, linux, file);
                return await Mount(run, linux, file);
            }
            catch (Refusal refusal) when (!refusal.IsUncertain && refusal.Code != Codes.List)
            {
                // Linux put everything back by itself. Only an uncertain end stays in the record.
                if (ours) await Release(run, linux, work.Path, work.Image);
                if (files.Read(work.Path).InUse != true || !ours) data.Finish(work.Id);
                throw;
            }
        }
    }

    /// <param name="stay">True leaves nothing in Linux that brings the disk back. The wish is kept here and counts again with the next connection.</param>
    public Task<Result> Disconnect(string path, bool stay = false, Action<Progress>? progress = null, CancellationToken cancel = default) => Begin(path, null, () =>
    {
        var saved = data.Disk(path) ?? throw new Refusal(Codes.FileMissing, facts: ("path", path));
        return new(Guid.NewGuid(), Kind.Disconnect, "check", DateTimeOffset.UtcNow, saved.Image, path, saved.Capacity)
        {
            FileId = saved.FileId, Uuid = saved.Uuid, Distribution = saved.DistributionId, Folder = saved.Mount, Auto = stay ? false : null
        };
    }, Disconnect, progress, cancel);

    private async Task<Result> Disconnect(Run run)
    {
        // Only the name was left, and the person has connected the disk again since then.
        var result = run.Work.IsDone && data.Disk(run.Work.Path) is { Connected: true } again ? await FreeOldName(run, again) : await Leave(run);
        // It was backed up first and leaves the list too. A name that waits needs no entry there.
        if (run.Work.Next == Next.Forget)
        {
            data.SetReturns(run.Work.Image, null);
            data.SetOnce(run.Work.Image, null);
            data.Forget(run.Work.Path);
        }
        if (!run.NameWaits) data.Finish(run.Work.Id);
        return result;
    }

    /// <summary>Frees the name in the Linux where the disk was before. Where it is now, nothing is touched.</summary>
    private async Task<Result> FreeOldName(Run run, SavedDisk now)
    {
        var target = (await wsl.Distributions(run.Cancel)).FirstOrDefault(item => item.Id == run.Work.Distribution);
        if (target is not null && target.Id != now.DistributionId)
        {
            await using var linux = await wsl.Open(target, run.Tell, run.Cancel);
            using var gate = await wsl.Gate(run.Tell, run.Cancel);
            run.Hear(await linux.Disconnect(run.Work.Image, now.Capacity));
        }
        return new(End.Done) { Disk = now, Distribution = target?.Id };
    }

    /// <summary>Takes the disk out of Linux, gives the file back to Windows and frees the folder name.</summary>
    private async Task<Result> Leave(Run run)
    {
        var work = run.Work;
        var file = files.Read(work.Path);
        // The names must be freed also when the file is gone. Another file at this place is not touched.
        bool gone = file.Fault is Codes.FileMissing or Codes.DriveMissing;
        if (!gone) file = Expect(work.Path, work.Image, work.FileId);
        run.Tell("linux");
        var all = await wsl.Distributions(run.Cancel);
        var target = all.FirstOrDefault(item => item.Id == work.Distribution);
        bool isSure = true;
        if (file.InUse == true && target is not { Running: true })
        {
            (var holder, _, isSure) = await Holder(run, all);
            target = holder ?? target;
        }
        ILinux? opened = null;
        try
        {
            if (target is not null) opened = await wsl.Open(target, run.Tell, run.Cancel);
        }
        catch (Refusal refusal) when (file.InUse != true && refusal.Code is Codes.Start or Codes.Python || refusal.Code == Codes.Start && target is { Running: false } && isSure)
        {
            // Nobody uses the disk, only the name in Linux is not free. It waits until Linux starts again.
            if (file.InUse == true) await Free(run);
            Step(run, "names", old => old with { DistributionName = target!.Name });
            run.NameWaits = true;
            Remember(work, file, false);
            run.Names.Add(new(work.Folder ?? "", "unknown", Sure: true, By: "tool", Why: refusal.Code, Message: refusal.Detail));
            return new(End.Done) { Disk = data.Disk(work.Path), Folder = work.Folder, Distribution = target!.Id };
        }
        if (opened is null)
        {
            // This distribution was removed, and its folder with it. WSL may still have the disk, but no other Linux uses it.
            Refusal.Unless(file.InUse != true || isSure, Codes.NoLinux);
            if (file.InUse == true) await Free(run);
            Remember(work, file, false);
            return new(End.Done) { Disk = data.Disk(work.Path) };
        }
        await using var linux = opened;
        return await Leave(run, linux, all);
    }

    /// <summary>WSL still has the disk, but no Linux that runs uses it.</summary>
    private async Task Free(Run run)
    {
        using var gate = await wsl.Gate(run.Tell, run.Cancel);
        Step(run, "detach");
        await Detach(run, null, run.Work.Path, run.Work.Image);
    }

    private async Task<Result> Leave(Run run, ILinux linux, Distribution[] all)
    {
        var work = run.Work;
        run.Cancel.ThrowIfCancellationRequested();
        // A new disconnection has no record yet. One that stopped before keeps its own, and the restart of WSL finishes it.
        await NotCutOff(linux, work.Path, work.Image);
        run.Tell("flush");
        Hear(run, await linux.Flush(work.Image, run.Tell, run.Cancel));
        run.Cancel.ThrowIfCancellationRequested();
        using (await wsl.Gate(run.Tell, run.Cancel))
        {
            // Where the disk really is counts, because a script may have connected it somewhere else than the list says.
            var before = await Standing(linux, work.Image);
            // Before the first change, because afterwards Linux does not know it any more. It forgets the rule first, so a second attempt sees the wish still there or nothing at all.
            // A disk that is here only once, or while everything is paused, has its wish here already.
            if (work is { Kind: Kind.Disconnect, Auto: false } && (before.Rule is not null || before.Auto) && data.Once(work.Image) is null && data.Pause.Since is null) data.SetReturns(work.Image, before.Auto);
            work = Step(run, "disconnect", old => old with { Distribution = linux.Target.Id, DistributionName = linux.Target.Name, Folder = before.Folder ?? old.Folder });
            run.Tell("disconnect");
            Answer answer;
            try { answer = await linux.Disconnect(work.Image, work.Capacity); }
            catch (Refusal refusal) when (!refusal.IsUncertain && (run.IsNew || work.Kind == Kind.Disconnect))
            {
                // A program uses the disk, for example. When Linux still has everything as before, nothing was done and nothing is left to go on with.
                if (await Unchanged(linux, work.Image, before)) data.Finish(work.Id);
                throw;
            }
            Hear(run, answer);
            foreach (int line in answer.Lines ?? []) run.Notes.Add($"/etc/fstab:{line}");
            bool returns = answer.Auto;
            if (returns && (work.Kind is Kind.Move or Kind.MoveAll || work.IsResize))
            {
                // A real start of WSL must not bring the old file back while the new one is made. Mount turns it on again.
                Step(run, "auto", old => old with { Auto = true });
                returns = (await linux.Auto(work.Image, false, work.Path)).Auto;
            }
            else if (returns && work.Auto == false) returns = (await linux.Auto(work.Image, false, work.Path)).Auto;
            if (returns) await Mark(run, linux);
            if (answer.State == "shared" || answer is { State: "attached", Folder: null }) await LeaveOthers(run, all, linux);
            var file = files.Read(work.Path);
            // The names must be freed also when the file is gone.
            bool gone = file.Fault is Codes.FileMissing or Codes.DriveMissing;
            if (answer.State != "detached" || file.InUse == true)
            {
                Step(run, "detach");
                await Detach(run, linux, work.Path, work.Image);
            }
            Remember(work, gone ? file : Expect(work.Path, work.Image, work.FileId), false);
            return new(End.Done) { Disk = data.Disk(work.Path), Folder = answer.Folder ?? work.Folder, Distribution = linux.Target.Id, Returns = returns };
        }
    }

    /// <summary>What a disconnect changes in Linux.</summary>
    private static async Task<(string? State, string? Folder, string? Rule, bool Auto)> Standing(ILinux linux, Guid image) =>
        (await linux.Look([image])).Disks.FirstOrDefault(disk => disk.Image == image) is { } disk ? (disk.State, disk.Folder, disk.Rule, disk.Auto) : default;

    /// <summary>False also when Linux does not answer any more. Then the record stays.</summary>
    private static async Task<bool> Unchanged(ILinux linux, Guid image, (string?, string?, string?, bool) before)
    {
        try { return await Standing(linux, image) == before; }
        catch (Exception error) when (error is Refusal or IOException or OperationCanceledException) { return false; }
    }

    /// <summary>The running distribution that has the disk, for one that was connected without this engine. IsSure is false when one of them gave no answer.</summary>
    private async Task<(Distribution? Found, string? Folder, bool IsSure)> Holder(Run run, Distribution[] all)
    {
        bool isSure = true;
        foreach (var system in all.Where(item => item is { Version: 2, Running: true }))
        {
            try
            {
                await using var linux = await wsl.Open(system, run.Tell, run.Cancel);
                if ((await linux.Look([run.Work.Image])).Disks.FirstOrDefault(disk => disk.Image == run.Work.Image && disk.IsConnected) is { } disk) return (system, disk.Folder, true);
            }
            catch (Refusal refusal) when (refusal.Code is Codes.Python or Codes.Start) { isSure = false; }
        }
        return (null, null, isSure);
    }

    private static void Hear(Run run, Answer answer)
    {
        run.Lost |= answer.Notes is { Length: > 0 };
        run.Hear(answer);
    }

    private void Remember(Work work, DiskFile file, bool connected)
    {
        if (data.Disk(work.Path) is not { } saved) return;
        // It was there only once. From now on its place is again the one that the person saved.
        var back = !connected && work.Kind is Kind.Disconnect or Kind.Connect ? data.Once(work.Image) : null;
        if (back is not null) saved = saved with { DistributionId = back.Distribution, Mount = back.Folder };
        data.Save(saved with { Connected = connected, Uuid = saved.Uuid ?? file.Volume?.Uuid });
        if (back is not null) data.SetOnce(work.Image, null);
    }

    /// <summary>A script, or this app in another place, may have connected the disk in a second distribution.</summary>
    private async Task LeaveOthers(Run run, Distribution[] all, ILinux first)
    {
        foreach (var system in all.Where(item => item is { Version: 2, Running: true } && item.Id != first.Target.Id))
        {
            try
            {
                await using var other = await wsl.Open(system, run.Tell, run.Cancel);
                if ((await other.Look([run.Work.Image])).Disks.Any(disk => disk.Image == run.Work.Image && (disk.IsConnected || disk.Rule is not null)))
                    Hear(run, await other.Disconnect(run.Work.Image, run.Work.Capacity));
            }
            catch (Refusal refusal) when (refusal.Code is Codes.Python or Codes.Start) { }
        }
    }

    /// <summary>
    /// After a stop Linux cannot tell an idle WSL from one that really started again, and only a real start may bring back a disk that was disconnected on purpose.
    /// WSL attaches this small disk again after idle, but not after a real start.
    /// </summary>
    private async Task Mark(Run run, ILinux linux)
    {
        try
        {
            string path = files.Marker(linux.Target.Id);
            if (files.Read(path).Fault == Codes.FileMissing) files.Create(path, Guid.NewGuid(), 4 * Rules.MiB);
            var marker = Usable(path);
            await Attach(run, linux, marker);
            await linux.Witness(marker.Image!.Value);
        }
        catch (Refusal) { }  // Then the disk comes back already when WSL wakes up. Nothing is damaged by that.
    }

    /// <summary>
    /// Gives the default account of the Linux where the disk is connected the right to use every file on it, or takes that back. Files keep their owner.
    /// It needs no record: each file is complete in itself, and the same wish goes on where a stop left it.
    /// </summary>
    public Task<Result> Share(string path, bool on, Action<Progress>? progress = null, CancellationToken cancel = default) => Begin(path, null, () =>
    {
        var saved = data.Disk(path) ?? throw new Refusal(Codes.FileMissing, facts: ("path", path));
        return new(Guid.NewGuid(), Kind.Allow, "linux", DateTimeOffset.UtcNow, saved.Image, path, saved.Capacity) { FileId = saved.FileId, Uuid = saved.Uuid, Distribution = saved.DistributionId, Folder = saved.Mount };
    }, async run =>
    {
        run.Tell("linux");
        await using var linux = await wsl.Open(await Target(run.Work.Distribution ?? Guid.Empty, run.Cancel), run.Tell, run.Cancel);
        var now = (await linux.Look([run.Work.Image])).Disks.FirstOrDefault(disk => disk.Image == run.Work.Image);
        Refusal.Unless(now?.IsConnected == true, "missing", facts: ("path", path));
        var shared = await linux.Share(new(run.Work.Image, run.Work.Capacity, run.Work.Uuid), on, run.Tell, run.Cancel);
        return new(End.Done) { Disk = data.Disk(path), Distribution = linux.Target.Id, Folder = now!.Folder, Shared = shared };
    }, progress, cancel);

    public Task<Result> SetAuto(string path, bool on, Action<Progress>? progress = null, CancellationToken cancel = default) => Begin(path, null, () =>
    {
        var saved = data.Disk(path) ?? throw new Refusal(Codes.FileMissing, facts: ("path", path));
        return new(Guid.NewGuid(), Kind.Connect, "auto", DateTimeOffset.UtcNow, saved.Image, path, saved.Capacity) { FileId = saved.FileId, Uuid = saved.Uuid, Distribution = saved.DistributionId, Folder = saved.Mount };
    }, async run =>
    {
        // Where the disk is now counts only once, or everything is paused. So Linux hears nothing of the wish.
        if (data.Disk(path) is { Connected: true } && (data.Once(run.Work.Image) is not null || data.Pause.Since is not null))
        {
            data.SetReturns(run.Work.Image, on);
            return new(End.Done) { Disk = data.Disk(path), Folder = run.Work.Folder, Returns = on };
        }
        if (data.Disk(path) is { Connected: false })
        {
            // Something else may have mounted it. Linux forgets such a disk at the next pause of WSL, so a wish alone would promise too much. The app takes it over in the folder where it is.
            if (on && files.Read(path).InUse == true && await Holder(run, await wsl.Distributions(run.Cancel)) is { Found: { } holder, Folder: { } folder })
            {
                Rules.CheckLinuxFolder(folder);
                run.Work = run.Work with { Step = "check", Distribution = holder.Id, Folder = folder, Auto = true, Connect = true, Once = false };
                return await Connect(run);
            }
            data.SetReturns(run.Work.Image, on);
            // A Linux that never had it, or is not there any more, has nothing to forget.
            bool isKnown = !on && (await wsl.Distributions(run.Cancel)).Any(item => item.Id == run.Work.Distribution && item.Version == 2);
            if (!isKnown) return new(End.Done) { Disk = data.Disk(path), Folder = run.Work.Folder, Returns = on };
        }
        await using var linux = await wsl.Open(await Target(run.Work.Distribution ?? Guid.Empty, run.Cancel), run.Tell, run.Cancel);
        using var gate = await wsl.Gate(run.Tell, run.Cancel);
        var answer = await linux.Auto(run.Work.Image, on, path);  // One small change that Linux replaces as a whole. It needs no record.
        run.Hear(answer);
        return new(End.Done) { Disk = data.Disk(path), Distribution = linux.Target.Id, Folder = run.Work.Folder, Returns = answer.Auto };
    }, progress, cancel);

    // Names in Linux

    /// <summary>Every name that a disk uses or left, also those that the person leaves on purpose. It only reads. folders are the ones that the person added.</summary>
    public Task<FolderName[]> Names(Guid distribution, IReadOnlyCollection<string>? folders = null, CancellationToken cancel = default) => Away<FolderName[]>(async () =>
    {
        await using var linux = await wsl.Open(await Target(distribution, cancel), _ => { }, cancel);
        var kept = data.KeptNames(distribution);
        return [.. (await linux.Names(folders ?? [])).Select(name => name with { IsKept = kept.Contains(name.Folder) && name.State is not ("used" or "line") })];
    });

    /// <summary>Frees the names that the person chose. Every one gets an answer, and Linux checks each again before it removes the empty folder.</summary>
    public Task<FolderName[]> FreeNames(Guid distribution, IReadOnlyCollection<string> folders, CancellationToken cancel = default) => Away(async () =>
    {
        await using var linux = await wsl.Open(await Target(distribution, cancel), _ => { }, cancel);
        using var gate = await wsl.Gate(_ => { }, cancel);
        var answers = new List<FolderName>();
        foreach (var folder in folders.Distinct())
        {
            try
            {
                cancel.ThrowIfCancellationRequested();
                answers.Add(await linux.FreeName(folder));
            }
            catch (Refusal refusal) { answers.Add(new(folder, "unknown", Why: refusal.Code, Message: refusal.Detail)); }
            catch (OperationCanceledException) { answers.Add(new(folder, "unknown", Why: Codes.Cancelled)); }
        }
        return answers.ToArray();
    });

    /// <summary>The person looked at this folder and leaves it, or changed the mind.</summary>
    public void KeepName(Guid distribution, string folder, bool keep = true) => data.KeepName(distribution, folder, keep);
}
