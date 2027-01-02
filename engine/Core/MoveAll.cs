namespace WslDisks;

public sealed partial class Engine
{
    /// <summary>
    /// Moves everything from one disk to another one, as one piece of work. The old disk leaves Linux first, so nothing changes on it meanwhile. Then every file is copied and compared,
    /// and the other disk gets its place. The old disk stays until the person decides, and it does not come back by itself.
    /// </summary>
    /// <param name="folder">A new folder on a disk that has files already. Empty for an empty disk, which takes over the folder in Linux and the name of the old one.</param>
    /// <param name="oldTitle">What the old disk is called from then on.</param>
    /// <param name="look">The old disk stays in use, and the work waits with a complete copy until the person says Switch or EndLook. Only for a disk that takes over the whole place.</param>
    /// <param name="isNew">The other disk was made for this move and holds nothing else. So it goes when the move does.</param>
    public Task<Result> MoveAll(string source, string dest, string folder = "", string? oldTitle = null, bool look = false, bool isNew = false, Action<Progress>? progress = null, CancellationToken cancel = default) => Begin(source, dest, () =>
    {
        var (from, left) = Known(source);
        var (to, right) = Known(dest);
        Refusal.Unless(from.Image != to.Image, Codes.Twin, facts: ("path", dest));
        Refusal.Unless(!look || folder == "", Codes.NotAsked);
        return new(Guid.NewGuid(), Kind.MoveAll, "check", DateTimeOffset.UtcNow, from.Image, source, left.Capacity)
        {
            FileId = left.FileId, Uuid = left.Volume?.Uuid ?? from.Uuid, Distribution = from.DistributionId ?? to.DistributionId, Folder = from.Mount, Connect = from.Connected || left.InUse == true,
            To = dest, NewImage = to.Image, NewId = right.FileId, NewUuid = right.Volume?.Uuid ?? to.Uuid, Place = folder, ToDistribution = to.DistributionId, ToFolder = to.Mount,
            ToConnected = to.Connected || right.InUse == true, Title = oldTitle, ToTitle = to.Title, NewTitle = folder == "" ? from.Title ?? Path.GetFileNameWithoutExtension(Rules.File(source)) : null,
            IsLook = look, IsNewDisk = isNew
        };
    }, MoveAll, progress, cancel);

    private async Task<Result> MoveAll(Run run)
    {
        if (run.Work.IsQuestion) return new(End.Done) { Disk = data.Disk(run.Work.Step == "old" ? run.Work.To! : run.Work.Path), Copied = run.Work.Copy };
        if (run.Work.Asked is not null)
        {
            if (run.Work.Step != "take")
            {
                await LeaveForGood(run);
                run.MustFinish("connect");
            }
            return await Take(run);
        }
        if (run.Work.IsSwitching)
        {
            if (run.Work.Step is not ("close" or "take")) await Renew(run);
        }
        else if (run.Work.Copy is null)
        {
            // Until here nothing of the old disk has changed, so a refusal leaves nothing open.
            if (run.Work.Step is "check" or "attach") await CheckDestination(run);
            if (!run.Work.IsLook)
            {
                if (run.Work.Step is "check" or "attach" or "disconnect" or "auto" or "detach" or "names") await LeaveForGood(run);
                if (run.Work.Step != "files") await Clear(run);
            }
            await CopyAll(run);
        }
        if (run.Work.Step != "take")
        {
            long moment = await Close(run);
            if (run.Work is { IsLook: true, IsSwitching: false })
            {
                Step(run, "look", now => now with { Moment = moment });
                return new(End.Done) { Disk = data.Disk(run.Work.Path), Copied = run.Work.Copy };
            }
            run.MustFinish("connect");  // Now the other disk takes over.
        }
        return await Take(run);
    }

    // The person has looked at the copy

    /// <summary>
    /// The copy takes over. The old disk leaves Linux, what changed on it since the copy is copied too, and everything is compared once more. A copy that somebody has written to is refused, because that would be lost here.
    /// </summary>
    public Task<Result> Switch(Guid id, Action<Progress>? progress = null, CancellationToken cancel = default) => Resume(id, work => work is { Kind: Kind.MoveAll, Step: "look" }, async run =>
    {
        // Since the copy the disks may have been connected somewhere else, or not at all.
        var ((from, left), (to, right)) = (Known(run.Work.Path), Known(run.Work.To!));
        Expect(left.Path, run.Work.Image, run.Work.FileId);
        Expect(right.Path, run.Work.Made, run.Work.NewId);
        run.Work = data.Write(run.Work with
        {
            Step = "check", IsSwitching = true, Auto = null, Distribution = from.DistributionId ?? run.Work.Distribution, Folder = from.Mount ?? run.Work.Folder, Connect = from.Connected || left.InUse == true,
            ToDistribution = to.DistributionId, ToFolder = to.Mount, ToConnected = to.Connected || right.InUse == true
        });
        return await OrBack(run, MoveAll);
    }, progress, cancel);

