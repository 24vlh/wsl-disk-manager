using System.Windows;
using System.Windows.Controls;
using Jsy.Desktop;

namespace WslDisks.App;

/// <summary>Several disks are backed up as one set. They leave Linux together, so their backups belong to the same moment, and each is connected again as soon as its own copy is done.</summary>
internal sealed class BackUpSetPanel : ManyPanel
{
    private readonly (Row Row, CheckBox Tick, long Bytes)[] disks;
    private readonly TextBox name = new() { Text = Lang.Say("set.usual", Lang.Date(DateTime.Today)) };
    private readonly PathField place = new(Lang.Say("backup.folder"), PathMode.Folder, "backups") { IsWritten = true, MayBeNew = true };
    private readonly FormChoice kind = new();
    private readonly Command go;
    private string proposed = "";

    /// <param name="ticked">The disks that the person chose in the list. When there are none, all of them take part.</param>
    public BackUpSetPanel(MainWindow window, Row[] rows, IReadOnlyCollection<string> ticked) : base(window)
    {
        (Title, HelpSubject) = (Lang.Say("set.title"), "backups");
        disks = [.. rows.Select(row =>
        {
            long bytes = window.View(row.Path)?.File.Length ?? 0;
            string users = Rows.Names(window.Users(row));
            var tick = Choice.Tick(row.Title, users.Length > 0 ? Lang.Say("set.waits", Lang.Size(bytes), users) : Lang.Size(bytes));
            tick.IsChecked = ticked.Count == 0 || ticked.Contains(row.Path);
            return (row, tick, bytes);
        })];
        var nameField = new Field(Lang.Say("set.name"), name);
        var form = new Form(Words.Body(Lang.Say("set.is")), Choice.Group(Lang.Say("set.which"), [.. disks.Select(disk => disk.Tick)]), nameField, place, kind.Parts);
        form.Check(nameField, () => name.Text.Trim().Length == 0 ? Lang.Say("new.needsName") : name.Text.IndexOfAny(System.IO.Path.GetInvalidFileNameChars()) >= 0 ? Lang.Say("problem.name") : null);
        go = form.Submit(Lang.Count("set.go", rows.Length), Go);
        foreach (var disk in disks)
        {
            disk.Tick.Checked += (_, _) => Draw();
            disk.Tick.Unchecked += (_, _) => Draw();
        }
        name.TextChanged += (_, _) => Propose();
        Propose();
        Draw();
        Body = form;
        SetCommands(go);
    }

    private Row[] Chosen => [.. disks.Where(disk => disk.Tick.IsChecked == true).Select(disk => disk.Row)];

    /// <summary>A set has a folder of its own, which follows the name until the person writes another one.</summary>
    private void Propose()
    {
        if (place.Value != proposed || name.Text.Trim() is not { Length: > 0 } wanted || wanted.IndexOfAny(System.IO.Path.GetInvalidFileNameChars()) >= 0) return;
        place.Value = proposed = Rules.Join(Work.Preferences.Backups, wanted);
    }

    private void Draw()
    {
        int count = Chosen.Length;
        go.Words = Lang.Count("set.go", count);
        go.Off = count == 0 ? Lang.Say("set.choose") : null;
        place.Needs = disks.Where(disk => disk.Tick.IsChecked == true).Sum(disk => disk.Bytes);
    }

    private async Task Go()
    {
        string title = name.Text.Trim();
        var to = new BackupTo(place.Value, kind.IsPortable);
        if (await AllFree(Chosen) is not { } rows) return;
        SetResult? result = null;
        var stack = await Run(title, rows, Lang.Say("set.stop"), async (job, steps, stop) =>
        {
            // First all of them leave Linux, then the copies begin. So the first copy starts the first step.
            result = await Work.BackUpSet([.. rows.Select(row => row.Path)], title, to, Steps(job, rows, steps, progress => progress.Step is "copy" or "compare"), _ => job.StopsLater, stop);
            Settle(rows, steps, result.Disks);
            End(job, rows.Length, result.Disks.Count(disk => disk.Result.Ok), result.Disks.Count(disk => !disk.Result.Ok && disk.Result.End != WslDisks.End.Stopped), done => Lang.Count("set.done", done, rows.Length));
        }, Lang.Say("set.stopLater"));
        if (result is null) return;
        Window.Untick([.. result.Disks.Where(disk => disk.Result.Ok).Select(disk => disk.Path)]);
        await Show(stack, rows, result);
    }

