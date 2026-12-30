namespace WslDisks;

public sealed partial class Engine
{
    // Move

    /// <summary>Moves the file to another folder or drive. After a copy the old file stays until the person decides.</summary>
    public Task<Result> Move(string path, string to, Action<Progress>? progress = null, CancellationToken cancel = default) => Begin(path, to, () =>
    {
        var saved = data.Disk(path) ?? throw new Refusal(Codes.FileMissing, facts: ("path", path));
        Rules.CheckFile(to);
        Rules.CheckFileName(Path.GetFileNameWithoutExtension(Rules.File(to)));
        Refusal.Unless(!Rules.Paths.Equals(path, to), Codes.SamePlace);
        Refusal.Unless(data.Disk(to) is null && files.Read(to).Fault == Codes.FileMissing, Codes.Exists, facts: ("path", to));
        var file = Expect(path, saved.Image, saved.FileId);
        Room from = files.Room(Rules.Folder(path)), room = files.Room(Rules.Folder(to));
        if (room.Fault is { } fault) throw new Refusal(fault, facts: ("path", room.Folder));
        long needed = from.SharesDriveWith(room) == true ? 0 : file.Length + Rules.Reserve;
        Refusal.Unless(room.Free >= needed, Codes.NoRoom, facts: [("free", room.Free), ("needed", needed)]);
        return new(Guid.NewGuid(), Kind.Move, "check", DateTimeOffset.UtcNow, saved.Image, path, saved.Capacity)
        {
            FileId = saved.FileId, Uuid = saved.Uuid, Distribution = saved.DistributionId, Folder = saved.Mount, Connect = saved.Connected || file.InUse == true, To = to
        };
    }, Move, progress, cancel);

    private async Task<Result> Move(Run run)
    {
        var work = run.Work;
        string to = work.To!;
        if (work.Step == "old") return new(End.Done) { Disk = data.Disk(to) };
        var file = files.Read(to);
        // The new name is given only to a complete file. So if it is there, everything before it is done, unless somebody went on with the old file since.
        if (work.Asked is not null) work = await StepAside(run);
        else if (IsOutdated(work, file))
        {
            files.Delete(file);
            file = files.Read(to);
        }
        if (file.Fault == Codes.FileMissing) file = await Bring(run);
        Refusal.Unless(file.Fault is null && file.Image == work.Image, file.Fault ?? Codes.Changed, facts: ("path", to));
        bool renamed = file.FileId == work.FileId;
        work = Step(run, "save");
        data.Save(Entry(work, file, work.Uuid, false), work.Path);
        Result result;
        if (work.Connect)
        {
            Step(run, "connect");
            run.Tell("linux");
            await using var linux = await wsl.Open(await Target(work.Distribution!.Value, run.Cancel), run.Tell, run.Cancel);
            result = await Return(run, linux, file);
        }
        else result = new(End.Done) { Disk = data.Disk(to), Distribution = work.Distribution };
        if (renamed) data.Finish(work.Id);
        else Step(run, "old", now => now with { Moment = Now });  // Both files are complete now. The old one waits for a yes.
        return result;
    }

    /// <summary>Now, or the first second after it at which the name for an old file is free.</summary>
    private DateTimeOffset Began(string path)
    {
        var began = DateTimeOffset.UtcNow;
        while (files.Read(Rules.Kept(path, began)).Fault is null) began = began.AddSeconds(1);
        return began;
    }

    private static long Now => DateTimeOffset.UtcNow.ToUnixTimeSeconds();

    /// <summary>Going back after a move: the newer file only leaves Linux. The old one is complete at its old place.</summary>
    private async Task<Work> StepAside(Run run)
    {
        if (run.Work.Step is "save" or "connect") return run.Work;
        if (run.Work.Connect || Expect(run.Work.Path, run.Work.Image, run.Work.FileId).InUse == true) await Leave(run);
        else await TellNewPlace(run, run.Work.To!);
        var newer = Expect(run.Work.Path, run.Work.Image, run.Work.FileId);
        Refusal.Unless(newer.InUse == false, Codes.InUse, facts: ("path", newer.Path));
        return Step(run, "save", now => now with { Length = newer.Length, Modified = newer.Modified });
    }

