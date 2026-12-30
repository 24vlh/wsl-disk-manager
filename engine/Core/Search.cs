namespace WslDisks;

public enum Role
{
    Disk,
    /// <summary>It has a description, or lies between backups that have a list. It is never connected.</summary>
    Backup,
    /// <summary>The disk before its size was changed.</summary>
    Old,
    /// <summary>A working name of this engine without a work that knows it. It can look like a whole disk and be only half of one.</summary>
    Rest
}

/// <param name="Note">The description of a backup that can be put back.</param>
public sealed record FoundFile(DiskFile File, Role Role, BackupNote? Note = null)
{
    /// <summary>It can be read and holds a filesystem for Linux, or nobody knows yet what it holds.</summary>
    public bool IsUsable => File is { Fault: null, Volume: null or { Type: "ext4" } };
}

/// <summary>Everything on this PC that belongs to one disk. A rest that is only half a file stands alone, because nobody can say of which disk it is.</summary>
/// <param name="Best">The file to begin with. Null when nothing speaks for one of them.</param>
/// <param name="Why">used, only, last-used, listed or backup. Empty without a best one.</param>
/// <param name="Folder">Where the disk is or was in Linux, when the list, Linux or a backup says so.</param>
/// <param name="Linux">What a running Linux says about a disk that is not in the list, for example after the list was lost.</param>
public sealed record FoundDisk(FoundFile[] Files, string? Best, string Why, SavedDisk? Listed, string? Title, string? Folder, LinuxDisk? Linux = null, Guid? Distribution = null);

/// <param name="Unclear">Files whose content could not be seen. The fault says why. With access, Allow can help.</param>
/// <param name="Systems">Disks of Linux and WSL themselves.</param>
/// <param name="Others">Disks of Windows and other programs, and files that are no disk.</param>
/// <param name="Closed">Folders that this account may not open. A disk in there was not found.</param>
/// <param name="Folders">How many folders were looked at.</param>
/// <param name="Left">What a stop left out. Another search can begin with these places.</param>
public sealed record Findings(FoundDisk[] Disks, DiskFile[] Unclear, int Systems, int Others, int Closed, int Folders, string[] Left);

/// <summary>Where a search is.</summary>
/// <param name="Disks">Files so far that hold a Linux disk, or whose content nobody could see.</param>
/// <param name="New">The file that was found just now. Null when only the folder changed.</param>
public sealed record Looking(string Folder, int Folders, int Disks, int Backups, string? New = null);

public sealed partial class Engine
{
    /// <summary>Looks for disk files and backups and puts together what belongs to the same disk. It only reads. After a stop it says what it found until then.</summary>
    /// <param name="places">Folders and drives. Null means every drive of this PC.</param>
    /// <param name="before">What an earlier search found. It is looked at again, and what the new places add comes to it.</param>
    public Task<Result> Search(string[]? places = null, Findings? before = null, Action<Looking>? looking = null, CancellationToken cancel = default) => Away(async () =>
    {
        var paths = new List<string>(before is null ? [] : [.. before.Disks.SelectMany(disk => disk.Files).Select(found => found.File.Path), .. before.Unclear.Select(file => file.Path)]);
        var walk = new Walk(0, 0, places ?? []);
        var now = new Looking("", before?.Folders ?? 0, 0, 0);
        foreach (string path in paths) now = Count(now, path);
        Result result = new(End.Done);
        Distribution[] systems = [];
        (Distribution Distribution, LinuxDisk Disk)[] seen = [];
        try
        {
            foreach (string place in places ?? []) Refusal.Unless(Rules.IsPlace(place.TrimEnd('\\')), Codes.NotLocal, facts: ("path", place));
            systems = await wsl.Distributions(cancel);
            // Windows cannot say what is on a disk that is in use, but Linux can.
            var look = Look(cancel);
            walk = await files.Find(places, path =>
            {
                paths.Add(path);
                now = Count(now, path) with { New = path };
                looking?.Invoke(now);
            }, (folder, folders) => looking?.Invoke(now = now with { Folder = folder, Folders = (before?.Folders ?? 0) + folders, New = null }), cancel);
            cancel.ThrowIfCancellationRequested();
            seen = (await look).Others;
        }
        catch (Exception error) { result = Result.Of(error, cancel.IsCancellationRequested); }
        try { return result with { Findings = Sort(paths, systems, seen) with { Closed = walk.Closed + (before?.Closed ?? 0), Folders = walk.Folders + (before?.Folders ?? 0), Left = walk.Left } }; }
        catch (Exception error) { return Result.Of(error, false); }

        // Only for the person who waits. The end is put together from everything at once.
        Looking Count(Looking now, string path) => files.Read(path) switch
        {
            { Fault: Codes.NoDisk or Codes.HasParent or Codes.FileMissing or Codes.DriveMissing } or { Volume.Type: not "ext4" } => now,
            var file when IsSwap(file) => now,
            { IsProtected: true } => now with { Backups = now.Backups + 1 },
            _ => now with { Disks = now.Disks + 1 }
        };
    });