    /// <summary>The answer when the copy shall not take over. Both disks stay as they are, or the new one is deleted when it was made for this move.</summary>
    public Task<Result> EndLook(Guid id, bool delete, Action<Progress>? progress = null) => Resume(id, work => work is { Kind: Kind.MoveAll, Step: "look" } && (!delete || work.IsNewDisk), async run =>
    {
        if (delete) await DropNew(run);
        data.Finish(id);
        return new(End.Done) { Disk = data.Disk(run.Work.Path) };
    }, progress, default);

    /// <summary>What was written since the copy was made, or since the new disk took over. The old and the new disk each count their own files.</summary>
    public Task<Result> Since(Guid id, CancellationToken cancel = default)
    {
        if (data.Work(id) is not { IsQuestion: true } work) return Task.FromResult(Result.Of(new Refusal(Codes.NotAsked), false));
        // What was written while the copy went on may not be in it.
        long moment = work.Step == "look" ? work.Began.ToUnixTimeSeconds() : work.Moment;
        return Look(work.Step == "look" ? work.Path : Where(work), reader =>
        {
            var written = Walk(reader, new(null, true), cancel).Where(item => item.Entry.Has?.Changed > moment).ToLookup(item => item.Entry.Kind == EntryKind.Folder, item => item.Path);
            return new(End.Done) { Changes = new(written[false].LongCount(), written[true].LongCount(), [.. written[false].Take(500)]) };
        }, async (linux, disk) => new(End.Done) { Changes = await linux.Since(disk, moment, cancel) }, cancel);
    }

    /// <summary>The disk that was made for this move goes with it.</summary>
    private async Task DropNew(Run run)
    {
        var work = run.Work;
        if (files.Read(work.To!) is { Fault: Codes.FileMissing })
        {
            if (data.Disk(work.To!)?.Image == work.Made) data.Forget(work.To!);
            return;
        }
        var file = Expect(work.To!, work.Made, work.NewId);
        if (file.InUse == true || data.Disk(work.To!) is { Connected: true })
        {
            var saved = data.Disk(work.To!);
            await Also(run, new(Guid.NewGuid(), Kind.Disconnect, "check", DateTimeOffset.UtcNow, work.Made, work.To!, file.Capacity) { FileId = work.NewId, Uuid = work.NewUuid, Distribution = saved?.DistributionId, Folder = saved?.Mount, Auto = false }, Disconnect);
            file = Expect(work.To!, work.Made, work.NewId);
        }
        Refusal.Unless(file.InUse == false, Codes.InUse, facts: ("path", work.To));
        files.Delete(file);
        data.Forget(work.To!);
    }

    /// <summary>The old disk leaves, and the copy gets what was written since it was made.</summary>
    private async Task Renew(Run run)
    {
        if (run.Work.Step is "check" or "disconnect" or "auto" or "detach" or "names") await LeaveForGood(run);
        if (run.Work.Step != "files") await Clear(run);
        var work = run.Work;
        var (from, to) = (Expect(work.Path, work.Image, work.FileId), Expect(work.To!, work.Made, work.NewId));
        run.Tell("linux");
        await using var linux = await wsl.Open(await Target(work.Distribution ?? Guid.Empty, run.Cancel), run.Tell, run.Cancel);
        DiskPart source = new(work.Image, from.Capacity, work.Uuid), dest = new(work.Made, to.Capacity, work.NewUuid);
        await Lend(run, linux, from, to);
        long moment = work.Moment;
        if (work.Step != "files")
        {
            var used = await linux.Since(dest, moment, run.Cancel);
            Refusal.Unless(used.Files == 0, Codes.Used, facts: [("path", work.To), ("count", used.Files), ("names", string.Join(", ", used.Names.Take(5)))]);
            // From here on this work writes to the copy itself. So after a stop its own files count as nobody's.
            Step(run, "files", now => now with { Moment = 0 });
        }
        var copied = await linux.Refresh(source, dest, moment, run.Tell, run.Cancel);
        Step(run, "close", now => now with { Copy = copied });
    }