    /// <summary>Gets the complete file to its new place, by a new name on the same drive or by a compared copy.</summary>
    private async Task<DiskFile> Bring(Run run)
    {
        var work = run.Work;
        var old = Expect(work.Path, work.Image, work.FileId);
        if (old.InUse == true || work.Step is "check" or "disconnect" or "auto" or "detach" or "names")
        {
            if (old.InUse == true || work.Connect) await Leave(run);
            else await TellNewPlace(run, work.To!);
            work = run.Work;
            old = Expect(work.Path, work.Image, work.FileId);
        }
        Refusal.Unless(old.InUse == false, Codes.InUse, facts: ("path", work.Path));
        run.Cancel.ThrowIfCancellationRequested();
        work = Step(run, "rename");
        if (files.Rename(old, work.To!)) return Expect(work.To!, work.Image, work.FileId);

        string hash = await Duplicate(run, old);
        Name(run, Expect(work.Part, work.Image, null), hash);
        return Expect(work.To!, work.Image, null);
    }

    /// <summary>The copy is exactly as it was made, but a script or somebody else has used the original after the work stopped. So the original is the newer one.</summary>
    private bool IsOutdated(Work work, DiskFile made) => work.Asked is null && made is { Fault: null, InUse: false } && made.FileId == work.NewId && made.Modified == work.NewModified
        && files.Read(work.Path) is { Fault: null } old && old.FileId == work.FileId && (old.InUse == true || old.Length != work.Length || old.Modified != work.Modified);

    /// <summary>
    /// Deletes the copy that this work made under its own name, but only while the original is really there. Otherwise the copy may be all that is left of the data.
    /// Then it stays, as one does on a drive that is not there now, and the result names it.
    /// </summary>
    private void Discard(Run run)
    {
        var work = run.Work;
        if (work.Aside is not null) return;  // That is a file of the person.
        var part = files.Read(work.Part);
        if (part.Fault == Codes.FileMissing) return;
        bool hasOriginal = work.Kind == Kind.Create || work.Source is not null && files.Read(work.Source) is { Fault: null } source && source.FileId == work.SourceId
            || new[] { work.Path, work.To, work.IsSwap ? work.Kept : null }.OfType<string>().Any(path => IsOriginal(work, path));
        if (part.Fault == Codes.DriveMissing || !hasOriginal) run.Left = part.Path;
        else files.Delete(part);
    }

    /// <summary>
    /// A disconnected disk can still have Auto-mount, and then its Linux knows the place of the file. It has to learn the new one before anything is copied.
    /// Otherwise the next real start of WSL brings back the old file, and somebody goes on writing to it. While the new file is not there yet, nothing comes back.
    /// </summary>
    private async Task TellNewPlace(Run run, string path)
    {
        var work = run.Work;
        run.Tell("linux");
        var all = await wsl.Distributions(run.Cancel);
        if (all.FirstOrDefault(item => item.Id == work.Distribution && item.Version == 2) is not { } target) return;  // No Linux knows this disk.
        ILinux opened;
        try { opened = await wsl.Open(target, run.Tell, run.Cancel); }
        catch (Refusal refusal) when (refusal.Code is Codes.Start or Codes.Python)
        {
            run.Names.Add(new(work.Folder ?? "", "unknown", Sure: true, By: "tool", Why: refusal.Code, Message: refusal.Detail));
            return;
        }
        await using var linux = opened;
        if ((await linux.Look([work.Image])).Disks.FirstOrDefault(disk => disk.Image == work.Image) is not { } now) return;
        if (now.IsConnected || now.Rule is not null)
        {
            // It came back with this start. At its old place that is right.
            if (path == work.Path) return;
            run.Work = work with { Connect = true };
            await Leave(run, linux, all);
            if (work.Kind == Kind.Move) return;  // It is connected again at the end, and that saves the new place.
        }
        if (now.Auto)
        {
            using var gate = await wsl.Gate(run.Tell, run.Cancel);
            if (work.Kind == Kind.Move) Step(run, "auto", old => old with { Auto = true });
            await linux.Auto(work.Image, true, path);
        }
    }

