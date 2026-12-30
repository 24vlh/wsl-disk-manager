using System.Text;

namespace WslDisks;

[System.Text.Json.Serialization.JsonConverter(typeof(System.Text.Json.Serialization.JsonStringEnumConverter<EntryKind>))]
public enum EntryKind
{
    Folder, File, Link,
    /// <summary>A pipe, a socket or a device. It has no content that could be copied to Windows.</summary>
    Other,
    /// <summary>It is there, but the disk does not give back what it is.</summary>
    Unread
}

/// <summary>One name on a disk.</summary>
/// <param name="Path">From the top of the disk, without a slash at the beginning. Bytes that are no text stand in it as characters of their own, so the path always leads back to the same name.</param>
/// <param name="Size">The length of a file. 0 for everything else.</param>
public sealed record DiskEntry(string Path, EntryKind Kind, long Size = 0, DateTimeOffset Time = default)
{
    /// <summary>Where a link leads.</summary>
    public string? Target { get; init; }
    public string Name => Path[(Path.LastIndexOf('/') + 1)..];
    /// <summary>What Linux keeps beside the content. Only a reader that needs no Linux fills it.</summary>
    public Belongings? Has { get; init; }
}

/// <summary>Everything that Linux keeps about a file beside its name and its content.</summary>
/// <param name="Node">Two names with the same number are one file.</param>
/// <param name="Names">How many names the file has.</param>
/// <param name="Nanoseconds">The time of the last change since 1970.</param>
public sealed record Belongings(long Node, long Names, int Mode, long Owner, long Group, long Nanoseconds, int[]? Device = null)
{
    /// <summary>When Linux last changed anything about the file, also its name or its rights, in seconds since 1970. Nobody can set it.</summary>
    public long Changed { get; init; }
    /// <summary>Further rights and marks, as Linux names them.</summary>
    public IReadOnlyDictionary<string, byte[]> Attributes { get; init; } = new Dictionary<string, byte[]>();
}

/// <summary>What stands in one folder of a disk.</summary>
/// <param name="IsLimited">There are more. The list ends at a sensible number.</param>
public sealed record Listing(DiskEntry[] Entries, bool IsLimited = false)
{
    /// <summary>Linux or Windows was stopped before it finished its last writes, and what was written then can be missing here.</summary>
    public bool IsBehind { get; init; }
}

public sealed record Amount(long Files, long Bytes);

/// <summary>What happens with a file whose name is there already. A file with the same content is never copied again.</summary>
public enum Clash
{
    Refuse,
    /// <summary>The names come back as an answer, and nothing is copied yet.</summary>
    Ask,
    /// <summary>Both stay. The new one gets the date in its name.</summary>
    Both,
    /// <summary>The new one takes the name. The one that was there goes into a folder of its own on the disk and is never deleted.</summary>
    Replace,
    /// <summary>The one that is there stays, and the new one is not copied.</summary>
    Skip
}

/// <summary>What is copied from one disk to another, and where it goes.</summary>
/// <param name="Folder">A folder on the destination. Empty means the disk itself.</param>
/// <param name="Picks">Files and folders, as paths on the source. A folder stands for everything inside. Null means all.</param>
/// <param name="Answers">What the person said about single names. The rest follows Names.</param>
public sealed record CopyChoice(string Folder = "", string[]? Picks = null, Clash Names = Clash.Refuse, IReadOnlyDictionary<string, Clash>? Answers = null);

/// <param name="Time">Seconds since 1970.</param>
public sealed record EntryFacts(EntryKind Kind, long Size, long Time);

/// <summary>One name that both disks have, with different content.</summary>
public sealed record SameName(string Path, EntryFacts New, EntryFacts Old);

/// <param name="More">So many further names are not in the list.</param>
/// <param name="Same">So many files are the same in both places and need no answer.</param>
public sealed record Clashes(SameName[] Names, long More = 0, long Same = 0);

/// <summary>The files of a disk file that nobody uses, read directly by Windows. Nothing is attached, nothing is written, and no Linux is needed.</summary>
public interface IDiskReader : IDisposable
{
    /// <summary>Linux or Windows was stopped before it finished its last writes. What was written then can be missing here. Connecting the disk once finishes them.</summary>
    bool IsBehind { get; }
    /// <summary>The names in a folder. Empty is the top of the disk.</summary>
    DiskEntry[] List(string folder);
    /// <summary>One name with everything that belongs to it, or null when it is not there.</summary>
    DiskEntry? Find(string path);
    /// <summary>Gives the content in order. Parts that hold only zeros are left out, so their place says where each part belongs.</summary>
    void Read(DiskEntry file, Action<long, ReadOnlyMemory<byte>> part, CancellationToken cancel);
}

/// <summary>Names on a Linux disk are bytes. What is no text gets a character of its own, so that a name can stand in a list and still leads back to the same file.</summary>
public static class Names
{
    private const int First = 0x10fe80;
    private static readonly Encoding Strict = new UTF8Encoding(false, true);

    public static string Shown(ReadOnlySpan<byte> name)
    {
        try { return Strict.GetString(name); }
        catch (DecoderFallbackException) { }
        var text = new StringBuilder();
        while (!name.IsEmpty)
        {
            if (Rune.DecodeFromUtf8(name, out var letter, out int used) == System.Buffers.OperationStatus.Done) text.Append(letter.ToString());
            else
            {
                used = 1;
                text.Append(char.ConvertFromUtf32(First + name[0] - 0x80));
            }
            name = name[used..];
        }
        return text.ToString();
    }

    /// <summary>The name for Windows and for a person. A character that stands for a byte becomes a question mark there.</summary>
    public static string Plain(string name) => string.Concat(name.EnumerateRunes().Select(letter => letter.Value is >= First and < First + 128 ? "?" : letter.ToString()));
}
