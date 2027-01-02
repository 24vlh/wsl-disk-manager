using System.Text.Json.Serialization;

namespace WslDisks;

/// <summary>A disk file as Windows shows it now. A null value was not found out.</summary>
/// <param name="Fault">A code when the file is missing or cannot be used, otherwise null.</param>
public sealed record DiskFile(string Path, string? Fault = null)
{
    /// <summary>Volume and file number. It stays when the file is renamed and is another one after a copy.</summary>
    public string? FileId { get; init; }
    /// <summary>The ID inside the disk file. An exact copy has the same one.</summary>
    public Guid? Image { get; init; }
    public long Capacity { get; init; }
    /// <summary>What the file takes on the Windows drive.</summary>
    public long Allocated { get; init; }
    public long Length { get; init; }
    public DateTime Modified { get; init; }
    public bool IsFixedSize { get; init; }
    /// <summary>It lies in a folder of backups or has a checksum beside it. It is read, but never connected or changed.</summary>
    public bool IsProtected { get; init; }
    /// <summary>Where the disk begins inside a ZIP backup of an earlier version. Otherwise 0. Such a disk is only read.</summary>
    public long Offset { get; init; }
    /// <summary>WSL or a Windows program has the disk attached.</summary>
    public bool? InUse { get; init; }
    /// <summary>Only a file that nobody uses can be read from Windows.</summary>
    public Volume? Volume { get; init; }

    /// <summary>Nobody could look into the file: it is away, another program has it open, or Windows refuses it. That says nothing about its content.</summary>
    [JsonIgnore]
    public bool IsUnread => Fault is Codes.FileMissing or Codes.DriveMissing or Codes.InUse or Codes.Access or Codes.Other;

    public bool Is(DiskFile other) => FileId is not null && FileId == other.FileId && Image == other.Image && Capacity == other.Capacity;
}

/// <summary>What stands on a disk: "ext4", "partitioned", "empty" or "other".</summary>
/// <param name="HasErrors">Linux found an error while the disk was used. The mark stays until a repair.</param>
/// <param name="Total">What Linux would call its size, and Available what still fits. Both are null when Linux did not write them down at the end, for example after a power cut.</param>
public sealed record Volume(string Type, Guid? Uuid = null, string? Label = null, long Size = 0, bool HasErrors = false, long? Total = null, long? Available = null, long? Used = null)
{
    /// <summary>When Linux wrote to it last. It counts inside the disk, so a copy of the file does not change it.</summary>
    public DateTimeOffset? Written { get; init; }
    /// <summary>Where Linux had it last. It is a name only, and the Linux is not known.</summary>
    public string? LastFolder { get; init; }
    /// <summary>Files and folders, counted as for a connected disk. Null when Linux did not write it down at the end.</summary>
    public long? Files { get; init; }
}

/// <summary>An entry of disks.json. Another product reads this file, so names and meaning stay.</summary>
/// <param name="Connected">Linux keeps a rule for this disk. Whether it is mounted now is always asked in Linux.</param>
public sealed record SavedDisk(string Path, string FileId, Guid Image, long Capacity, Guid? Companion, Guid? Uuid, Guid? DistributionId = null, string? Mount = null,
    string? Title = null, string? BackupFolder = null, DateTimeOffset? LastConnected = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Connected = false)
{
    /// <summary>The name that it shares with disks that belong together. The case of the letters makes no other group.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? Group { get; init; }
    /// <summary>It is connected when somebody opens the app. Coming back after a restart is another wish, and Linux keeps that one.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] public bool Opens { get; init; }
}

/// <param name="File">The disk of this Linux itself. The engine never touches it.</param>
/// <param name="Running">Null when WSL did not answer.</param>
public sealed record Distribution(Guid Id, string Name, int Version = 2, bool IsDefault = false, string? File = null, bool? Running = null, uint User = 0);

public enum WslState
{
    Ready,
    Missing,
    /// <summary>Only the old WSL that came with Windows. It cannot connect a disk file.</summary>
    TooOld,
    /// <summary>It was installed, and Windows puts its own part in only while it restarts.</summary>
    NeedsRestart
}