    /// <summary>A complete and compared copy under the working name. It goes on where it stopped.</summary>
    private async Task<string> Duplicate(Run run, DiskFile old)
    {
        var work = run.Work;
        var part = files.Read(work.Part);
        // Somebody may have used the old file since the copy began. Then it starts again.
        bool same = old.Length == work.Length && old.Modified == work.Modified && part.Fault != Codes.FileMissing && part.Length >= work.Copied;
        work = Step(run, "copy", now => now with { Length = old.Length, Modified = old.Modified, Copied = same ? now.Copied : 0 });
        if (work.Copied == 0 && part.Fault != Codes.FileMissing) files.Delete(part);
        await files.Copy(old, work.Part, work.Copied, done => Step(run, "copy", now => now with { Copied = done }), done => run.Tell("copy", done, old.Length), run.Cancel);
        Step(run, "compare", now => now with { Copied = old.Length });
        // A ZIP backup has the sum of its disk inside, so the copy is compared with that and not with the ZIP.
        var hash = old.Offset > 0 ? await files.Digest(files.Read(work.Part), done => run.Tell("compare", done, old.Length), run.Cancel)
            : await files.Same(old, work.Part, done => run.Tell("compare", done, old.Length), run.Cancel);
        if (hash is null)
        {
            Step(run, "copy", now => now with { Copied = 0 });
            throw new Refusal(Codes.Different, facts: ("path", work.Part));
        }
        var after = Expect(old.Path, work.Image, old.FileId);
        Refusal.Unless(after.InUse == false && after.Length == old.Length && after.Modified == old.Modified, Codes.Changed, facts: ("path", old.Path));
        return hash;
    }

    /// <summary>The answer about the old file of a move, or of a change in a copy. It is deleted only when it is still exactly the file that was copied and the new one is in place.</summary>
    public Task<Result> Old(Guid id, bool delete) => Resume(id, work => work.Step == "old", run =>
    {
        var work = run.Work;
        string place = work.Pair.Old, now = Where(work);
        var old = files.Read(place);
        if (delete && old.Fault != Codes.FileMissing)
        {
            Expect(now, work.Made, null);
            bool isHarmed = work.Kind == Kind.Replace && IsHarmed(old);  // It may have been put aside because it was damaged.
            Refusal.Unless((old.Fault is null || isHarmed) && old.FileId == work.FileId && old.Length == work.Length && old.Modified == work.Modified, Codes.Changed, facts: ("path", place));
            Refusal.Unless(old.InUse == false || isHarmed, Codes.InUse, facts: ("path", place));
            files.Delete(old);
        }
        // The old disk was in the list beside the other one. A file that moved has only one entry.
        if (delete && work.Kind == Kind.MoveAll) data.Forget(place);
        data.Finish(id);
        return Task.FromResult(new Result(End.Done) { Disk = data.Disk(now) });
    }, null, default);

    // Check and repair

    /// <summary>Reads the whole filesystem and writes nothing. Errors are an answer here and no refusal. A disk that has some does not go back to Linux, because every file that is written then can lose more.</summary>
    /// <param name="distribution">The Linux that looks, for a disk that never had one.</param>
    public Task<Result> Check(string path, Guid? distribution = null, Action<Progress>? progress = null, CancellationToken cancel = default) => Check(path, Kind.Check, distribution, progress, cancel);

    /// <summary>Corrects what needs no decision. Before the first change there is a compared copy of the disk, so until then it can be stopped. Afterwards Linux has to finish.</summary>
    /// <param name="folder">Where the copy goes. Null when there is a verified backup of the disk exactly as it is now.</param>
    /// <param name="accepted">The person has read what can be lost and wants the repair without a copy.</param>
    public Task<Result> Repair(string path, string? folder = null, bool isPortable = false, bool accepted = false, Guid? distribution = null, Action<Progress>? progress = null, CancellationToken cancel = default) =>
        folder is not null ? Backup(path, folder, isPortable, Next.Repair, distribution, progress, cancel)
        : accepted || IsCovered(path) ? Check(path, Kind.Repair, distribution, progress, cancel)
        : Task.FromResult(Result.Of(new Refusal(Codes.NeedsBackup), false));

