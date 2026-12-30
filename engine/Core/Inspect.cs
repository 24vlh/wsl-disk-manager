namespace WslDisks;

/// <summary>What one file is, before anybody adds it to the list.</summary>
/// <param name="Listed">The disk of the list that has this file, or the same disk with another file.</param>
/// <param name="Folder">Where it was in Linux the last time, as the list, a backup or the disk itself says.</param>
/// <param name="Linux">The name of the Linux of that folder, when the list knows it.</param>
/// <param name="Backups">How many known backups there are of this disk.</param>
public sealed record FileFacts(DiskFile File, Role Role, SavedDisk? Listed, BackupNote? Note, string? Folder, string? Linux, int Backups)
{
    /// <summary>Somebody moved the file of this disk by hand. Adding it corrects the place in the list and makes no second row.</summary>
    public bool IsMoved { get; init; }
    public bool IsListed => Listed is { } disk && Rules.Paths.Equals(disk.Path, File.Path);
    /// <summary>It can come into the list.</summary>
    public bool IsDisk => !IsListed && Role is Role.Disk or Role.Old && File is { Fault: null, Volume: null or { Type: "ext4" } };
    /// <summary>The time inside the disk where it can be seen. Otherwise the one of the file.</summary>
    public DateTimeOffset Written => File.Volume?.Written ?? new DateTimeOffset(DateTime.SpecifyKind(File.Modified, DateTimeKind.Utc));
}

public enum Kinship
{
    /// <summary>Neither the disk ID nor the filesystem is the same.</summary>
    Different,
    /// <summary>One of them could not be read, so nobody can say it.</summary>
    Unknown,
    /// <summary>The same disk, and both were written at the same moment. Whether every byte is the same is not said.</summary>
    Same,
    /// <summary>The same disk at two moments. The first one is the later one.</summary>
    FirstIsLater,
    SecondIsLater
}

public sealed partial class Engine
{
    /// <summary>Looks into files without changing them. It asks neither WSL nor Linux.</summary>
    public Task<FileFacts[]> Inspect(IEnumerable<string> paths) => Away(() =>
    {
        var listed = data.Disks;
        var backups = data.Backups;
        return Task.FromResult(paths.Distinct(Rules.Paths).Select(path =>
        {
            if (!Rules.IsLocal(path)) return new FileFacts(new(path, Codes.NotLocal), Role.Disk, null, null, null, null, 0);
            var file = files.Read(path);
            var note = file.IsProtected ? BackupNote.Read(files.Description(path)) : null;
            if (note?.Image != file.Image) note = null;
            var known = listed.FirstOrDefault(disk => Rules.Paths.Equals(disk.Path, path)) ?? listed.FirstOrDefault(disk => file.Image is not null && disk.Image == file.Image);
            var choice = known is null ? null : data.HomeOf(known);
            string? folder = choice?.Folder ?? note?.Folder ?? file.Volume?.LastFolder;
            return new FileFacts(file, Rules.IsPart(path) ? Role.Rest : file.IsProtected ? Role.Backup : Rules.IsKept(path) ? Role.Old : Role.Disk, known, note, folder,
                choice?.Folder is null ? null : data.LinuxName(choice.Distribution), file.Image is { } image ? backups.Count(row => row.Image == image && !Rules.Paths.Equals(row.Output, path)) : 0)
                { IsMoved = known is not null && !Rules.Paths.Equals(known.Path, path) && files.Read(known.Path).Fault == Codes.FileMissing };
        }).ToArray());
    });

    /// <summary>Whether two files are the same disk, and which one was written later. A copy keeps both the ID and the filesystem, but a new ID can be given to it.</summary>
    public static Kinship Compare(FileFacts one, FileFacts other)
    {
        var (first, second) = (one.File.Volume?.Uuid ?? one.Note?.Uuid ?? one.Listed?.Uuid, other.File.Volume?.Uuid ?? other.Note?.Uuid ?? other.Listed?.Uuid);
        bool isSame = one.File.Image is { } image && image == other.File.Image || first is { } uuid && uuid != Guid.Empty && uuid == second;
        if (!isSame) return one.File.Image is null || other.File.Image is null || first is null || second is null ? Kinship.Unknown : Kinship.Different;
        // Two clocks cannot be compared: the time inside a disk with the time of a file.
        bool isInside = one.File.Volume?.Written is not null && other.File.Volume?.Written is not null;
        var (when, then) = isInside ? (one.Written, other.Written) : (one.File.Modified, (DateTimeOffset)other.File.Modified);
        return when == then ? Kinship.Same : when > then ? Kinship.FirstIsLater : Kinship.SecondIsLater;
    }
}
