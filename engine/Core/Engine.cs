namespace WslDisks;

/// <summary>What the person chose for a new disk.</summary>
/// <param name="Path">The whole path of the new file on Windows.</param>
/// <param name="Folder">The folder in Linux where the disk appears.</param>
/// <param name="Connect">False leaves the finished disk disconnected.</param>
/// <param name="IsChosen">False when the person chose no Linux and no folder yet. Some Linux has to write the filesystem, but the first connection asks where the disk goes.</param>
public sealed record NewDisk(string Path, long Capacity, Guid Distribution, string Folder, bool Auto = false, bool Connect = true, bool IsChosen = true)
{
    /// <summary>The name in the list, when it says more than the name of the file.</summary>
    public string? Title { get; init; }
}

/// <summary>
/// The operations. Each one looks at what is really there before every step, writes the step down and then does it.
/// So it can run again from the start after any stop, and it never does a step twice.
/// </summary>
public sealed partial class Engine
{
    private readonly IDiskFiles files;
    private readonly IWsl wsl;
    private readonly Data data;

    public Engine(IDiskFiles files, IWsl wsl, string folder) : this(files, wsl, new Data(folder)) { }
    internal Engine(IDiskFiles files, IWsl wsl, Data data) => (this.files, this.wsl, this.data) = (files, wsl, data);

    public SavedDisk[] Disks => data.Disks;
    /// <summary>Operations that stopped halfway, also those of an earlier start.</summary>
    public Work[] Unfinished
    {
        get
        {
            // Work that ended between the two questions did not stop halfway.
            var free = data.Works.Where(work => !data.IsHeld(work.Path)).Select(work => work.Id).ToHashSet();
            return [.. data.Works.Where(work => free.Contains(work.Id))];
        }
    }
    /// <summary>Files of the Data folder that could not be read and were kept under these names.</summary>
    public string[] KeptFiles => data.Kept;

    // Running an operation

    private sealed class Run(Work work, Action<Progress> progress, CancellationToken cancel)
    {
        public Work Work = work;
        public CancellationToken Cancel { get; private set; } = cancel;
        /// <summary>No earlier attempt left a record. So nothing is done yet until this one changes something.</summary>
        public bool IsNew;
        /// <summary>The disk is free, but its Linux did not start, so the folder name is still reserved there.</summary>
        public bool NameWaits;
        public bool Lost;
        /// <summary>A copy of ours that could not be deleted.</summary>
        public string? Left;
        public List<string> Notes = [];
        public List<FolderName> Names = [];
        /// <summary>Names that need an answer before a copy can begin.</summary>
        public Clashes? Clashes;
        /// <summary>Another piece of work of the same person, with a record of its own.</summary>
        public Run For(Work other) => new(other, progress, default);
        private bool mustFinish;
        public void Tell(string step, long done = 0, long total = 0) => Tell(new Progress(step, done, total));
        /// <summary>
        /// Directly before the change after which the work has to finish. Whoever asked to stop until now has ended it here, also in the moment in which the window took its button away.
        /// It never stands where a disk goes back to its place after a stop.
        /// </summary>
        public void MustFinish(string step)
        {
            mustFinish = true;
            Tell(step);
            Cancel.ThrowIfCancellationRequested();
            Cancel = default;  // From here on no Stop counts.
        }
        public void Tell(Progress inner) => progress(inner with { CanStop = !mustFinish });
        public void Hear(Answer answer)
        {
            // Linux reports a lost write only once. So it is kept for the end, whatever happens until then.
            if (answer.Notes is { Length: > 0 } notes) Notes.AddRange(notes.Except(Notes));
            if (answer.Names is { } names) Names.AddRange(names);
        }
    }

    /// <summary>
    /// One operation for a disk at a time, also when the app runs twice. Only when the disk is ours, plan looks at it and says what is to be done.
    /// Every way out ends here, with a result and never with an exception.
    /// </summary>
    private Task<Result> Do(string path, string? to, Func<(Work Work, bool IsNew)> plan, Func<Run, Task<Result>> operation, Action<Progress>? progress, CancellationToken cancel) => Away(async () =>
    {
        Run? run = null;
        IDisposable? held = null;
        Result result;
        try
        {
            held = data.Hold(path, to);
            if (held is null) throw new Refusal(Codes.Working, facts: [("path", path), ("kind", Word(data.WorkAt(path, to)))]);
            var (work, isNew) = plan();
            run = new(work, progress ?? (_ => { }), cancel) { IsNew = isNew };
            result = await operation(run);
        }
        catch (Exception error)
        {
            result = Result.Of(error, cancel.IsCancellationRequested);
        }
        using (held)
        {
            if (run is null) return result;
            try
            {
                if (data.Work(run.Work.Id) is { } left)
                {
                    if (!result.Ok) data.Write(left with { Code = result.Code, Detail = result.Detail });
                    result = result with { Unfinished = left.Id };
                }
            }
            catch (Exception) when (!result.Ok) { }  // The first reason matters more.
            catch (Exception error) { result = Result.Of(error, false); }
            return result with { Clashes = run.Clashes, Lost = run.Lost, Left = run.Left, Notes = [.. result.Notes, .. run.Notes.Except(result.Notes)], Names = [.. run.Names.DistinctBy(name => name.Folder)] };
        }
    });

