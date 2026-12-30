using System.Security.Cryptography;
using System.Text;

namespace WslDisks.Tests;

/// <summary>The files on a disk of the model. A name with / lies in folders, which exist as long as something is in them.</summary>
internal sealed class Tree(Pc.Disk disk, Pc? pc = null) : IDiskReader
{
    public static long Now => DateTimeOffset.UtcNow.ToUnixTimeSeconds();
    public static string Sum(string text) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

    public bool IsBehind => disk.Behind;
    public int Open = 1;
    public void Dispose() => Open = 0;

    public DiskEntry[] List(string folder)
    {
        if (pc?.Stopped == true) throw new Cut();
        string start = folder == "" ? "" : folder + "/";
        if (folder != "" && !disk.Entries.Any(name => name.StartsWith(start, StringComparison.Ordinal))) throw new Refusal(Codes.Gone, facts: ("path", folder));
        return [.. disk.Entries.Where(name => name.StartsWith(start, StringComparison.Ordinal)).Select(name => name[start.Length..].Split('/')[0]).Distinct().Select(name => Find(start + name)!)];
    }

    public DiskEntry? Find(string path)
    {
        if (path == "" || disk.Entries.Any(name => name.StartsWith(path + "/", StringComparison.Ordinal))) return new(path, EntryKind.Folder) { Has = new(1, 2, 0x41ed, 1000, 1000, 0) };
        if (!disk.Entries.Contains(path)) return null;
        if (disk.Links.TryGetValue(path, out var target)) return new(path, EntryKind.Link) { Target = target, Has = new(2, 1, 0xa1ff, 1000, 1000, 0) };
        string twin = disk.Twins.GetValueOrDefault(path, path);
        return new(path, EntryKind.File, disk.Text(path).Length, DateTimeOffset.FromUnixTimeSeconds(1_700_000_000))
            { Has = new(1000 + twin.GetHashCode(StringComparison.Ordinal), disk.Twins.ContainsKey(path) || disk.Twins.ContainsValue(path) ? 2 : 1, disk.Modes.GetValueOrDefault(path, 0x81a4), 1000, 1000, 1_700_000_000L * 1_000_000_000) { Changed = disk.Changed.GetValueOrDefault(path) } };
    }

    public void Read(DiskEntry file, Action<long, ReadOnlyMemory<byte>> part, CancellationToken cancel)
    {
        cancel.ThrowIfCancellationRequested();
        if (disk.Bad.Contains(file.Path)) throw new Refusal(Codes.Read, facts: ("path", file.Path));
        byte[] text = Encoding.UTF8.GetBytes(disk.Text(file.Path));
        part(0, text.AsMemory(0, Math.Min(4, text.Length)));
        if (text.Length > 4) part(4, text.AsMemory(4));
    }

    /// <summary>What is meant, with the name that it gets.</summary>
    public (string From, string To)[] Wanted(CopyChoice choice)
    {
        var picked = new Picked(choice.Picks, choice.Folder == "");
        foreach (var pick in choice.Picks ?? []) if (Find(pick) is null) throw new Refusal(Codes.Gone, facts: ("path", pick));
        return [.. disk.Entries.Order(StringComparer.Ordinal).Where(name => choice.Picks is null || choice.Picks.Any(pick => name == pick || name.StartsWith(pick + "/", StringComparison.Ordinal)))
            .Select(name => (name, Picked.Join(choice.Folder, picked.Base == "" ? name : name[(picked.Base.Length + 1)..])))];
    }
}

/// <summary>A file on Windows while it is written.</summary>
internal sealed class NewText(Pc pc, string path) : INewFile
{
    private readonly MemoryStream text = new();
    private bool isSealed;
    public void Write(long at, ReadOnlyMemory<byte> part)
    {
        text.Position = at;
        text.Write(part.Span);
        pc.Tick("");
    }
    public string Seal(long length, DateTimeOffset time)
    {
        text.SetLength(length);
        pc.Plain[path] = Encoding.UTF8.GetString(text.ToArray());
        isSealed = true;
        pc.Tick("write " + path);
        return pc.WrongSum ? "wrong" : Tree.Sum(pc.Plain[path]);
    }
    public void Dispose() { if (!isSealed && !pc.Stopped) pc.Plain.Remove(path); }
}

/// <summary>The side of Linux that takes files which Windows read from a backup.</summary>
internal sealed class Arrived : IGiver
{
    public readonly Dictionary<string, string> Files = [], Links = [];
    public readonly List<string> Bad = [];
    public bool HasRoot;
    private string? now;
    private readonly StringBuilder text = new();
    public void Entry(string path, DiskEntry entry, string? same = null)
    {
        if (path == "") HasRoot = true;
        else if (entry.Kind == EntryKind.Link) (Files[path], Links[path]) = ("", entry.Target!);
        else if (same is not null) Files[path] = Files[same];
        else if (entry.Kind == EntryKind.File) (now, _) = (path, text.Clear());
    }
    public void Data(long at, ReadOnlyMemory<byte> part) => text.Append('\0', (int)at - text.Length).Append(Encoding.UTF8.GetString(part.Span));
    public void End(string sha256)
    {
        if (Tree.Sum(text.ToString()) != sha256) throw new Refusal(Codes.Different);
        Files[now!] = text.ToString();
    }
    public void Unread(string path) => Bad.Add(path);
}
