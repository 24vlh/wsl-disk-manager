using System.Buffers.Binary;
using System.Numerics;
using System.Text;

namespace WslDisks;

/// <summary>
/// Reads the files of an ext4 disk file or of a backup without Linux and without attaching it. The format is the one of the Linux kernel, fs/ext4.
/// Every number from the disk is checked before it is used, so a damaged disk ends in a refusal for that one file and never in wrong content.
/// </summary>
internal sealed class DiskReader : IDiskReader
{
    private const uint Sorted = 0x1000, Extents = 0x80000, Inline = 0x10000000, Encrypted = 0x800, InValue = 0x200000;
    private const int Most = 1 << 20, Piece = 1 << 16, Largest = 1 << 20;
    /// <summary>Everything that changes the format and is understood here: types in folders, an open journal, groups without a table of their own, extents, 64 bit, flexible groups, large attributes, a seed for the sums, large folders, small files inside and names without case.</summary>
    private const uint Known = 0x2 | 0x4 | 0x10 | 0x40 | 0x80 | 0x100 | 0x200 | 0x400 | 0x2000 | 0x4000 | 0x8000 | 0x20000;

    private readonly Stream file;
    private readonly Volumes.Plan plan;
    private readonly int blockSize, inodeSize, groupSize, inodesPerGroup;
    private readonly uint firstBlock, features, firstMeta, seed;
    private readonly bool hasSums;
    private readonly long blocks, inodes;
    private readonly Dictionary<long, byte[]> pieces = [];
    private readonly Queue<long> order = [];
    private readonly Dictionary<long, long?> places = [];

    /// <param name="offset">Where the disk begins inside a ZIP. Otherwise 0.</param>
    /// <param name="length">The length of the disk file itself.</param>
    public DiskReader(Stream file, long offset, long length)
    {
        try
        {
            this.file = offset == 0 ? file : new Part(file, offset, length);
            plan = Volumes.Look(this.file);
            Refusal.Unless(!plan.HasParent, Codes.HasParent);
            var super = Bytes(1024, 1024);
            Refusal.Unless(Short(super, 56) == 0xef53, Codes.NotExt4);
            features = Volumes.Number(super, 96);
            Refusal.Unless((features & ~Known) == 0 && (features & 0x42) != 0, Codes.NotExt4, facts: ("features", (features & ~Known).ToString("x")));
            uint shift = Volumes.Number(super, 24);
            Volumes.Require(shift <= 6);
            blockSize = 1024 << (int)shift;
            bool isLarge = (features & 0x80) != 0;
            blocks = Volumes.Number(super, 4) | (isLarge ? (long)Volumes.Number(super, 336) << 32 : 0);
            inodes = Volumes.Number(super, 0);
            firstBlock = Volumes.Number(super, 20);
            inodesPerGroup = checked((int)Volumes.Number(super, 40));
            inodeSize = Volumes.Number(super, 76) == 0 ? 128 : Short(super, 88);
            groupSize = isLarge ? Short(super, 254) : 32;
            firstMeta = (features & 0x10) != 0 ? Volumes.Number(super, 260) : uint.MaxValue;
            Volumes.Require(blocks > 0 && blocks <= plan.Capacity / blockSize && inodesPerGroup > 0 && inodeSize is >= 128 and <= 4096 && BitOperations.IsPow2(inodeSize) && groupSize is >= 32 and <= 1024 && BitOperations.IsPow2(groupSize));
            hasSums = (Volumes.Number(super, 100) & 0x400) != 0;
            seed = (features & 0x2000) != 0 ? Volumes.Number(super, 0x270) : Sum(uint.MaxValue, super.AsSpan(104, 16));
            IsBehind = plan.IsUnfinished || (features & 4) != 0;
        }
        catch (Exception error) when (IsDamage(error)) { throw Damage(""); }
    }

    /// <summary>The disk says something that cannot be true, or it ends too early.</summary>
    private static bool IsDamage(Exception error) => error is InvalidDataException or EndOfStreamException or OverflowException or ArgumentOutOfRangeException or IndexOutOfRangeException;
    private static Refusal Damage(string path) => new("read", facts: ("path", path));

    public bool IsBehind { get; }
    public void Dispose() => file.Dispose();

    // The disk inside the file

    private static int Short(ReadOnlySpan<byte> data, int at) => BinaryPrimitives.ReadUInt16LittleEndian(data[at..]);

