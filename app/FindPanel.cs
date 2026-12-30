using System.IO;
using System.Windows;
using System.Windows.Controls;
using Jsy.Desktop;

namespace WslDisks.App;

/// <summary>
/// Looks for disks and backups where the person says, and only when they say so. One panel with three states: where to look, what was found so far, and what comes into the list.
/// The search goes on when the panel is closed, and Find disks shows it again. Finding adds nothing, and adding connects nothing.
/// </summary>
internal sealed class FindPanel : SidePanel
{
    private readonly MainWindow window;
    private readonly Dictionary<CheckBox, Found> disks = [];
    private readonly Dictionary<CheckBox, FoundBackup> backups = [];
    private readonly Command add;
    private Scope scope = new(null);
    private Job? job;
    private bool isUnread;

    public FindPanel(MainWindow window)
    {
        this.window = window;
        (Title, HelpSubject) = (Lang.Say("find.title"), "find-disks");
        add = new Command(Lang.Say("find.add"), Add);
        Loaded += (_, _) => isUnread = false;
    }

    /// <summary>It searches, or it has found something that nobody has seen yet. Then Find disks leads here and does not begin again.</summary>
    public bool IsWaiting => job is { IsActive: true } || isUnread;

    public async Task Begin()
    {
        Title = Lang.Say("find.title");
        Body = new Notice { IsRunning = true, Message = Lang.Say("find.drives") };
        SetCommands();
        Ask(await Task.Run(window.Work.Drives));
    }

    private void Ask(Room[] rooms)
    {
        var folder = new PathField(Lang.Say("find.folder"), PathMode.Folder, "find");
        var drives = rooms.Select(room => (Tick: Choice.Tick(Lang.Say(room.IsRemovable ? "find.driveOut" : "find.drive", room.Folder[..2]), room.Fault is null ? Lang.Say("find.driveIs", Lang.Size(room.Total - room.Free), Lang.Size(room.Total)) : Lang.Say("find.driveSilent")), Path: room.Folder[..2] + "\\")).ToArray();
        RadioButton within = Choice.Pick("find", Lang.Say("find.within"), Lang.Say("find.withinIs")), some = Choice.Pick("find", Lang.Say("find.some"), Lang.Say("find.someIs")), all = Choice.Pick("find", Lang.Say("find.all"), Lang.Say("find.allIs"));
        CheckBox wantsDisks = Choice.Tick(Lang.Say("disks")), wantsBackups = Choice.Tick(Lang.Say("find.backups"), Lang.Say("find.backupsIs"));
        // The narrow place is proposed. Nothing of it runs before the button.
        (within.IsChecked, wantsDisks.IsChecked, wantsBackups.IsChecked) = (true, true, true);
        var form = new Form(Choice.Group(Lang.Say("find.ask"), Choice.With(within, folder), Choice.With(some, new Stack([.. drives.Select(drive => drive.Tick)])), all),
            Choice.Group(Lang.Say("find.what"), wantsDisks, wantsBackups), Words.Small(Lang.Say("find.changes")), File());  // Who knows the file needs no search.
        Body = form;
        SetCommands(form.Submit(Lang.Say("find.search"), () =>
        {
            string[]? places = all.IsChecked == true ? null : within.IsChecked == true ? [folder.Value] : [.. drives.Where(drive => drive.Tick.IsChecked == true).Select(drive => drive.Path)];
            form.Error = places is { Length: 0 } ? Lang.Say("find.noDrive") : wantsDisks.IsChecked != true && wantsBackups.IsChecked != true ? Lang.Say("find.noKind") : "";
            if (form.Error.Length > 0) return;
            scope = new Scope(places, wantsDisks.IsChecked == true, wantsBackups.IsChecked == true);
            _ = Search(false);
        }, "search"));
    }

    private string Place => scope.Places switch { null => Lang.Say("find.thisPc"), [var one] => one, var several => Rows.Names(several) };