    private Task<Result> Check(string path, Kind kind, Guid? distribution, Action<Progress>? progress, CancellationToken cancel) => Begin(path, null, () =>
    {
        var saved = data.Disk(path) ?? throw new Refusal(Codes.FileMissing, facts: ("path", path));
        return new(Guid.NewGuid(), kind, "check", DateTimeOffset.UtcNow, saved.Image, path, saved.Capacity)
        {
            FileId = saved.FileId, Uuid = saved.Uuid, Distribution = (saved.Connected ? saved.DistributionId : null) ?? distribution ?? saved.DistributionId, Folder = saved.Mount,
            Connect = saved.Connected
        };
    }, Check, progress, cancel);

    private async Task<Result> Check(Run run)
    {
        var work = run.Work;
        bool repair = work.Kind == Kind.Repair;
        var file = Expect(work.Path, work.Image, work.FileId);
        NoTwin(file);
        run.Tell("linux");
        var all = await wsl.Distributions(run.Cancel);
        await using var linux = await wsl.Open(await Target(work.Distribution ?? Guid.Empty, run.Cancel), run.Tell, run.Cancel);
        run.Cancel.ThrowIfCancellationRequested();
        // Linux runs now, so what its start brings back is there. A disk that nobody has connected needs no farewell.
        if ((await linux.Look([work.Image])).Disks.FirstOrDefault(disk => disk.Image == work.Image) is { } now && (now.IsConnected || now.Rule is not null))
        {
            run.Work = work with { Connect = true };  // The first change writes it down.
            await Leave(run, linux, all);
        }
        work = Step(run, "attach", now => now with { DistributionName = linux.Target.Name });
        using (await wsl.Gate(run.Tell, run.Cancel)) await Attach(run, linux, file);
        Health health;
        try
        {
            if (repair) run.MustFinish("check");
            Step(run, repair ? "repair" : "health");
            health = await linux.Maintain(work.Image, work.Capacity, work.Uuid, repair ? "repair" : "examine", run.Tell, run.Cancel);
        }
        catch (Exception error) when (error is not Refusal { IsUncertain: true })
        {
            // A disk with errors does not come back by itself. Everything else leaves it as it was.
            bool damaged = error is Refusal { Code: Codes.Unhealthy or Codes.Manual };
            using (await wsl.Gate(run.Tell, default))
            {
                if (work.Connect && !damaged) await Mount(run, linux, file);
                else
                {
                    await Release(run, linux, work.Path, work.Image);
                    if (files.Read(work.Path).InUse == false) data.Finish(work.Id);
                }
            }
            throw;
        }
        using (await wsl.Gate(run.Tell, default))
        {
            if (work.Connect && !health.IsDamaged) return await Mount(run, linux, file) with { Health = health };
            Step(run, "detach");
            await Detach(run, linux, work.Path, work.Image);
            data.Finish(work.Id);
            return new(End.Done) { Disk = data.Disk(work.Path), Distribution = linux.Target.Id, Health = health };
        }
    }

    // After a stop

    /// <summary>Goes on with an operation that stopped. What is already done is not done again.</summary>
    public Task<Result> Continue(Guid id, Action<Progress>? progress = null, CancellationToken cancel = default) => Resume(id, _ => true, run => run.Work.Kind switch
    {
        Kind.Create => Create(run, false),
        Kind.Connect => Connect(run),
        Kind.Disconnect => Disconnect(run),
        Kind.Move => Move(run),
        Kind.Enlarge or Kind.Compact => Resize(run),
        Kind.Backup => Backup(run),
        Kind.PutBack => PutBack(run),
        Kind.Replace => Replace(run),
        Kind.Clone => Clone(run),
        Kind.CopyFiles => run.Work.Step == "drop" ? UndoCopy(run) : CopyFiles(run),
        Kind.MoveAll => MoveAll(run),
        Kind.TakeOut => TakeOut(run),
        Kind.Compare => Compare(run),
        _ => Check(run)
    }, progress, cancel);

