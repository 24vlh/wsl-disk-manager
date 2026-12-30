namespace WslDisks;

public sealed partial class Engine
{
    // Enlarge and compact

    /// <summary>Makes the disk larger. Linux sees the new room at once, and the file grows only when something is written.</summary>
    /// <param name="onCopy">True works on a copy, and the old file stays until the person decides. False changes the file itself. Null takes a copy when the drive has room for it.</param>
    /// <param name="accepted">There is a backup, or the person goes on without one. Only a change of the file itself needs it.</param>
    public Task<Result> Enlarge(string path, long capacity, bool? onCopy = null, bool accepted = false, Guid? distribution = null, Action<Progress>? progress = null, CancellationToken cancel = default) =>
        Resize(Kind.Enlarge, path, capacity, onCopy, accepted, distribution, progress, cancel);

    /// <summary>Gives the room of deleted files back to Windows. The disk keeps its size in Linux.</summary>
    public Task<Result> Compact(string path, bool? onCopy = null, bool accepted = false, Guid? distribution = null, Action<Progress>? progress = null, CancellationToken cancel = default) =>
        Resize(Kind.Compact, path, 0, onCopy, accepted, distribution, progress, cancel);

    private Task<Result> Resize(Kind kind, string path, long capacity, bool? onCopy, bool accepted, Guid? distribution, Action<Progress>? progress, CancellationToken cancel) => Begin(path, null, () =>
    {
        var saved = data.Disk(path) ?? throw new Refusal(Codes.FileMissing, facts: ("path", path));
        var file = Expect(path, saved.Image, saved.FileId);
        Refusal.Unless(!file.IsProtected, Codes.Protected, facts: ("path", path));
        if (kind == Kind.Enlarge)
        {
            Rules.CheckCapacity(capacity);
            CheckLarger(capacity, file);
        }
        else Refusal.Unless(!file.IsFixedSize, Codes.Size, facts: ("fixed", true));
        var room = files.Room(Rules.Folder(path));
        if (room.Fault is { } fault) throw new Refusal(fault, facts: ("path", room.Folder));
        long needed = file.Length + Rules.Reserve;
        bool copy = onCopy ?? room.Free >= needed;
        Refusal.Unless(!copy || room.Free >= needed, Codes.NoRoom, facts: [("free", room.Free), ("needed", needed)]);
        Refusal.Unless(copy || accepted || IsCovered(path), Codes.NeedsBackup, facts: [("free", room.Free), ("needed", needed)]);
        return new(Guid.NewGuid(), kind, "check", Began(path), saved.Image, path, file.Capacity)
        {
            FileId = saved.FileId, Uuid = saved.Uuid, Distribution = (saved.Connected ? saved.DistributionId : null) ?? distribution ?? saved.DistributionId, Folder = saved.Mount,
            Connect = saved.Connected, OnCopy = copy, Wanted = capacity
        };
    }, Resize, progress, cancel);

    /// <summary>The same size is right when Linux does not use the whole disk yet. While the disk is connected nobody knows that, and it is looked at again later.</summary>
    private static void CheckLarger(long capacity, DiskFile file) => Refusal.Unless(capacity > file.Capacity || capacity == file.Capacity && !(file.Volume?.Size >= file.Capacity),
        Codes.Size, facts: [("size", capacity), ("capacity", file.Capacity)]);