    /// <param name="goesOn">Only the places that a stopped search left out. What it found is kept.</param>
    private async Task Search(bool goesOn)
    {
        var place = new PanelLine("search", Lang.Say("find.looksAt", Place), Lang.Say("find.begins")) { IsBoxed = true };
        var count = Words.Small("");
        var soFar = new Stack();
        var heading = Words.Section(Lang.Say("find.soFar"));
        heading.Visibility = System.Windows.Visibility.Collapsed;
        Finds? finds = null;
        int seen = 0;
        long next = 0;
        var mine = job = new Job(Lang.Say("find.job", Place), async (job, stop) =>
        {
            finds = await window.Work.Find(scope, goesOn, step =>
            {
                // A search passes hundreds of folders in a second. Nobody can read them, and the window has other work.
                long now = Environment.TickCount64;
                if (step.New is null && now < next) return;
                next = now + 150;
                Dispatcher.InvokeAsync(() =>
                {
                    place.Detail = step.Folder;
                    count.Text = Lang.Count("find.counted", step.Folders, Numbers(step.Disks, step.Backups));
                    if (step.New is not { } file) return;
                    heading.Visibility = System.Windows.Visibility.Visible;
                    soFar.Children.Add(new PanelLine(step.Backups > seen ? "backup" : "disk", Path.GetFileNameWithoutExtension(file), file));
                    seen = step.Backups;
                });
            }, stop);
            job.DoneWords = Lang.Say(finds.IsStopped ? "find.stoppedJob" : "find.doneJob", Numbers(finds.Disks.Length, finds.Backups.Length + finds.Lost.Length));
        }) { StopWords = Lang.Say("find.stop") };
        Title = Lang.Say("find.title");
        Body = new Stack(place, count, heading, soFar, Words.Small(Lang.Say("find.stays")));
        SetButtons(new Command(Lang.Say("find.stop"), mine.Stop).Button());
        window.Jobs.Start(mine);
        await mine.Ended;
        isUnread = !IsLoaded;
        if (finds is not null) Show(finds);
        else if (mine.Error is Refusal refusal) Refused(Lang.Say("find.failed"), Result.Of(refusal, false));
        else Refused(Lang.Say("find.failed"), new(End.Unknown, Codes.Other, mine.Problem));
    }

    /// <summary>"2 disks and 1 backup"</summary>
    private static string Numbers(int disks, int backups) => backups == 0 ? Lang.Count("find.disk", disks) : disks == 0 ? Lang.Count("find.backup", backups) : Lang.Say("names.two", Lang.Count("find.disk", disks), Lang.Count("find.backup", backups));

    private void Refused(string what, Result result)
    {
        Body = new Stack(new Notice { Outcome = Outcome.Warning, Title = what, Message = new Problem(result).Message, Details = result.Detail }, File());
        SetCommands(new Command(Lang.Say("find.elsewhere"), Begin));
    }

    /// <summary>For a disk in a folder that this account may not look into.</summary>
    private Button File() => new Command(Lang.Say("find.file"), window.OpenFiles).Button(Look.Link);

    private void Show(Finds found)
    {
        disks.Clear();
        backups.Clear();
        int all = found.Disks.Length + found.Backups.Length;
        Title = all + found.Lost.Length > 0 ? Numbers(found.Disks.Length, found.Backups.Length + found.Lost.Length) : Lang.Say("find.title");
        UIElement[] stopped = !found.IsStopped ? [] : [new Notice { Title = Lang.Say("find.stopped"), Message = Lang.Count("find.looked", found.Folders) + (found.Left.Length > 0 ? " " + Lang.Count("find.left", found.Left.Length, found.Left[0]) : "") }];
        UIElement[] none = all + found.Lost.Length > 0 ? [] : [Words.Body(Lang.Say(window.HasDisks ? "find.none" : "find.nothing", Place)), Words.Body(Lang.Say("find.noneWhy"))];
        UIElement[] lost = found.Lost.Length > 0 ? [Words.Section(Lang.Count("find.lost", found.Lost.Length)), .. found.Lost.Select(Line)] : [];
        UIElement[] unclear = found.Unclear.Length > 0 ? [Words.Section(Lang.Count("find.unclear", found.Unclear.Length)), .. found.Unclear.Select(Line)] : [];
        UIElement[] rests = found.Rests is { Length: > 0 } files ? [Words.Section(Lang.Count("find.rest", files.Length)), .. files.Select(Line)] : [];
        UIElement[] closed = found.Disks.Length == 0 && found.Closed > 0 ? [Words.Small(Lang.Count("find.closed", found.Closed))] : [];
        var ways = new List<UIElement>();
        if (found.Left.Length > 0) ways.Add(new Command(Lang.Say("find.goOn"), () => { _ = Search(true); }).Button(Look.Link));
        ways.Add(new Command(Lang.Say("find.elsewhere"), Begin).Button(Look.Link));
        ways.Add(File());
        UIElement[] note = all > 0 ? [Words.Small(Lang.Say("find.only"))] : [];
        Body = new Stack([.. stopped, .. none, .. found.Disks.Select(Line), .. found.Backups.Select(Line), .. lost, .. unclear, .. rests, .. closed, new Cluster([.. ways]), .. note]);
        SetCommands(all > 0 ? [add] : [new Command(Lang.Say("find.again"), () => { _ = Search(false); })]);
        Count();
    }