    /// <summary>Reads from the disk, across its blocks. Small reads come from memory when they were read before.</summary>
    private byte[] Bytes(long at, int count)
    {
        var data = new byte[count];
        for (int done = 0; done < count;)
        {
            long piece = (at + done) / Piece;
            if (!pieces.TryGetValue(piece, out var held))
            {
                held = new byte[Piece];
                Fill(piece * Piece, held);
                pieces[piece] = held;
                order.Enqueue(piece);
                if (order.Count > 512) pieces.Remove(order.Dequeue());
            }
            int from = (int)((at + done) % Piece), part = Math.Min(Piece - from, count - done);
            held.AsSpan(from, part).CopyTo(data.AsSpan(done));
            done += part;
        }
        return data;
    }

    /// <summary>False when nothing was ever written there, and then the span holds zeros.</summary>
    private bool Fill(long at, Span<byte> data)
    {
        bool isWritten = false;
        while (!data.IsEmpty)
        {
            long block = at / plan.Block;
            int from = (int)(at % plan.Block), part = (int)Math.Min(plan.Block - from, data.Length);
            if (at < plan.Capacity && Place(block) is { } place)
            {
                file.Position = place + from;
                file.ReadExactly(data[..part]);
                isWritten = true;
            }
            else data[..part].Clear();
            at += part;
            data = data[part..];
        }
        return isWritten;
    }

    private long? Place(long block)
    {
        if (places.TryGetValue(block, out var known)) return known;
        // After each chunk stands one entry for a list that only a dependent disk needs.
        long entry = plan.Table + 8 * (block + block / ((1L << 23) * plan.Sector / plan.Block));
        Volumes.Require(entry + 8 <= plan.TableEnd);
        return places[block] = Volumes.Where(Volumes.Large(Volumes.Read(file, entry, 8), 0), plan);
    }

    private byte[] Block(long number)
    {
        Volumes.Require(number > 0 && number < blocks);
        return Bytes(number * blockSize, blockSize);
    }

    /// <summary>The sum that Linux writes beside its own lists.</summary>
    private static uint Sum(uint start, ReadOnlySpan<byte> data)
    {
        int at = 0;
        for (; at + 8 <= data.Length; at += 8) start = BitOperations.Crc32C(start, BinaryPrimitives.ReadUInt64LittleEndian(data[at..]));
        for (; at < data.Length; at++) start = BitOperations.Crc32C(start, data[at]);
        return start;
    }

    // Files

    private sealed record Node(long Number, byte[] Data, uint Seed)
    {
        public int Mode => Short(Data, 0);
        public uint Flags => Volumes.Number(Data, 0x20);
        public long Length => Volumes.Number(Data, 4) | (long)Volumes.Number(Data, 0x6c) << 32;
        public ReadOnlySpan<byte> Map => Data.AsSpan(0x28, 60);
        public int Extra => Data.Length > 128 ? Short(Data, 0x80) : 0;
        public bool IsFolder => (Mode & 0xf000) == 0x4000;
        public bool IsFile => (Mode & 0xf000) == 0x8000;
        public bool IsLink => (Mode & 0xf000) == 0xa000;
    }

    private readonly Dictionary<long, long> tables = [];

    private Node Open(long number)
    {
        Volumes.Require(number > 0 && number <= inodes);
        long group = (number - 1) / inodesPerGroup;
        if (!tables.TryGetValue(group, out long table))
        {
            int perBlock = blockSize / groupSize;
            long list = group / perBlock;
            // With 1 KiB blocks the first one is empty. Where each part of the list lies depends on how the disk was made.
            long at = list < firstMeta ? firstBlock + 1 + list : MetaBlock(list, perBlock);
            var entry = Bytes(at * blockSize + group % perBlock * groupSize, groupSize);
            table = Volumes.Number(entry, 8) | (groupSize >= 64 ? (long)Volumes.Number(entry, 0x28) << 32 : 0);
            Volumes.Require(table > 0 && table < blocks);
            tables[group] = table;
        }
        var data = Bytes(table * blockSize + (number - 1) % inodesPerGroup * inodeSize, inodeSize);
        var own = data.AsSpan();
        uint start = Sum(Sum(seed, BitConverter.GetBytes((uint)number)), own.Slice(0x64, 4));
        if (hasSums)
        {
            bool isLong = inodeSize > 128 && Short(own, 0x80) >= 4;
            uint sum = Sum(Sum(Sum(start, own[..0x7c]), new byte[2]), own[0x7e..128]);
            if (inodeSize > 128)
            {
                sum = Sum(sum, own[128..0x82]);
                sum = isLong ? Sum(Sum(sum, new byte[2]), own[0x84..]) : Sum(sum, own[0x82..]);
            }
            uint written = (uint)Short(own, 0x7c) | (isLong ? (uint)Short(own, 0x82) << 16 : 0);
            Volumes.Require(written == (isLong ? sum : sum & 0xffff));
        }
        var node = new Node(number, data, start);
        Volumes.Require(node.Extra <= inodeSize - 128 && (node.Flags & Encrypted) == 0);
        return node;
    }