    /// <summary>The old disk is again where it was, and the copy waits for an answer as before.</summary>
    private async Task<Result> UndoSwitch(Run run)
    {
        var work = run.Work;
        long moment = work.Moment;
        if (work.Lent.Length > 0 || work.Step is "files" or "close") moment = await Close(run) is var now && moment == 0 ? now : moment;
        await GiveUpPlace(run);
        return await AskAgain(run, run.Work with { Step = "look", IsSwitching = false, Moment = moment, Lent = [] });
    }

    /// <summary>The empty disk had a folder of its own in Linux and gets it back.</summary>
    private async Task GiveUpPlace(Run run)
    {
        var work = run.Work;
        if (work is not { Takes: true, ToConnected: true, ToFolder: not null, Step: "clear" or "files" or "close" }) return;
        await using var linux = await wsl.Open(await Target(work.ToDistribution ?? Guid.Empty, default), run.Tell, default);
        await Join(run, linux, work.ToFolder, null);
        if (data.Disk(work.To!) is { } saved) data.Save(saved with { Connected = true });
    }

    // Going back to the old one

    /// <summary>
    /// The old disk, or the old disk file, gets its place back, and the newer one steps aside. Nothing is deleted: the newer one is now the one that the person is asked about.
    /// What was written to it meanwhile is only there, so Since says it before.
    /// </summary>
    public Task<Result> GoBack(Guid id, Action<Progress>? progress = null, CancellationToken cancel = default) => Resume(id, CanGoBack, run =>
    {
        run.Work = data.Write(Turn(run.Work));
        return OrBack(run, run.Work.Kind switch { Kind.Move => Move, Kind.MoveAll => MoveAll, _ => Replace });
    }, progress, cancel);

    public static bool CanGoBack(Work work) => work.Step == "old" && (work.Kind != Kind.MoveAll || work.Inner == "");

    /// <summary>The same work the other way round. Everything that has to be copied is there already.</summary>
    private Work Turn(Work asked)
    {
        string place = asked.Pair.Old, now = Where(asked);
        Refusal.Unless(asked.Kind is Kind.Move or Kind.MoveAll || Rules.Paths.Equals(now, asked.Path), Codes.Changed, facts: ("path", asked.Path));
        var saved = data.Disk(now) ?? throw new Refusal(Codes.FileMissing, facts: ("path", now));
        var today = Expect(now, asked.Made, null);
        var old = files.Read(place);
        Refusal.Unless(old.Fault is null && old.FileId == asked.FileId && old.Length == asked.Length && old.Modified == asked.Modified, old.Fault ?? Codes.Changed, facts: ("path", place));
        var back = asked with
        {
            Step = "check", Began = Began(now), Path = now, Image = asked.Made, Capacity = today.Capacity, FileId = today.FileId, NewId = old.FileId, Uuid = today.Volume?.Uuid ?? saved.Uuid,
            Distribution = saved.DistributionId, Folder = saved.Mount, Connect = saved.Connected || today.InUse == true, Auto = null, OnCopy = true, Moment = 0, Lent = [], Code = "", Detail = "",
            IsBack = !asked.IsBack, Asked = asked with { Asked = null }
        };
        return asked.Kind switch
        {
            Kind.Move => back with { To = place },
            Kind.MoveAll => back with { To = place, NewImage = asked.Image, NewUuid = asked.Uuid, NewTitle = saved.Title, Title = asked.ToTitle, ToTitle = data.Disk(place)?.Title, ToDistribution = null, ToFolder = null, ToConnected = false, IsLook = false, IsSwitching = false },
            _ => back with { Kind = Kind.Replace, Aside = place, Source = null, SourceId = null, Sha256 = null }
        };
    }

    /// <summary>The new disk file may have moved again since the question began. The list knows where it is.</summary>
    private string Where(Work work) => data.Disks.FirstOrDefault(disk => disk.Image == work.Made && !Rules.Paths.Equals(disk.Path, work.Pair.Old))?.Path ?? work.Pair.New;

    /// <summary>Answers a question. When that is refused or stopped before the disks change places, everything is as before and the question stands again.</summary>
    private async Task<Result> OrBack(Run run, Func<Run, Task<Result>> operation)
    {
        try { return await operation(run); }
        catch (Exception error) when (error is OperationCanceledException or IOException or Refusal { IsUncertain: false } && CanUndo(run.Work))
        {
            // When this fails too, the record stays and says how it goes on.
            try { await (run.Work.Asked is { } asked ? AskAgain(run, asked) : UndoSwitch(run)); }
            catch (Exception other) when (other is Refusal or IOException or OperationCanceledException) { }
            throw;
        }
    }

