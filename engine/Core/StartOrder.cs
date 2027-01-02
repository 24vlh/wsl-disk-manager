namespace WslDisks;

/// <summary>What a shortcut or a script asks the program for: <c>--connect [NAME ...] [--no-window]</c>.</summary>
/// <param name="Names">Titles, file names, whole paths or groups. None means the disks that are connected when the app opens.</param>
/// <param name="IsSilent">No window. The answer goes to the console and into the number that the program ends with.</param>
public sealed record StartOrder(string[] Names, bool IsSilent)
{
    public const string Connect = "--connect", NoWindow = "--no-window";
    /// <summary>What the program ends with: every disk is connected, at least one is not, or the order itself was not understood and nothing was done.</summary>
    public const int Good = 0, NotAll = 1, NotUnderstood = 2;

    /// <summary>Null when nothing of this is asked, and then the app opens as always.</summary>
    public static StartOrder? Read(IReadOnlyList<string> words)
    {
        int at = words.ToList().FindIndex(word => word.Equals(Connect, StringComparison.OrdinalIgnoreCase));
        if (at < 0) return null;
        bool isSilent = words.Any(word => word.Equals(NoWindow, StringComparison.OrdinalIgnoreCase));
        return new([.. words.Skip(at + 1).TakeWhile(word => !word.StartsWith("--", StringComparison.Ordinal)).Where(word => word.Trim().Length > 0)], isSilent);
    }

    /// <summary>What has to stand behind the program so that exactly these disks are connected. A group goes by its name, so a disk that joins it later comes along.</summary>
    public static string Behind(IReadOnlyList<SavedDisk> disks, IReadOnlyList<SavedDisk> list, string? group = null)
    {
        bool Fits(string? name, params SavedDisk[] wanted) => !string.IsNullOrWhiteSpace(name) && !name.Contains('"') && !name.StartsWith("--", StringComparison.Ordinal) && !name.EndsWith('\\')
            && new StartOrder([name], false).Pick(list) is { Unknown.Length: 0 } found && found.Disks.ToHashSet().SetEquals(wanted);
        // The name stays when the file moves. Where it isn't clear, the whole path is.
        string[] names = Fits(group, [.. disks]) ? [group!] : [.. disks.Select(disk => new[] { disk.Title, Path.GetFileNameWithoutExtension(Rules.File(disk.Path)) }.FirstOrDefault(name => Fits(name, disk)) ?? disk.Path)];
        return string.Join(' ', names.Select(name => $"\"{name}\"").Prepend(Connect));
    }

    /// <summary>The disks that are meant, each once and in the order of the list, and every name that fits none. A name that fits two disks, or a disk and a group, means neither, because the wrong one could be connected.</summary>
    public (SavedDisk[] Disks, string[] Unknown) Pick(IReadOnlyList<SavedDisk> list)
    {
        if (Names.Length == 0) return ([.. list.Where(disk => disk.Opens)], []);
        var chosen = new HashSet<SavedDisk>();
        var unknown = new List<string>();
        foreach (string name in Names)
        {
            bool Is(string? other) => name.Equals(other, StringComparison.OrdinalIgnoreCase);
            if (list.FirstOrDefault(disk => Rules.Paths.Equals(disk.Path, name)) is { } exact)
            {
                chosen.Add(exact);
                continue;
            }
            SavedDisk[] fit = [.. list.Where(disk => Is(disk.Title) || Is(Path.GetFileNameWithoutExtension(Rules.File(disk.Path))))];
            // A group with the name of a disk could mean either of them, unless it is only this disk.
            SavedDisk[] group = [.. list.Where(disk => Is(disk.Group))];
            if (fit.Length == 0) fit = group;
            else if (fit.Length > 1 || group.Except(fit).Any()) fit = [];
            if (fit.Length == 0) unknown.Add(name);
            chosen.UnionWith(fit);
        }
        return ([.. list.Where(chosen.Contains)], [.. unknown]);
    }
}