    private long MetaBlock(long list, int perBlock)
    {
        long first = list * perBlock * BlocksPerGroup + firstBlock;
        return first + (HasSuper(list * perBlock) ? 1 : 0);
    }

    private long BlocksPerGroup => Volumes.Number(Bytes(1024 + 32, 4), 0);

    /// <summary>With the usual setting a copy of the first block stands only in the groups 0, 1 and the powers of 3, 5 and 7.</summary>
    private bool HasSuper(long group)
    {
        var super = Bytes(1024, 1024);
        if ((Volumes.Number(super, 92) & 0x200) != 0) return group == 0 || group == Volumes.Number(super, 0x24c) || group == Volumes.Number(super, 0x250);
        if ((Volumes.Number(super, 100) & 1) == 0 || group <= 1) return true;
        return new[] { 3, 5, 7 }.Any(root => { long value = root; while (value < group) value *= root; return value == group; });
    }

    /// <summary>The parts of a file that were written: from which of its blocks on, how many, and where they lie on the disk.</summary>
    private IEnumerable<(long From, long Count, long Place)> Parts(Node node)
    {
        if ((node.Flags & Extents) != 0) return Tree(node, node.Map.ToArray(), -1, 0);
        return Old(node);
    }

    private IEnumerable<(long From, long Count, long Place)> Tree(Node node, byte[] data, int depth, long least)
    {
        Volumes.Require(Short(data, 0) == 0xf30a);
        int count = Short(data, 2), room = Short(data, 4), level = Short(data, 6);
        Volumes.Require(count <= room && 12 + 12 * room <= data.Length && (depth < 0 ? level <= 5 : level == depth));
        if (hasSums && depth >= 0) Volumes.Require(12 + 12 * room + 4 <= data.Length && Sum(node.Seed, data.AsSpan(0, 12 + 12 * room)) == Volumes.Number(data, 12 + 12 * room));
        for (int i = 0; i < count; i++)
        {
            int at = 12 + 12 * i;
            long from = Volumes.Number(data, at);
            Volumes.Require(from >= least);
            if (level > 0)
            {
                foreach (var part in Tree(node, Block(Volumes.Number(data, at + 4) | (long)Short(data, at + 8) << 32), level - 1, from))
                {
                    yield return part;
                    least = part.From + part.Count;
                }
                continue;
            }
            int length = Short(data, at + 4);
            long place = Volumes.Number(data, at + 8) | (long)Short(data, at + 6) << 32;
            bool isEmpty = length > 32768;  // The room is there, but nothing was written yet, so it reads as zeros.
            if (isEmpty) length -= 32768;
            Volumes.Require(length > 0 && place > 0 && place <= blocks - length);
            least = from + length;
            if (!isEmpty) yield return (from, length, place);
        }
    }

    /// <summary>Files from the time before extents, as ext2 and ext3 write them.</summary>
    private IEnumerable<(long From, long Count, long Place)> Old(Node node)
    {
        var map = node.Map.ToArray();
        long at = 0, end = (node.Length + blockSize - 1) / blockSize, each = blockSize / 4;
        for (int i = 0; i < 15 && at < end; i++)
            foreach (var part in Under(Volumes.Number(map, 4 * i), Math.Max(0, i - 11))) yield return part;

        IEnumerable<(long, long, long)> Under(long place, int depth)
        {
            long covers = 1;
            for (int i = 0; i < depth; i++) covers *= each;
            if (place == 0) { at += covers; yield break; }
            if (depth == 0)
            {
                Volumes.Require(place < blocks);
                yield return (at++, 1, place);
                yield break;
            }
            var list = Block(place);
            for (int i = 0; i < each && at < end; i++)
                foreach (var part in Under(Volumes.Number(list, 4 * i), depth - 1)) yield return part;
        }
    }

