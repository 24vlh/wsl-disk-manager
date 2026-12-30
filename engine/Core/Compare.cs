namespace WslDisks;

/// <summary>How a disk differs from a backup. The lists hold the first names, the numbers count all of them.</summary>
/// <param name="IsSame">Both are the same, byte by byte.</param>
public sealed record Compared(bool IsSame)
{
    /// <summary>Files that only the disk has. A folder stands here itself only when it is empty, and then it ends with a slash.</summary>
    public string[] Added { get; init; } = [];
    public long AddedCount { get; init; }
    /// <summary>Files that only the backup has, in the same way.</summary>
    public string[] Gone { get; init; } = [];
    public long GoneCount { get; init; }
    /// <summary>What both have, with another content, owner or right.</summary>
    public string[] Changed { get; init; } = [];
    public long ChangedCount { get; init; }
    /// <summary>What one of them does not give back.</summary>
    public string[] Unread { get; init; } = [];
    public long UnreadCount { get; init; }
    /// <summary>Every file is the same. Linux only noted something for itself, for example when the disk was last connected.</summary>
    public bool IsOnlyNotes => !IsSame && AddedCount + GoneCount + ChangedCount + UnreadCount == 0;
}

public sealed partial class Engine
{
    /// <summary>
    /// Compares a disk with a backup at a moment that the person chooses, first byte by byte. When that differs, every file is read in both and the names say what is different.
    /// A connected disk leaves Linux for it and goes back afterwards.
    /// </summary>
    public Task<Result> Compare(string path, string backup, Action<Progress>? progress = null, CancellationToken cancel = default) => Begin(path, backup, () =>
    {
        var file = Usable(path);
        var saved = data.Disk(path);
        var kept = Usable(backup);
        Refusal.Unless(!Rules.Paths.Equals(path, backup), Codes.SamePlace, facts: ("path", path));
        foreach (var one in new[] { file, kept }) Refusal.Unless(one.Volume is null or { Type: "ext4" }, Codes.NotExt4, facts: ("type", one.Volume?.Type));
        return new(Guid.NewGuid(), Kind.Compare, "check", DateTimeOffset.UtcNow, file.Image!.Value, path, file.Capacity)
        {
            FileId = file.FileId, Uuid = file.Volume?.Uuid ?? saved?.Uuid, Distribution = saved?.DistributionId, Folder = saved?.Mount, Connect = saved?.Connected == true || file.InUse == true,
            Source = backup, SourceId = kept.FileId
        };
    }, Compare, progress, cancel);

    private async Task<Result> Compare(Run run)
    {
        Compared answer;
        try
        {
            var work = run.Work;
            var file = Expect(work.Path, work.Image, work.FileId);
            if (file.InUse == true || work.Connect && work.Step == "check")
            {
                await Leave(run);
                file = Expect(work.Path, work.Image, work.FileId);
            }
            var kept = files.Read(work.Source!);
            Refusal.Unless(kept.Fault is null && kept.FileId == work.SourceId, kept.Fault ?? Codes.Changed, facts: ("path", work.Source));
            foreach (var one in new[] { file, kept }) Refusal.Unless(one.InUse == false, Codes.InUse, facts: ("path", one.Path));
            Step(run, "compare");
            answer = await IsSame(run, file, kept) ? new(true) : Differ(run, file, kept);
        }
        catch (Exception error) when (error is OperationCanceledException or IOException or Refusal { IsUncertain: false } && data.Work(run.Work.Id) is not null)
        {
            // Nothing was changed, so the disk goes back at once. When that fails too, the record stays.
            try { await Rejoin(run); }
            catch (Exception other) when (other is Refusal or IOException or OperationCanceledException) { }
            throw;
        }
        return await Rejoin(run) with { Compared = answer };
    }

    private async Task<bool> IsSame(Run run, DiskFile file, DiskFile kept)
    {
        if (file.Length != kept.Length) return false;
        if (kept.Offset == 0) return await files.Same(file, kept.Path, done => run.Tell("compare", done, file.Length), run.Cancel) is not null;
        string sum = await files.Digest(file, done => run.Tell("compare", done, file.Length * 2), run.Cancel);
        return await files.Digest(kept, done => run.Tell("compare", file.Length + done, file.Length * 2), run.Cancel) == sum;
    }