    /// <summary>The disk goes back to its place in Linux, as a connection with a record of its own. The question takes the place of this work.</summary>
    private async Task<Result> AskAgain(Run run, Work question)
    {
        var work = run.Work;
        if (!work.Connect && work.Auto == true) await WishAgain(run);
        Work? back = work.Connect && work.Folder is not null
            ? data.Write(new(Guid.NewGuid(), Kind.Connect, "check", DateTimeOffset.UtcNow, work.Image, work.Path, work.Capacity) { FileId = work.FileId, Uuid = work.Uuid, Distribution = work.Distribution, Folder = work.Folder, Auto = work.Auto, Connect = true })
            : null;
        run.Work = data.Write(question with { Code = "", Detail = "" });
        return back is null ? new(End.Done) { Disk = data.Disk(work.Path) } : await Also(run, back, Connect);
    }

    /// <summary>Another piece of work with a record of its own. What it has to tell belongs to this one.</summary>
    private static async Task<Result> Also(Run run, Work work, Func<Run, Task<Result>> operation)
    {
        var other = run.For(work);
        try { return await operation(other); }
        finally
        {
            run.Lost |= other.Lost;
            run.Left ??= other.Left;
            run.Notes.AddRange(other.Notes);
            run.Names.AddRange(other.Names);
        }
    }

    /// <summary>A disk that takes the place of another one is really empty, and no program works on it.</summary>
    private async Task CheckDestination(Run run)
    {
        var work = run.Work;
        if (work.Inner != "") return;
        try
        {
            var users = work.ToConnected ? await Holders(work.To!, run.Cancel) : [];
            Refusal.Unless(users.Length == 0, Codes.Busy, facts: [("path", work.To), ("programs", string.Join(", ", users.Select(program => program.Name).Distinct()))]);
            var to = Expect(work.To!, work.Made, work.NewId);
            run.Tell("linux");
            await using var linux = await wsl.Open(await Target(work.Distribution ?? Guid.Empty, run.Cancel), run.Tell, run.Cancel);
            try
            {
                await Lend(run, linux, to);
                Refusal.Unless(await linux.IsEmpty(new(work.Made, to.Capacity, work.NewUuid)), Codes.NotEmpty, facts: ("path", work.To));
            }
            finally { await GiveBack(run, linux); }
        }
        catch (Exception error) when (error is OperationCanceledException or Refusal { IsUncertain: false })
        {
            data.Finish(work.Id);
            throw;
        }
    }

    /// <summary>The old disk leaves Linux, and a start of WSL does not bring it back.</summary>
    private async Task LeaveForGood(Run run)
    {
        if (run.Work.Connect || Expect(run.Work.Path, run.Work.Image, run.Work.FileId).InUse == true)
        {
            await Leave(run);
            return;
        }
        var all = await wsl.Distributions(run.Cancel);
        if (all.FirstOrDefault(item => item.Id == run.Work.Distribution && item.Version == 2) is not { } target) return;  // No Linux knows this disk.
        await using var linux = await wsl.Open(target, run.Tell, run.Cancel);
        if ((await linux.Look([run.Work.Image])).Disks.FirstOrDefault(disk => disk.Image == run.Work.Image) is not { } now) return;
        if (now.IsConnected || now.Rule is not null)
        {
            run.Work = run.Work with { Connect = true };  // It came back with this start.
            await Leave(run, linux, all);
        }
        else if (now.Auto)
        {
            using var gate = await wsl.Gate(run.Tell, run.Cancel);
            Step(run, "auto", old => old with { Auto = true });
            await linux.Auto(run.Work.Image, false, run.Work.Path);
        }
    }

    /// <summary>An empty disk gives up its own folder in Linux when it gets the one of the old disk.</summary>
    private async Task Clear(Run run)
    {
        var work = Step(run, "clear");
        if (!work.Takes || !work.ToConnected || data.Disk(work.To!) is not { } saved) return;
        var to = Expect(work.To!, work.Made, work.NewId);
        await using var linux = await wsl.Open(await Target(work.ToDistribution ?? Guid.Empty, run.Cancel), run.Tell, run.Cancel);
        using var gate = await wsl.Gate(run.Tell, run.Cancel);
        run.Hear(await linux.Disconnect(work.Made, to.Capacity));
        data.Save(saved with { Connected = false });
    }

