using System.Windows;
using System.Windows.Controls;
using Jsy.Desktop;

namespace WslDisks.App;

/// <summary>Another Linux for a disk whose own one is not on this PC any more. The app takes none by itself. Every Linux says what it has at that folder.</summary>
internal sealed class GonePanel : SidePanel
{
    private readonly MainWindow window;
    private readonly Row row;
    private readonly DiskView view;
    private readonly Form form;
    private readonly TextBox folder = new();
    private readonly Field field;
    private readonly Notice lacks = InstallPanel.Place();
    private readonly CheckBox returns;
    private readonly Dictionary<RadioButton, Distribution> ways = [];
    private readonly Dictionary<CheckBox, DiskView> others = [];
    private readonly Dictionary<Guid, FolderAnswer> answers = [];
    private readonly CancellationTokenSource gone = new();
    private CancellationTokenSource? asking;
    private bool connects = true;

    public GonePanel(MainWindow window, Row row, DiskView view)
    {
        (this.window, this.row, this.view) = (window, row, view);
        (Title, Detail, HelpSubject) = (Lang.Say("gone.title", row.Title), row.Path, "connect");
        folder.Text = view.Home.Folder ?? view.Disk.Mount ?? "/" + EngineWork.Plain(row.Title);
        foreach (var system in window.Systems)
        {
            var way = Choice.Pick("gone", system.Name, PlaceFields.About(system));
            // The usual one is only proposed. Nothing happens before the person presses a button that names what it does.
            way.IsChecked = system.Id == window.Usual;
            way.Checked += (_, _) => Draw();
            ways[way] = system;
        }
        field = new Field(Lang.Say("new.folder"), folder);
        returns = Choice.Switch(Lang.Say("new.returns"), Lang.Say(view.Returns is null ? "new.returnsIs" : "gone.before"));
        returns.IsChecked = view.Returns ?? window.Work.Preferences.Returns;
        foreach (var other in window.Alone(view)) others[Choice.Tick(Lang.Say("gone.also", Rows.Title(other.Disk)), view.LinuxName is { } name ? Lang.Say("gone.alsoIs", name) : Lang.Say("gone.alsoToo"))] = other;
        form = new Form([Choice.Group(Lang.Say("gone.pick"), [.. ways.Keys]), lacks, field, .. others.Keys, returns]);
        form.CheckLater(field, async cancel => Wrong(await Answer(cancel)), () => Good);
        Body = form;
        var saves = form.Submit(Lang.Say("how.save"), () => Run(false));
        var save = new Command(Lang.Say("how.save"), async () =>
        {
            connects = false;
            try { await saves.Run(); }
            finally { connects = true; }
        });
        SetCommands(save, form.Submit(Lang.Say("how.saveConnect"), () => Run(true)));
        folder.TextChanged += (_, _) => Look();
        Closed += (_, _) => gone.Cancel();
        Look();
    }

    private Distribution Chosen => ways.First(way => way.Key.IsChecked == true).Value;
    private string Path => folder.Text.Trim();
    private string Good => answers.TryGetValue(Chosen.Id, out var answer) && answer.State is FolderState.Free or FolderState.Own ? Lang.Say("how.free", Chosen.Name) : "";
    private string? Wrong(FolderAnswer answer) => PlaceFields.Stops(answer, connects) ? PlaceFields.Words(answer) : null;

    /// <summary>Asks every Linux about the folder, so the person sees the difference before they choose. A Linux that sleeps stays asleep.</summary>
    private async void Look()
    {
        asking?.Cancel();
        var mine = asking = CancellationTokenSource.CreateLinkedTokenSource(gone.Token);
        answers.Clear();
        field.Help = "";
        InstallPanel.Show(lacks, window, null, Again);
        try
        {
            await Task.Delay(400, mine.Token);
            string wanted = Path;
            foreach (var (way, system) in ways)
            {
                var answer = await window.Work.CheckFolder(row.Path, system.Id, wanted, mine.Token);
                mine.Token.ThrowIfCancellationRequested();
                answers[system.Id] = answer;
                Choice.Explain(way, Lang.Say("gone.way", PlaceFields.About(system), At(answer, wanted)));
            }
            Draw();
        }
        catch (OperationCanceledException) { }
    }

    private Task Again()
    {
        Look();
        return Task.CompletedTask;
    }

    private static string At(FolderAnswer answer, string folder) => answer.State switch
    {
        FolderState.Free or FolderState.Own => Lang.Say("gone.free", folder), FolderState.Disk when answer.By is { } disk => Lang.Say("gone.used", folder, disk), FolderState.Saved => Lang.Say("gone.saved", folder, answer.By ?? ""),
        FolderState.Sleeping => Lang.Say("gone.later", folder), FolderState.Unknown => Lang.Say(Lack.Of(answer.Why) is { Kit: Kit.Python } ? "gone.lacks" : "gone.silent"), FolderState.Wrong => Lang.Say("problem.path"), _ => Lang.Say("gone.taken", folder)
    };

    private async Task<FolderAnswer> Answer(CancellationToken cancel) => answers.TryGetValue(Chosen.Id, out var known) ? known : await window.Work.CheckFolder(row.Path, Chosen.Id, Path, cancel);

    private void Draw()
    {
        if (!answers.TryGetValue(Chosen.Id, out var answer)) return;
        InstallPanel.Show(lacks, window, answer.Why, Again);
        field.Error = PlaceFields.Words(answer);
        if (field.Error.Length == 0) field.Good = Good;
    }

    private async Task Run(bool isConnecting)
    {
        var place = new LinuxPlace(Chosen.Id, Path, returns.IsChecked == true);
        // The other disks keep their own folder and what was said about their return. Only the Linux is another one.
        foreach (var other in others.Where(other => other.Key.IsChecked == true).Select(other => other.Value))
            if (await window.Work.Choose(other.Disk.Path, new(place.Linux, other.Home.Folder ?? "/" + EngineWork.Plain(Rows.Title(other.Disk)), other.Returns)) is { Ok: false } bad)
            {
                form.Error = Lang.Say("gone.other", Rows.Title(other.Disk), new Problem(bad).Message);
                return;
            }
        if (isConnecting)
        {
            await window.Connect(row, place);
            return;
        }
        if (await window.Work.Choose(row.Path, place) is { Ok: false } refused)
        {
            form.Error = new Problem(refused).Message;
            return;
        }
        await window.Refresh();
        window.ShowDisk(row.Path);
    }
}
