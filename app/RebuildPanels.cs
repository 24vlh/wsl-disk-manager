using System.Windows;
using System.Windows.Controls;
using Jsy.Desktop;

namespace WslDisks.App;

/// <summary>Before WSL is set up again: every disk leaves Linux, with a backup first if the person wants one, and a list says where each one was connected.</summary>
internal sealed class PreparePanel : ManyPanel
{
    private readonly (Row Row, CheckBox Tick, long Bytes)[] disks;
    private readonly CheckBox backs;
    private readonly PathField place = new(Lang.Say("backup.folder"), PathMode.Folder, "backups") { IsWritten = true, MayBeNew = true }, file;
    private readonly Form form;
    private readonly Command go;

    public PreparePanel(MainWindow window, Row[] rows) : base(window)
    {
        (Title, HelpSubject) = (Lang.Say("rebuild.title"), "rebuild");
        disks = [.. rows.Select(row => (row, Choice.Tick(row.Title, row.LinuxDetail), window.View(row.Path)?.File.Length ?? 0))];
        foreach (var disk in disks) disk.Tick.IsChecked = true;
        backs = Choice.Switch(Lang.Say("rebuild.backup"));
        file = new PathField(Lang.Say("rebuild.list"), PathMode.NewFile, "lists", ListKind) { IsWritten = true, MayReplace = true, MayBeNew = true, UsualName = Lang.Say("rebuild.name") + ".json", Value = Rules.Join(Work.Preferences.Backups, Lang.Say("rebuild.name") + ".json"), Help = Lang.Say("rebuild.listIs") };
        place.Value = Work.Preferences.Backups;
        form = new Form(Words.Body(Lang.Say("rebuild.is") + " " + Lang.Say("rebuild.untouched")), Choice.Group(Lang.Say("set.which"), [.. disks.Select(disk => disk.Tick)]), Words.Section(Lang.Say("rebuild.before")), Choice.With(backs, place), file);
        go = form.Submit(Lang.Count("rebuild.go", rows.Length), Go);
        foreach (var tick in disks.Select(disk => disk.Tick).Append(backs))
        {
            tick.Checked += (_, _) => Draw();
            tick.Unchecked += (_, _) => Draw();
        }
        Draw();
        Body = form;
        SetCommands(go);
    }

    public static FileKind ListKind => new(Lang.Say("rebuild.kind"), "json");
    private Row[] Chosen => [.. disks.Where(disk => disk.Tick.IsChecked == true).Select(disk => disk.Row)];

    private void Draw()
    {
        int count = Chosen.Length;
        long bytes = disks.Where(disk => disk.Tick.IsChecked == true).Sum(disk => disk.Bytes);
        go.Words = Lang.Count("rebuild.go", count);
        go.Off = count == 0 ? Lang.Say("set.choose") : null;
        place.Needs = backs.IsChecked == true ? bytes : 0;
        Choice.Explain(backs, Lang.Say("rebuild.backupIs", Lang.Size(bytes)));
    }

    private async Task Go()
    {
        string list = file.Value;
        BackupTo? to = backs.IsChecked == true ? new(place.Value) : null;
        if (await AllFree(Chosen) is not { } rows) return;
        SetResult? result = null;
        var stack = await Run(Title, rows, Lang.Say("new.stop"), async (job, steps, stop) =>
        {
            result = await Work.Prepare([.. rows.Select(row => row.Path)], list, Lang.Say("set.usual", Lang.Date(Clock.Now.Date)), to, Steps(job, rows, steps, to is null ? null : progress => progress.Step is "copy" or "compare"), stop);
            Settle(rows, steps, result.Disks);
            // The list itself can be what failed. Then it stands in the answer under its own path.
            foreach (var one in result.Disks.Where(disk => disk.Path == list && !disk.Result.Ok)) job.Write(new Problem(one.Result).Message + " " + one.Result.Detail);
            End(job, rows.Length, result.Disks.Count(disk => disk.Result.Ok), result.Disks.Count(disk => !disk.Result.Ok && disk.Result.End != WslDisks.End.Stopped), done => Lang.Count("rebuild.ready", done));
        });
        if (result is null) return;
        if (!result.Ok)
        {
            Parts.Tell(stack, [.. result.Disks.Where(disk => !disk.Result.Ok).Select(one => Parts.Bad(one.Result, rows.FirstOrDefault(row => row.Path == one.Path)?.Title ?? one.Path))]);
            stack.Children.Add(Words.Body(Lang.Say("rebuild.partly")));
            SetCommands(new Command(Lang.Say("rebuild.again"), () => { Body = form; SetCommands(go); }));
            return;
        }
        stack.Children.Add(new Notice { Outcome = Outcome.Verified, Title = Lang.Say("rebuild.can"), Message = Lang.Say("rebuild.canIs") });
        stack.Children.Add(new PanelLine("report", Lang.Say("rebuild.kind"), list, new Command(Lang.Say("menu.file"), () => Work.ShowFile(list)).Button()) { IsBoxed = true });
        stack.Children.Add(new Notice { Outcome = Outcome.Information, Message = Lang.Say("rebuild.waits") });
        SetCommands(new Command(Lang.Say("rebuild.back"), Window.BringDisksBack));
    }
}

/// <summary>The disks that waited for a new WSL: which Linux and which folder each one gets now. The app proposes the places of before.</summary>
internal sealed class BringBackPanel : ManyPanel
{
    private readonly (Row Row, ListedDisk Disk, CheckBox Tick, PlaceFields Place)[] disks;
    private readonly Picker<Guid> all = new(Lang.Say("how.pick"));
    private readonly Command save, connect;