    private async Task Show(Stack stack, Row[] rows, SetResult result)
    {
        var good = result.Disks.Where(disk => disk.Result.Ok).ToArray();
        if (good.Length == 0)
        {
            stack.Children.Add(Words.Body(Lang.Say("set.none")));
            return;
        }
        if (good.Length < rows.Length) Parts.Tell(stack, new Notice { Outcome = Outcome.Warning, Title = Lang.Say("set.notWhole"), Message = Lang.Say("set.notWholeIs") });
        foreach (var row in rows.Where(row => good.All(disk => disk.Path != row.Path)))
            stack.Children.Add(new PanelLine("disk", row.Title, Lang.Say("set.missing"), new Command(Lang.Say("set.again"), () => Window.Open(new MissingPanel(Window, row, result.Set.Id, result.Set.Name))).Button()) { IsBoxed = true, State = Tone.Caution });
        var view = (await Work.Sets()).FirstOrDefault(view => view.Set.Id == result.Set.Id);
        if (view is not null) stack.Children.Add(new LineButton(new Command(Lang.Say("set.open"), () => Window.Open(new SetPanel(Window, view) { Previous = this }), "archive"), Lang.Say("set.openIs")));
        if (good[0].Result.Backup is { } file) stack.Children.Add(new Cluster(new Command(Lang.Say("set.folder"), () => Work.ShowFile(file.Output)).Button(Look.Link)));
    }
}

/// <summary>One disk of a set that has no backup there yet. Its files are of a later moment than those of the others, and the set says so.</summary>
internal sealed class MissingPanel : CarePanel
{
    private readonly Guid set;

    public MissingPanel(MainWindow window, Row row, Guid set, string name) : base(window, row)
    {
        this.set = set;
        (Title, Detail, HelpSubject) = (Lang.Say("list.backup") + " " + row.Title, name, "backups");
        Body = new Stack([.. Users, Words.Body(Lang.Say("set.later")), Words.Small(Lang.Say("care.meanwhile", row.Title))]);
        SetCommands(new Command(Lang.Say("backup.now"), () => Do(Lang.Say("backup.now"), () => Lang.Say("set.added", row.Title, name), Lang.Say("backup.stop"),
            [("check", Lang.Say("backup.free", row.Title)), ("copy", Lang.Say("backup.copy")), ("compare", Lang.Say("backup.compare")), ("connect", Lang.Say("care.back", row.Title))],
            (tell, stop) => Work.BackUpMissing(this.set, row.Path, tell, stop), new Command(Lang.Say("all.title"), window.AllBackups))));
    }
}

/// <summary>One set: which disks it holds, whether they fit together, and the way back for all of them.</summary>
internal sealed class SetPanel : ManyPanel
{
    private readonly SetView set;
    private Backup[] backups = [];

    public SetPanel(MainWindow window, SetView set) : base(window)
    {
        this.set = set;
        (Title, Detail, HelpSubject) = (set.Set.Name, Lang.When(set.Set.Moment.LocalDateTime), "backups");
        Body = new Notice { IsRunning = true, Message = Lang.Say("backup.look") };
        Begin();
    }

