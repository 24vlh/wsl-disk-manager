namespace WslDisks;

/// <summary>Every reason that the engine can give. The app has the words for each, and a test compares both lists.</summary>
public static class Codes
{
    // The choice of the person
    public const string Name = "name", Size = "size", Folder = "folder-windows", Path = "path", Exists = "exists", NotLocal = "not-local", Protected = "protected", SamePlace = "same-place";
    // The disk file
    public const string FileMissing = "file-missing", DriveMissing = "drive-missing", Access = "access", InUse = "in-use", NoDisk = "no-disk", HasParent = "has-parent",
        Linked = "linked", Changed = "changed", Damaged = "damaged", NotExt4 = "not-ext4", SystemDisk = "system-disk", NoRoom = "no-room", Packed = "packed", Read = "read",
        /// <summary>A file or folder on the disk that somebody chose and that is not there any more.</summary>
        Gone = "gone";
    // Where it stands
    public const string Twin = "twin", Elsewhere = "elsewhere", Held = "held", Shared = "shared", Busy = "busy", OpenInWindows = "open-in-windows", Working = "working", Unfinished = "unfinished",
        /// <summary>Linux still shows the disk, although nothing uses its file.</summary>
        CutOff = "cut-off";
    // Linux and WSL
    public const string NoLinux = "no-linux", NoChoice = "no-choice", Settings = "wsl-settings", SettingsChanged = "wsl-settings-changed", Start = "start", Python = "python", Tools = "tools", Stopped = "stopped", NotStopped = "not-stopped", NoWslCame = "no-wsl-came", Timeout = "timeout", Attach = "attach", Detach = "detach",
        /// <summary>What the app needs in Linux could not be installed there.</summary>
        Offline = "offline", Source = "source", ManagerBusy = "manager-busy", LinuxFull = "linux-full", Half = "half-installed", LinuxReadOnly = "linux-readonly", NotInstalled = "not-installed", NoManager = "no-manager",
        Refused = "permission-refused", Occupied = "occupied", FolderFiles = "folder", FolderLine = "fstab";
    // The work itself
    public const string Cancelled = "cancelled", Locked = "locked", List = "list", Lost = "lost", Different = "different", NeedsBackup = "needs-backup", Unhealthy = "unhealthy", NotEmpty = "not-empty",
        /// <summary>Windows did not take the task that makes automatic backups.</summary>
        NoTask = "no-task",
        Manual = "manual", NotAsked = "not-asked", NoBackup = "no-backup", Unverified = "unverified", Other = "other",
        /// <summary>Names that both disks have need an answer.</summary>
        Names = "names", Conflict = "conflict", Used = "used", Title = "title", NotSame = "not-same", NoList = "no-list";

    /// <summary>What the two helpers in Linux can answer, as they write it.</summary>
    public static readonly string[] Linux =
    [
        "attach", "blank", "book", "busy", "cancelled", "changing", "check", "conflict", "content", "copy", "duplicate", "elsewhere", "ext4", "filesystem", "folder", "format", "fstab", "gone",
        "growth", "hostspace", "identity", "interop", "linux", "locked", "manual", "measure", "missing", "mount", "namespace", "occupied", "other", "path", "read", "readonly", "rights", "space",
        "start", "sync", "timeout", "tools", "trim", "unhealthy", "used", "uuid"
    ];

    public static readonly IReadOnlySet<string> All = typeof(Codes).GetFields().Where(field => field.IsLiteral).Select(field => (string)field.GetRawConstantValue()!).Concat(Linux).ToHashSet();
}

/// <summary>
/// The engine did not do something, or cannot say whether it was done. Code says why, Facts name what it is about, and Detail holds the exact words of Linux or Windows
/// for a report.
/// </summary>
public sealed class Refusal : Exception
{
    public Refusal(string code, string? detail = null, params (string Name, object? Value)[] facts) : base(detail ?? code)
    {
        (Code, Detail) = (code, detail ?? "");
        Facts = facts.Where(fact => fact.Value is not null).ToDictionary(fact => fact.Name, fact => Convert.ToString(fact.Value, System.Globalization.CultureInfo.InvariantCulture)!);
    }