    public BringBackPanel(MainWindow window, DiskList list) : base(window)
    {
        (Title, HelpSubject) = (Lang.Count("rebuild.bring", list.Disks.Length), "rebuild");
        all.Options = [.. window.Systems.Select(one => new Option<Guid>(one.Id, one.Name) { Glyph = "terminal", Detail = PlaceFields.About(one) })];
        Guid? usual = window.Systems.FirstOrDefault(one => list.Disks.Any(disk => disk.Distribution == one.Id || disk.Linux == one.Name))?.Id ?? window.Usual;
        disks = [.. list.Disks.Where(disk => disk.IsThere).Select(disk => (Row: window.Disks.FirstOrDefault(row => row.Path == disk.Path), Disk: disk)).Where(item => item.Row is not null).Select(item =>
        {
            // A Linux that was installed again has the same name and another identifier.
            var own = window.Systems.FirstOrDefault(one => one.Id == item.Disk.Distribution || one.Name == item.Disk.Linux)?.Id ?? usual;
            var place = new PlaceFields(window, item.Disk.Path, own, item.Disk.Folder ?? window.Folder(item.Row!));
            var tick = Choice.Tick(item.Row!.Title, Lang.Say(item.Disk.Returns ? "rebuild.returns" : "rebuild.staysOff"));
            tick.IsChecked = true;
            return (item.Row!, item.Disk, tick, place);
        })];
        Detail = Lang.Say("rebuild.made", Lang.When(list.Made.LocalDateTime));
        bool isSame = disks.All(disk => disk.Place.Chosen == usual);
        var gone = list.Disks.Where(disk => !disk.IsThere).ToArray();
        string? lost = list.Disks.Select(disk => disk.Linux).OfType<string>().FirstOrDefault(name => window.Systems.All(one => one.Name != name));
        var common = new Field(Lang.Say("rebuild.linux"), all);
        Command each = null!;
        each = new Command(Lang.Say("rebuild.each"), () => Own(true));
        if (usual is { } chosen) all.Choose(chosen);
        all.Changed += _ => { if (common.Visibility == Visibility.Visible && all.Chosen is { } one) foreach (var disk in disks) disk.Place.Choose(one.Value); };
        Body = new Stack([.. lost is null ? Array.Empty<UIElement>() : [Words.Body(Lang.Say("rebuild.gone", lost))], common, .. disks.Select(disk => Choice.With(disk.Tick, new Stack(disk.Place.Linux, disk.Place.Lacks, disk.Place.Folder))),
            .. window.Systems.Length > 1 ? [each.Button(Look.Link)] : Array.Empty<UIElement>(),
            .. gone.Select(disk => new PanelLine("missingSource", disk.Title, Lang.Say("rebuild.lost", disk.Path), new Command(Lang.Say("find.disks"), () => window.Find()).Button()) { IsBoxed = true, State = Tone.Caution }),
            new Command(Lang.Say("rebuild.end"), () => { window.Work.EndWaiting(); window.ClosePanel(); }).Button(Look.Link)]);
        save = new Command(Lang.Say("rebuild.save"), () => Bring(false));
        connect = new Command(Lang.Count("rebuild.connect", list.Disks.Length), () => Bring(true));
        foreach (var disk in disks)
        {
            disk.Tick.Checked += (_, _) => Draw();
            disk.Tick.Unchecked += (_, _) => Draw();
        }
        SetCommands(save, connect);
        Own(!isSame);
        Draw();

        void Own(bool isOwn)
        {
            // Nothing is lost by it: each disk keeps the Linux that was chosen for all.
            common.Visibility = isOwn ? Visibility.Collapsed : Visibility.Visible;
            each.IsHidden = isOwn;
            foreach (var disk in disks) disk.Place.Linux.Visibility = isOwn ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    private Row[] Chosen => [.. disks.Where(disk => disk.Tick.IsChecked == true).Select(disk => disk.Row)];

    private void Draw()
    {
        int count = Chosen.Length;
        connect.Words = Lang.Count("rebuild.connect", count);
        save.Off = connect.Off = count == 0 ? Lang.Say("set.choose") : null;
    }

    private async Task Bring(bool isConnecting)
    {
        var rows = Chosen;
        if (disks.Any(disk => disk.Tick.IsChecked == true && disk.Place.Chosen is null)) return;
        // The fields are read here, because the work runs beside the window.
        var places = disks.Where(disk => disk.Tick.IsChecked == true).ToDictionary(disk => disk.Row.Path, disk => new LinuxPlace(disk.Place.Chosen!.Value, disk.Place.Path, disk.Disk.Returns));
        var all = await Each(Title, rows, Lang.Say("new.stop"), done => Lang.Count(isConnecting ? "rebuild.connected" : "rebuild.saved", done), (row, tell, stop) =>
            isConnecting ? Work.Connect(row.Path, places[row.Path], tell, stop) : Work.Choose(row.Path, places[row.Path]));
        // What was saved needs no reminder. A disk that could not be connected still waits in its row, with its reason.
        if (all.Length == rows.Length && all.All(item => item.Result.Ok) && rows.Length == disks.Length) Work.EndWaiting();
        foreach (var (row, _) in all.Where(item => !item.Result.Ok)) ((Stack)Body!).Children.Add(new PanelLine("disk", row.Title, Lang.Say("rebuild.alone"), new Command(Lang.Say("menu.how"), () => Window.How([row.Path])).Button()) { IsBoxed = true });
        await Window.Refresh();
    }
}
