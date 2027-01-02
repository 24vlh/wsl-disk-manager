namespace WslDisks;

/// <summary>
/// After the drive of a disk went away, WSL keeps the path of its file as attached until it restarts, also when Linux has let go of it. It follows links to folders, but it takes the same file by a second name.
/// So the file gets one in a hidden folder beside it, another one each time, and loses it when the disk is free. Only NTFS and ReFS can do this. Elsewhere a restart of WSL remains.
/// </summary>
/// <param name="link">Gives a file (second) one more name (first).</param>
/// <param name="id">Which file has this name. Null when none has.</param>
internal sealed class Ways(Action<string, string> link, Func<string, string?> id)
{
    public const string FolderName = ".wsl-disk-manager";

    public static readonly Ways Usual = new(Native.Link, path => File.Exists(path) ? Native.Identity(path).Id : null);

    private static string Place(string file) => Path.Combine(Path.GetDirectoryName(file)!, FolderName);

    /// <summary>The second names of this very file. What only looks like one is left alone.</summary>
    public string[] Of(string file) => Directory.Exists(Place(file)) && id(file) is { } own ? [.. Directory.GetFiles(Place(file), "*.vhdx").Where(name => id(name) == own)] : [];

    public string Next(string file)
    {
        var place = Directory.CreateDirectory(Place(file));
        try
        {
            place.Attributes |= FileAttributes.Hidden;
            string name = Path.Combine(place.FullName, $"{Path.GetFileNameWithoutExtension(file)}-{Guid.NewGuid().ToString("N")[..8]}.vhdx");
            link(name, file);
            return name;
        }
        catch { Empty(file); throw; }
    }

    /// <summary>Takes the second names away. The first one is there, as Of has just seen, so nothing is lost. Windows refuses while the disk is in use, and then they go the next time.</summary>
    public void Forget(string file)
    {
        foreach (string name in Of(file))
            try
            {
                using (new FileStream(name, FileMode.Open, FileAccess.Read, FileShare.None)) { }
                File.Delete(name);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
        Empty(file);
    }

    private static void Empty(string file) { try { Directory.Delete(Place(file), false); } catch (Exception error) when (error is IOException or UnauthorizedAccessException) { } }
}