    private PanelLine Line(Lost disk) => new("backup", disk.Name, Lang.Say("find.lostIs", Lang.When(disk.Newest.When.LocalDateTime), disk.Newest.Path, Lang.Size(disk.Newest.Bytes)),
        new Command(Lang.Say("backup.put"), () => window.PutBack(disk)).Button(Look.Link));

    private PanelLine Line(Unclear file) => new(file.Code == Codes.NoBackup ? "backup" : "disk", file.Path, file.Code == Codes.NoBackup ? Lang.Say("files.copy") : new Problem(new(End.Refused, file.Code)).Message,
        file.Code == Codes.Access ? new Command(Lang.Say("find.allow"), () => window.Open(new AllowPanel(window, file.Path) { Previous = this })).Button(Look.Link) : null);

    private PanelLine Line(Rest rest) => new("file", rest.Path, Lang.Size(rest.Bytes) + ". " + Lang.Say("find.restIs"), new Command(Lang.Say("backup.delete"), () => Delete(rest)).Button(Look.Link));

    private async Task Delete(Rest rest)
    {
        // Without the whole disk this may be the only thing that is left of it.
        var ask = new ConfirmPanel(Lang.Say("find.restQuestion"), Lang.Say("find.restVerb"), Lang.Say(rest is { IsDisk: true, Whole: null } ? "find.restAlone" : "delete.message")).Goes(Lang.Say("delete.goes", rest.Path, Lang.Size(rest.Bytes)));
        if (rest.Whole is { } whole) ask = ask.Stays(Lang.Say("find.restWhole", whole));
        if (!await window.Ask(ask)) return;
        var result = await window.Work.DeleteRest(rest);
        await Search(false);
        if (!result.Ok && Body is Stack page) Parts.Tell(page, isFirst: true, result: new Notice { Outcome = Outcome.Warning, Message = new Problem(result).Message, Details = result.Detail });
    }

    private PanelLine Line(Found disk)
    {
        string detail = Lang.Say("find.where", disk.Path, Lang.Size(disk.FileBytes)) + "\n" + (disk.Folder is not { } folder ? Lang.Say("files.never")
            : Lang.Say(disk.IsConnected ? "find.at" : "find.was", disk.Linux is { } linux ? Lang.Say("row.where", folder, linux) : folder));
        if (disk.Was is { } was) detail += "\n" + Lang.Say("find.moved", was);
        if (disk.Copies > 0) detail += "\n" + Lang.Count("find.copies", disk.Copies);
        return Tick(disks, disk, disk.Name, detail);
    }

    private PanelLine Line(FoundBackup backup) => Tick(backups, backup, Lang.Say("find.backupOf", backup.Name, Lang.When(backup.When.LocalDateTime)),
        Lang.Say("find.where", backup.Path, Lang.Size(backup.Bytes)) + "\n" + (backup.IsListed ? Lang.Say("find.belongs", backup.Name) : Lang.Say("find.belongsToo", backup.Name)));

    /// <summary>To add one costs nothing and is what the person came for, so it is ticked already.</summary>
    private PanelLine Tick<T>(Dictionary<CheckBox, T> to, T what, string title, string detail)
    {
        var tick = Choice.Tick(title, detail);
        tick.IsChecked = true;
        to[tick] = what;
        tick.Checked += (_, _) => Count();
        tick.Unchecked += (_, _) => Count();
        return new PanelLine(tick);
    }

    private static T[] Ticked<T>(Dictionary<CheckBox, T> from) => [.. from.Where(choice => choice.Key.IsChecked == true).Select(choice => choice.Value)];

    private void Count()
    {
        int count = Ticked(disks).Length + Ticked(backups).Length;
        add.Off = count == 0 ? Lang.Say("find.tick") : null;
        add.Words = count == 0 ? Lang.Say("find.add") : Lang.Say("find.addCount", count);
    }

    private async Task Add()
    {
        var result = await window.Work.Add(Ticked(disks), Ticked(backups));
        await window.Refresh();
        if (result.Ok) window.ClosePanel();
        else Refused(Lang.Say("find.partly"), result);
    }
}
