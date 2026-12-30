using System.Security.Cryptography;

namespace WslDisks;

/// <summary>The files and folders that are meant, as in the helper. A folder stands for everything inside.</summary>
internal sealed class Picked
{
    private readonly HashSet<string> picks = [], above = [];

    /// <summary>Everything is meant.</summary>
    public bool IsWhole { get; } = true;
    /// <summary>The folder that all of them share. What is copied keeps its path below it.</summary>
    public string Base { get; } = "";

    /// <param name="keepsPath">False when they go into a folder of their own. Then the way to them does not matter.</param>
    public Picked(string[]? paths, bool keepsPath)
    {
        if (paths is null) return;
        Refusal.Unless(paths.Length > 0 && paths.All(path => path != ""), Codes.Path);
        IsWhole = false;
        if (!keepsPath)
        {
            string[] shared = Above(paths[0]).Split('/');
            foreach (var path in paths) shared = [.. shared.Zip(Above(path).Split('/')).TakeWhile(pair => pair.First == pair.Second).Select(pair => pair.First)];
            Base = string.Join('/', shared);
        }
        foreach (var path in paths)
        {
            string name = Base == "" ? path : path[(Base.Length + 1)..];
            picks.Add(name);
            for (int end = name.IndexOf('/'); end > 0; end = name.IndexOf('/', end + 1)) above.Add(name[..end]);
        }
    }

    internal static string Above(string path) => path.LastIndexOf('/') is > 0 and var end ? path[..end] : "";
    internal static string Join(string folder, string name) => folder == "" ? name : name == "" ? folder : $"{folder}/{name}";

    /// <summary>Whether everything below this path is meant, or only a part of it. Null when it stays out.</summary>
    public bool? Wants(string path, bool isWhole) => isWhole || picks.Contains(path) ? true : above.Contains(path) ? false : null;
}

public sealed partial class Engine
{
    /// <summary>
    /// The names in one folder of a disk or of a backup. Nothing is written and nothing stays open, so it can be asked again for every folder that the person opens.
    /// A disk that Linux uses is read there. Everything else Windows reads itself, because WSL writes into every file that it gets.
    /// </summary>
    /// <param name="folder">From the top of the disk. Empty is the top itself.</param>
    public Task<Result> LookInside(string path, string folder = "", CancellationToken cancel = default) => Look(path, reader =>
        new(End.Done) { Listing = Shorten(reader.List(folder)) with { IsBehind = reader.IsBehind } },
        async (linux, disk) => new(End.Done) { Listing = await linux.List(disk, folder, cancel) }, cancel);

    /// <summary>How many files are meant, and how much they hold.</summary>
    /// <param name="picks">Files and folders as LookInside names them. Null means everything.</param>
    public Task<Result> CountInside(string path, string[]? picks = null, CancellationToken cancel = default) => Look(path, reader =>
        new(End.Done) { Amount = Count(reader, new(picks, true), cancel) },
        async (linux, disk) => new(End.Done) { Amount = await linux.Count(disk, picks, cancel) }, cancel);

    /// <summary>Whether the default account can read and write on a connected disk. What it writes for that is gone at once.</summary>
    public Task<Result> Try(string path, CancellationToken cancel = default) => Away(async () =>
    {
        try
        {
            var saved = data.Disk(path) ?? throw new Refusal(Codes.FileMissing, facts: ("path", path));
            await using var linux = await wsl.Open(await Target(saved.DistributionId ?? Guid.Empty, cancel), _ => { }, cancel);
            return new Result(End.Done) { Trial = await linux.Try(saved.Image) };
        }
        catch (Exception error) { return Result.Of(error, cancel.IsCancellationRequested); }
    });

    private const int MostNames = 20_000;
    private static Listing Shorten(DiskEntry[] all) => all.Length <= MostNames ? new(all) : new(all[..MostNames], true);

    private Task<Result> Look(string path, Func<IDiskReader, Result> read, Func<ILinux, DiskPart, Task<Result>> ask, CancellationToken cancel) => Away(async () =>
    {
        try
        {
            var file = Usable(path);
            if (file.InUse == true) return await Ask(file, ask, _ => { }, cancel);
            Refusal.Unless(file.Volume is null or { Type: "ext4" }, Codes.NotExt4, facts: ("type", file.Volume?.Type));
            using var reader = files.Open(file);
            return read(reader);
        }
        catch (Exception error) { return Result.Of(error, cancel.IsCancellationRequested); }
    });