    private Findings Sort(IEnumerable<string> paths, Distribution[] all, (Distribution Distribution, LinuxDisk Disk)[] seen)
    {
        var (listed, works) = (data.Disks, data.Works);
        var own = all.SelectMany(item => new[] { item.File, files.Marker(item.Id) }).OfType<string>().ToHashSet(Rules.Paths);
        // Open work names its files itself, and the person answers it there.
        var busy = works.SelectMany(work => new[] { work.Part, work.OnCopy ? work.Kept : null }).OfType<string>().ToHashSet(Rules.Paths);
        var groups = new List<List<FoundFile>>();
        var unclear = new List<DiskFile>();
        int systems = 0, others = 0;
        foreach (string path in paths.Distinct(Rules.Paths))
        {
            if (own.Contains(path)) { systems++; continue; }
            if (busy.Contains(path)) continue;
            var file = files.Read(path);
            var known = listed.FirstOrDefault(disk => Rules.Paths.Equals(disk.Path, path));
            if (file.Fault is Codes.FileMissing or Codes.DriveMissing) continue;  // It went away while the search was going on.
            if (known is null && IsSwap(file) && seen.All(item => item.Disk.Image != file.Image)) { systems++; continue; }
            if (file.Fault is Codes.NoDisk or Codes.HasParent && known is null && !Rules.IsPart(path) || file.Volume is { Type: not "ext4" } && known is null) { others++; continue; }
            var note = file.IsProtected ? BackupNote.Read(files.Description(path)) : null;
            var found = new FoundFile(file, Rules.IsPart(path) ? Role.Rest : file.IsProtected ? Role.Backup : Rules.IsKept(path) ? Role.Old : Role.Disk, note is not null && note.Image == file.Image ? note : null);
            if (file.Image is null && found.Role != Role.Rest) { unclear.Add(file); continue; }
            // One file can show that two groups are the same disk, because a copy may have another disk ID and the same filesystem.
            var same = groups.Where(group => group.Any(other => IsSame(other, found, listed))).ToArray();
            groups.RemoveAll(same.Contains);
            groups.Add([.. same.SelectMany(group => group), found]);
        }
        var disks = new List<FoundDisk>();
        foreach (var group in groups)
        {
            var (from, linux) = seen.FirstOrDefault(item => group.Any(found => found.File.Image == item.Disk.Image));
            // Without Linux, the list or a second file, a disk that is used now could be anything.
            if (linux is null && group is [{ File: { InUse: true, Image: { } image } alone }] && listed.All(disk => disk.Image != image))
            {
                unclear.Add(alone);
                continue;
            }
            var disk = Describe(group, listed);
            disks.Add(linux is null ? disk : disk with { Linux = linux, Distribution = from.Id, Folder = linux.Folder ?? linux.Rule ?? disk.Folder, Title = disk.Title ?? (linux.Label is { Length: > 0 } label ? label : null) });
        }
        return new([.. disks.OrderBy(disk => disk.Listed is null).ThenBy(disk => disk.Title ?? Rules.File(disk.Files[0].File.Path), StringComparer.OrdinalIgnoreCase)], [.. unclear], systems, others, 0, 0, []);
    }

    /// <summary>WSL makes this file for its own memory. A power cut leaves it unfinished in a folder for temporary files, and then its content says nothing.</summary>
    private static bool IsSwap(DiskFile file) => Rules.Paths.Equals(Rules.File(file.Path), "swap.vhdx") && file.Volume is not { Type: "ext4" };

