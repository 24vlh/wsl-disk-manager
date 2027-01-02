namespace WslDisks;

/// <summary>A disk as Linux has to find it. All three must fit before it is touched.</summary>
public sealed record DiskPart(Guid Image, long Capacity, Guid? Uuid);

/// <summary>What was copied and compared.</summary>
/// <param name="Earlier">Seconds since 1970, when an earlier attempt had compared everything already. Null when it was now.</param>
public sealed record CopiedFiles(long Files, long Bytes, string Folder = "", long? Earlier = null)
{
    /// <summary>Files that the destination had already, with the same content. They were not copied again.</summary>
    public long Same { get; init; }
    /// <summary>Files that stayed out because the destination had another one with this name.</summary>
    public long Skipped { get; init; }
    /// <summary>Names that both disks had. The new file stands beside the old one, with <see cref="Stamp"/> in its name. The lists hold the first ones.</summary>
    public string[] Both { get; init; } = [];
    public long BothCount { get; init; }
    public string? Stamp { get; init; }
    /// <summary>Files that took the place of another one. That one lies in the folder <see cref="Aside"/> on the same disk.</summary>
    public string[] Replaced { get; init; } = [];
    public long ReplacedCount { get; init; }
    public string? Aside { get; init; }
    /// <summary>Files that the source could not give back.</summary>
    public string[] Unread { get; init; } = [];
    public long UnreadCount { get; init; }
    /// <summary>Taken out to Windows: what did not come along, and what has another name there.</summary>
    public LeftOut[] Left { get; init; } = [];
    public long LeftCount { get; init; }
    public NewName[] Renamed { get; init; } = [];
    public long RenamedCount { get; init; }
}

/// <summary>A copy that was begun and is not complete. It lies in a hidden folder on the destination.</summary>
public sealed record OpenCopy(Guid Source, string Folder = "");

public sealed partial class Engine
{
    /// <summary>
    /// Copies files of one disk to another one and compares them. The source is only read, and both disks may stay connected and in use.
    /// A disk that is not connected is given to WSL for this work and goes back afterwards. The source can also be a backup or a disk file that is in no list. That one stays as it is, because the app reads it itself.
    /// </summary>
    /// <param name="choice">What is copied, where it goes, and what happens with names that are taken. Without it everything goes into the disk itself, and a taken name is a refusal.</param>
    /// <param name="distribution">The Linux that does the work when none of the two is connected.</param>
    public Task<Result> CopyFiles(string source, string dest, CopyChoice? choice = null, Guid? distribution = null, Action<Progress>? progress = null, CancellationToken cancel = default) => Begin(source, dest, () =>
    {
        choice ??= new();
        _ = new Picked(choice.Picks, choice.Folder == "");
        var from = data.Disk(source);
        var left = Usable(source);
        // WSL writes into every file that it gets. A backup would not be the same any more, and a file outside the list belongs to nobody here.
        bool isRead = left.InUse != true && (from is null || left.IsProtected);
        if (!isRead && from is not null) (from, left) = Known(source);
        Refusal.Unless(left.Volume is null or { Type: "ext4" }, Codes.NotExt4, facts: ("type", left.Volume?.Type));
        var (to, right) = Known(dest);
        Refusal.Unless(isRead || left.Image != to.Image, Codes.Twin, facts: ("path", dest));
        return new(Guid.NewGuid(), Kind.CopyFiles, "check", DateTimeOffset.UtcNow, left.Image!.Value, source, left.Capacity)
        {
            FileId = left.FileId, Uuid = left.Volume?.Uuid ?? from?.Uuid, To = dest, NewImage = to.Image, NewId = right.FileId, NewUuid = right.Volume?.Uuid ?? to.Uuid,
            Folder = choice.Folder, Picks = choice.Picks, Names = choice.Names, Answers = choice.Answers is null ? null : new(choice.Answers), IsRead = isRead,
            Distribution = (to.Connected ? to.DistributionId : from?.Connected == true ? from.DistributionId : null) ?? distribution ?? to.DistributionId ?? from?.DistributionId
        };
    }, CopyFiles, progress, cancel);

    /// <summary>A disk of the list that can be used.</summary>
    private (SavedDisk Saved, DiskFile File) Known(string path)
    {
        var saved = data.Disk(path) ?? throw new Refusal(Codes.FileMissing, facts: ("path", path));
        var file = Expect(path, saved.Image, saved.FileId);
        Refusal.Unless(!file.IsProtected, Codes.Protected, facts: ("path", path));
        Refusal.Unless(file.Volume is null or { Type: "ext4" }, Codes.NotExt4, facts: ("type", file.Volume?.Type));
        NoTwin(file);
        return (saved, file);
    }

    private async Task<Result> CopyFiles(Run run)
    {
        await CopyAll(run);
        await Close(run);
        data.Finish(run.Work.Id);
        return new(End.Done) { Disk = data.Disk(run.Work.To!), Distribution = run.Work.Distribution, Copied = run.Work.Copy };
    }