    /// <summary>
    /// Nothing here works on the thread of a window. A drive can need seconds to wake up, and Windows shows its question for as long as the person thinks.
    /// Progress is told from other threads too.
    /// </summary>
    private static Task<T> Away<T>(Func<Task<T>> work) => Task.Run(work);

    /// <summary>A new operation. Open work knows how the disk was before, and anything else in between would take that away. So the person answers it first.</summary>
    private async Task<Result> Begin(string path, string? to, Func<Work> plan, Func<Run, Task<Result>> operation, Action<Progress>? progress, CancellationToken cancel)
    {
        Work? open = null;
        var result = await Do(path, to, () =>
        {
            open = data.WorkAt(path, to) is { IsDone: false } work ? work : null;
            return open is null ? (plan(), true) : throw new Refusal(Codes.Unfinished, facts: [("path", path), ("kind", Word(open))]);
        }, operation, progress, cancel).ConfigureAwait(false);
        return open is null ? result : result with { Unfinished = open.Id };
    }

    /// <summary>Goes on with work that stopped. It must still be there, and still fit, when the disk is ours. Until then another program may have gone on with it.</summary>
    private async Task<Result> Resume(Guid id, Func<Work, bool> fits, Func<Run, Task<Result>> operation, Action<Progress>? progress, CancellationToken cancel)
    {
        Work Find() => data.Work(id) is { } work && fits(work) ? work : throw new Refusal(Codes.NotAsked);
        Work now;
        try { now = Find(); }
        catch (Exception error) { return Result.Of(error, false); }
        return await Do(now.Path, now.To ?? now.Source, () => (Find(), false), operation, progress, cancel).ConfigureAwait(false);
    }

    private static string? Word(Work? work) => work?.Kind.ToString().ToLowerInvariant();

    private Work Step(Run run, string step, Func<Work, Work>? change = null) => run.Work = data.Write((change?.Invoke(run.Work) ?? run.Work) with { Step = step, Code = "", Detail = "" });

    // Looking

    private DiskFile Usable(string path)
    {
        var file = files.Read(path);
        if (file.Fault is { } fault) throw new Refusal(fault, facts: ("path", path));
        return file;
    }

    /// <summary>The file is still the disk that was meant. A copy has another file ID, a replaced file another disk ID.</summary>
    private DiskFile Expect(string path, Guid image, string? fileId)
    {
        var file = Usable(path);
        Refusal.Unless(file.Image == image && (fileId is null || file.FileId == fileId), Codes.Changed, facts: ("path", path));
        return file;
    }

    private async Task<Distribution> Target(Guid id, CancellationToken cancel)
    {
        var found = (await wsl.Distributions(cancel)).FirstOrDefault(item => item.Id == id) ?? throw new Refusal(Codes.NoLinux);
        Refusal.Unless(found.Version == 2, Codes.NoLinux, facts: ("name", found.Name));
        return found;
    }

    private static void NotSystem(IEnumerable<Distribution> all, string path) =>
        Refusal.Unless(!all.Any(item => Rules.Paths.Equals(item.File, path)), Codes.SystemDisk, facts: ("path", path));

    /// <summary>Another file has the same disk ID and is in use. Linux cannot tell the two apart.</summary>
    private void NoTwin(DiskFile file)
    {
        foreach (var other in data.Disks.Where(disk => disk.Image == file.Image && !Rules.Paths.Equals(disk.Path, file.Path)))
            Refusal.Unless(files.Read(other.Path) is not { InUse: true } twin || twin.Image != file.Image, Codes.Twin, facts: ("path", other.Path));
    }

    // The small changes that every operation is made of

