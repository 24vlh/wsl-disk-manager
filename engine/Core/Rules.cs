using System.Text.RegularExpressions;

namespace WslDisks;

/// <summary>What a name, a size and a folder may look like. Nothing here asks Windows or Linux.</summary>
public static partial class Rules
{
    public const long MiB = 1L << 20, GiB = 1L << 30, MaxCapacity = 64L << 40;
    /// <summary>Stays free on the Windows drive when the engine writes a large file there.</summary>
    public const long Reserve = 5 * GiB;
    /// <summary>What a copy of files leaves free on the drive on top of that. disk-tasks.py has the same number.</summary>
    public const long CopyReserve = 64 << 20;
    /// <summary>An empty ext4 filesystem on a large disk already takes this much.</summary>
    public const long NewDisk = GiB;
    public static readonly StringComparer Paths = StringComparer.OrdinalIgnoreCase;

    [GeneratedRegex(@"\A[A-Za-z0-9_][A-Za-z0-9_-]{0,62}\z")] private static partial Regex FileName();
    [GeneratedRegex(@"\A(CON|AUX|PRN|NUL|COM[0-9]|LPT[0-9])\z", RegexOptions.IgnoreCase)] private static partial Regex Device();
    [GeneratedRegex(@"\A(/[A-Za-z0-9_][A-Za-z0-9_.-]*)+\z")] private static partial Regex LinuxPath();
    [GeneratedRegex(@"\A/(bin|boot|dev|etc|home|lib|lib32|lib64|libx32|proc|root|run|sbin|sys|tmp|usr|var|wsl)(/|\z)")] private static partial Regex System();

    public const string Zip = ".zip";
    public static bool IsZip(string path) => path.EndsWith(Zip, StringComparison.OrdinalIgnoreCase);
    public static bool IsImage(string path) => path.EndsWith(".vhdx", StringComparison.OrdinalIgnoreCase);

    /// <summary>A plain path on a drive letter: no network, no device, no stream, no link syntax.</summary>
    public static bool IsLocal(string? path) => path is { Length: >= 4 and <= 4096 } && char.IsAsciiLetter(path[0]) && path[1] == ':' && path[2] == '\\'
        && !path.AsSpan(2).Contains(':') && !path.Any(letter => letter < ' ' || letter is '/' or '*' or '?' or '<' or '>' or '"' or '|')
        && path[3..].Split('\\').All(part => part.Length > 0 && !part.EndsWith('.') && !part.EndsWith(' '));

    /// <summary>A folder on a drive of this PC, or the drive itself. That is where new folders with files can go. A disk file needs more, see CheckFile.</summary>
    public static bool IsPlace(string? path) => IsLocal(path) || path is [_, ':'] or [_, ':', '\\'] && char.IsAsciiLetter(path[0]);

    /// <summary>The folder of a file. For one that lies directly on a drive it is the drive without its last sign, for example "D:".</summary>
    public static string Folder(string path) => path[..path.LastIndexOf('\\')];
    public static string File(string path) => path[(path.LastIndexOf('\\') + 1)..];
    public static string Join(string folder, string file) => folder.TrimEnd('\\') + "\\" + file;

    /// <summary>A working name of this engine.</summary>
    public static bool IsPart(string path) => PartName().IsMatch(File(path));
    /// <summary>The name of an old file that stays beside the new one.</summary>
    public static string Kept(string path, DateTimeOffset began) => Join(Folder(path), $"{Path.GetFileNameWithoutExtension(File(path))}.before-{began.ToLocalTime():yyyyMMdd-HHmmss}.vhdx");
    public static bool IsKept(string path) => KeptName().IsMatch(File(path));

    public static bool IsDevice(string name) => Device().IsMatch(name);
    /// <summary>The working name of a folder with files that are being taken out.</summary>
    public static bool IsBag(string path) => BagName().IsMatch(File(path));

    public static void CheckFileName(string name) => Refusal.Unless(FileName().IsMatch(name) && !Device().IsMatch(name), Codes.Name, facts: ("name", name));

    /// <summary>The name that a person gives a disk. It stands in lists and in descriptions of backups.</summary>
    public static string CheckTitle(string title)
    {
        title = title.Trim();
        Refusal.Unless(title.Length is > 0 and <= 60 && !title.Any(char.IsControl), Codes.Title, facts: ("name", title));
        return title;
    }

    /// <summary>The label of the filesystem, which other programs show for the disk: the beginning of its file name as far as ext4 can hold it. Null when nothing is left of it.</summary>
    public static string? Label(string path)
    {
        string plain = string.Concat(Path.GetFileNameWithoutExtension(File(path)).Select(letter => char.IsAsciiLetterOrDigit(letter) || letter is '_' or '.' or '-' ? letter : '-')).TrimStart('.', '-');
        return plain.Length == 0 ? null : plain[..Math.Min(plain.Length, 16)];
    }

    public static void CheckCapacity(long bytes) => Refusal.Unless(bytes is >= GiB and <= MaxCapacity && bytes % MiB == 0, Codes.Size, facts: ("size", bytes));

    /// <summary>A disk file needs a folder of its own below the root of the drive.</summary>
    public static void CheckFile(string path, bool isBackup = false)
    {
        Refusal.Unless(IsLocal(path) && (IsImage(path) || isBackup && IsZip(path)), Codes.NotLocal, facts: ("path", path));
        Refusal.Unless(Folder(path).Length > 3, Codes.Folder, facts: ("path", path));
    }

    /// <summary>The same rule as in the helper, so that a wrong folder is refused before Linux starts.</summary>
    public static void CheckLinuxFolder(string folder) => Refusal.Unless(IsLinuxFolder(folder), Codes.Path, facts: ("folder", folder));

    /// <summary>A disk can stay at this folder. One below the folder of WSL itself goes with every restart, and one of the system belongs to Linux.</summary>
    public static bool IsLinuxFolder(string folder)
    {
        bool good = folder.Length <= 240 && LinuxPath().IsMatch(folder) && !System().IsMatch(folder) && folder is not ("/mnt" or "/media" or "/opt" or "/srv");
        var parts = folder.Split('/');
        if (good && parts[1] == "mnt") good = parts[2].Length > 1 && !parts[2].StartsWith("wsl", StringComparison.Ordinal);
        return good;
    }

    /// <summary>One folder lies inside the other one, or both are the same.</summary>
    public static bool Overlap(string? one, string? other) => one is not null && other is not null
        && ((one + "/").StartsWith(other + "/", StringComparison.Ordinal) || (other + "/").StartsWith(one + "/", StringComparison.Ordinal));

    [GeneratedRegex(@"^~[0-9a-f]{32}\.(vhdx|zip)$", RegexOptions.IgnoreCase)] private static partial Regex PartName();
    [GeneratedRegex(@"^~[0-9a-f]{32}$", RegexOptions.IgnoreCase)] private static partial Regex BagName();
    [GeneratedRegex(@"\.before-\d{8}-\d{6}\.vhdx$", RegexOptions.IgnoreCase)] private static partial Regex KeptName();
}