    /// <summary>Copies and compares every file. An earlier attempt may have done it already.</summary>
    private async Task CopyAll(Run run)
    {
        var work = run.Work;
        if (work.Copy is null)
        {
            CopiedFiles done;
            var from = Expect(work.Path, work.Image, work.FileId);
            var to = Expect(work.To!, work.Made, work.NewId);
            run.Tell("linux");
            await using var linux = await wsl.Open(await Target(work.Distribution ?? Guid.Empty, run.Cancel), run.Tell, run.Cancel);
            DiskPart source = new(work.Image, from.Capacity, work.Uuid), dest = new(work.Made, to.Capacity, work.NewUuid);
            try
            {
                if (work.IsRead) await Lend(run, linux, to); else await Lend(run, linux, from, to);
                // The file on Windows grows with the copy. So the drive must have the room too.
                long room = to.IsFixedSize ? 0 : Math.Max(1, files.Room(Rules.Folder(work.To!)).Free - Rules.Reserve);
                if (work.IsRead) done = await Send(run, linux, from, dest, room);
                else
                {
                    if (run.IsNew && work.Names == Clash.Ask) Settle(run, await linux.Clashes(source, dest, work.Choice, run.Tell, run.Cancel));
                    Step(run, "files");
                    done = await linux.Transfer(source, dest, work.Choice, room, work.Id, run.Tell, run.Cancel);
                }
            }
            catch (Exception error) when (error is OperationCanceledException or Refusal { IsUncertain: false })
            {
                // The disks go back at once. Without a part on the destination nothing was begun, so nothing stays open.
                bool isOpen = !run.IsNew || run.Work.Step == "files" && (await linux.OpenCopies(dest)).Any(part => part.Source == work.Image && part.Folder == work.Inner);
                await GiveBack(run, linux);
                if (!isOpen && work.Kind == Kind.MoveAll) await UndoMoveAll(run, hasPart: false);
                else if (!isOpen) data.Finish(work.Id);
                throw;
            }
            // From here on Linux needs this work no more. It may forget its note about the copy only after this line is written.
            Step(run, "close", now => now with { Copy = done });
        }
    }

    /// <summary>Every taken name needs an answer. Without one the names go back to the person, and nothing is begun.</summary>
    private static void Settle(Run run, Clashes found)
    {
        var open = found.Names.Where(name => run.Work.Answers?.ContainsKey(name.Path) != true).ToArray();
        if (open.Length == 0 && found.More == 0) return;
        run.Clashes = found with { Names = open };
        throw new Refusal(Codes.Names, facts: ("count", open.Length + found.More));
    }

    /// <summary>The files of a backup go to Linux one after the other. The backup itself is never attached.</summary>
    private async Task<CopiedFiles> Send(Run run, ILinux linux, DiskFile from, DiskPart dest, long room)
    {
        var work = run.Work;
        run.Tell("names");
        using var reader = files.Open(from);
        Expect(reader, work.Picks);
        var picked = new Picked(work.Picks, work.Inner == "");
        NamePlan? plan = null;
        HashSet<string> leave = [];
        if (work.Names != Clash.Refuse || !picked.IsWhole) (plan, leave) = await Plan(run, linux, reader, picked, dest);
        long bytes = Count(reader, picked, run.Cancel, leave).Bytes;
        Step(run, "files");
        return await linux.Receive(work.Image, dest, work.Choice, plan, bytes, room, work.Id, giver =>
        {
            if (picked.IsWhole && reader.Find("") is { } top) giver.Entry("", top);
            var sent = new Dictionary<long, string>();
            foreach (var (path, entry) in Walk(reader, picked, run.Cancel, leave))
            {
                if (entry.Kind == EntryKind.Unread) giver.Unread(path);
                else if (entry is not { Kind: EntryKind.File, Has: { } has }) giver.Entry(path, entry);
                else if (has.Names > 1 && sent.TryGetValue(has.Node, out var same)) giver.Entry(path, entry, same);
                else
                {
                    giver.Entry(path, entry);
                    try { giver.End(Read(reader, entry, giver.Data, run.Cancel)); }
                    catch (Refusal refusal) when (refusal.Code == Codes.Read)
                    {
                        giver.Unread(path);
                        continue;
                    }
                    if (has.Names > 1) sent[has.Node] = path;
                }
            }
        }, run.Tell, run.Cancel);
    }