    public static bool CanContinue(Work work) => !work.IsQuestion;
    /// <summary>Whether everything can be as it was before. A disconnected disk is connected again with Connect instead.</summary>
    public static bool CanUndo(Work work) => work.Kind switch
    {
        Kind.Create or Kind.Connect or Kind.Check or Kind.TakeOut or Kind.Compare => true,
        Kind.Repair => work.Step != "repair",
        Kind.CopyFiles => work.Copy is null,
        Kind.MoveAll => !work.IsQuestion && (work.Asked is not null || work.IsSwitching ? work.Step != "take" : work.Copy is null),
        Kind.Enlarge or Kind.Compact or Kind.Replace => work.Step is not ("switch" or "save" or "connect" or "old"),
        Kind.Backup or Kind.PutBack or Kind.Clone => work.NewId is null,
        Kind.Move => work.Step is "check" or "disconnect" or "auto" or "detach" or "names" or "rename" or "copy" or "compare",
        _ => false
    };

    /// <summary>Makes it as it was before the operation. It deletes only a file that this operation made and that nobody used yet.</summary>
    public Task<Result> Undo(Guid id, Action<Progress>? progress = null) => Resume(id, CanUndo, async run =>
    {
        var work = run.Work;
        if (work.Asked is not null) return await AskAgain(run, work.Asked);
        if (work.Kind == Kind.Create)
        {
            if (data.Disk(work.Path)?.Image != work.Image)  // Otherwise it was finished, and the person may have used it.
            {
                if (files.Read(work.Path).Image == work.Image)
                {
                    await Leave(run);
                    files.Delete(Expect(work.Path, work.Image, work.FileId));
                }
                Discard(run);
            }
        }
        else if (work.Kind == Kind.Connect)
        {
            await Leave(run);
            if (work.From is { Folder.Length: > 0 } from)
            {
                // It was connected somewhere else before. This is a connection like any other, and after another stop it goes on to that place.
                run.Work = data.Write(work with { Step = "check", Distribution = from.Distribution, Folder = from.Folder, Auto = from.Auto || work.Auto is null ? from.Auto : null, Once = from.Once, From = null, IsMoved = false });
                return await Connect(run);
            }
        }
        else if (work.Kind == Kind.CopyFiles) return await UndoCopy(run);
        else if (work.Kind == Kind.MoveAll) return await (work.IsSwitching ? UndoSwitch(run) : UndoMoveAll(run));
        else if (work.Kind == Kind.TakeOut) files.DeleteFolder(work.Bag);
        else if (work.Kind == Kind.Replace) return await UndoReplace(run);
        else if (work.IsResize)
        {
            await using var linux = await wsl.Open(await Target(work.Distribution ?? Guid.Empty, default), run.Tell, default);
            return await Back(run, linux);
        }
        else return await Revert(run);
        data.Finish(id);
        return new(End.Done) { Disk = data.Disk(work.Path) };
    }, progress, default);

    /// <summary>The disk goes back to where it was. A copy that was begun is thrown away.</summary>
    private async Task<Result> Revert(Run run)
    {
        var work = run.Work;
        if (work.To is not null)
        {
            if (work.Kind == Kind.Move && IsOriginal(work, work.To)) Refusal.Unless(files.Rename(files.Read(work.To), work.Path), Codes.Other);  // The same file under its new name.
            Refusal.Unless(files.Read(work.To).Image != work.Made, Codes.NotAsked);
            Refusal.Unless(await IsFree(run, work.Part), Codes.Held, facts: ("path", work.Part));
            Discard(run);
        }
        return await Rejoin(run);
    }

