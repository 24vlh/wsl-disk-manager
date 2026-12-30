using System.Windows;
using System.Windows.Controls;
using Jsy.Desktop;

namespace WslDisks.App;

/// <summary>Old folder names in Linux. The person ticks what goes, and nothing is ticked beforehand.</summary>
internal sealed class NamesPanel : SidePanel
{
    private readonly MainWindow window;
    private readonly Dictionary<CheckBox, OldName> choices = [];
    private OldName[] full = [];
    private readonly Command remove, leave;

    public NamesPanel(MainWindow window)
    {
        this.window = window;
        (Title, Detail, HelpSubject) = (Lang.Say("old.title"), Lang.Say("old.detail"), "old-names");
        remove = new Command(Lang.Say("old.remove"), Remove);
        leave = new Command(Lang.Say("old.leave"), () => Leave([.. choices.Values]));
        Body = new Notice { IsRunning = true, Message = Lang.Say("old.look") };
    }

    public async Task Begin()
    {
        var (names, silent) = await window.Work.OldNames();
        Show(names, silent);
    }

    private void Show(OldName[] names, string[]? silent = null)
    {
        choices.Clear();
        full = [.. names.Where(name => !name.Name.Removable)];
        Detail = Lang.Say("old.detail");
        // The ones that a record of ours names stand on top. A folder with files is last, because it stays.
        var lines = names.OrderBy(name => name.Name.Removable ? name.Name.Sure ? 0 : 1 : 2).ThenBy(name => name.Name.Folder, StringComparer.Ordinal).Select(Line).ToArray();
        bool isNew = choices.Values.Any(name => !name.IsLeft);
        UIElement[] none = lines.Length == 0 ? [Words.Body(Lang.Say("old.nothing"))] : [];
        // Without this line a Linux that says nothing would look like one without old names.
        UIElement[] missing = silent is { Length: > 0 } ? [new Notice { Outcome = Outcome.Warning, Message = Lang.Say("old.silent", Rows.Names(silent)) }] : [];
        Body = new Stack([.. missing, .. none, .. lines, Words.Small(Lang.Say(isNew ? "old.only" : "old.onlyLeft")), new Command(Lang.Say("old.other"), Other).Button(Look.Link)]);
        // What the person has left already needs no second answer.
        if (isNew) SetCommands(leave, remove);
        else SetCommands(remove);
        Count();
    }

    /// <summary>A folder that the person knows, for example from a script. It is judged like all others.</summary>
    internal void Other()
    {
        Detail = "";
        var folder = new TextBox();
        var systems = window.Systems;
        var linux = new ComboBox { ItemsSource = systems, DisplayMemberPath = nameof(Distribution.Name), SelectedIndex = 0 };
        var field = new Field(Lang.Say("new.folder"), folder, Lang.Say("old.otherIs"));
        Body = systems.Length > 1 ? new Stack(field, new Field(Lang.Say("new.linux"), linux)) : new Stack(field);
        SetCommands(new Command(Lang.Say("back"), Begin), new Command(Lang.Say("old.lookAt"), async () =>
        {
            string wanted = folder.Text.Trim();
            field.Error = "";
            if (!wanted.StartsWith('/') || wanted.Length < 2) { field.Error = Lang.Say("problem.path"); return; }
            var found = await window.Work.OldName((Distribution)linux.SelectedItem, wanted);
            if (found.Name.State is "used" or "refused" or "missing") { field.Error = Lang.Say("old." + found.Name.State); return; }
            Show([found]);
        }));
        folder.Focus();
    }

    private PanelLine Line(OldName old)
    {
        string title = Lang.Say("old.in", old.Name.Folder, old.Linux.Name), detail = Facts(old);
        if (!old.Name.Removable) return new PanelLine("folder", title, detail, new Command(Lang.Say("old.files"), () => window.Work.ShowFolder(old.Linux.Name, old.Name.Folder)).Button(Look.Link));
        var tick = Choice.Tick(title, detail);
        choices[tick] = old;
        tick.Checked += (_, _) => Count();
        tick.Unchecked += (_, _) => Count();
        return new PanelLine(tick);
    }

    private static string Facts(OldName old)
    {
        string born = old.Name.Born is { } seconds ? DateTimeOffset.FromUnixTimeSeconds(seconds).LocalDateTime.ToString("d MMMM", Lang.Culture) : "";
        return old.IsLeft && old.Name.Removable ? Lang.Say("old.left", Made(old, born)) : !old.Name.Removable ? Lang.Count("old.holds", old.Name.Count, Lang.Size(old.Name.Size))
            : Made(old, born);
    }

    private static string Made(OldName old, string born) => old.Disk is { } disk ? Lang.Say("old.made", disk, born) : Lang.Say("old.perhaps", old.Name.Owner ?? "root", born);

    private OldName[] Ticked => [.. choices.Where(choice => choice.Key.IsChecked == true).Select(choice => choice.Value)];

    private void Count()
    {
        int count = Ticked.Length;
        remove.Off = count == 0 ? Lang.Say("old.none") : null;
        leave.Off = count == 0 ? null : Lang.Say("old.untick");
        remove.Words = count == 0 ? Lang.Say("old.remove") : Lang.Count("old.removeCount", count, count == 1 ? Ticked[0].Name.Folder : "");
    }

    /// <summary>The person looked and keeps them. Settings still lead here.</summary>
    private async Task Leave(OldName[] names)
    {
        await window.Work.LeaveNames(names);
        window.ClosePanel();
        await window.Refresh();
    }

    private async Task Remove()
    {
        OldName[] ticked = Ticked, rest = [.. choices.Values.Where(name => !name.IsLeft).Except(ticked)];
        var done = await window.Work.FreeNames(ticked);
        Body = new Stack([.. done.Select(old => new PanelLine("folder", Lang.Say("old.in", old.Name.Folder, old.Linux.Name), old.Name.State == "free" ? Lang.Say("old.gone") : Facts(old))
            { DetailState = old.Name.State == "free" ? Tone.Active : Tone.Caution }),
            .. rest.Length + full.Length > 0 ? [Words.Section(Lang.Say("old.rest")), .. rest.Concat(full).Select(old => new PanelLine("folder", Lang.Say("old.in", old.Name.Folder, old.Linux.Name), Facts(old)))] : Array.Empty<UIElement>()]);
        // What the person did not tick can be left for good at once, without a second visit.
        var again = new Command(Lang.Say("old.back"), Begin);
        if (rest.Length > 0) SetCommands(again, new Command(Lang.Count("old.leaveRest", rest.Length, rest[0].Name.Folder), () => Leave(rest)));
        else SetCommands(again);
        await window.Refresh();
    }
}