    public string Code { get; }
    public string Detail { get; }
    public IReadOnlyDictionary<string, string> Facts { get; }
    /// <summary>A time limit passed, so the step may still be going on.</summary>
    public bool IsUncertain { get; init; }

    public static void Unless(bool condition, string code, string? detail = null, params (string, object?)[] facts)
    {
        if (!condition) throw new Refusal(code, detail, facts);
    }
}

public enum End { Done, Stopped, Refused, Unknown }

/// <summary>How an operation ended.</summary>
/// <param name="Unfinished">The record that is left, or the one that has to be answered first. It can be continued or undone.</param>
/// <param name="Lost">Linux could not write everything. This stays true whatever happened afterwards.</param>
public sealed record Result(End End, string Code = "", string Detail = "", IReadOnlyDictionary<string, string>? Facts = null, Guid? Unfinished = null, bool Lost = false)
{
    public SavedDisk? Disk { get; init; }
    /// <summary>The disk on which a finished copy stays although its work was undone.</summary>
    public SavedDisk? CopyOn { get; init; }
    public string? Folder { get; init; }
    public Guid? Distribution { get; init; }
    /// <summary>The disk comes back by itself when WSL really starts.</summary>
    public bool Returns { get; init; }
    public IReadOnlyList<FolderName> Names { get; init; } = [];
    public BackupRecord? Backup { get; init; }
    /// <summary>What a search found on this PC.</summary>
    public Findings? Findings { get; init; }
    /// <summary>The names in a folder of a disk or a backup.</summary>
    public Listing? Listing { get; init; }
    /// <summary>How much the chosen files are.</summary>
    public Amount? Amount { get; init; }
    public Trial? Trial { get; init; }
    /// <summary>What was written on a disk since a moment.</summary>
    public Changes? Changes { get; init; }
    /// <summary>What was copied from disk to disk, or to Windows.</summary>
    public CopiedFiles? Copied { get; init; }
    /// <summary>Names that need an answer before a copy can begin.</summary>
    public Clashes? Clashes { get; init; }
    /// <summary>How a disk differs from its backup.</summary>
    public Compared? Compared { get; init; }
    /// <summary>What giving a right to an account changed.</summary>
    public Shared? Shared { get; init; }
    /// <summary>What a check found.</summary>
    public Health? Health { get; init; }
    /// <summary>What else the person should know, in the words of Linux.</summary>
    public IReadOnlyList<string> Notes { get; init; } = [];
    /// <summary>A copy that this work made and that could not be deleted, for example because its drive is not there. Or the last file with the data, when it still has its working name.</summary>
    public string? Left { get; init; }
    public bool Ok => End == End.Done;

    public static Result Of(Exception error, bool stopped) => error switch
    {
        Refusal { IsUncertain: true } refusal => new(End.Unknown, refusal.Code, refusal.Detail, refusal.Facts),
        Refusal { Code: Codes.Cancelled } => new(End.Stopped, Codes.Cancelled),
        Refusal refusal => new(End.Refused, refusal.Code, refusal.Detail, refusal.Facts),
        OperationCanceledException when stopped => new(End.Stopped, Codes.Cancelled),
        OperationCanceledException or TimeoutException => new(End.Unknown, Codes.Timeout, error.Message),
        FileNotFoundException or DirectoryNotFoundException => new(End.Refused, Codes.FileMissing, error.Message),
        UnauthorizedAccessException => new(End.Refused, Codes.Access, error.Message),
        _ => new(End.Refused, Codes.Other, error.Message)
    };
}

/// <summary>How far an operation is. Total is 0 while nobody knows it.</summary>
/// <param name="Step">The name of the step, for example copy or compare.</param>
/// <param name="CanStop">False from the moment on after which the work has to finish. A short step in the middle does not say it, because what follows it can be stopped again.</param>
public readonly record struct Progress(string Step, long Done = 0, long Total = 0, bool CanStop = true);
