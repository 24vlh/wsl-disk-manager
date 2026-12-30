namespace WslDisks;

/// <summary>One place that everything of a disk can go to: another drive of Windows for the disk file itself, or another connected disk for its files.</summary>
/// <param name="Path">The first folder of the drive, or the file of the other disk. On a drive the file still needs a folder of its own.</param>
/// <param name="Free">What fits there now. On a disk whose file still grows, the drive under it counts too.</param>
/// <param name="Missing">How many bytes are too few, or 0. It follows the same rule as the move, so what is offered is not refused later.</param>
/// <param name="IsEmpty">The other disk has no files. It can take over the folder in Linux.</param>
public sealed record Place(string Path, long Free, long Missing, DiskView? Disk = null, bool IsEmpty = false);

/// <param name="Files">Files and folders on the disk, or null while it is not connected.</param>
/// <param name="Bytes">What they take, or null while it is not connected.</param>
/// <param name="FileBytes">What the disk file takes on Windows.</param>
public sealed record Places(long? Files, long? Bytes, long FileBytes, Place[] All);

public sealed partial class Engine
{
    /// <summary>Where everything of this disk can go, each with its room. It only looks.</summary>
    public async Task<Places> Places(string path, CancellationToken cancel = default)
    {
        var seen = await Look(cancel);
        var from = seen.Disks.FirstOrDefault(view => Rules.Paths.Equals(view.Disk.Path, path)) ?? throw new Refusal(Codes.FileMissing, facts: ("path", path));
        var drives = await Away(() => Task.FromResult(files.Drives()));
        long file = from.File.Length;
        long? bytes = from.Linux is { IsConnected: true } linux ? linux.Used : null;
        var places = drives.Where(drive => drive.Fault is null && !drive.Folder[..2].Equals(path[..2], StringComparison.OrdinalIgnoreCase))
            .Select(drive => new Place(drive.Folder, drive.Free, Math.Max(0, file + Rules.Reserve - drive.Free))).ToList();
        foreach (var to in seen.Disks.Where(view => view.State == State.Connected && view.Disk.Image != from.Disk.Image))
        {
            long free = to.Linux!.Available ?? 0;
            if (!to.File.IsFixedSize) free = Math.Min(free, Math.Max(0, (to.Room?.Free ?? 0) - Rules.Reserve - Rules.CopyReserve));
            places.Add(new(to.Disk.Path, free, bytes is { } needed ? Math.Max(0, needed - free) : 0, to, to.Linux.Empty == true));
        }
        return new(from.Linux?.Files, bytes, file, [.. places]);
    }
}