    private void Content(Node node, Action<long, ReadOnlyMemory<byte>> give, CancellationToken cancel)
    {
        long length = node.Length;
        if ((node.Flags & Inline) != 0)
        {
            var small = Small(node);
            Volumes.Require(length <= small.Length);
            if (length > 0) give(0, small.AsMemory(0, (int)length));
            return;
        }
        var buffer = new byte[Largest];
        foreach (var (from, count, place) in Parts(node))
            for (long done = 0; done < count * blockSize; done += buffer.Length)
            {
                cancel.ThrowIfCancellationRequested();
                long at = from * blockSize + done;
                if (at >= length) break;
                int size = (int)Math.Min(Math.Min(buffer.Length, count * blockSize - done), length - at);
                if (Fill(place * blockSize + done, buffer.AsSpan(0, size)) && buffer.AsSpan(0, size).ContainsAnyExcept((byte)0)) give(at, buffer.AsMemory(0, size));
            }
    }

    /// <summary>A small file that stands in its own entry. The first 60 bytes are where the map would be, and the rest is an attribute.</summary>
    private byte[] Small(Node node) => [.. node.Map, .. Own(node).FirstOrDefault(item => item.Name == "system.data").Value ?? []];

    /// <summary>A number whose upper half was added later in another place.</summary>
    private static long Whole(ReadOnlySpan<byte> data, int low, int high) => (uint)Short(data, low) | (uint)Short(data, high) << 16;

    private byte[] Whole(Node node, int most)
    {
        Volumes.Require(node.Length >= 0 && node.Length <= most);
        var data = new byte[node.Length];
        Content(node, (at, part) => part.CopyTo(data.AsMemory((int)at)), default);
        return data;
    }

    // Names

    private IEnumerable<(string Name, long Number)> NamesOf(Node node)
    {
        Volumes.Require(node.IsFolder);
        if ((node.Flags & Inline) != 0)
        {
            // The first four bytes say which folder this one lies in.
            var small = Small(node);
            foreach (var item in NamesOf(small.AsMemory(4, 56), false)) yield return item;
            if (small.Length > 60) foreach (var item in NamesOf(small.AsMemory(60), false)) yield return item;
            yield break;
        }
        Volumes.Require(node.Length % blockSize == 0);
        long next = 0;
        foreach (var (from, count, place) in Parts(node))
        {
            Volumes.Require(from == next);  // A folder has no gaps, so a missing part is damage.
            for (long i = 0; i < count && (from + i) * blockSize < node.Length; i++)
            {
                var block = Block(place + i);
                Volumes.Require(!hasSums || IsRight(node, block));
                foreach (var item in NamesOf(block, true)) yield return item;
            }
            next = from + count;
        }
        Volumes.Require(next * blockSize >= node.Length);
    }

    /// <summary>
    /// The sum at the end of a block of names. In a large folder some blocks hold the tree over the names and have another sum.
    /// Such a block began as a list, and Linux leaves the end of that list in it. So its beginning says what it is, never its end.
    /// </summary>
    private bool IsRight(Node node, byte[] block)
    {
        int tree = (node.Flags & Sorted) == 0 ? 0 : LengthOf(block) == blockSize ? 8 : LengthOf(block) == 12 && LengthOf(block.AsSpan(12)) == blockSize - 12 && Volumes.Number(block, 24) == 0 && block[29] == 8 ? 32 : 0;
        if (tree == 0) return Short(block, blockSize - 8) != 12 || block[blockSize - 5] != 0xde || Volumes.Number(block, blockSize - 12) != 0 || Sum(node.Seed, block.AsSpan(0, blockSize - 12)) == Volumes.Number(block, blockSize - 4);
        int end = tree + 8 * Short(block, tree), used = tree + 8 * Short(block, tree + 2);
        return used <= end && end <= blockSize - 8 && Sum(Sum(Sum(node.Seed, block.AsSpan(0, used)), block.AsSpan(end, 4)), new byte[4]) == Volumes.Number(block, end + 4);
    }

    /// <summary>How far it is to the next name. A block of 64 KB does not fit into the number.</summary>
    private int LengthOf(ReadOnlySpan<byte> name) => blockSize == 65536 && Short(name, 4) is 65535 or 0 ? 65536 : Short(name, 4);

