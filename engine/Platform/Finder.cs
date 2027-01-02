using System.IO.Enumeration;

namespace WslDisks;

/// <summary>Walks through one drive and names the files that could be a disk or a backup. It opens only ZIP files, and of those only the first bytes.</summary>
internal sealed class Finder(string drive, Action<string, int> looking, CancellationToken cancel, int before = 0, bool isDeep = true) : FileSystemEnumerator<string>(drive, new EnumerationOptions
{
    RecurseSubdirectories = isDeep, IgnoreInaccessible = false, ReturnSpecialDirectories = false, AttributesToSkip = FileAttributes.ReparsePoint | FileAttributes.Offline
})
{
    private static readonly string Windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
    private readonly string root = Path.TrimEndingDirectorySeparator(drive);
    /// <summary>When it said last where it is, so that many small folders do not say it more often.</summary>
    public long Told { get; set; }
    /// <summary>Folders that this account may not open.</summary>
    public int Closed { get; private set; }
    /// <summary>Folders that it looked into, with the first one.</summary>
    public int Folders { get; private set; } = 1;

    /// <summary>The folders right in this one, as far as a search goes into them.</summary>
    public List<string> Inside { get; } = [];

    protected override bool ShouldIncludeEntry(ref FileSystemEntry entry) => entry.IsDirectory ? Note(ref entry)
        : (entry.FileName.EndsWith(".vhdx", StringComparison.OrdinalIgnoreCase) || entry.FileName.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) && OldBackup.Begins(entry.ToFullPath()));

    /// <summary>A folder is no find. Without going deeper this only remembers where the search has to go on.</summary>
    private bool Note(ref FileSystemEntry entry)
    {
        if (!isDeep && GoesInto(ref entry)) Inside.Add(entry.ToFullPath());
        return false;
    }

    protected override bool ShouldRecurseIntoEntry(ref FileSystemEntry entry)
    {
        if (!GoesInto(ref entry)) return false;
        Folders++;
        return true;
    }

    private bool GoesInto(ref FileSystemEntry entry)
    {
        cancel.ThrowIfCancellationRequested();
        if (entry.FileName.Equals(Ways.FolderName, StringComparison.OrdinalIgnoreCase)) return false;  // Second names of disks that are found anyway.
        if (!isDeep && Path.TrimEndingDirectorySeparator(entry.Directory).Equals(root, StringComparison.OrdinalIgnoreCase)
            && (entry.FileName.Equals("$Recycle.Bin", StringComparison.OrdinalIgnoreCase) || entry.FileName.Equals("System Volume Information", StringComparison.OrdinalIgnoreCase))) return false;
        if (Environment.TickCount64 - Told >= 250)
        {
            Told = Environment.TickCount64;
            looking(entry.ToFullPath(), before + Folders);
        }
        return !entry.FileName.Equals(Path.GetFileName(Windows), StringComparison.OrdinalIgnoreCase) || !Rules.Paths.Equals(entry.ToFullPath(), Windows);
    }

    protected override string TransformEntry(ref FileSystemEntry entry) => entry.ToFullPath();
    protected override bool ContinueOnError(int error)
    {
        (Closed, Folders) = (Closed + 1, Folders - 1);
        return true;
    }
}