    /// <summary>The other disk is connected with the files. An empty one now stands where the old disk was. From then on only the question about the old one is open.</summary>
    private async Task<Result> Take(Run run)
    {
        var work = Step(run, "take");
        var (home, folder) = work.Takes ? (work.Distribution, work.Folder) : (work.ToDistribution ?? work.Distribution, work.ToFolder ?? (work.Inner == "" ? work.Folder : null));
        bool? returns = null;
        bool isConnected = (work.Takes || work.Connect || work.ToConnected) && folder is not null;
        if (isConnected)
        {
            run.Tell("linux");
            var target = await Target(home ?? Guid.Empty, default);
            await using var linux = await wsl.Open(target, run.Tell, default);
            returns = await Join(run, linux, folder!, work.Takes ? work.Auto == true : null);
            data.FinishNames(work.Made, target.Id);
        }
        // Neither of them is connected, so the wish of the old disk waits for the one that has its files now.
        if (isConnected && data.Pause.Since is null) data.SetReturns(work.Made, null);
        else if (work.Inner == "" && data.Returns(work.Image) is { } wish) data.SetReturns(work.Made, wish);
        if (data.Disk(work.To!) is { } other)
            data.Save(other with { Title = work.NewTitle ?? other.Title, Mount = folder ?? other.Mount, DistributionId = home, Connected = isConnected, Uuid = other.Uuid ?? work.NewUuid, LastConnected = isConnected ? DateTimeOffset.UtcNow : other.LastConnected });
        if (data.Disk(work.Path) is { } old) data.Save(old with { Title = work.Title ?? old.Title, Connected = false });
        var file = files.Read(work.Path);
        Step(run, "old", now => now with { Length = file.Length, Modified = file.Modified, Moment = Now });
        return new(End.Done) { Disk = data.Disk(work.To!), Folder = folder, Distribution = home, Returns = returns ?? false, Copied = work.Copy };
    }

    /// <summary>Connects the other disk. When it is there already, this only completes what an earlier attempt left out. Answers whether the disk comes back by itself.</summary>
    private async Task<bool> Join(Run run, ILinux linux, string folder, bool? auto)
    {
        var work = run.Work;
        var to = Expect(work.To!, work.Made, work.NewId);
        using var gate = await wsl.Gate(run.Tell, default);
        bool ours = await Attach(run, linux, to);
        run.Tell("connect");
        try
        {
            await linux.Guard(new(work.Made, to.Capacity, work.NewUuid));
            var answer = await linux.Connect(work.Made, to.Capacity, folder, work.NewUuid, auto, work.To!);
            run.Hear(answer);
            return answer.Auto;
        }
        catch (Refusal refusal) when (ours && !refusal.IsUncertain)
        {
            await Release(run, linux, work.To!, work.Made);
            throw;
        }
    }

    /// <summary>Both disks are again where they were. What was copied is removed, only files that have their place on the other disk already stay.</summary>
    /// <param name="hasPart">False when the copy never began.</param>
    private async Task<Result> UndoMoveAll(Run run, bool hasPart = true)
    {
        if (hasPart && run.Work.Step == "files") await DropPart(run);
        else if (run.Work.Lent.Length > 0)
        {
            await using var linux = await wsl.Open(await Target(run.Work.Distribution ?? Guid.Empty, default), run.Tell, default);
            await GiveBack(run, linux);
        }
        await GiveUpPlace(run);
        // A disk that was made for the move goes with everything on it.
        if (run.Work.IsNewDisk) await DropNew(run);
        var work = run.Work;
        var left = work.IsLeft && !work.IsNewDisk ? data.Disk(work.To!) : null;
        if (work.IsLook)
        {
            // Nothing has happened to the old disk.
            data.Finish(work.Id);
            return new(End.Done) { Disk = data.Disk(work.Path), CopyOn = left };
        }
        if (!work.Connect && work.Auto == true) await WishAgain(run);
        // It came back by itself with a start of WSL. That is where it belongs.
        else if (!work.Connect && work.Folder is not null && files.Read(work.Path).InUse == true) run.Work = work with { Connect = true };
        return await Rejoin(run) with { CopyOn = left };
    }

    /// <summary>
    /// The old disk was free, but would have come back at the next start. Linux forgot its folder together with that wish and learns both only from a connection.
    /// So the disk is connected once and leaves again.
    /// </summary>
    private async Task WishAgain(Run run)
    {
        var work = run.Work;
        await using var linux = await wsl.Open(await Target(work.Distribution ?? Guid.Empty, default), run.Tell, default);
        var file = Expect(work.Path, work.Image, work.FileId);
        using var gate = await wsl.Gate(run.Tell, default);
        await Attach(run, linux, file);
        await linux.Guard(new(work.Image, work.Capacity, work.Uuid));
        await linux.Connect(work.Image, work.Capacity, work.Folder!, work.Uuid, true, work.Path);
        run.Hear(await linux.Disconnect(work.Image, work.Capacity));
        await Detach(run, linux, work.Path, work.Image);
    }
}