/// <summary>What one distribution says about a disk. State is connected, attached, detached or unknown.</summary>
/// <param name="Rule">The folder of the line that this tool wrote. It mounts the disk again after WSL was idle.</param>
/// <param name="Access">write, read, none or unknown, for the default account.</param>
/// <param name="Problem">What Linux noted when it could not bring the disk back at its start.</param>
/// <param name="Given">The app gave an account of this Linux the right to use every file on it.</param>
/// <param name="Errors">How many errors Linux found on it while it was used. They count until a repair.</param>
public sealed record LinuxDisk(Guid Image, string State, string? Folder = null, string? Rule = null, string? Uuid = null, string? Label = null, string? Filesystem = null,
    bool Auto = false, string? Problem = null, string? Access = null, long Capacity = 0, long? Total = null, long? Used = null, long? Available = null,
    OpenCopy[]? Partial = null, long Errors = 0, bool Given = false)
{
    // What Linux says when somebody asks whether it still reaches the disk. Its drive went away, or it cannot tell. A folder may still show the disk.
    public const string CutOff = "cut-off", Unclear = "unclear";
    public bool IsConnected => State == "connected";
    /// <summary>The file on Windows, as Linux noted it to bring the disk back. The file may have moved since then.</summary>
    public string? Path { get; init; }
    /// <summary>What WSL calls the disk now, for example /dev/sdd.</summary>
    public string? Name { get; init; }
    /// <summary>Files and folders on a connected disk, as Linux counts them itself.</summary>
    public long? Files { get; init; }
    /// <summary>Nothing is on a connected disk, not even a file that a repair saved.</summary>
    public bool? Empty { get; init; }
    public bool IsAttached => State is "attached" or "connected";
}

public enum HolderKind
{
    Program, Terminal, Windows,
    /// <summary>It sees the disk under a folder of its own. The person stops it where it was started.</summary>
    Container,
    /// <summary>The helper of Podman, which keeps the disk also without a container. Only Podman ends it without harm.</summary>
    Podman,
    /// <summary>Another program without an open file that only keeps a copy of the disk from its start. It lets go when it ends.</summary>
    Copy
}

/// <summary>A program that has something open on a disk.</summary>
/// <param name="Start">When it began, in the count of its Linux. Its number and this name it for good, because Linux uses a number again.</param>
/// <param name="Place">The folder that it works in. Empty for a Windows program, which reaches the files through WSL and can only be closed in Windows.</param>
public sealed record Holder(int Id, long Start, string Name, string Place, DateTimeOffset Since, HolderKind Kind = HolderKind.Program, Guid Distribution = default)
{
    /// <summary>Linux may ask it to end.</summary>
    public bool CanEnd => Kind is not (HolderKind.Windows or HolderKind.Podman);

    /// <summary>For Podman the names of its containers that run now. They stop with it.</summary>
    public string[] Containers { get; init; } = [];

    /// <summary>For Podman the account that it runs under. Each account has its own, and ending one leaves the containers of the others alone.</summary>
    public string Account { get; init; } = "";

    public bool Equals(Holder? other) => other is not null && (Id, Start, Name, Place, Since, Kind, Distribution) == (other.Id, other.Start, other.Name, other.Place, other.Since, other.Kind, other.Distribution)
        && Account == other.Account && Containers.SequenceEqual(other.Containers);

    public override int GetHashCode() => HashCode.Combine(Id, Start, Distribution);
}

/// <summary>What Linux holds under one folder name. The helper decides, the engine only passes it on.</summary>
/// <param name="State">used, line, files, unfinished, left, returns, free, refused or unknown.</param>
/// <param name="Sure">A record of ours names the folder. Otherwise it is only probable.</param>
/// <param name="By">tool, earlier or unknown.</param>
/// <param name="Why">One word for the reason, for example ours, locked, empty, files, package, owner.</param>
/// <param name="Born">Seconds since 1970.</param>
public sealed record FolderName(string Folder, string State, bool Sure = false, string By = "unknown", bool Removable = false, string Why = "", string Message = "",
    Guid? Image = null, string? Path = null, bool Locked = false, string? Owner = null, long? Born = null, string[]? Files = null, long Count = 0, long Folders = 0,
    long Size = 0, bool Complete = true, int? Line = null)
{
    /// <summary>The person looked at it and leaves it. It is no leftover any more, but can still be freed.</summary>
    public bool IsKept { get; init; }
}

/// <summary>A folder on a Windows drive, for a new disk file.</summary>
/// <param name="Drives">The numbers of the physical drives, or null when Windows does not say.</param>
public sealed record Room(string Folder, long Free, long Total, bool IsRemovable = false, int[]? Drives = null, bool Exists = true, string? Fault = null)
{
    /// <summary>True, false, or null when nobody knows.</summary>
    public bool? SharesDriveWith(Room other) => string.Equals(Folder[..2], other.Folder[..2], StringComparison.OrdinalIgnoreCase) ? true
        : Drives is null || other.Drives is null ? null : Drives.Intersect(other.Drives).Any();
}