    private async Task<Result> Resize(Run run)
    {
        if (run.Work.Step == "old") return new(End.Done) { Disk = data.Disk(run.Work.Path) };
        run.Tell("linux");
        var all = await wsl.Distributions(run.Cancel);
        NotSystem(all, run.Work.Path);
        await using var linux = await wsl.Open(await Target(run.Work.Distribution ?? Guid.Empty, run.Cancel), run.Tell, run.Cancel);
        run.Cancel.ThrowIfCancellationRequested();
        Health? health = null;
        // The original steps aside only when the new file is complete and checked. So if it stands there, everything before it is done.
        // A disk that was changed itself is only connected again after its last check.
        if (run.Work.OnCopy ? files.Read(run.Work.Kept).FileId != run.Work.FileId : run.Work.Step is not ("save" or "connect"))
        {
            try { health = await Change(run, linux, all); }
            catch (Refusal refusal) when (!refusal.IsUncertain && refusal.Code is not (Codes.Cancelled or Codes.List) && data.Work(run.Work.Id) is not null)
            {
                // Windows or Linux refused it. Then the disk goes back by itself. If that fails too, the record stays.
                try { await Back(run, linux); }
                catch (Exception error) when (error is Refusal or IOException or OperationCanceledException) { }
                throw;
            }
            if (run.Work.OnCopy)
            {
                run.MustFinish("switch");  // Until here only the copy was changed.
                Step(run, "switch");
                Refusal.Unless(files.Rename(Expect(run.Work.Path, run.Work.Image, run.Work.FileId), run.Work.Kept), Codes.Other);
            }
        }
        if (run.Work.OnCopy && files.Read(run.Work.Path).Fault == Codes.FileMissing)
            Refusal.Unless(files.Rename(Expect(run.Work.Part, run.Work.Image, null), run.Work.Path), Codes.Other);
        var file = Expect(run.Work.Path, run.Work.Image, run.Work.OnCopy ? null : run.Work.FileId);
        Step(run, "save", now => now with { Capacity = file.Capacity });
        var result = await Return(run, linux, file);
        if (run.Work.OnCopy) Step(run, "old", now => now with { Moment = Now });  // Both files are complete. The old one waits for a yes.
        else data.Finish(run.Work.Id);
        return result with { Health = health };
    }

    /// <summary>Everything until the changed file is complete and checked. The file is the copy, or the disk itself.</summary>
    private async Task<Health> Change(Run run, ILinux linux, Distribution[] all)
    {
        var image = run.Work.Image;
        bool isBegun = run.Work.Step is "change" or "proof" or "switch";
        await LetGo(run, linux, run.Work.Part, image);
        run.Work = run.Work with { Capacity = Expect(run.Work.Path, image, run.Work.FileId).Capacity };
        if ((await linux.Look([image])).Disks.FirstOrDefault(disk => disk.Image == image) is { } now && (now.IsConnected || now.Rule is not null))
        {
            run.Work = run.Work with { Connect = true };
            await Leave(run, linux, all);
        }
        await LetGo(run, linux, run.Work.Path, image);
        run.Cancel.ThrowIfCancellationRequested();

        var original = Expect(run.Work.Path, image, run.Work.FileId);
        if (run.Work.Kind == Kind.Enlarge && !isBegun) CheckLarger(run.Work.Wanted, original);
        var target = original;
        if (run.Work.OnCopy)
        {
            var part = files.Read(run.Work.Part);
            bool isSame = original.Length == run.Work.Length && original.Modified == run.Work.Modified;
            bool isCopied = isBegun && isSame && part.Fault is null;
            if (isCopied && !await IsHealthy(run, linux, part))
            {
                // Something stopped while the copy was changed. It is thrown away, and the original was never touched.
                Step(run, "copy", old => old with { Copied = 0 });
                files.Delete(files.Read(run.Work.Part));
                isCopied = false;
            }
            if (!isCopied)
            {
                if (part.Fault == Codes.FileMissing)
                {
                    // A disk with errors is found before a long copy.
                    Step(run, "health");
                    await Tend(run, linux, original, "health");
                    original = Expect(run.Work.Path, image, run.Work.FileId);
                }
                await Duplicate(run, original);
            }
            target = Expect(run.Work.Part, image, null);
        }

        run.Cancel.ThrowIfCancellationRequested();
        Step(run, "change");
        // An earlier attempt may have been cut off while Linux wrote to the disk itself. The person agreed to this change, so what it left is corrected first.
        if (!run.Work.OnCopy && !(isBegun && await IsSound(run, linux, target))) await Tend(run, linux, target, "health");
        Health health;
        if (run.Work.Kind == Kind.Enlarge)
        {
            target = Expect(target.Path, image, target.FileId);
            if (target.Capacity < run.Work.Wanted)
            {
                // A copy can still be thrown away. The disk itself cannot.
                if (run.Work.OnCopy) run.Tell("enlarge"); else run.MustFinish("enlarge");
                await files.Enlarge(target, run.Work.Wanted, (done, total) => run.Tell("enlarge", done, total), default);
                target = Expect(target.Path, image, target.FileId);
            }
            health = await Tend(run, linux, target, "health");
            if (health.Total < target.Capacity) health = await Tend(run, linux, target, "expand");
        }
        else
        {
            health = await Tend(run, linux, target, "compact");
            run.Cancel.ThrowIfCancellationRequested();
            target = Expect(target.Path, image, target.FileId);
            await files.Compact(target, (done, total) => run.Tell("compact", done, total), run.Cancel);
            Step(run, "proof");
            health = await Tend(run, linux, Expect(target.Path, image, target.FileId), "health") with { Outcome = health.Outcome };
        }
        return health;
    }

