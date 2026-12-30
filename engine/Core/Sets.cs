using System.Text.Json;

namespace WslDisks;

/// <summary>How a piece of work with several disks ended, one answer for each of them in their order.</summary>
public sealed record SetResult(BackupSet Set, IReadOnlyList<DiskResult> Disks)
{
    public bool Ok => Disks.Count > 0 && Disks.All(disk => disk.Result.Ok);
}
public sealed record DiskResult(string Path, Result Result);

/// <summary>A set with what is true about each of its backups now.</summary>
public sealed record SetView(BackupSet Set, IReadOnlyList<SetPart> Parts)
{
    public bool IsComplete => Parts.All(part => part.Backup is { Code: "" });
}
/// <param name="Backup">Null when this one is missing.</param>
/// <param name="IsLater">It was tried again after the others, so its files are of another moment.</param>
public sealed record SetPart(SetMember Disk, BackupView? Backup, bool IsLater);

/// <summary>Where every disk belongs, kept outside WSL while WSL is set up again. It names files on Windows, folders in Linux and nothing of what is in them.</summary>
public sealed record DiskList(DateTimeOffset Made, ListedDisk[] Disks)
{
    public const int Format = 1;
    public int Version { get; init; } = Format;
}
/// <param name="Linux">The name of its Linux. After a rebuild a Linux has a new number, so only the name can be recognised.</param>
/// <param name="Returns">It came back by itself after a restart.</param>
public sealed record ListedDisk(string Path, Guid Image, Guid? Uuid, string Title, Guid? Distribution, string? Linux, string? Folder, bool Returns)
{
    /// <summary>The file is there, and it is this disk. Only the app fills it when it reads a list.</summary>
    [System.Text.Json.Serialization.JsonIgnore] public bool IsThere { get; init; } = true;
}

