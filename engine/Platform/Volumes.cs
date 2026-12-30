using System.Buffers.Binary;
using System.Text;

namespace WslDisks;

/// <summary>
/// Reads from a free disk file what it is and which filesystem it holds. It looks only at the lists and the first block (MS-VHDX 2.2, 2.5 and 2.6, then the ext4 superblock) and never changes anything.
/// </summary>
internal static class Volumes
{
    private static readonly Guid Table = new("2dc27766-f623-4200-9d64-115e9bfd4a08");
    private const int MiB = 1 << 20;
    internal static uint Number(ReadOnlySpan<byte> data, int at) => BinaryPrimitives.ReadUInt32LittleEndian(data[at..]);
    internal static ulong Large(ReadOnlySpan<byte> data, int at) => BinaryPrimitives.ReadUInt64LittleEndian(data[at..]);
    internal static void Require(bool condition) { if (!condition) throw new InvalidDataException(); }

    private static readonly Guid Metadata = new("8b7ca206-4790-4b9a-b8fe-575f050f886e"), Parameters = new("caa16737-fa36-4d43-b3b6-33f0aa44e76b"),
        Size = new("2fa54224-cd1b-4876-b211-5dbed83bf4b8"), Identity = new("beca12ab-b2e6-4523-93ef-c309e000c746"), Sector = new("8141bf1d-a96f-4709-ba47-f233a8faab5f");

    /// <summary>What a free disk file says about itself.</summary>
    /// <param name="IsUnfinished">Windows was stopped, as by a power cut, before it finished its last writes. The next one who may change the file finishes them, and a connection does.</param>
    /// <param name="Volume">Null when an unfinished file does not show it yet.</param>
    internal sealed record Facts(bool IsUnfinished, Guid Image, long Capacity, bool IsFixedSize, bool HasParent, Volume? Volume);

    /// <summary>Opens the file so that nobody can write to it meanwhile. That fails while a disk is connected.</summary>
    internal static Facts Read(string path)
    {
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        return Read(file);
    }

    internal static Facts Read(Stream file)
    {
        var plan = Look(file);
        var facts = new Facts(plan.IsUnfinished, plan.Image, plan.Capacity, plan.IsFixedSize, plan.HasParent, null);
        // Only the lists of Windows can be unfinished, never the content. So a filesystem that is plainly there is really there, and nothing else is concluded.
        try { return First() is { } volume && (!plan.IsUnfinished || volume.Type == "ext4") ? facts with { Volume = volume } : facts; }
        catch (InvalidDataException) when (plan.IsUnfinished) { return facts; }

        Volume First()
        {
            // Nothing was ever written to the first block.
            if (Where(Large(Read(file, plan.Table, 8), 0), plan) is not { } block) return new("empty");
            return Filesystem(Read(file, block, 8192), plan.Capacity);
        }
    }

    /// <summary>How the disk lies in its file.</summary>
    /// <param name="Table">Where the list begins that says where each block of the disk is.</param>
    /// <param name="Used">Parts of the file that hold lists, so no block of the disk can be there.</param>
    internal sealed record Plan(bool IsUnfinished, Guid Image, long Capacity, bool IsFixedSize, bool HasParent, long Table, long TableEnd, uint Block, uint Sector, (long Start, long End)[] Used);

    /// <summary>The place of a block of the disk in the file. Null when nothing was written there, and then it reads as zeros.</summary>
    internal static long? Where(ulong entry, Plan plan)
    {
        if ((entry & 7) is 0 or 1 or 2 or 3) return null;
        Require((entry & 0xffff8) == 0 && (entry & 7) == 6);
        long block = (long)(entry & ~0xfffffUL);
        Require(block >= MiB && !plan.Used.Any(range => block >= range.Start && block < range.End));
        return block;
    }

    internal static Plan Look(Stream file)
    {
        Require(Read(file, 0, 8).AsSpan().SequenceEqual("vhdxfile"u8));
        var headers = new[] { Read(file, 65536, 4096), Read(file, 131072, 4096) }.Where(header => IsValid(header, "head"u8)).OrderByDescending(header => Large(header, 8)).ToArray();
        Require(headers.Length > 0 && (headers.Length == 1 || Large(headers[0], 8) != Large(headers[1], 8)));
        bool isUnfinished = new Guid(headers[0].AsSpan(48, 16)) != Guid.Empty;
        var regions = Read(file, 196608, 65536);
        Require(IsValid(regions, "regi"u8) && Number(regions, 8) <= 2047);
        var used = new Dictionary<Guid, (long Start, long End)>();
        for (int i = 0; i < Number(regions, 8); i++)
        {
            int at = 16 + 32 * i;
            long start = (long)Large(regions, at + 16), length = Number(regions, at + 24);
            Require(start >= MiB && start % MiB == 0 && length >= MiB && length % MiB == 0 && start <= file.Length - length);
            Require(used.TryAdd(new Guid(regions.AsSpan(at, 16)), (start, start + length)));
        }
        Require(used.ContainsKey(Table) && used.ContainsKey(Metadata));

        var (from, _) = used[Metadata];
        var list = Read(file, from, 65536);
        Require(list.AsSpan(0, 8).SequenceEqual("metadata"u8) && (list[10] | list[11] << 8) <= 2047);
        byte[] Item(Guid id, int length)
        {
            for (int i = 0; i < (list[10] | list[11] << 8); i++)
                if (new Guid(list.AsSpan(32 + 32 * i, 16)) == id)
                {
                    long at = Number(list, 48 + 32 * i);
                    Require(at >= 65536 && Number(list, 52 + 32 * i) >= length && at + length <= used[Metadata].End - from);
                    return Read(file, from + at, length);
                }
            throw new InvalidDataException();
        }
        var parameters = Item(Parameters, 8);
        uint block = Number(parameters, 0), kind = Number(parameters, 4), sector = Number(Item(Sector, 4), 0);
        long capacity = (long)Large(Item(Size, 8), 0);
        Require(capacity > 0);
        Require(block is >= MiB and <= 256 * MiB && (block & (block - 1)) == 0 && sector is 512 or 4096);
        return new(isUnfinished, new Guid(Item(Identity, 16)), capacity, (kind & 1) != 0, (kind & 2) != 0, used[Table].Start, used[Table].End, block, sector, [.. used.Values]);
    }

