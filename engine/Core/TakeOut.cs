using System.Text;

namespace WslDisks;

/// <summary>Something that did not come along. Why is link or other for what Windows cannot hold, unread for what the disk does not give back, and gone when a program deleted it meanwhile.</summary>
public sealed record LeftOut(string Path, string Why);

/// <summary>A file or folder whose name Windows does not allow, with the name that it has there.</summary>
public sealed record NewName(string Path, string Name);

public sealed partial class Engine
{
    /// <summary>
    /// Copies files of a disk or of a backup into a new folder on Windows. The folder gets its name only when everything in it is complete and compared, and never replaces anything.
    /// </summary>
    /// <param name="picks">Files and folders as LookInside names them. Null means everything.</param>
    /// <param name="folder">The whole path of the new folder.</param>
    public Task<Result> TakeOut(string path, string[]? picks, string folder, Action<Progress>? progress = null, CancellationToken cancel = default) => Begin(path, folder, () =>
    {
        var file = Usable(path);
        Refusal.Unless(file.Volume is null or { Type: "ext4" }, Codes.NotExt4, facts: ("type", file.Volume?.Type));
        Refusal.Unless(Rules.IsLocal(folder), Codes.NotLocal, facts: ("path", folder));
        _ = new Picked(picks, false);
        // A folder with backups is good enough for ordinary files.
        if (files.Room(folder).Fault is { } fault and not Codes.Protected) throw new Refusal(fault, facts: ("path", folder));
        Refusal.Unless(!files.Exists(folder), Codes.Exists, facts: ("path", folder));
        return new(Guid.NewGuid(), Kind.TakeOut, "check", DateTimeOffset.UtcNow, file.Image!.Value, path, file.Capacity) { FileId = file.FileId, To = folder, Picks = picks };
    }, TakeOut, progress, cancel);

    private async Task<Result> TakeOut(Run run)
    {
        var work = run.Work;
        if (work.Step != "name")
        {
            try
            {
                files.DeleteFolder(work.Bag);  // What an earlier attempt left cannot be compared any more.
                var file = Expect(work.Path, work.Image, work.FileId);
                work = Step(run, "files");
                var taken = file.InUse == true ? await Ask(file, (linux, disk) => Take(run, linux, disk), run.Tell, run.Cancel) : Take(run, file);
                work = Step(run, "name", now => now with { Copy = taken });
            }
            catch (Exception error) when (error is OperationCanceledException or IOException or Refusal)
            {
                files.DeleteFolder(work.Bag);
                data.Finish(work.Id);
                throw;
            }
        }
        if (files.Exists(work.Bag)) files.NameFolder(work.Bag, work.To!);
        data.Finish(work.Id);
        return new(End.Done) { Disk = data.Disk(work.Path), Folder = work.To, Copied = work.Copy };
    }

    private async Task<CopiedFiles> Take(Run run, ILinux linux, DiskPart disk)
    {
        CheckRoom(run.Work.Bag, (await linux.Count(disk, run.Work.Picks, run.Cancel)).Bytes);
        using var taker = new Taker(files, run.Work.Bag);
        await linux.Take(disk, run.Work.Picks, taker, run.Tell, run.Cancel);
        return taker.Taken;
    }

    private CopiedFiles Take(Run run, DiskFile file)
    {
        run.Tell("files");
        using var reader = files.Open(file);
        Expect(reader, run.Work.Picks);
        var picked = new Picked(run.Work.Picks, false);
        long total = Count(reader, picked, run.Cancel).Bytes, done = 0;
        CheckRoom(run.Work.Bag, total);
        using var taker = new Taker(files, run.Work.Bag);
        foreach (var (path, entry) in Walk(reader, picked, run.Cancel))
        {
            if (entry.Kind == EntryKind.Folder) taker.Folder(path);
            else if (entry.Kind != EntryKind.File) taker.Left(path, entry.Kind.ToString().ToLowerInvariant());
            else
            {
                taker.File(path, entry.Size, entry.Time);
                long before = done;
                try
                {
                    string sum = Read(reader, entry, (at, part) =>
                    {
                        taker.Data(at, part);
                        run.Tell("files", Math.Min(before + at + part.Length, total), total);
                    }, run.Cancel);
                    taker.End(sum, entry.Size);
                }
                catch (Refusal refusal) when (refusal.Code == Codes.Read) { taker.Left(path, "unread"); }
                run.Tell("files", Math.Min(done += entry.Size, total), total);
            }
        }
        return taker.Taken;
    }

    /// <summary>Puts files into a folder on Windows, with names that Windows allows.</summary>
    internal sealed class Taker : ITaker, IDisposable
    {
        private const int Shown = 500;
        private readonly IDiskFiles files;
        private readonly Dictionary<string, (string Place, HashSet<string> Used)> folders = [];
        private readonly List<LeftOut> left = [];
        private readonly List<NewName> renamed = [];
        private (INewFile File, string Path, DateTimeOffset Time)? now;
        private long count, bytes, leftCount, renamedCount;

        public Taker(IDiskFiles files, string root)
        {
            this.files = files;
            files.MakeFolder(root);
            folders[""] = (root, new(StringComparer.OrdinalIgnoreCase));
        }

        public CopiedFiles Taken => new(count, bytes) { Left = [.. left], LeftCount = leftCount, Renamed = [.. renamed], RenamedCount = renamedCount };

        public void Folder(string path)
        {
            string place = Place(path);
            files.MakeFolder(place);
            folders[path] = (place, new(StringComparer.OrdinalIgnoreCase));
        }

        public void File(string path, long size, DateTimeOffset time) => now = (files.NewFile(Place(path)), path, time);
        public void Data(long at, ReadOnlyMemory<byte> part) => now!.Value.File.Write(at, part);

        public void End(string sha256, long length)
        {
            var (file, path, time) = now!.Value;
            Refusal.Unless(file.Seal(length, time) == sha256, Codes.Different, facts: ("path", path));
            Dispose();
            count++;
            bytes += length;
        }

        public void Left(string path, string why)
        {
            Dispose();
            if (++leftCount <= Shown) left.Add(new(path, why));
        }

        /// <summary>A file that never got its end does not stay.</summary>
        public void Dispose()
        {
            now?.File.Dispose();
            now = null;
        }

        private string Place(string path)
        {
            var (folder, used) = folders[Picked.Above(path)];
            string name = path[(path.LastIndexOf('/') + 1)..], fit = Fit(name), free = fit;
            // Windows does not tell small letters from capital ones, Linux does.
            for (int number = 2; !used.Add(free); number++) free = $"{System.IO.Path.GetFileNameWithoutExtension(fit)} ({number}){System.IO.Path.GetExtension(fit)}";
            if (free != name && ++renamedCount <= Shown) renamed.Add(new(path, free));
            return Rules.Join(folder, free);
        }

        /// <summary>The nearest name that Windows can hold.</summary>
        internal static string Fit(string name)
        {
            var text = new StringBuilder();
            foreach (char letter in WslDisks.Names.Plain(name)) text.Append(letter < ' ' || "<>:\"/\\|?*".Contains(letter) ? '_' : letter);
            if (text[^1] is '.' or ' ') text[^1] = '_';
            string fit = text.ToString();
            int end = fit.IndexOf('.');
            string stem = end < 0 ? fit : fit[..end];
            return Rules.IsDevice(stem.TrimEnd()) ? stem + "_" + fit[stem.Length..] : fit;
        }
    }
}