    private async Task<bool> Attach(Run run, ILinux linux, DiskFile file)
    {
        var now = await Shown(linux, file.Image!.Value);
        bool isUsed = Usable(file.Path).InUse == true;
        if (now?.IsAttached == true && isUsed) return false;
        Refusal.Unless(!isUsed, Codes.OpenInWindows, facts: ("path", file.Path));
        if (now is not null) await Replace(run, linux, file);
        run.Tell("attach");
        try { await wsl.Attach(file.Path); }
        catch (Refusal refusal) when (refusal.Code == Codes.Access)
        {
            run.Tell("permit");
            Refusal.Unless(await files.Permit(Expect(file.Path, file.Image.Value, file.FileId)), Codes.Refused, facts: ("path", file.Path));
            await wsl.Attach(file.Path);
        }
        await linux.Wait(file.Image.Value);
        return true;
    }

    /// <summary>
    /// Linux shows a disk with this ID, and nobody uses this file. When something can be read there, it belongs to another file with the same ID, and nothing of that one is touched.
    /// When its drive went away and came back, WSL and Linux keep the old connection until somebody ends it. Only what Linux can read tells the two apart. Without a clear answer nothing is changed.
    /// </summary>
    private async Task Replace(Run run, ILinux linux, DiskFile file)
    {
        var image = file.Image!.Value;
        string state = await linux.Reach(image);
        if (state == "detached") return;
        Refusal.Unless(state != "attached", Codes.Twin, facts: ("path", file.Path));
        Refusal.Unless(state == LinuxDisk.CutOff, Codes.CutOff, facts: ("path", file.Path));
        run.Tell("disconnect");
        var answer = await linux.Disconnect(image, file.Capacity);
        Hear(run, answer);
        if (answer.State == "shared") await LeaveOthers(run, await wsl.Distributions(run.Cancel), linux, image, file.Capacity);
        await Unhook(run, linux, file.Path, image);
    }

    /// <summary>Ends a connection behind which nothing is left, and proves that Linux does not show it any more. No folder shows it now.</summary>
    private async Task Unhook(Run run, ILinux linux, string path, Guid image)
    {
        run.Tell("detach");
        await linux.Ready(image);
        Refusal? said = null;
        // WSL knows its disks by their path. When another file was cut off, it has nothing at this one and changes nothing.
        try { await wsl.Detach(path); }
        catch (Refusal kept) { said = kept; }
        for (int left = said is null ? 40 : 8; await Shown(linux, image) is not null; left--)
        {
            if (left == 0) throw new Refusal(Codes.CutOff, said?.Detail, ("path", path));
            await Task.Delay(Pause);
        }
    }

    private static async Task<LinuxDisk?> Shown(ILinux linux, Guid image) => (await linux.Look([image])).Disks.FirstOrDefault(disk => disk.Image == image && disk.State != "detached");

    /// <summary>Gives the file back to Windows and proves it.</summary>
    private async Task Detach(Run run, ILinux? linux, string path, Guid image)
    {
        if (files.Read(path) is { Fault: null, InUse: false })
        {
            // The file is free also when its drive was away. What Linux still shows of it leaves now, while the file has the path that WSL knows. Otherwise the next connection decides.
            try { if (linux is not null && await Shown(linux, image) is { Folder: null } && await linux.Reach(image) == LinuxDisk.CutOff) await Unhook(run, linux, path, image); }
            catch (Refusal) { }
            return;
        }
        run.Tell("detach");
        if (linux is not null) await linux.Ready(image);
        Refusal? said = null;
        try { await wsl.Detach(path); }
        // WSL takes the disk out first and its own right from the file afterwards. When only the second fails, it refuses although the disk is free. So the file decides.
        catch (Refusal refusal) { said = refusal; }
        for (int left = said is null ? 40 : 8; ; left--)
        {
            var file = files.Read(path);
            if (file.InUse == false || file.Fault is Codes.FileMissing or Codes.DriveMissing) return;
            if (left == 0) throw said ?? new Refusal(Codes.Held, facts: ("path", path));
            await Task.Delay(Pause);
        }
    }

    internal static TimeSpan Pause = TimeSpan.FromMilliseconds(250);

    /// <summary>A refused operation leaves the file as free as it was. What went wrong first is what counts.</summary>
    private async Task Release(Run run, ILinux linux, string path, Guid image)
    {
        try { await Detach(run, linux, path, image); }
        catch (Exception error) when (error is Refusal or IOException or OperationCanceledException) { }
    }

    /// <summary>A disk without a name of its own is called like its file. When the file gets another name on its new drive, the disk still keeps the one that the person knows.</summary>
    private static string? KeptName(string from, string to)
    {
        string name = Path.GetFileNameWithoutExtension(Rules.File(from));
        return name.Equals(Path.GetFileNameWithoutExtension(Rules.File(to)), StringComparison.OrdinalIgnoreCase) ? null : name;
    }