    /// <summary>One piece of work of Linux on a file that is not connected. The file is free again afterwards.</summary>
    private async Task<Health> Tend(Run run, ILinux linux, DiskFile file, string action)
    {
        bool writes = action is "expand" or "repair";
        using (await wsl.Gate(run.Tell, run.Cancel)) await Attach(run, linux, file);
        var health = await linux.Maintain(run.Work.Image, file.Capacity, run.Work.Uuid, action, run.Tell, writes ? default : run.Cancel);
        using (await wsl.Gate(run.Tell, default)) await Detach(run, linux, file.Path, run.Work.Image);
        return health;
    }

    private async Task<bool> IsHealthy(Run run, ILinux linux, DiskFile file)
    {
        try { await Tend(run, linux, file, "health"); return true; }
        catch (Refusal refusal) when (refusal.Code is Codes.Unhealthy or Codes.Manual)
        {
            await LetGo(run, linux, file.Path, run.Work.Image);
            return false;
        }
    }

    /// <summary>Healthy, or healthy again after corrections that need no decision.</summary>
    private async Task<bool> IsSound(Run run, ILinux linux, DiskFile file)
    {
        if (await IsHealthy(run, linux, file)) return true;
        try { await Tend(run, linux, Expect(file.Path, run.Work.Image, file.FileId), "repair"); return true; }
        catch (Refusal refusal) when (refusal.Code is Codes.Unhealthy or Codes.Manual)
        {
            await LetGo(run, linux, file.Path, run.Work.Image);
            return false;
        }
    }

    /// <summary>Takes back a file that an earlier attempt left attached, also when its drive was away since then. A disk that somebody uses in a folder is not touched.</summary>
    private async Task LetGo(Run run, ILinux linux, string path, Guid image)
    {
        if (files.Read(path).InUse is null) return;
        if ((await linux.Look([image])).Disks.Any(disk => disk.Image == image && disk is { IsAttached: true, IsConnected: false }))
            using (await wsl.Gate(run.Tell, default)) await Detach(run, linux, path, image);
    }

    /// <summary>The disk as it was before, connected again if it was. A copy is thrown away. A file that was changed itself goes back only when it is sound.</summary>
    private async Task<Result> Back(Run run, ILinux linux)
    {
        var work = run.Work;
        await LetGo(run, linux, work.Part, work.Image);
        await LetGo(run, linux, work.Path, work.Image);
        if (work.OnCopy) Discard(run);
        var file = Expect(work.Path, work.Image, work.FileId);
        run.Work = work with { Capacity = file.Capacity };
        if (file.InUse != true)
        {
            bool isSound = work.OnCopy || work.Step is not ("change" or "proof") || await IsSound(run, linux, file);
            data.Save(Entry(run.Work, files.Read(work.Path), work.Uuid, false));
            if (!isSound)
            {
                data.Finish(work.Id);  // It is an ordinary disconnected disk now, and its errors need a decision.
                throw new Refusal(Codes.Unhealthy, facts: ("path", work.Path));
            }
        }
        var result = await Return(run, linux, files.Read(work.Path));
        data.Finish(work.Id);
        return result;
    }

    /// <summary>The file stands in the list, and a disk that was connected is connected again.</summary>
    private async Task<Result> Return(Run run, ILinux linux, DiskFile file)
    {
        var work = run.Work;
        if (!work.Connect)
        {
            var saved = Entry(work, file, work.Uuid, false);
            data.Save(saved, work.Kind == Kind.Move ? work.Path : null);
            return new(End.Done) { Disk = saved, Distribution = work.Distribution };
        }
        using var gate = await wsl.Gate(run.Tell, default);
        bool ours = await Attach(run, linux, file);
        try { return await Mount(run, linux, file); }
        catch (Refusal refusal) when (ours && !refusal.IsUncertain)
        {
            await Release(run, linux, file.Path, work.Image);
            throw;
        }
    }
}
