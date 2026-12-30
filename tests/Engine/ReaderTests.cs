using System.Buffers.Binary;
using System.Diagnostics;
using System.Numerics;
using System.Security.Cryptography;
using static WslDisks.Tests.World;

namespace WslDisks.Tests;

/// <summary>The reader is compared with disks that the real tools of Linux made, in every form that a disk can have.</summary>
[OnlyInLinux]
public sealed class ReaderTests : IDisposable
{
    private readonly string root = Directory.CreateTempSubdirectory("reader-").FullName;
    private string Source => Path.Combine(root, "source");
    private string Raw => Path.Combine(root, "disk");
    /// <summary>.NET cannot delete a file whose name is no text, and some of these are there on purpose.</summary>
    public void Dispose() => Run("rm", "-rf", "--", root);

    private static string Run(string program, params string[] words)
    {
        var start = new ProcessStartInfo(program, words) { RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (string folder in new[] { "/usr/sbin", "/sbin" }) if (File.Exists($"{folder}/{program}")) start.FileName = $"{folder}/{program}";
        using var process = Process.Start(start)!;
        var said = process.StandardError.ReadToEndAsync();
        string text = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        True(process.ExitCode is 0 or 1, $"{program} ended with {process.ExitCode}: {said.Result}{text}");
        return text;
    }

    private static void Sh(string text, string at) => Run("sh", "-ec", $"cd '{at}'; {text}");

    /// <summary>Files of every kind that people have, and those that go wrong first.</summary>
    private void Fill()
    {
        Directory.CreateDirectory(Path.Combine(Source, "a/b"));
        Directory.CreateDirectory(Path.Combine(Source, "many"));
        for (int i = 0; i < 1500; i++) File.WriteAllText(Path.Combine(Source, $"many/a longer name that fills the blocks of a folder {i:0000}"), i % 40 == 0 ? $"{i}" : "");
        var random = new Random(5);
        var big = new byte[9_500_000];
        random.NextBytes(big);
        File.WriteAllBytes(Path.Combine(Source, "a/big"), big);
        File.WriteAllText(Path.Combine(Source, "a/small"), "small");
        File.WriteAllText(Path.Combine(Source, "a/b/empty"), "");
        File.WriteAllText(Path.Combine(Source, "a/b/119"), new string('x', 119));
        // Every second block is a hole, so the map of this file is a tree of its own.
        using (var file = File.OpenWrite(Path.Combine(Source, "a/pieces")))
            for (int i = 0; i < 1200; i++) { file.Position = i * 16384L; file.Write(big.AsSpan(i, 4096)); }
        using (var file = File.OpenWrite(Path.Combine(Source, "a/far"))) { file.Position = 90_000_000; file.Write("end"u8); }
        Sh("""
            ln -s small a/link; ln -s "$(printf 'l%.0s' $(seq 1 200))" a/long; ln a/small a/b/same; mkfifo pipe; chmod 6751 a/small; chmod 1777 a/b
            printf 'a' > 'Fotografii și văi'; python3 -c "open(bytes.fromhex('626164ffc36e616d65'), 'w').write('b')"
            python3 - <<'END'
            import os, struct
            os.setxattr('a/small', 'user.note', b'hello'); os.setxattr('a/small', 'user.more', b'm' * 900); os.setxattr('a', 'user.note', b'')
            rights = struct.pack('<I', 2) + b''.join(struct.pack('<HHI', *item) for item in ((1, 6, 0xffffffff), (2, 4, 1234), (4, 4, 0xffffffff), (16, 6, 0xffffffff), (32, 4, 0xffffffff)))
            os.setxattr('a/big', 'system.posix_acl_access', rights)
            END
            touch -d '2031-05-06 07:08:09.123456789 UTC' a/small; touch -d '1960-01-02 03:04:05 UTC' a/b/119
            """, Source);
    }

    /// <summary>A disk file with small blocks in reverse order, so a wrong map cannot be right by chance.</summary>
    internal static byte[] Vhdx(string raw, Action<byte[]>? change = null)
    {
        const int MiB = 1 << 20;
        using var from = File.OpenRead(raw);
        int count = (int)((from.Length + MiB - 1) / MiB);
        var parts = Enumerable.Range(0, count).Select(i =>
        {
            var part = new byte[MiB];
            from.Position = (long)i * MiB;
            from.ReadAtLeast(part, MiB, false);
            return part.AsSpan().ContainsAnyExcept((byte)0) ? part : null;
        }).ToArray();
        int used = parts.Count(part => part is not null);
        byte[] head = PlatformTests.Image(file =>
        {
            BinaryPrimitives.WriteInt32LittleEndian(file.AsSpan(2 * MiB + 65536), MiB);
            BinaryPrimitives.WriteInt64LittleEndian(file.AsSpan(2 * MiB + 65544), from.Length);
            int place = 3 + used;
            // Behind every 4096 blocks stands an entry that only a dependent disk uses.
            for (int i = 0; i < count; i++) BinaryPrimitives.WriteUInt64LittleEndian(file.AsSpan(MiB + 8 * (i + i / 4096)), parts[i] is null ? 0 : ((ulong)--place << 20) | 6);
            change?.Invoke(file);
        });
        var all = new byte[(3 + used) * (long)MiB];
        head.AsSpan(0, 3 * MiB).CopyTo(all);
        int at = 3 + used;
        foreach (var part in parts.OfType<byte[]>()) part.CopyTo(all, --at * (long)MiB);
        return all;
    }

    private void Make(string size, params string[] options) => Run("mke2fs", ["-q", "-F", "-t", "ext4", "-d", Source, .. options, Raw, size]);

    private DiskReader Open(byte[]? file = null) => new(new MemoryStream(file ?? Vhdx(Raw)), 0, 0);

    private static byte[] Content(IDiskReader disk, DiskEntry entry)
    {
        var data = new byte[entry.Size];
        long next = 0;
        disk.Read(entry, (at, part) =>
        {
            True(at >= next, "The parts are not in order.");
            part.CopyTo(data.AsMemory((int)at));
            next = at + part.Length;
        }, default);
        return data;
    }

    /// <summary>What Python sees in the folder, one line for each name.</summary>
    private Dictionary<string, string> Wanted() => Run("python3", "-c", """
        import hashlib, os, sys
        top = os.fsencode(sys.argv[1])
        def shown(name):
            return name.decode(errors='surrogateescape').translate({0xdc80 + i: chr(0x10fe80 + i) for i in range(128)})
        first = {}
        for folder, folders, files in os.walk(top):
            for name in folders + files:
                path = os.path.join(folder, name)
                info = os.lstat(path)
                kind = {0o040000: 'Folder', 0o100000: 'File', 0o120000: 'Link'}.get(info.st_mode & 0o170000, 'Other')
                marks = {key: os.getxattr(path, key, follow_symlinks=False).hex() for key in os.listxattr(path, follow_symlinks=False) if not key.startswith('security.')}
                what = hashlib.sha256(open(path, 'rb').read()).hexdigest() if kind == 'File' else shown(os.readlink(path)) if kind == 'Link' else ''
                same = first.setdefault(info.st_ino, shown(os.path.relpath(path, top)))
                print(shown(os.path.relpath(path, top)), kind, info.st_mode, info.st_uid, info.st_gid, int(info.st_mtime_ns // 1000000000), info.st_nlink if kind != 'Folder' else 0, sorted(marks.items()), what, sep='\t')
        """, Source).Split('\n', StringSplitOptions.RemoveEmptyEntries).ToDictionary(line => line[..line.IndexOf('\t')]);

    private static Dictionary<string, string> Found(IDiskReader disk)
    {
        var all = new Dictionary<string, string>();
        void Look(string folder)
        {
            foreach (var entry in disk.List(folder))
            {
                var has = entry.Has ?? throw new InvalidOperationException($"{entry.Path} could not be read.");
                string marks = string.Join(", ", has.Attributes.Where(item => !item.Key.StartsWith("security.")).OrderBy(item => item.Key, StringComparer.Ordinal).Select(item => $"('{item.Key}', '{Convert.ToHexStringLower(item.Value)}')"));
                string what = entry.Kind == EntryKind.File ? Convert.ToHexStringLower(SHA256.HashData(Content(disk, entry))) : entry.Target ?? "";
                all[entry.Path] = string.Join('\t', entry.Path, entry.Kind, has.Mode, has.Owner, has.Group, Math.DivRem(has.Nanoseconds, 1_000_000_000).Quotient, entry.Kind == EntryKind.Folder ? 0 : has.Names, $"[{marks}]", what);
                if (entry.Kind == EntryKind.Folder) Look(entry.Path);
            }
        }
        Look("");
        return all;
    }

    private void SameAsLinux(IDiskReader disk, string form)
    {
        Dictionary<string, string> wanted = Wanted(), found = Found(disk);
        foreach (string path in wanted.Keys.Union(found.Keys))
            True(wanted.GetValueOrDefault(path) == found.GetValueOrDefault(path), $"{form}: {wanted.GetValueOrDefault(path) ?? "nothing"} became {found.GetValueOrDefault(path) ?? "nothing"}");
        True(wanted.Count > 1500, "The folder has too few files for this test.");
    }

    public void A_disk_is_read_as_Linux_wrote_it()
    {
        Fill();
        foreach (var (form, options) in new (string, string[])[]
        {
            ("as WSL makes it", ["-b", "4096"]), ("small blocks", ["-b", "1024"]), ("from the time of ext3", ["-b", "1024", "-O", "^extents,^64bit,^metadata_csum,^flex_bg"]), ("ext3 with large blocks", ["-O", "^extents,^64bit,^metadata_csum"]),
            ("small files inside", ["-O", "inline_data", "-I", "512"]), ("groups without a table", ["-b", "1024", "-g", "2048", "-O", "meta_bg,^resize_inode"]), ("short entries", ["-I", "128", "-O", "^metadata_csum"]),
            ("a seed of its own", ["-O", "metadata_csum_seed"])
        })
        {
            // Short entries have no room for parts of a second or for years after 2038.
            if (form == "short entries") Sh("find . -exec touch -h -d '2026-01-02 03:04:05 UTC' {} +", Source);
            Make(form.Contains("small blocks") ? "4200M" : "220M", options);
            if (form == "as WSL makes it") True(Run("e2fsck", "-fyD", Raw).Length > 0, "");  // Linux itself sorts a large folder into a tree.
            using var disk = Open();
            True(!disk.IsBehind, "Everything is written.");
            SameAsLinux(disk, form);
        }
    }

    public void A_large_folder_that_grew_in_Linux_is_read()
    {
        Fill();
        Make("220M", "-b", "4096");
        Run("e2fsck", "-fyD", Raw);
        // Linux makes the tree when a folder outgrows its first block. It leaves the end of the old list there, and the tool above does not.
        byte[] disk = File.ReadAllBytes(Raw);
        int trees = 0;
        foreach (int at in Enumerable.Range(0, disk.Length / 4096).Select(i => i * 4096).Where(at => disk.AsSpan(at + 4, 5).SequenceEqual(new byte[] { 12, 0, 1, 2, (byte)'.' }) && BitConverter.ToUInt16(disk, at + 16) == 4084))
        {
            Same(0u, BitConverter.ToUInt32(disk, at + 4088));
            disk[at + 4088] = 12;
            disk[at + 4091] = 0xde;
            // The sum counts these four bytes and then four zeros, so the difference is the sum of that alone.
            uint change = BitOperations.Crc32C(BitOperations.Crc32C(0u, 0xde00000cu), 0u);
            BitConverter.TryWriteBytes(disk.AsSpan(at + 4092), BitConverter.ToUInt32(disk, at + 4092) ^ change);
            trees++;
        }
        Same(1, trees);
        File.WriteAllBytes(Raw, disk);
        True(Run("e2fsck", "-fn", Raw).Length > 0, "");
        using (var good = Open()) SameAsLinux(good, "grown in Linux");
        // Its own sum still notices a change.
        int root = disk.AsSpan().IndexOf(new byte[] { 12, 0, 0, 0xde }.AsSpan());
        for (int next; root % 4096 != 4088; root += 1 + next) next = disk.AsSpan(root + 1).IndexOf(new byte[] { 12, 0, 0, 0xde }.AsSpan());
        while (BitConverter.ToUInt16(disk, root - 4088 + 16) != 4084) root += 4096;
        disk[root - 4088 + 40] ^= 1;
        File.WriteAllBytes(Raw, disk);
        Same("read", Catch(() => Open().List("many")));
    }

    public void One_name_is_found_and_a_wrong_one_is_not()
    {
        Fill();
        Make("220M");
        using var disk = Open();
        Same("small", System.Text.Encoding.UTF8.GetString(Content(disk, disk.Find("a/b/same")!)));
        Same(disk.Find("a/small")!.Has!.Node, disk.Find("a/b/same")!.Has!.Node);
        Same(null, disk.Find("a/none"));
        Same(null, disk.Find("a/small/none"));
        Same("read", Catch(() => disk.List("a/small")));
        Same(Codes.Gone, Catch(() => disk.List("none")));
        Same("bad??name", Names.Plain(disk.List("").First(entry => entry.Name.StartsWith("bad")).Name));
    }

    public void Owners_devices_and_exact_times_are_read()
    {
        // The tool that fills a disk leaves these out, so they are written one by one.
        File.WriteAllText(Path.Combine(Directory.CreateDirectory(Source).FullName, "one"), "one");
        Make("16M");
        foreach (string change in new[] { "set_inode_field one uid 132072", "set_inode_field one gid 7", "set_inode_field one mtime 0x7fffffff", $"set_inode_field one mtime_extra {(123456789u << 2) | 1}", "mknod disk b 8 17", "mknod wide c 1 1", "set_inode_field wide block[0] 0", "set_inode_field wide block[1] 0x11112c70" })
            Run("debugfs", "-w", "-R", change, Raw);
        using var disk = Open();
        var one = disk.Find("one")!;
        Same((1000L + 2 * 65536, 7L, (0x7fffffffL + (1L << 32)) * 1_000_000_000 + 123456789), (one.Has!.Owner, one.Has.Group, one.Has.Nanoseconds));
        Same(2174, one.Time.Year);
        Same("8 17", string.Join(' ', disk.Find("disk")!.Has!.Device!));
        Same("300 70000", string.Join(' ', disk.Find("wide")!.Has!.Device!));
        Same(EntryKind.Other, disk.Find("wide")!.Kind);
    }

    public void A_disk_inside_a_ZIP_is_read_where_it_lies()
    {
        Fill();
        Make("220M");
        byte[] file = Vhdx(Raw);
        using var disk = new DiskReader(new MemoryStream([.. new byte[39], .. file, .. new byte[500]]), 39, file.Length);
        SameAsLinux(disk, "in a ZIP");
    }

    private static string Catch(Action work)
    {
        try { work(); }
        catch (Refusal refusal) { return refusal.Code; }
        return "";
    }

    public void Damage_ends_in_a_refusal_and_never_in_wrong_content()
    {
        Directory.CreateDirectory(Path.Combine(Source, "folder"));
        var random = new Random(7);
        var data = new byte[400_000];
        random.NextBytes(data);
        File.WriteAllBytes(Path.Combine(Source, "folder/file"), data);
        File.WriteAllText(Path.Combine(Source, "folder/other"), "other");
        // Which blocks a disk of this size gets depends on the Linux. A disk of WSL has the large ones.
        foreach (string block in new[] { "1024", "4096" }) Try(block);

        void Try(string block)
        {
            Make("16M", "-b", block);
            byte[] good = Vhdx(Raw);
            string whole = Convert.ToHexStringLower(SHA256.HashData(data));
            int noticed = 0, content = good.AsSpan().IndexOf(data.AsSpan(0, 64));
            // The two maps of what is taken are filled up with 0xFF to the end of their block. Nobody needs them to read, and with large blocks they are nine of ten bytes.
            int[] written = [.. Enumerable.Range((3 << 20) + 1024, good.Length - (3 << 20) - 1024).Where(i => good[i] is not (0 or 0xFF) && (i < content || i >= content + data.Length))];
            for (int i = 0; i < 400; i++)
            {
                var bad = (byte[])good.Clone();
                // Only in the lists of Linux. Whether the content itself is right is what a backup has its sum for.
                bad[written[random.Next(written.Length)]] ^= (byte)(1 << random.Next(8));
                try
                {
                    using var disk = Open(bad);
                    foreach (var entry in disk.List("folder"))
                        if (entry.Kind == EntryKind.Unread) noticed++;
                        else if (entry.Path == "folder/file") Same(400_000L, entry.Size);
                }
                catch (Refusal refusal) { True(refusal.Code is "read" or Codes.NotExt4, $"{refusal.Code}"); noticed++; }
            }
            True(noticed > 20, $"Only {noticed} of the changes were noticed with blocks of {block} bytes.");
            Same(whole, Convert.ToHexStringLower(SHA256.HashData(Content(Open(good), Open(good).Find("folder/file")!))));
            // The folder itself, one byte after the other.
            int at = good.AsSpan().IndexOf("\u0005\u0001other"u8);
            True(at > 0, "The folder is not where the test looks.");
            for (int i = 0; i < 6; i++)
            {
                var bad = (byte[])good.Clone();
                bad[at + i] ^= 1;
                Same("read", Catch(() => Open(bad).List("folder")));
            }
            foreach (int length in new[] { 0, 1 << 20, (3 << 20) + 5000 }) Same("read", Catch(() => Open(good[..length]).List("folder")));
        }
    }

    /// <summary>An older disk has no sums that would notice a change, so what stands there has to be possible.</summary>
    public void A_disk_without_sums_is_not_believed_when_it_says_the_impossible()
    {
        Directory.CreateDirectory(Path.Combine(Source, "folder"));
        File.WriteAllText(Path.Combine(Source, "folder/file"), new string('x', 100_000));
        File.WriteAllText(Path.Combine(Source, "folder/other"), "other");
        using (var file = File.OpenWrite(Path.Combine(Source, "folder/two"))) { file.Write(new byte[4096].Select(_ => (byte)1).ToArray()); file.Position = 1 << 20; file.Write("end"u8); }
        Make("16M", "-O", "^metadata_csum");
        byte[] good = Vhdx(Raw);
        void ReadAll(byte[] file)
        {
            using var disk = Open(file);
            foreach (string folder in new[] { "", "folder" })
                foreach (var entry in disk.List(folder).Where(entry => entry.Kind == EntryKind.File)) Content(disk, entry);
        }
        Same("", Catch(() => ReadAll(good)));
        // A name with a slash would lead out of the folder that a person chose.
        int name = good.AsSpan().IndexOf("\u0005\u0001other"u8);
        True(name > 0, "The folder is not where the test looks.");
        foreach (byte sign in "/\0"u8.ToArray())
        {
            var bad = (byte[])good.Clone();
            bad[name + 4] = sign;
            Same("read", Catch(() => ReadAll(bad)));
        }
        // A map with one part that says it has five, where only four find room.
        ReadOnlySpan<byte> map = [0x0a, 0xf3, 1, 0, 4, 0];
        int refused = 0;
        for (int at = good.AsSpan().IndexOf(map), next; at >= 0; at = (next = good.AsSpan(at + 1).IndexOf(map)) < 0 ? -1 : at + 1 + next)
        {
            var bad = (byte[])good.Clone();
            bad[at + 2] = 5;
            if (Catch(() => ReadAll(bad)) is { Length: > 0 } code) { Same("read", code); refused++; }
        }
        True(refused >= 3, $"Only {refused} wrong maps were refused.");  // The two folders and the file.
        // Two parts of a file that lie on each other. Nobody could say which of them is right.
        int two = good.AsSpan().IndexOf(new byte[] { 0x0a, 0xf3, 2, 0, 4, 0 });
        True(two > 0, "The file with two parts has no map of its own.");
        var both = (byte[])good.Clone();
        both.AsSpan(two + 24, 4).Clear();
        Same("read", Catch(() => ReadAll(both)));
    }

    public void What_was_not_written_to_its_end_is_told()
    {
        File.WriteAllText(Path.Combine(Directory.CreateDirectory(Source).FullName, "one"), "one");
        Make("16M");
        True(!Open().IsBehind, "");
        True(Open(Vhdx(Raw, file => file[65536 + 48] = file[131072 + 48] = 1)).IsBehind, "Windows did not finish.");
        Run("debugfs", "-w", "-R", "feature needs_recovery", Raw);
        True(Open().IsBehind, "Linux did not finish.");
        Run("mke2fs", "-q", "-F", "-t", "ext4", "-O", "encrypt", Raw, "16M");
        Same(Codes.NotExt4, Catch(() => Open()));
    }
}