    private static IEnumerable<(string Name, long Number)> NamesOf(ReadOnlyMemory<byte> data, bool isWhole)
    {
        for (int at = 0; at + 8 <= data.Length;)
        {
            var part = data.Span[at..];
            long number = Volumes.Number(part, 0);
            int length = Short(part, 4), name = part[6];
            if (isWhole && data.Length == 65536 && length is 65535 or 0) length = 65536;
            if (!isWhole && length == 0) yield break;
            Volumes.Require(length >= 8 && length % 4 == 0 && length <= part.Length && 8 + name <= length);
            if (number != 0 && name > 0)
            {
                var text = part.Slice(8, name);
                Volumes.Require(!text.ContainsAny((byte)0, (byte)'/'));
                if (!text.SequenceEqual("."u8) && !text.SequenceEqual(".."u8)) yield return (Names.Shown(text), number);
            }
            at += length;
        }
    }

    // Rights and marks

    /// <summary>What stands in the entry of the file itself, behind its fixed part.</summary>
    private List<(string Name, byte[] Value)> Own(Node node)
    {
        int at = 128 + node.Extra;
        return node.Data.Length <= 128 || at + 8 > node.Data.Length || Volumes.Number(node.Data, at) != 0xea020000 ? [] : Marks(node.Data.AsSpan(at + 4), 0);
    }

    private Dictionary<string, byte[]> All(Node node)
    {
        var all = Own(node);
        long place = Volumes.Number(node.Data, 0x68) | (long)Short(node.Data, 0x76) << 32;
        if (place != 0)
        {
            var block = Block(place);
            Volumes.Require(Volumes.Number(block, 0) == 0xea020000);
            all.AddRange(Marks(block, 32));
        }
        var found = new Dictionary<string, byte[]>();
        foreach (var (name, value) in all.Where(item => item.Name != "system.data")) Volumes.Require(found.TryAdd(name, value));
        return found;
    }

    private List<(string Name, byte[] Value)> Marks(ReadOnlySpan<byte> data, int first)
    {
        var found = new List<(string, byte[])>();
        for (int at = first; at + 4 <= data.Length && Volumes.Number(data, at) != 0;)
        {
            Volumes.Require(at + 16 <= data.Length);
            int name = data[at], kind = data[at + 1], from = Short(data, at + 2);
            long node = Volumes.Number(data, at + 4), size = Volumes.Number(data, at + 8);
            Volumes.Require(at + 16 + name <= data.Length && size <= Most);
            byte[] value;
            if (node != 0)
            {
                var other = Open(node);
                Volumes.Require((other.Flags & InValue) != 0 && other.Length == size);
                value = Whole(other, Most);
            }
            else
            {
                Volumes.Require(size == 0 || from + size <= data.Length);
                value = size == 0 ? [] : data.Slice(from, (int)size).ToArray();
            }
            string begins = kind switch { 0 => "", 1 => "user.", 2 => "system.posix_acl_access", 3 => "system.posix_acl_default", 4 => "trusted.", 6 => "security.", 7 => "system.", 8 => "system.richacl", _ => throw new InvalidDataException() };
            found.Add((begins + Encoding.UTF8.GetString(data.Slice(at + 16, name)), kind is 2 or 3 ? Rights(value) : value));
            at += (16 + name + 3) & ~3;
        }
        return found;
    }

    /// <summary>A list of rights is shorter on the disk than what Linux gives to programs, and takes from them.</summary>
    private static byte[] Rights(byte[] value)
    {
        Volumes.Require(value.Length >= 4 && Volumes.Number(value, 0) == 1);
        var all = new MemoryStream();
        all.Write(BitConverter.GetBytes(2));
        for (int at = 4; at < value.Length;)
        {
            Volumes.Require(at + 4 <= value.Length);
            bool hasId = Short(value, at) is 2 or 8;
            Volumes.Require(!hasId || at + 8 <= value.Length);
            all.Write(value.AsSpan(at, 4));
            all.Write(hasId ? value.AsSpan(at + 4, 4) : [255, 255, 255, 255]);
            at += hasId ? 8 : 4;
        }
        return all.ToArray();
    }

    // What the engine asks