    /// <summary>Goes through both at the same time, folder by folder.</summary>
    private Compared Differ(Run run, DiskFile file, DiskFile kept)
    {
        run.Tell("names");
        using IDiskReader now = files.Open(file), then = files.Open(kept);
        long total = Count(now, new(null, true), run.Cancel).Bytes, done = 0;
        List<string> added = [], gone = [], changed = [], unread = [];
        long addedCount = 0, goneCount = 0, changedCount = 0, unreadCount = 0;
        static void Note(List<string> names, ref long count, string path)
        {
            if (++count <= 500) names.Add(path);
        }
        static string Named(DiskEntry entry, string path) => entry.Kind == EntryKind.Folder ? path + "/" : path;
        // A folder that only one of them has counts with every file inside. "1 file is gone" would hide that it held 700.
        void Alone(IDiskReader reader, DiskEntry entry, string path, List<string> names, ref long count)
        {
            long before = count + unreadCount;
            if (entry.Kind == EntryKind.Folder)
            {
                foreach (var (inside, one) in Walk(reader, new([path], true), run.Cancel))
                {
                    if (one.Kind == EntryKind.Unread) Note(unread, ref unreadCount, inside);
                    else if (one.Kind != EntryKind.Folder) Note(names, ref count, inside);
                }
            }
            if (count + unreadCount == before) Note(names, ref count, Named(entry, path));
        }
        var open = new Stack<string>([""]);
        while (open.TryPop(out var folder))
        {
            Dictionary<string, DiskEntry> left, right;
            try { (left, right) = (now.List(folder).ToDictionary(entry => entry.Name), then.List(folder).ToDictionary(entry => entry.Name)); }
            catch (Refusal refusal) when (refusal.Code == Codes.Read)
            {
                Note(unread, ref unreadCount, folder);
                continue;
            }
            foreach (string name in left.Keys.Union(right.Keys).Order(StringComparer.Ordinal))
            {
                run.Cancel.ThrowIfCancellationRequested();
                string path = Picked.Join(folder, name);
                left.TryGetValue(name, out var entry);
                if (!right.TryGetValue(name, out var old)) Alone(now, entry!, path, added, ref addedCount);
                else if (entry is null) Alone(then, old, path, gone, ref goneCount);
                else if (entry.Kind == EntryKind.Unread || old.Kind == EntryKind.Unread) Note(unread, ref unreadCount, path);
                else if (entry.Kind == EntryKind.Folder != (old.Kind == EntryKind.Folder))
                {
                    Alone(now, entry, path, added, ref addedCount);
                    Alone(then, old, path, gone, ref goneCount);
                }
                else
                {
                    try
                    {
                        long before = done;
                        bool isEqual = entry.Kind == old.Kind && entry.Size == old.Size && entry.Target == old.Target && entry.Has?.Mode == old.Has?.Mode && entry.Has?.Owner == old.Has?.Owner && entry.Has?.Group == old.Has?.Group
                            && (entry.Kind != EntryKind.File || Read(now, entry, (at, part) => run.Tell("names", Math.Min(before + at, total), total), run.Cancel) == Read(then, old, null, run.Cancel));
                        if (!isEqual) Note(changed, ref changedCount, Named(entry, path));
                    }
                    catch (Refusal refusal) when (refusal.Code == Codes.Read) { Note(unread, ref unreadCount, path); }
                    run.Tell("names", Math.Min(done += entry.Size, total), total);
                    if (entry.Kind == EntryKind.Folder && old.Kind == EntryKind.Folder) open.Push(path);
                }
            }
        }
        return new(false)
        {
            Added = [.. added], AddedCount = addedCount, Gone = [.. gone], GoneCount = goneCount, Changed = [.. changed], ChangedCount = changedCount, Unread = [.. unread], UnreadCount = unreadCount
        };
    }
}