    private async void Begin()
    {
        backups = [.. (await Work.AllBackups()).SelectMany(disk => disk.Backups)];
        var parts = new List<UIElement> { new Notice { Outcome = set.IsComplete ? Outcome.Verified : Outcome.Warning, Title = Lang.Say(set.IsComplete ? "set.wholeTitle" : "set.brokenTitle"), Message = Lang.Say(set.IsComplete ? "set.wholeIs" : "set.brokenIs") } };
        foreach (var part in set.Parts)
        {
            var row = Row(part);
            if (part.Backup is { } view && Of(view) is { } backup)
                parts.Add(new LineButton(new Command(part.Disk.Title, () => Window.Open(new BackupPanel(Window, row, part.Disk.Title, backup) { Previous = this }), "backup"), (part.IsLater ? Lang.Say("set.isLater") + " " : "") + BackupsPanel.Said(backup)));
            else parts.Add(new PanelLine("missingSource", part.Disk.Title, Lang.Say("set.missing"), row is null ? null : new Command(Lang.Say("set.again"), () => Window.Open(new MissingPanel(Window, row, set.Set.Id, set.Set.Name) { Previous = this })).Button()) { IsBoxed = true, State = Tone.Caution });
        }
        Body = new Stack([.. parts, Words.Small(Lang.Say("set.each"))]);
        bool isAny = Usable.Length > 0;
        SetCommands(new Command(Lang.Say("set.check"), Check) { Off = isAny ? null : Lang.Say("set.nothing") }, new Command(Lang.Say("set.put"), Ask) { Off = isAny ? null : Lang.Say("set.nothing") });
    }

    private Row? Row(SetPart part) => Window.Disks.FirstOrDefault(row => Window.View(row.Path)?.Disk.Image == part.Disk.Image);
    private Backup? Of(BackupView view) => backups.FirstOrDefault(backup => backup.Path == view.Record.Output);
    private (SetPart Part, Backup Backup)[] Usable => [.. set.Parts.Where(part => part.Backup is not null).Select(part => (part, Of(part.Backup!))).Where(item => item.Item2 is { Code: "" or Codes.Unverified }).Select(item => (item.part, item.Item2!))];

    /// <summary>A line for every backup of the set, also for a disk that is not in the list any more.</summary>
    private Dictionary<string, (Row Row, Backup Backup)> Lines(Func<SetPart, Backup, string> path) => Usable.Select(item => (Row: Row(item.Part) ?? new Source(path(item.Part, item.Backup), item.Part.Disk.Title).Row(Window), item.Backup)).ToDictionary(item => item.Row.Path);

    private async Task Check()
    {
        var lines = Lines((_, backup) => backup.Path);
        Row[] rows = [.. lines.Values.Select(line => line.Row)];
        await Each(Lang.Say("set.checkTitle", set.Set.Name), rows, Lang.Say("backup.stopCheck"), done => Lang.Count("set.right", done), async (row, tell, stop) =>
        {
            var result = await Work.CheckBackup(lines[row.Path].Backup, tell, stop);
            return result.Code == Codes.Different ? result with { Code = Codes.Changed } : result;
        });
        SetButtons(new Command(Lang.Say("set.open"), Begin).Button());
    }

    /// <summary>Says for each disk what becomes of its file of today, before anything changes.</summary>
    private async Task Ask()
    {
        var plan = await Work.Plan("disk");
        var lines = Lines((part, _) => WslDisks.App.EngineWork.FileOf(plan.Place, part.Disk.Title));
        Row[] rows = [.. lines.Values.Select(line => line.Row)];
        bool Is(Row row) => Window.Disks.Any(other => other.Path == row.Path);
        Body = new Stack([Words.Body(Lang.Say("set.putIs", Detail)), .. rows.Select(row => new PanelLine("disk", row.Title, Is(row) ? Window.Holds(row) is { } off ? Lang.Say("set.putNot", off) : Lang.Say("set.putBeside") : Lang.Say("set.putAt", row.Path)) { IsBoxed = true })]);
        rows = [.. rows.Where(row => !Is(row) || Window.Holds(row) is null)];
        SetCommands(new Command(Lang.Say("set.open"), Begin), new Command(Lang.Count("set.putNow", rows.Length), async () =>
        {
            if (await AllFree(rows) is not { } free) return;
            await Each(Lang.Say("set.put"), free, Lang.Say("put.stop"), done => Lang.Count("set.putDone", done), (row, tell, stop) => Work.PutBack(row.Path, lines[row.Path].Backup, null, tell, stop));
            // The files of before still take room. Each one is deleted in the panel of its disk.
            if (free.Any(row => Window.View(row.Path)?.Unfinished is { IsQuestion: true })) ((Stack)Body!).Children.Add(Words.Small(Lang.Say("set.putOld")));
        }) { Off = rows.Length == 0 ? Lang.Say("set.nothing") : null });
    }
}