    private DiskEntry Entry(string path, long number)
    {
        Node node;
        IReadOnlyDictionary<string, byte[]> marks;
        string? target = null;
        try
        {
            node = Open(number);
            marks = All(node);
            // A short link stands where the map of its blocks would be.
            if (node.IsLink) target = Names.Shown(node.Length < 60 && (node.Flags & (Extents | Inline)) == 0 ? node.Map[..(int)node.Length] : Whole(node, 65536));
        }
        catch (Exception error) when (IsDamage(error)) { return new(path, EntryKind.Unread); }
        var data = node.Data;
        long seconds = (int)Volumes.Number(data, 0x10), more = node.Extra >= 12 ? Volumes.Number(data, 0x88) : 0;
        long time = (seconds + ((more & 3) << 32)) * 1_000_000_000 + (more >> 2);
        int[]? device = null;
        if ((node.Mode & 0xf000) is 0x2000 or 0x6000)
        {
            uint old = Volumes.Number(node.Map, 0), wide = Volumes.Number(node.Map, 4);
            device = old != 0 ? [(int)(old >> 8 & 0xff), (int)(old & 0xff)] : [(int)(wide >> 8 & 0xfff), (int)(wide & 0xff | wide >> 12 & 0xfff00)];
        }
        return new(path, node.IsFolder ? EntryKind.Folder : node.IsFile ? EntryKind.File : node.IsLink ? EntryKind.Link : EntryKind.Other, node.IsFile ? node.Length : 0,
            DateTimeOffset.UnixEpoch.AddTicks(time / 100))
        {
            Target = target,
            Has = new(number, Short(data, 0x1a), node.Mode, Whole(data, 2, 0x78), Whole(data, 0x18, 0x7a), time, device) { Attributes = marks, Changed = (int)Volumes.Number(data, 0x0c) + ((node.Extra >= 8 ? Volumes.Number(data, 0x84) & 3L : 0) << 32) }
        };
    }

    private long? Number(string path)
    {
        long number = 2;
        foreach (string part in path.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            var node = Open(number);
            if (!node.IsFolder) return null;
            if (NamesOf(node).Where(item => item.Name == part).Select(item => (long?)item.Number).FirstOrDefault() is not { } next) return null;
            number = next;
        }
        return number;
    }

    public DiskEntry[] List(string folder)
    {
        try
        {
            long number = Number(folder) ?? throw new Refusal(Codes.Gone, facts: ("path", folder));
            string before = folder.Length == 0 ? "" : folder + "/";
            return [.. NamesOf(Open(number)).Where(item => folder.Length > 0 || item.Name != "lost+found" || NamesOf(Open(item.Number)).Any())
                .Select(item => Entry(before + item.Name, item.Number)).OrderBy(item => item.Name, StringComparer.Ordinal)];
        }
        catch (Exception error) when (IsDamage(error)) { throw Damage(folder); }
    }

    public DiskEntry? Find(string path)
    {
        try { return Number(path) is { } number ? Entry(path, number) : null; }
        catch (Exception error) when (IsDamage(error)) { throw Damage(path); }
    }

    public void Read(DiskEntry entry, Action<long, ReadOnlyMemory<byte>> part, CancellationToken cancel)
    {
        try
        {
            var node = Open(entry.Has?.Node ?? Number(entry.Path) ?? throw new Refusal(Codes.Gone, facts: ("path", entry.Path)));
            Volumes.Require(node.IsFile && node.Length == entry.Size);
            Content(node, part, cancel);
        }
        catch (Exception error) when (IsDamage(error)) { throw Damage(entry.Path); }
    }

    /// <summary>A disk inside a ZIP, as if it were a file of its own.</summary>
    private sealed class Part(Stream file, long offset, long length) : Stream
    {
        public override bool CanRead => true;
        public override bool CanSeek => true;
        public override bool CanWrite => false;
        public override long Length => length;
        public override long Position { get => file.Position - offset; set => file.Position = offset + value; }
        public override int Read(byte[] buffer, int from, int count) => Read(buffer.AsSpan(from, count));
        public override int Read(Span<byte> buffer) => file.Read(buffer[..(int)Math.Clamp(length - Position, 0, buffer.Length)]);
        public override long Seek(long at, SeekOrigin origin) => Position = origin switch { SeekOrigin.Begin => at, SeekOrigin.Current => Position + at, _ => length + at };
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int from, int count) => throw new NotSupportedException();
        public override void Flush() { }
        protected override void Dispose(bool isOpen) { if (isOpen) file.Dispose(); }
    }
}