public sealed partial class Engine
{
    /// <summary>
    /// Backs up several disks as they are at one moment. First all of them leave Linux, then one after the other is copied, compared and goes back. If one of them cannot leave, nothing is backed up, because the set would not fit together.
    /// A copy that fails leaves the others as they are.
    /// </summary>
    /// <param name="isLeft">Asked before each copy. A disk that the person leaves out goes back at once.</param>
    public Task<SetResult> BackUpSet(string[] paths, string folder, string name, bool isPortable = false, Next next = Next.Return, Action<string, Progress>? progress = null, Func<string, bool>? isLeft = null, CancellationToken cancel = default) => Away(async () =>
    {
        var set = new BackupSet(Guid.NewGuid(), name.Trim(), DateTimeOffset.UtcNow, []);
        var done = new Dictionary<string, Result>(Rules.Paths);
        SetResult Answer() => new(set, [.. paths.Where(done.ContainsKey).Select(path => new DiskResult(path, done[path]))]);
        try
        {
            Rules.CheckTitle(name);
            var disks = paths.Select(path => data.Disk(path) ?? throw new Refusal(Codes.FileMissing, facts: ("path", path))).ToArray();
            set = set with { Disks = [.. disks.Select(disk => new SetMember(disk.Image, TitleOf(disk), data.HomeOf(disk).Folder))] };
            CheckRoom(Rules.Join(folder, "disk.vhdx"), disks.Sum(disk => files.Read(disk.Path).Length) + Rules.Reserve);
        }
        catch (Exception error)
        {
            var refused = Result.Of(error, false);
            foreach (var path in paths) done[path] = refused;
            return Answer();
        }

        // Two disk files can have the same name in different folders.
        var stems = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var path in paths)
        {
            string plain = Path.GetFileNameWithoutExtension(Rules.File(path)), stem = plain;
            for (int number = 2; !stems.Add(stem); number++) stem = $"{plain}-{number}";
            done[path] = await Backup(path, folder, isPortable, next, null, set, true, step => progress?.Invoke(path, step), cancel, stem);
            if (done[path].Ok) continue;
            foreach (var other in paths.Where(done.ContainsKey)) done[other] = await GiveUp(done[other], done[path].End == End.Stopped);
            return Answer();
        }
        set = set with { Moment = DateTimeOffset.UtcNow };
        try { foreach (var result in done.Values) data.Write(data.Work(result.Unfinished!.Value)! with { Set = set }); }
        catch (Exception error)
        {
            foreach (var path in paths) done[path] = await GiveUp(Result.Of(error, false) with { Unfinished = done[path].Unfinished }, false);
            return Answer();
        }
        foreach (var path in paths)
        {
            var id = done[path].Unfinished!.Value;
            done[path] = cancel.IsCancellationRequested || isLeft?.Invoke(path) == true ? await GiveUp(done[path], true) : await Continue(id, step => progress?.Invoke(path, step), cancel);
            if (!done[path].Ok && done[path].Unfinished is not null) done[path] = await GiveUp(done[path], done[path].End == End.Stopped);
        }
        return Answer();
    });

    private static string TitleOf(SavedDisk disk) => disk.Title ?? Path.GetFileNameWithoutExtension(Rules.File(disk.Path));

    /// <summary>The disk goes back to where it was. When not even that works, its record stays and the person decides.</summary>
    private async Task<Result> GiveUp(Result result, bool isStopped)
    {
        if (result.Ok && isStopped) result = result with { End = End.Stopped, Code = Codes.Cancelled };
        if (result.Unfinished is not { } id || data.Work(id) is not { Set: not null } work || !CanUndo(work)) return result;
        var back = await Undo(id);
        if (result.Ok) result = result with { End = End.Stopped, Code = Codes.Cancelled };
        return result with { Unfinished = back.Unfinished, Lost = result.Lost || back.Lost, Disk = back.Disk ?? result.Disk };
    }

    /// <summary>One more try for a disk of a set. Its backup says that it was made later than the others.</summary>
    public Task<Result> BackUpMissing(Guid set, string path, Action<Progress>? progress = null, CancellationToken cancel = default)
    {
        var others = data.Backups.Where(row => row.Set?.Id == set).ToArray();
        if (others.Length == 0 || data.Disk(path) is not { } disk || others[0].Set!.Disks.All(member => member.Image != disk.Image)) return Task.FromResult(Result.Of(new Refusal(Codes.NotAsked), false));
        string output = others[0].Output;
        return Backup(path, Rules.Folder(output), Rules.IsZip(output), Next.Return, null, others[0].Set, false, progress, cancel);
    }

    public SetView[] Sets()
    {
        var all = Backups();
        return [.. all.Where(view => view.Record.Set is not null).GroupBy(view => view.Record.Set!.Id).Select(group =>
        {
            var set = group.First().Record.Set!;
            return new SetView(set, [.. set.Disks.Select(member =>
            {
                var view = group.Where(item => item.Record.Image == member.Image).OrderBy(item => item.Code != "").FirstOrDefault();
                return new SetPart(member, view, view?.Record.Started > set.Moment);
            })]);
        })];
    }

    // Before and after a new WSL

    private static readonly JsonSerializerOptions Easy = new(JsonSerializerOptions.Web) { WriteIndented = true };

    /// <summary>
    /// Before WSL is set up again: every one of these disks leaves Linux for good, and a list on Windows says where each belongs. What came back by itself does not until BringBack.
    /// A disk that cannot leave now stops here. The ones before it are out already, and the same call goes on.
    /// </summary>
    /// <param name="file">The new list. An older list at this place is replaced, any other file is not.</param>
    public Task<SetResult> PrepareRebuild(string[] paths, string file, Action<string, Progress>? progress = null, CancellationToken cancel = default) => Away(async () =>
    {
        var done = new List<DiskResult>();
        var set = new BackupSet(Guid.NewGuid(), Rules.File(file), DateTimeOffset.UtcNow, []);
        try
        {
            Refusal.Unless(Rules.IsLocal(file) && file.EndsWith(".json", StringComparison.OrdinalIgnoreCase) && Rules.Folder(file).Length > 2, Codes.NotLocal, facts: ("path", file));
            Refusal.Unless(!files.Exists(file) || List(files.Text(file)) is not null, Codes.Exists, facts: ("path", file));
            var before = data.Waiting?.Disks ?? [];
            var known = (await wsl.Distributions(cancel)).ToDictionary(item => item.Id, item => item.Name);
            ListedDisk Row(string path)
            {
                var disk = data.Disk(path) ?? throw new Refusal(Codes.FileMissing, facts: ("path", path));
                var home = data.HomeOf(disk);
                return new(path, disk.Image, disk.Uuid, TitleOf(disk), home.Distribution, home.Distribution is { } id ? known.GetValueOrDefault(id) ?? data.LinuxName(id) : null, home.Folder, data.Returns(disk.Image) == true);
            }
            var rows = paths.Select(Row).ToArray();
            void Write(IEnumerable<ListedDisk> all) => files.Write(file, JsonSerializer.Serialize(new DiskList(DateTimeOffset.UtcNow, [.. all]), Easy));
            Write(rows);  // A place where nothing can be written is found before the first disk leaves.
            for (int at = 0; at < rows.Length; at++)
            {
                var result = await Disconnect(paths[at], true, step => progress?.Invoke(paths[at], step), cancel);
                done.Add(new(paths[at], result));
                if (!result.Ok) break;
                rows[at] = Row(paths[at]);  // Only now is it known whether it came back by itself.
                data.Wait(new(DateTimeOffset.UtcNow, [.. before.Where(row => rows.All(other => other.Image != row.Image)), .. rows[..(at + 1)]]));
            }
            Write(rows);
        }
        catch (Exception error)
        {
            done.Add(new(done.Count < paths.Length ? paths[done.Count] : file, Result.Of(error, cancel.IsCancellationRequested)));
        }
        return new SetResult(set, done);
    });

    /// <summary>The disks that were prepared for a new WSL and that nobody has connected since. Null when there are none.</summary>
    public DiskList? Waiting => data.Waiting is { } list && See(list.Disks.Where(row => data.Disks.FirstOrDefault(disk => disk.Image == row.Image) is not { Connected: true })) is { Length: > 0 } rows ? list with { Disks = rows } : null;

    /// <summary>The person does not want them back in this way. The disks stay in the list as they are.</summary>
    public void EndWaiting() => data.Wait(null);

    /// <summary>Reads a list that PrepareRebuild has written, perhaps on a Windows that is new too. Its disks come into the list of this app and wait to be brought back.</summary>
    public DiskList OpenList(string file)
    {
        var list = List(files.Text(file)) ?? throw new Refusal(Codes.NoList, facts: ("path", file));
        var rows = See(list.Disks);
        foreach (var row in rows.Where(row => row.IsThere && data.Disks.All(disk => disk.Image != row.Image)))
        {
            var disk = Add(row.Path);
            data.Save(disk with { Title = row.Title, Mount = row.Folder, DistributionId = row.Distribution });
            data.SetReturns(row.Image, row.Returns);
        }
        data.Wait(list);
        return list with { Disks = rows };
    }

    private ListedDisk[] See(IEnumerable<ListedDisk> rows) => [.. rows.Select(row =>
    {
        string path = data.Disks.FirstOrDefault(disk => disk.Image == row.Image)?.Path ?? row.Path;
        return row with { Path = path, IsThere = files.Read(path) is { Fault: null } file && file.Image == row.Image };
    })];

    private static DiskList? List(string? text)
    {
        try
        {
            return text is not null && JsonSerializer.Deserialize<DiskList>(text, JsonSerializerOptions.Web) is { Version: DiskList.Format, Disks.Length: > 0 } list
                && list.Disks.All(row => row is { Title: not null } && row.Image != Guid.Empty && Rules.IsLocal(row.Path) && Rules.IsImage(row.Path)) ? list : null;
        }
        catch (JsonException) { return null; }
    }
}