    private static bool IsSame(FoundFile one, FoundFile other, SavedDisk[] listed)
    {
        Guid? Uuid(FoundFile found) => found.File.Volume?.Uuid ?? found.Note?.Uuid ?? listed.FirstOrDefault(disk => disk.Image == found.File.Image)?.Uuid;
        return one.File.Image is { } image && image == other.File.Image || Uuid(one) is { } uuid && uuid != Guid.Empty && uuid == Uuid(other);
    }

    private static FoundDisk Describe(List<FoundFile> group, SavedDisk[] listed)
    {
        var saved = listed.FirstOrDefault(disk => group.Any(found => Rules.Paths.Equals(disk.Path, found.File.Path))) ?? listed.FirstOrDefault(disk => group.Any(found => found.File.Image == disk.Image));
        var ordered = group.OrderBy(found => found.Role).ThenByDescending(found => found.Note?.Created.UtcDateTime ?? found.File.Modified).ToArray();
        var note = ordered.Select(found => found.Note).OfType<BackupNote>().FirstOrDefault();
        var whole = ordered.Where(found => found.Role == Role.Disk && found.IsUsable).ToArray();
        var newest = whole.TakeWhile(found => found.File.Modified == whole[0].File.Modified).ToArray();
        // What was written last holds the newest files. The place in the list only decides between files of the same date.
        var (best, why) = whole.Where(found => found.File.InUse == true).ToArray() is [var used] ? (used, "used")
            : whole.Length == 1 ? (whole[0], "only")
            : newest.Length == 1 ? (newest[0], "last-used")
            : newest.FirstOrDefault(found => Rules.Paths.Equals(found.File.Path, saved?.Path)) is { } row ? (row, "listed")
            : whole.Length == 0 && ordered.FirstOrDefault(found => found.Note is not null) is { } backup ? (backup, "backup") : (null, "");
        return new(ordered, best?.File.Path, why, saved, saved?.Title ?? note?.Title ?? ordered.Select(found => found.File.Volume?.Label).FirstOrDefault(label => !string.IsNullOrEmpty(label)), saved?.Mount ?? note?.Folder);
    }

    /// <summary>
    /// Deletes a rest that no work knows any more. When it looks like a disk, another whole file of the same disk must be there, or the person has said yes to losing it.
    /// </summary>
    /// <param name="fileId">The file that the person saw. Another one with this name stays.</param>
    /// <param name="stays">Another file of the same disk, as Search found it.</param>
    public Task<Result> DeleteRest(string path, string fileId, string? stays = null, bool accepted = false) => Begin(path, null, () =>
    {
        Refusal.Unless(Rules.IsLocal(path) && Rules.IsPart(path), Codes.Protected, facts: ("path", path));
        Refusal.Unless(!data.Works.Any(work => Rules.Paths.Equals(work.Part, path)), Codes.Unfinished, facts: ("path", path));
        var file = files.Read(path);
        Refusal.Unless(!file.IsUnread, file.Fault ?? "", facts: ("path", path));
        Refusal.Unless(file.FileId == fileId, Codes.Changed, facts: ("path", path));
        Refusal.Unless(file.InUse != true, Codes.InUse, facts: ("path", path));
        if (file.Image is { } image && !accepted)
            Refusal.Unless(stays is not null && !Rules.IsPart(stays) && files.Read(stays) is { Fault: null } other && other.Image == image, Codes.NeedsBackup, facts: ("path", path));
        return new(Guid.NewGuid(), Kind.Verify, "delete", DateTimeOffset.UtcNow, file.Image ?? Guid.Empty, path, file.Capacity) { FileId = fileId };
    }, run =>
    {
        files.Delete(files.Read(path));
        return Task.FromResult(new Result(End.Done));
    }, null, default);

    /// <summary>
    /// The list follows a disk whose file somebody moved to another folder or drive. Its name, its folder in Linux and its backups stay with it. Null when no disk of the list is missing its file.
    /// </summary>
    private SavedDisk? Follow(DiskFile file)
    {
        if (data.Disks.FirstOrDefault(disk => disk.Image == file.Image && files.Read(disk.Path).Fault == Codes.FileMissing && data.WorkAt(disk.Path) is null) is not { } old) return null;
        var now = old with { Path = file.Path, FileId = file.FileId!, Capacity = file.Capacity };
        data.Save(now, old.Path);
        return now;
    }
}