    /// <summary>
    /// Somebody uses the disk. When that is WSL, every Linux of this PC sees it, because all of them share one machine. So one that runs is asked, best the one of the disk.
    /// </summary>
    private async Task<T> Ask<T>(DiskFile file, Func<ILinux, DiskPart, Task<T>> ask, Action<Progress> tell, CancellationToken cancel)
    {
        var all = await wsl.Distributions(cancel);
        NotSystem(all, file.Path);
        var saved = data.Disk(file.Path);
        var target = all.Where(item => item.Version == 2).OrderByDescending(item => item.Running == true).ThenByDescending(item => item.Id == saved?.DistributionId).ThenByDescending(item => item.IsDefault).FirstOrDefault()
            ?? throw new Refusal(Codes.OpenInWindows, facts: ("path", file.Path));
        await using var linux = await wsl.Open(target, tell, cancel);
        bool isThere = (await linux.Look([file.Image!.Value])).Disks.Any(disk => disk.Image == file.Image && disk.IsAttached);
        Refusal.Unless(isThere, Codes.OpenInWindows, facts: ("path", file.Path));
        return await ask(linux, new(file.Image.Value, file.Capacity, saved?.Uuid));
    }

    // What a reader finds

    /// <summary>Everything that is meant, folders before what is in them. What the disk does not give back comes as unread.</summary>
    /// <param name="leave">Names that stay out, with everything inside.</param>
    private static IEnumerable<(string Path, DiskEntry Entry)> Walk(IDiskReader reader, Picked picked, CancellationToken cancel, IReadOnlySet<string>? leave = null)
    {
        var open = new Stack<(string Path, bool IsWhole)>([("", picked.IsWhole)]);
        while (open.TryPop(out var folder))
        {
            DiskEntry[]? inside = null;
            try { inside = reader.List(Picked.Join(picked.Base, folder.Path)); }
            catch (Refusal refusal) when (refusal.Code == Codes.Read && folder.Path != "") { }
            if (inside is null)
            {
                yield return (folder.Path, new(folder.Path, EntryKind.Unread));
                continue;
            }
            var folders = new List<(string, bool)>();
            foreach (var entry in inside.OrderBy(entry => entry.Name, StringComparer.Ordinal))
            {
                cancel.ThrowIfCancellationRequested();
                string path = Picked.Join(folder.Path, entry.Name);
                if (leave?.Contains(path) == true || picked.Wants(path, folder.IsWhole) is not { } isWhole) continue;
                yield return (path, entry);
                if (entry.Kind == EntryKind.Folder) folders.Add((path, isWhole));
            }
            foreach (var next in Enumerable.Reverse(folders)) open.Push(next);
        }
    }

    /// <summary>A file with several names counts its bytes once.</summary>
    private static Amount Count(IDiskReader reader, Picked picked, CancellationToken cancel, IReadOnlySet<string>? leave = null)
    {
        long count = 0, bytes = 0;
        var seen = new HashSet<long>();
        foreach (var (_, entry) in Walk(reader, picked, cancel, leave))
        {
            if (entry.Kind == EntryKind.Folder) continue;
            count++;
            if (entry.Has is not { Names: > 1 } has || seen.Add(has.Node)) bytes += entry.Size;
        }
        return new(count, bytes);
    }

    private static void Expect(IDiskReader reader, string[]? picks)
    {
        foreach (var pick in picks ?? []) Refusal.Unless(reader.Find(pick) is not null, Codes.Gone, facts: ("path", pick));
    }

    private static readonly byte[] Nothing = new byte[1 << 16];

    /// <summary>Gives the content of a file and answers with its SHA-256. Parts that hold only zeros are left out, but they count in the sum.</summary>
    private static string Read(IDiskReader reader, DiskEntry entry, Action<long, ReadOnlyMemory<byte>>? part, CancellationToken cancel)
    {
        using var sum = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        long at = 0;
        void Fill(long until)
        {
            while (at < until)
            {
                int count = (int)Math.Min(until - at, Nothing.Length);
                sum.AppendData(Nothing, 0, count);
                at += count;
            }
        }
        reader.Read(entry, (place, data) =>
        {
            Fill(place);
            sum.AppendData(data.Span);
            at += data.Length;
            part?.Invoke(place, data);
        }, cancel);
        Fill(entry.Size);
        return Convert.ToHexStringLower(sum.GetHashAndReset());
    }
}