    private SavedDisk Entry(Work work, DiskFile file, Guid? uuid, bool connected)
    {
        var old = data.Disks.FirstOrDefault(disk => Rules.Paths.Equals(disk.Path, work.Path)) ?? data.Disks.FirstOrDefault(disk => Rules.Paths.Equals(disk.Path, file.Path));
        return new(file.Path, file.FileId!, file.Image!.Value, file.Capacity, Rules.Paths.Equals(old?.Path, file.Path) ? old!.Companion : null, uuid ?? old?.Uuid, work.Distribution ?? old?.DistributionId, work.Folder ?? old?.Mount,
            old?.Title ?? (work.Kind == Kind.Create ? work.Title : work.Kind == Kind.Move ? KeptName(work.Path, file.Path) : null), old?.BackupFolder, connected ? DateTimeOffset.UtcNow : old?.LastConnected, connected);
    }

    // Create

    public Task<Result> Create(NewDisk choice, Action<Progress>? progress = null, CancellationToken cancel = default)
    {
        var work = new Work(Guid.NewGuid(), Kind.Create, "check", DateTimeOffset.UtcNow, Guid.NewGuid(), choice.Path, choice.Capacity)
        {
            Uuid = Guid.NewGuid(), Distribution = choice.Distribution, Folder = choice.Folder, Auto = choice.Auto && choice.Connect, Connect = choice.Connect, Saved = choice.IsChosen ? null : new(), Title = choice.Title
        };
        return Begin(work.Path, null, () =>
        {
            if (choice.Title is { } title) Rules.CheckTitle(title);
            return work;
        }, async run =>
        {
            try { return await Create(run, true); }
            catch (Refusal) when (files.Read(work.Path).Image != work.Image && files.Read(work.Part).Fault == Codes.FileMissing)
            {
                data.Finish(work.Id);  // Nothing was made, so there is nothing to continue.
                throw;
            }
        }, progress, cancel);
    }

    /// <summary>Refuses what cannot work, before anything is made. The app can call it while the person types.</summary>
    public void CheckNew(NewDisk choice)
    {
        Rules.CheckFile(choice.Path);
        Rules.CheckFileName(Path.GetFileNameWithoutExtension(Rules.File(choice.Path)));
        Rules.CheckCapacity(choice.Capacity);
        Rules.CheckLinuxFolder(choice.Folder);
        var other = !choice.Connect ? null : data.Disks.FirstOrDefault(disk => disk.DistributionId == choice.Distribution && disk.Connected && Rules.Overlap(disk.Mount, choice.Folder));
        Refusal.Unless(other is null, Codes.Occupied, facts: [("folder", choice.Folder), ("path", other?.Path)]);
        var room = files.Room(Rules.Folder(choice.Path));
        if (room.Fault is { } fault) throw new Refusal(fault, facts: ("path", room.Folder));
        Refusal.Unless(files.Read(choice.Path).Fault == Codes.FileMissing, Codes.Exists, facts: ("path", choice.Path));
        Refusal.Unless(room.Free >= Rules.NewDisk, Codes.NoRoom, facts: [("free", room.Free), ("needed", Rules.NewDisk)]);
    }

