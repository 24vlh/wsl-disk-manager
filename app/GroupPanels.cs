using System.Windows;
using System.Windows.Controls;
using Jsy.Desktop;

namespace WslDisks.App;

/// <summary>Which group these disks belong to: one that is there, a new one, or none.</summary>
internal sealed class GroupPanel : SidePanel
{
    public GroupPanel(MainWindow window, Row[] rows)
    {
        (Title, Detail, HelpSubject) = (rows.Length == 1 ? Lang.Say("group.title", rows[0].Title) : Lang.Count("group.several", rows.Length), rows.Length == 1 ? "" : string.Join(", ", rows.Select(row => row.Title)), "connect");
        string? now = rows.Select(row => row.Group).Distinct(StringComparer.CurrentCultureIgnoreCase).ToArray() is [var one] ? one : null;
        var known = window.Groups.Select(group => (Pick: Choice.Pick("group", group.Name, string.Join(", ", group.Rows.Select(row => row.Title))), group.Name)).ToArray();
        var name = new TextBox();
        var field = new Field(Lang.Say("group.name"), name, Lang.Say("group.nameIs"));
        RadioButton fresh = Choice.Pick("group", Lang.Say("group.new")), none = Choice.Pick("group", Lang.Say("groups.none"));
        foreach (var (pick, called) in known) pick.IsChecked = now?.Equals(called, StringComparison.CurrentCultureIgnoreCase);
        // For a disk without a group a new one is the only thing that somebody can want here.
        (known.Any(item => item.Pick.IsChecked == true) ? null : known.Length > 0 && now == "" ? known[0].Pick : fresh)?.SetCurrentValue(System.Windows.Controls.Primitives.ToggleButton.IsCheckedProperty, true);
        var form = new Form(Words.Body(Lang.Say("group.is")), Choice.Group(Lang.Say("group.which"), [.. known.Select(item => (UIElement)item.Pick), Choice.With(fresh, field), .. rows.Any(row => row.Group.Length > 0) ? [none] : Array.Empty<UIElement>()]));
        Body = form;
        SetCommands(new Command(Lang.Say("how.save"), async () =>
        {
            string? wanted = none.IsChecked == true ? null : known.FirstOrDefault(item => item.Pick.IsChecked == true).Name ?? name.Text.Trim();
            if (wanted?.Length == 0)
            {
                field.Error = Lang.Say("group.needsName");
                name.Focus();
                return;
            }
            foreach (var row in rows)
                if (await window.Work.SetGroup(row.Path, wanted) is { Ok: false } refused)
                {
                    await window.Refresh();
                    window.Failed(refused);
                    return;
                }
            window.Untick([.. rows.Select(row => row.Path)]);
            window.ClosePanel();
            await window.Refresh();
        }));
    }
}

/// <summary>Every group with its disks. One press connects or disconnects all of them.</summary>
internal sealed class GroupsPanel : SidePanel
{
    private readonly MainWindow window;

    public GroupsPanel(MainWindow window)
    {
        (this.window, Title, HelpSubject) = (window, Lang.Say("groups"), "connect");
        window.Follow(this, Draw);
        Draw();
    }

    public void Draw() => Body = new Stack([.. window.Groups.Select(group =>
    {
        int here = group.Rows.Count(row => row.IsConnected);
        Command connect = new(Lang.Say("do.connect"), () => window.ConnectAll(group.Rows)) { Off = here == group.Rows.Length ? Lang.Say("groups.allHere") : null },
            leave = new(Lang.Say("do.disconnect"), () => window.DisconnectAll(group.Rows)) { Off = here == 0 ? Lang.Say("groups.noneHere") : null };
        return (UIElement)new PanelLine("grid", group.Name, Lang.Count("groups.state", group.Rows.Length, here) + "\n" + string.Join(", ", group.Rows.Select(row => row.Title)), new Cluster(connect.Button(), leave.Button(), new MenuButton(Lang.Say("groups.menu", group.Name), () => [new(Lang.Say("shortcut.menu"), () => { window.Open(new ShortcutPanel(window, group.Rows, group.Name)); }, "link")]))) { IsBoxed = true };
    }), Words.Small(Lang.Say("groups.how"))]);
}