    /// <summary>The disk is again where the record says that it was.</summary>
    private async Task<Result> Rejoin(Run run)
    {
        var work = run.Work;
        var file = Expect(work.Path, work.Image, work.FileId);
        if (work.Connect)
        {
            await using var linux = await wsl.Open(await Target(work.Distribution!.Value, default), run.Tell, default);
            using var gate = await wsl.Gate(run.Tell, default);
            await Attach(run, linux, file);
            run.Work = work with { Kind = Kind.Connect, OnCopy = false };  // From here on it is a connection like any other, with no old file to ask about.
            return await Mount(run, linux, file);
        }
        if (file.InUse == true) await Leave(run);
        else if (work.Kind == Kind.Move && work.Auto == true) await TellNewPlace(run, work.Path);
        data.Finish(work.Id);
        return new(End.Done) { Disk = data.Disk(work.Path) };
    }

    /// <summary>Offered only after Continue was tried and could not do it, or for a name in a Linux that does not start any more.</summary>
    public static bool CanSettle(Work work) => !work.IsQuestion && (work.IsDone || work.Code is not ("" or Codes.Cancelled));

    /// <summary>
    /// The last way out, when neither Continue nor Undo can work any more, because the file, its drive or its Linux is gone. It needs no Linux and takes everything as it is now:
    /// the original gets its name back, a copy that is not needed any more is deleted, and the disk is an ordinary one that can be connected. The last file with the data always stays.
    /// </summary>
    public Task<Result> Settle(Guid id) => Resume(id, CanSettle, async run =>
    {
        var work = run.Work;
        foreach (var path in work.Lent) await IsFree(run, path);
        if (work.Kind == Kind.TakeOut) files.DeleteFolder(work.Bag);
        if (work.Kind is Kind.Backup or Kind.PutBack or Kind.Clone)
        {
            // A complete copy of a disk that is gone now becomes what it was meant to be.
            if (await IsReplaced(run))
            {
                var made = files.Read(work.To!);
                run.Work = work with { NewId = made.FileId };
                if (work.Kind == Kind.Backup) Note(run); else PutInList(run.Work, made);
            }
        }
        else if (work.IsAsked && await IsReplaced(run))
        {
            var (old, place) = work.Pair;
            data.Save(Entry(work, files.Read(place), work.Uuid, false), work.Path);
            if (IsOriginal(work, old))
            {
                Step(run, "old");  // Both files are complete, so this is the ordinary question.
                return new(End.Done) { Disk = data.Disk(place) };
            }
        }
        else if (work.Kind == Kind.Create && await IsFree(run, work.Part)) Discard(run);
        else if (work.IsSwap && IsOriginal(work, work.Path)) data.Save(Entry(work, files.Read(work.Path), work.Uuid, false));
        data.Finish(id);
        return new(End.Done) { Disk = data.Disk(work.Pair.New) ?? data.Disk(work.Path) };
    }, null, default);

    /// <summary>Whether the new file has the place of the original for good. If not, the original gets its name back and the copy goes, unless it is all there is.</summary>
    private async Task<bool> IsReplaced(Run run)
    {
        var work = run.Work;
        var (old, place) = work.Pair;
        var made = files.Read(place);
        if (work.Kind == Kind.Move && IsOutdated(work, made))
        {
            files.Delete(made);
            return false;
        }
        if (made.Fault is null && made.Image == work.Made && (work.To is not null || made.FileId != work.FileId)) return true;
        if (work.IsSwap && made.Fault == Codes.FileMissing && IsOriginal(work, old)) files.Rename(files.Read(old), place);
        var part = files.Read(work.Part);
        if (part.Fault == Codes.FileMissing) return false;
        bool isFree = await IsFree(run, work.Part);
        // It was compared, and it is all there is.
        if (isFree && !IsOriginal(work, work.Path) && work.Step is "name" or "switch" && part.Fault is null && files.Read(place).Fault == Codes.FileMissing) return files.Rename(files.Read(work.Part), place);
        if (isFree) Discard(run);
        else run.Left = work.Part;
        return false;
    }

    private bool IsOriginal(Work work, string path) => files.Read(path) is { Fault: null } file && file.Image == work.Image && file.FileId == work.FileId;

    private async Task<bool> IsFree(Run run, string path)
    {
        if (files.Read(path).InUse != true) return true;
        try { await Detach(run, null, path, run.Work.Image); return true; }
        catch (Exception error) when (error is Refusal or IOException or OperationCanceledException) { return false; }
    }
}
