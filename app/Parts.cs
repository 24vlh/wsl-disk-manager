using System.IO;
using System.Text;
using System.Windows;
using Jsy.Desktop;

namespace WslDisks.App;

/// <summary>Something that holds files: a disk of the list, a backup, or any other disk file.</summary>
/// <param name="Disk">The disk of the list that it is, or whose backup it is. Null when the list has none.</param>
/// <param name="When">The day of a backup.</param>
internal sealed record Source(string Path, string Name, string? Disk = null, DateTime? When = null)
{
    public bool IsDisk => Path.Equals(Disk, StringComparison.OrdinalIgnoreCase);
    /// <summary>"projects", or "projects, backup of 10 Dec 2026".</summary>
    public string Title => When is { } when ? Lang.Say("inside.backup", Name, Lang.When(when)) : Name;

    /// <summary>The disk of the list that it is. For every other file it is a line that only stands for this file.</summary>
    public Row Row(MainWindow window) => window.Disks.FirstOrDefault(row => IsDisk && row.Path == Disk) ?? new(Path, Name, "", Tone.Inactive, "", "", "", "", false, "", Do.None);

    public static Source Of(Row row) => new(row.Path, row.Title, row.Path);
    public static Source Of(Row row, Backup backup) => new(backup.Path, row.Title, row.Path, backup.When.LocalDateTime);
}

/// <summary>Which Linux does the work. The question stands there only when <see cref="MainWindow.Worker"/> has no answer.</summary>
internal sealed class LinuxChoice
{
    private readonly MainWindow window;
    private readonly Picker<Guid> picker = new(Lang.Say("how.pick"));
    private Guid? known;

    /// <param name="disk">The disk that the work is about. Null, or one that is not in the list, needs no Linux.</param>
    public LinuxChoice(MainWindow window, string? disk)
    {
        this.window = window;
        picker.Options = [.. window.Systems.Select(one => new Option<Guid>(one.Id, one.Name) { Glyph = "terminal", Detail = PlaceFields.About(one) })];
        if (window.Usual is { } usual) picker.Choose(usual);
        Field = new Field(Lang.Say("copy.linux"), picker);
        For(disk);
    }

    /// <summary>Another disk was chosen.</summary>
    public void For(string? disk)
    {
        known = window.Worker(disk);
        bool asks = known is null && window.Systems.Length > 0 && disk is not null && window.View(disk) is not null;
        Field.Help = asks ? Lang.Say(window.View(disk!)!.Home.Distribution is null ? "copy.linuxIs" : "copy.linuxGone") : "";
        Field.Visibility = asks ? Visibility.Visible : Visibility.Collapsed;
    }

    public Field Field { get; }
    public Guid? Chosen => known ?? (Field.Visibility == Visibility.Visible ? picker.Chosen?.Value : null);
}

/// <summary>Small parts that several panels show in the same way.</summary>
internal static class Parts
{
    /// <summary>A result that did not go well comes into an open panel, where the person may see another part of it. So it comes into view.</summary>
    public static void Tell(Stack stack, UIElement result, bool isFirst = false)
    {
        if (isFirst) stack.Children.Insert(0, result);
        else stack.Children.Add(result);
        Fields.BringIntoView((FrameworkElement)result);
    }

    /// <summary>The same with several. The person reads from the first one on.</summary>
    public static void Tell(Stack stack, IReadOnlyList<UIElement> results)
    {
        foreach (var result in results) stack.Children.Add(result);
        if (results is [FrameworkElement first, ..]) Fields.BringIntoView(first);
    }

    /// <summary>So many names are shown. The report has all that are known.</summary>
    private const int Most = 100;
    /// <summary>So many names stand there at once. Nobody has to open a line to read one name.</summary>
    private const int Few = 5;

    public static Notice Bad(Result result, string title = "") => new() { Outcome = Outcome.Warning, Title = title, Message = new Problem(result).Message, Details = result.Detail };

    /// <summary>"4 files", closed, with their names inside.</summary>
    /// <param name="all">How many there are, when only the first ones are known by name.</param>
    public static UIElement Names(string glyph, string title, string detail, IReadOnlyCollection<string> names, long all = 0)
    {
        long more = Math.Max(all, names.Count) - Math.Min(names.Count, Most);
        var words = new Stack([.. names.Take(Most).Select(name => Words.Small(WslDisks.Names.Plain(name), muted: false)), .. more > 0 ? [Words.Small(Lang.Count("parts.more", more))] : Array.Empty<UIElement>()]);
        return new LineDisclosure(glyph, title, detail, words) { IsExpanded = Math.Max(all, names.Count) <= Few };
    }

    /// <summary>A backup or another file, with the way to copy its path.</summary>
    public static CopyButton Path(string path) => new(Lang.Say("facts.file"), () => path, Lang.Say("facts.copy"));

    /// <summary>Saves what a panel says as a text, where the person chooses.</summary>
    public static Command Save(MainWindow window, string name, Func<IEnumerable<string>> lines) => new(Lang.Say("parts.save"), () =>
    {
        string plain = string.Concat(name.Select(letter => System.IO.Path.GetInvalidFileNameChars().Contains(letter) ? '-' : letter));
        if (FileChoice.SaveFile("reports", $"{plain} {DateTime.Now:yyyy-MM-dd}.txt", new FileKind(Lang.Say("parts.text"), "txt")) is not { } file) return;
        try { File.WriteAllText(file, string.Join("\r\n", lines()) + "\r\n", new UTF8Encoding(false)); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            window.Tell(Outcome.Failure, Lang.Say("parts.unsaved"), null, error.Message);
            return;
        }
        window.Tell(Outcome.Verified, Lang.Say("parts.saved", file), new Command(Lang.Say("menu.file"), () => window.Work.ShowFile(file)));
    });
}