    /// <summary>What happens with every name that the destination has already. Linux says what it has, and the reader compares.</summary>
    private static async Task<(NamePlan Plan, HashSet<string> Leave)> Plan(Run run, ILinux linux, IDiskReader reader, Picked picked, DiskPart dest)
    {
        var work = run.Work;
        var all = Walk(reader, picked, run.Cancel).Where(item => item.Entry.Kind != EntryKind.Unread).ToDictionary(item => item.Path, item => item.Entry);
        var met = await linux.Meets(dest, work.Inner, [.. all.Select(item => item.Value with { Path = item.Key })], run.Tell, run.Cancel);
        var (decided, leave, open, same) = (new Dictionary<string, string>(), new HashSet<string>(), new List<SameName>(), 0);
        foreach (var name in met)
        {
            var entry = all[name.Path];
            bool isSame = entry.Kind == name.Old.Kind && entry.Kind switch
            {
                EntryKind.File => name.Sha256 is { } sum && Try(() => Read(reader, entry, null, run.Cancel)) == sum,
                EntryKind.Link => name.Target == entry.Target,
                _ => true
            };
            var answer = isSame ? Clash.Skip : work.Answers?.GetValueOrDefault(name.Path, work.Names) ?? work.Names;
            if (answer == Clash.Ask) open.Add(new(name.Path, new(entry.Kind, entry.Size, entry.Time.ToUnixTimeSeconds()), name.Old));
            else if (answer == Clash.Skip) leave.Add(name.Path);
            else decided[name.Path] = answer.ToString().ToLowerInvariant();
            Refusal.Unless(answer != Clash.Refuse, Codes.Conflict, facts: ("path", name.Path));
            if (isSame) same++;
        }
        if (open.Count > 0) Settle(run, new([.. open.Take(500)], Math.Max(0, open.Count - 500), same));
        return (new(DateTime.Now.ToString("yyyy-MM-dd HH.mm.ss", System.Globalization.CultureInfo.InvariantCulture), decided, same, leave.Count - same), leave);

        // What the disk does not give back is not the same as anything.
        static string? Try(Func<string> read)
        {
            try { return read(); }
            catch (Refusal refusal) when (refusal.Code == Codes.Read) { return null; }
        }
    }

    /// <summary>Linux forgets its note about the finished copy, and the disks go back. The answer is the time in Linux.</summary>
    private async Task<long> Close(Run run)
    {
        var work = run.Work;
        var to = Expect(work.To!, work.Made, work.NewId);
        run.Tell("linux");
        await using var linux = await wsl.Open(await Target(work.Distribution ?? Guid.Empty, default), run.Tell, default);
        await Lend(run, linux, to);
        long moment = await linux.CloseCopy(work.Image, new(work.Made, to.Capacity, work.NewUuid), work.Inner);
        await GiveBack(run, linux);
        return moment;
    }

    /// <summary>Takes the part off the destination. Files that already have their place stay, because the person may use them.</summary>
    private async Task<Result> UndoCopy(Run run)
    {
        await DropPart(run);
        data.Finish(run.Work.Id);
        return new(End.Done) { Disk = data.Disk(run.Work.To!), CopyOn = run.Work.IsLeft ? data.Disk(run.Work.To!) : null };
    }

    /// <summary>Removes what an interrupted copy left on a disk when nothing here knows that copy any more, for example because another PC made it.</summary>
    public Task<Result> DropRest(string dest, OpenCopy rest, Action<Progress>? progress = null) => Begin(dest, null, () =>
    {
        var (to, file) = Known(dest);
        return new(Guid.NewGuid(), Kind.CopyFiles, "drop", DateTimeOffset.UtcNow, rest.Source, dest, file.Capacity)
        {
            To = dest, NewImage = to.Image, NewId = file.FileId, NewUuid = file.Volume?.Uuid ?? to.Uuid, Folder = rest.Folder, Distribution = to.DistributionId
        };
    }, UndoCopy, progress, default);

    private async Task DropPart(Run run)
    {
        var work = run.Work;
        var to = Expect(work.To!, work.Made, work.NewId);
        run.Tell("linux");
        await using (var linux = await wsl.Open(await Target(work.Distribution ?? Guid.Empty, default), run.Tell, default))
        {
            await Lend(run, linux, to);
            // Written down at once: Linux has no note about the copy any more, and a second try could not know it.
            if (await linux.DropCopy(work.Image, new(work.Made, to.Capacity, work.NewUuid), work.Inner, run.Tell)) Step(run, run.Work.Step, now => now with { IsLeft = true });
        }
        await Close(run);
    }

    /// <summary>Gives free disks to WSL for this work alone. That is written down first, so they go back after any stop.</summary>
    private async Task Lend(Run run, ILinux linux, params DiskFile[] all)
    {
        string[] free = [.. all.Where(file => file.InUse == false).Select(file => file.Path)];
        if (free.Except(run.Work.Lent).Any()) Step(run, run.Work.Step == "check" ? "attach" : run.Work.Step, now => now with { Lent = [.. now.Lent.Union(free)] });
        foreach (var file in all)
        {
            using var gate = await wsl.Gate(run.Tell, run.Cancel);
            await Attach(run, linux, file);
        }
    }

    private async Task GiveBack(Run run, ILinux linux)
    {
        foreach (var path in run.Work.Lent)
        {
            Guid image = path == run.Work.Path ? run.Work.Image : run.Work.Made;
            if (files.Read(path) is not { InUse: true } || (await linux.Look([image])).Disks.Any(disk => disk.Image == image && disk.IsConnected)) continue;
            using var gate = await wsl.Gate(run.Tell, default);
            await Detach(run, linux, path, image);
        }
    }
}