    private async Task<Result> Create(Run run, bool first)
    {
        var work = run.Work;
        string folder = work.Folder!;
        if (first) CheckNew(new(work.Path, work.Capacity, work.Distribution!.Value, folder, Connect: work.Connect));
        run.Tell("linux");
        var target = await Target(work.Distribution!.Value, run.Cancel);
        await using var linux = await wsl.Open(target, run.Tell, run.Cancel);
        var missing = await linux.MissingTools();
        if (missing.Length > 0) throw new Refusal(Codes.Tools, facts: [("name", target.Name), ("linux", target.Id), ("manager", await wsl.Manager(target, run.Cancel)), ("tools", string.Join(", ", missing))]);
        if (first && work.Saved is null)
            foreach (var name in await linux.Names([folder]))
                if (name.Folder == folder) Free(name);
        run.Cancel.ThrowIfCancellationRequested();

        work = Step(run, "file", old => old with { DistributionName = target.Name });
        var file = Make(run);
        work = Step(run, "format", old => old with { FileId = file.FileId });
        using (await wsl.Gate(run.Tell, run.Cancel))
        {
            await Attach(run, linux, file);
            // An earlier attempt may have ended right after connecting it. Then only the list is missing.
            if ((await linux.Look([work.Image])).Disks.Any(disk => disk.Image == work.Image && disk.IsConnected)) return await Mount(run, linux, file);
            run.Tell("format");
            try { await linux.Format(work.Image, work.Capacity, folder, work.Uuid!.Value, Rules.Label(work.Path)); }
            catch (Refusal refusal) when (refusal.Code == "content")
            {
                // An earlier attempt was cut off in the middle of formatting. The file is ours and holds nothing yet, so it is made again.
                await Detach(run, linux, work.Path, work.Image);
                files.Delete(Expect(work.Path, work.Image, work.FileId));
                file = Make(run);
                work = Step(run, "format", old => old with { FileId = file.FileId });
                await Attach(run, linux, file);
                await linux.Format(work.Image, work.Capacity, folder, work.Uuid!.Value, Rules.Label(work.Path));
            }
            if (!work.Connect)
            {
                Step(run, "detach");
                await Detach(run, linux, work.Path, work.Image);
                var saved = Entry(work, Expect(work.Path, work.Image, work.FileId), work.Uuid, false);
                if (work.Saved is { } choice) saved = saved with { DistributionId = choice.Distribution, Mount = choice.Folder };
                data.Save(saved);
                data.Finish(work.Id);
                return new(End.Done) { Disk = saved, Distribution = target.Id };
            }
            return await Mount(run, linux, file);
        }
    }

    private static void Free(FolderName name)
    {
        var code = name.State switch { "used" => Codes.Occupied, "files" => Codes.FolderFiles, "line" => Codes.FolderLine, "refused" => Codes.Path, _ => null };
        if (code is not null) throw new Refusal(code, name.Message, ("folder", name.Folder), ("line", name.Line), ("count", name.Count));
    }

    /// <summary>
    /// The new file gets its real name only when Windows finished it. Until then the name belongs to this work alone, so a rest of it can be thrown away.
    /// </summary>
    private DiskFile Make(Run run)
    {
        var work = run.Work;
        run.Tell("file");
        var there = files.Read(work.Path);
        if (there.Fault != Codes.FileMissing)
        {
            Refusal.Unless(there.Image == work.Image, Codes.Exists, facts: ("path", work.Path));
            return there;
        }
        var part = files.Read(work.Part);
        if (part.Fault is not null || part.Image != work.Image || part.Capacity != work.Capacity)
        {
            if (part.Fault != Codes.FileMissing) files.Delete(part);
            files.Create(work.Part, work.Image, work.Capacity);
            part = Expect(work.Part, work.Image, null);
        }
        Refusal.Unless(files.Rename(part, work.Path), Codes.Other);
        return Expect(work.Path, work.Image, part.FileId);
    }

    /// <summary>The last steps of Create, Connect and Move: the disk appears in Linux and stands in the list.</summary>
    private async Task<Result> Mount(Run run, ILinux linux, DiskFile file)
    {
        var work = Step(run, "connect");
        run.Tell("connect");
        await linux.Guard(new(work.Image, work.Capacity, work.Uuid));
        // What is here only once, or while everything is paused, must not come back by itself. Then the wish waits here.
        bool isOnce = work.Once ?? data.Once(work.Image) is not null, isPaused = data.Pause.Since is not null;
        // Linux may be the only one that knows it, and the next line makes it forget.
        if ((isOnce || isPaused) && (await Standing(linux, work.Image)).Auto) data.SetReturns(work.Image, true);
        var answer = await linux.Connect(work.Image, work.Capacity, work.Folder!, work.Uuid, isOnce || isPaused ? false : work.Auto, file.Path);
        run.Hear(answer);
        var saved = Entry(work, file, answer.Uuid ?? work.Uuid, true);
        if (work.Once == true) data.SetOnce(work.Image, work.Saved ?? new());
        data.Save(saved, work.Kind == Kind.Move ? work.Path : null);
        if (work.Once == false) data.SetOnce(work.Image, null);
        data.NameLinux(linux.Target);
        data.FinishNames(work.Image, linux.Target.Id);
        if (isPaused && !isOnce && work.Auto is { } wish) data.SetReturns(work.Image, wish);
        else if (!isOnce && !isPaused) data.SetReturns(work.Image, null);  // From now on Linux knows it.
        if (!work.IsAsked) data.Finish(work.Id);
        return new(End.Done) { Disk = saved, Folder = answer.Folder ?? work.Folder, Distribution = linux.Target.Id, Returns = isOnce ? false : isPaused ? data.Returns(work.Image) == true : answer.Auto };
    }
}