    internal static Volume Filesystem(ReadOnlySpan<byte> data, long capacity)
    {
        if (data[510] == 0x55 && data[511] == 0xaa || data.Slice(512, 8).SequenceEqual("EFI PART"u8) || data.Slice(4096, 8).SequenceEqual("EFI PART"u8)) return new("partitioned");
        var super = data[1024..];
        if (super[56] != 0x53 || super[57] != 0xef) return new(data.IndexOfAnyExcept((byte)0) < 0 ? "empty" : "other");
        uint shift = Number(super, 24), features = Number(super, 96);
        ulong blocks = Number(super, 4) | ((features & 128) != 0 ? (ulong)Number(super, 336) << 32 : 0);
        Require(shift <= 6 && blocks > 0 && blocks <= (ulong)capacity >> (10 + (int)shift));
        var id = new Guid(super.Slice(104, 16), bigEndian: true);
        string label = Encoding.UTF8.GetString(super.Slice(120, 16)).Split('\0')[0];
        var (total, available, taken) = Room(super, blocks, (features & 128) != 0);
        return new((features & 0x40) != 0 ? "ext4" : "other", id == Guid.Empty ? null : id, new([.. label.Where(letter => !char.IsControl(letter))]), (long)blocks << (10 + (int)shift), (super[58] & 2) != 0 || Number(super, 404) != 0,
            total << (10 + (int)shift), available << (10 + (int)shift), taken << (10 + (int)shift))
        {
            Written = Number(super, 0x30) is var low && (low | (long)super[0x274] << 32) is > 0 and var seconds ? DateTimeOffset.FromUnixTimeSeconds(seconds) : null,
            LastFolder = Encoding.UTF8.GetString(super.Slice(0x88, 64)).Split('\0')[0] is ['/', _, ..] folder && !folder.Any(char.IsControl) ? folder : null,
            // The free ones are right only when the room is. The first eleven belong to the filesystem itself.
            Files = total is null || Number(super, 0) is var all && Number(super, 0x10) > all ? null : Math.Max(0, (long)Number(super, 0) - Number(super, 0x10) - 11)
        };
    }

    /// <summary>The same numbers as statfs gives for a mounted ext4, in blocks. Linux writes them down when it lets the disk go, so they count only without an open journal.</summary>
    private static (long? Total, long? Available, long? Used) Room(ReadOnlySpan<byte> super, ulong blocks, bool isLarge)
    {
        const uint OpenJournal = 4, Clusters = 0x200;
        ulong Count(ReadOnlySpan<byte> data, int low, int high) => Number(data, low) | (isLarge ? (ulong)Number(data, high) << 32 : 0);
        ulong own = Number(super, 0x248), free = Count(super, 0x0c, 0x158), kept = Count(super, 0x08, 0x154) + Math.Min(blocks / 50, 4096);
        if ((Number(super, 96) & OpenJournal) != 0 || (Number(super, 100) & Clusters) != 0 || own == 0 || own >= blocks || free > blocks - own) return default;
        return ((long)(blocks - own), (long)(free > kept ? free - kept : 0), (long)(blocks - own - free));
    }

    internal static byte[] Read(Stream file, long offset, int count)
    {
        Require(offset >= 0 && offset <= file.Length - count);
        file.Position = offset;
        var data = new byte[count];
        file.ReadExactly(data);
        return data;
    }

    private static bool IsValid(byte[] data, ReadOnlySpan<byte> name)
    {
        if (!data.AsSpan(0, 4).SequenceEqual(name)) return false;
        uint expected = Number(data, 4), sum = uint.MaxValue;
        data.AsSpan(4, 4).Clear();
        foreach (byte value in data)
        {
            sum ^= value;
            for (int i = 0; i < 8; i++) sum = (sum >> 1) ^ ((sum & 1) != 0 ? 0x82f63b78u : 0u);
        }
        return ~sum == expected;
    }
}
