using System.Text;
using System.Text.Json;

namespace WslDisks;

/// <summary>
/// A backup in one file, as earlier versions made it too, format 2. It has exactly two entries without compression: disk.vhdx first, then disk.json with the description. So the disk can be read directly where it lies.
/// </summary>
internal sealed record OldBackup(BackupNote Note, long Offset)
{
    private sealed record Info(int Version, DateTimeOffset Created, Guid Image, Guid Uuid, long Capacity, long Bytes, string Sha256, bool Companion, string Inventory, BackupSet? Set = null);
    private sealed record Member(Guid Image, Guid Uuid, string? Title, string? Mount);
    private sealed record Set(Guid Id, Member[] Members);

    internal static bool IsZip(string path) => path.EndsWith(".zip", StringComparison.OrdinalIgnoreCase);

    /// <summary>A quick look at the first bytes, because a PC holds many ZIP files. A file that cannot be opened is none.</summary>
    internal static bool Begins(string path)
    {
        try
        {
            using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1);
            var head = new byte[39];
            return file.ReadAtLeast(head, head.Length, false) == head.Length && BitConverter.ToUInt32(head) == 0x04034b50 && BitConverter.ToUInt16(head, 26) == 9 && head.AsSpan(30).SequenceEqual("disk.vhdx"u8);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return false; }
    }

    /// <summary>Writes one. The sum of the disk is known only when it is written, so the description comes last.</summary>
    internal static string Write(Stream file, BackupNote note, Func<Stream, string> disk)
    {
        using var zip = new System.IO.Compression.ZipArchive(file, System.IO.Compression.ZipArchiveMode.Create, true);
        string sum;
        using (var place = zip.CreateEntry("disk.vhdx", System.IO.Compression.CompressionLevel.NoCompression).Open()) sum = disk(place);
        var uuid = note.Uuid ?? Guid.Empty;
        string inventory = JsonSerializer.Serialize(new Set(note.Image, [new(note.Image, uuid, note.Title, note.Folder)]));
        using var text = zip.CreateEntry("disk.json", System.IO.Compression.CompressionLevel.NoCompression).Open();
        JsonSerializer.Serialize(text, new Info(2, note.Created, note.Image, uuid, note.Capacity, note.Bytes, sum, false, inventory, note.Set));
        return sum;
    }

    /// <summary>Null when it is another ZIP or a damaged one.</summary>
    internal static OldBackup? Read(Stream file)
    {
        try
        {
            using var zip = new System.IO.Compression.ZipArchive(file, System.IO.Compression.ZipArchiveMode.Read, true);
            if (zip.Entries.Count != 2 || zip.GetEntry("disk.vhdx") is not { } disk || zip.GetEntry("disk.json") is not { Length: > 0 and <= 524288 } description) return null;
            Info? info;
            using (var text = description.Open()) info = JsonSerializer.Deserialize<Info>(text);
            if (info is not { Version: 2, Sha256.Length: 64, Inventory: not null } || info.Image == Guid.Empty || info.Bytes != disk.Length || info.Capacity <= 0) return null;
            var member = JsonSerializer.Deserialize<Set>(info.Inventory)?.Members?.FirstOrDefault(item => item.Image == info.Image);
            // The local header of the first entry stands at the very beginning: 30 bytes, the name and an extra field.
            var head = new byte[30];
            file.Position = 0;
            file.ReadExactly(head);
            int name = BitConverter.ToUInt16(head, 26), extra = BitConverter.ToUInt16(head, 28);
            var title = new byte[name];
            file.ReadExactly(title);
            if (BitConverter.ToUInt32(head) != 0x04034b50 || BitConverter.ToUInt16(head, 8) != 0 || Encoding.UTF8.GetString(title) != "disk.vhdx") return null;
            var note = new BackupNote(BackupNote.Format, BackupNote.Number(info.Sha256), info.Created, info.Image, info.Uuid == Guid.Empty ? null : info.Uuid, info.Capacity, info.Bytes, info.Sha256, member?.Title, member?.Mount, default);
            return new(note with { Set = info.Set }, 30 + name + extra);
        }
        catch (Exception error) when (error is InvalidDataException or JsonException or EndOfStreamException or FormatException or NotSupportedException) { return null; }
    }
}
