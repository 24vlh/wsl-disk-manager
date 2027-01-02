using System.Windows;
using System.Windows.Controls;
using Jsy.Desktop;

namespace WslDisks.App;

/// <summary>The backups of one disk, and one press for a new one.</summary>
internal sealed class BackupsPanel : CarePanel
{
    public BackupsPanel(MainWindow window, Row row) : base(window, row)
    {
        (Title, Detail, HelpSubject) = (Lang.Say("backup.title", row.Title), Lang.Say("backup.to", window.Work.BackupsOf(row.Path)), "backups");
        Body = new Notice { IsRunning = true, Message = Lang.Say("backup.look") };
        window.Follow(this, () => { foreach (var command in waiting) command.Off = Off; });
    }

    private BackupRecord? made;
    /// <summary>What cannot begin while something else works on the disk.</summary>
    private readonly List<Command> waiting = [];

    private Command Waits(Command command)
    {
        command.Off = Off;
        waiting.Add(command);
        return command;
    }

    public async Task Begin()
    {
        Detail = Lang.Say("backup.to", Work.BackupsOf(Row.Path));
        var all = await Work.Backups(Row.Path);
        waiting.Clear();
        var lines = all.Select(backup => (UIElement)new LineButton(new Command(Lang.When(backup.When.LocalDateTime, alone: true), () => Window.Open(new BackupPanel(Window, Row, Row.Title, backup) { Previous = this }), "backup"), Said(backup)));
        UIElement[] first = all.Length == 0 ? [Words.Body(Lang.Say("backup.none"))] : [];
        UIElement[] apart = all.Length > 0 && !all.Any(backup => backup.IsApart) ? [new Notice { Outcome = Outcome.Warning, Message = Lang.Say("backup.same", Row.Drive) }] : [];
        // A disk with a folder of its own says so, and one press gives it up.
        var ways = new Cluster(Elsewhere().Button(Look.Link), Waits(new Command(Lang.Say("menu.leave"), () => Window.Leave(Row))).Button(Look.Link));
        if (HasOwn) ways.Children.Add(new Command(Lang.Say("backup.asAll", Work.Preferences.Backups), AsAll).Button(Look.Link));
        var (title, words, isWrong) = PlanPanel.Said(Window.View(Row.Path)?.Plan);
        var plan = new PanelLine("clock", title, words, new Command(Lang.Say(Window.View(Row.Path)?.Plan is null ? "plan.open" : "plan.change"), () => Window.Open(new PlanPanel(Window, Row) { Previous = this })).Button(Look.Link)) { IsBoxed = true };
        if (isWrong) plan.State = Tone.Caution;
        Body = new Stack([.. Users, .. first, .. apart, plan, ways, .. lines, Words.Small(Lang.Say("backup.rules", Row.Title))]);
        SetCommands(Waits(new Command(Lang.Say("backup.now"), () => Make(null))));
    }

    /// <summary>Why this disk cannot be copied now. Its backups can be used all the same.</summary>
    private string? Off => Window.View(Row.Path) is null ? null : Window.CannotCopy(Row);

    /// <summary>Path, size and state in one line.</summary>
    internal static string Said(Backup backup) => Lang.Say("backup.is", backup.Path, Lang.Size(backup.Bytes), Lang.Say(Now(backup)));

    private static string Now(Backup backup) => backup.Code switch
    {
        Codes.DriveMissing => "backup.away", Codes.InUse => "backup.taken", Codes.Access or Codes.Other => "backup.unread", Codes.Changed => "backup.changed", _ => backup.IsChecked ? "backup.checked" : "backup.unchecked"
    };

    protected override Command? Way(string code) => code is Codes.NoRoom or Codes.DriveMissing ? Elsewhere() : null;

    private bool HasOwn => !Work.BackupsOf(Row.Path).Equals(Work.Preferences.Backups, StringComparison.OrdinalIgnoreCase);

    private Command Elsewhere() => Waits(new(Lang.Say("backup.elsewhere"), Ask));

    /// <summary>Another folder or another form, and for what the folder counts. Nothing is kept before the button.</summary>
    private void Ask()
    {
        var place = new PathField(Lang.Say("backup.folder"), PathMode.Folder, "backups") { IsWritten = true, MayBeNew = true, Needs = Window.View(Row.Path)?.File.Allocated ?? 0, Value = Work.BackupsOf(Row.Path) };
        RadioButton now = Choice.Pick("backups", Lang.Say("backup.onlyNow"), Lang.Say("backup.onlyNowIs")), always = Choice.Pick("backups", Lang.Say("backup.always", Row.Title), Lang.Say("backup.alwaysIs")),
            all = Choice.Pick("backups", Lang.Say("backup.all"), Lang.Say("backup.allIs"));
        now.IsChecked = true;
        var kind = new FormChoice();
        var form = new Form([.. Users, place, Choice.Group(Lang.Say("backup.counts"), now, always, all), kind.Parts]);
        Body = form;
        SetCommands(new Command(Lang.Say("backup.show"), Begin), form.Submit(Lang.Say("backup.now"), async () =>
        {
            string folder = place.Value;
            if (always.IsChecked == true && await Work.SetBackupsOf(Row.Path, folder) is { Ok: false } refused)
            {
                form.Error = new Problem(refused).Message;
                return;
            }
            if (all.IsChecked == true)
            {
                // A folder of its own would still win over the one for all.
                Work.Preferences = Work.Preferences with { Backups = folder };
                await Work.SetBackupsOf(Row.Path, null);
            }
            Detail = Lang.Say("backup.to", folder);
            await Make(new(now.IsChecked == true ? folder : null, kind.IsPortable));
        }));
    }

    private async Task AsAll()
    {
        var result = await Work.SetBackupsOf(Row.Path, null);
        await Begin();
        if (!result.Ok) Parts.Tell((Stack)Body!, Parts.Bad(result), isFirst: true);
    }

    /// <param name="to">Null takes the folder that counts for this disk, as a disk file.</param>
    private Task Make(BackupTo? to) => Do(Lang.Say("backup.now"), () => made is { } file ? Lang.Say("backup.done", Row.Title, Rules.Folder(file.Output), Lang.Size(file.Bytes ?? 0)) : Row.Title, Lang.Say("backup.stop"),
        [("check", Lang.Say("backup.free", Row.Title)), ("copy", Lang.Say("backup.copy")), ("compare", Lang.Say("backup.compare")), ("connect", Lang.Say("care.back", Row.Title))],
        async (tell, stop) =>
        {
            var result = await Work.BackUp(Row.Path, to, false, tell, stop);
            made = result.Backup;
            return result;
        }, new Command(Lang.Say("backup.show"), Begin), Row.Next == App.Do.Repair ? new Command(Lang.Say("do.repair"), () => Window.Next(Row.Path)) : null);
}

/// <summary>A disk file, or one portable file: the same question wherever a backup is made.</summary>
internal sealed class FormChoice
{
    private readonly RadioButton portable;

    public FormChoice()
    {
        var file = Choice.Pick("form", Lang.Say("form.file"), Lang.Say("form.fileIs"));
        portable = Choice.Pick("form", Lang.Say("form.portable"), Lang.Say("form.portableIs"));
        file.IsChecked = true;
        Parts = Choice.Group(Lang.Say("form.title"), file, portable);
    }

    public FrameworkElement Parts { get; }
    public bool IsPortable => portable.IsChecked == true;
}

/// <summary>One backup: what it is, whether it is as good as on the day it was made, and everything that can be done with it.</summary>
internal sealed class BackupPanel : SidePanel
{
    private readonly MainWindow window;
    private readonly Row? row;
    private readonly string name;
    private readonly Backup backup;

    /// <param name="row">The disk of the list that it belongs to. Null when that one is not in the list any more.</param>
    public BackupPanel(MainWindow window, Row? row, string name, Backup backup)
    {
        (this.window, this.row, this.name, this.backup) = (window, row, name, backup);
        (Title, Detail, HelpSubject) = (Lang.Say("backup.of", Lang.When(backup.When.LocalDateTime)), name, "backups");
        Draw();
        window.Follow(this, Renew);
    }

    private Command? over, compare;

    /// <summary>Work on the disk begins and ends while this panel is open.</summary>
    private void Renew()
    {
        if (row is null || window.View(row.Path) is null || over is null || compare is null) return;
        over.Off = Unread ?? window.Holds(row);
        compare.Off = window.CannotCopy(row);
    }

    private Source Source => new(backup.Path, name, row?.Path, backup.When.LocalDateTime);
    private bool IsThere => backup.Code is "" or Codes.Unverified or Codes.Changed;
    /// <summary>A backup whose file was only found has to be read once before it takes the place of anything.</summary>
    private string? Unread => backup.Code == Codes.Unverified ? Lang.Say("backup.first") : null;

    private void Draw()
    {
        var file = new Fact(Lang.Say("facts.file"), backup.Path);
        file.SetButtons(Parts.Path(backup.Path));
        var parts = new List<UIElement> { file, new Fact(Lang.Say("form.title"), Lang.Say("find.where", Lang.Say(backup.IsPortable ? "form.portable" : "form.file"), Lang.Size(backup.Bytes))),
            new Fact(Lang.Say("backup.checked"), backup.Checked is { } when ? Lang.Say("backup.theSame", Lang.When(when.LocalDateTime)) : Lang.Say("backup.unchecked")) { State = backup.IsChecked ? Tone.Active : Tone.Caution } };
        if (row is not null && backup.IsToday is { } isToday) parts.Add(new Fact(Lang.Say("backup.since"), Lang.Say(isToday ? "backup.sinceSame" : "backup.sinceOther", name)));
        if (backup.Set is { } set) parts.Add(new Fact(Lang.Say("set.part"), Lang.Count("set.partIs", set.Disks.Length, set.Name)));
        if (!IsThere) parts.Add(new Notice { Outcome = Outcome.Warning, Message = Lang.Say("facts.sentence", BackupsPanel.Said(backup)) });
        if (backup.Code == Codes.Changed) parts.Add(new Notice { Outcome = Outcome.Warning, Message = Lang.Say("backup.wrong", name) });
        if (IsThere)
        {
            parts.Add(new LineButton(new Command(Lang.Say("menu.inside"), () => window.Open(new InsidePanel(window, Source) { Previous = this }), "openFolder"), Lang.Say("backup.insideIs")));
            if (backup.Code != Codes.Changed)
            {
                string? unread = Unread;
                if (row is not null) parts.Add(new LineButton(over = new Command(Lang.Say("backup.over", name), () => window.PutBack(row, backup), "restore"), Lang.Say("backup.overIs")));
                else parts.Add(new LineButton(new Command(Lang.Say("backup.again", name), () => window.Restore(backup.Path), "restore") { Off = unread }, Lang.Say("backup.againIs")));
                parts.Add(new LineButton(new Command(Lang.Say("backup.second"), () => window.Open(new MakeDiskPanel(window, Source) { Previous = this }), "clone") { Off = unread }, row is null ? Lang.Say("backup.secondOnly") : Lang.Say("backup.secondIs", name)));
                if (row is not null) parts.Add(new LineButton(compare = new Command(Lang.Say("backup.compareDisk", name), () => window.Open(new CompareBackupPanel(window, row, backup) { Previous = this }), "compare"), Lang.Say("backup.compareIs")));
            }
            parts.Add(new LineButton(new Command(Lang.Say("backup.checkFile"), Check, "backupVerified"), Lang.Say("backup.checkIs")));
        }
        parts.Add(new Cluster(new Command(Lang.Say("menu.file"), () => window.Work.ShowFile(backup.Path)) { Off = IsThere ? null : Lang.Say("menu.noFile") }.Button(Look.Link), new Command(Lang.Say("backup.delete"), Delete) { Off = IsThere ? null : Lang.Say("menu.noFile") }.Button(Look.Link)));
        Body = new Stack([.. parts]);
        SetButtons();
        Renew();
    }

    /// <summary>The disk itself is not touched, so it stays connected and in use meanwhile.</summary>
    internal async Task Check()
    {
        var job = new Job(Lang.Say("backup.checkTitle", name), async (job, cancel) =>
        {
            var step = job.AddStep(Lang.Say("backup.read"));
            step.Begin();
            var result = await window.Work.CheckBackup(backup, progress => { if (progress.Total > 0) job.Report(progress.Done, progress.Total); }, cancel);
            if (result.End == WslDisks.End.Stopped) throw new OperationCanceledException();
            // A copy that differs is removed, but a backup stays. So this one has words of its own.
            if (result.Code == Codes.Different) throw new Problem(result, Lang.Say("backup.wrong", name));
            if (!result.Ok) throw Problem.In(job, result);
            step.End();
        }) { Records = [backup.Path], StopWords = Lang.Say("backup.stopCheck"), StoppedWords = Lang.Say("backup.checkStopped"), DoneWords = Lang.Say("backup.right"), CanRetry = false };
        var view = new JobView(job);
        Body = new Stack(new PanelLine("backup", Lang.When(backup.When.LocalDateTime, alone: true), Lang.Say("find.where", backup.Path, Lang.Size(backup.Bytes))) { IsBoxed = true }, view);
        SetButtons(view.StopButton());
        window.Jobs.Start(job);
        await job.Ended;
        SetButtons(Back().Button());
    }

    private Command Back() => row is null ? new(Lang.Say("all.title"), () => window.AllBackups()) : new(Lang.Say("backup.show"), () => window.Backups(row));

    private async Task Delete()
    {
        if (!await window.Ask(new ConfirmPanel(Lang.Say("backup.question"), Lang.Say("backup.verb"), Lang.Say("delete.message")).Goes(Lang.Say("delete.goes", backup.Path, Lang.Size(backup.Bytes))).Stays(row is null ? Lang.Say("backup.staysOther", name) : Lang.Say("backup.stays", name)))) return;
        var result = await window.Work.DeleteBackup(backup);
        await window.Refresh();
        await Back().Run();
        if (!result.Ok) window.Failed(result);
    }
}

/// <summary>Reads a disk and a backup of it side by side, byte by byte, and names what differs.</summary>
internal sealed class CompareBackupPanel : CarePanel
{
    private readonly Backup backup;
    private Compared? found;

    public CompareBackupPanel(MainWindow window, Row row, Backup backup) : base(window, row)
    {
        this.backup = backup;
        string when = Lang.When(backup.When.LocalDateTime);
        (Title, Detail, HelpSubject) = (Lang.Say("differ.title", row.Title), Lang.Say("backup.of", when), "backups");
        Body = new Stack([new Route(new PanelLine("disk", row.Title, row.Path), new PanelLine("backup", when, backup.Path)) { Text = Lang.Say("copy.stay") }, .. Users, Words.Body(Lang.Say("differ.is")), Words.Small(Lang.Say("care.meanwhile", row.Title))]);
        SetCommands(new Command(Lang.Say("differ.go"), Compare));
    }

    private Task Compare() => Do(Title, () => Lang.Say(found is { IsSame: true } ? "differ.same" : found is { IsOnlyNotes: true } ? "differ.notes" : "differ.other", Row.Title), Lang.Say("backup.stopCheck"),
        [("check", Lang.Say("backup.free", Row.Title)), ("compare", Lang.Say("differ.reads")), ("names", Lang.Say("differ.names")), ("connect", Lang.Say("care.back", Row.Title))],
        async (tell, stop) =>
        {
            var result = await Work.Compare(Row.Path, backup.Path, tell, stop);
            found = result.Compared;
            return result;
        }, new Command(Lang.Say("backup.show"), () => Window.Backups(Row)));

    protected override IEnumerable<UIElement> Found(Result result)
    {
        if (result.Compared is not { IsSame: false } now) yield break;
        if (now.ChangedCount > 0) yield return Parts.Names("edit", Lang.Count("differ.changed", now.ChangedCount), Lang.Say("differ.changedIs"), now.Changed, now.ChangedCount);
        if (now.AddedCount > 0) yield return Parts.Names("add", Lang.Count("differ.added", now.AddedCount), Lang.Say("differ.addedIs", Row.Title), now.Added, now.AddedCount);
        if (now.GoneCount > 0) yield return Parts.Names("missingSource", Lang.Count("differ.gone", now.GoneCount), Lang.Say("differ.goneIs"), now.Gone, now.GoneCount);
        if (now.UnreadCount > 0) yield return Parts.Names("warning", Lang.Count("copy.unread", now.UnreadCount), Lang.Say("differ.unreadIs"), now.Unread, now.UnreadCount);
        yield return new Cluster(Parts.Save(Window, Title, () => [Title, Row.Path, backup.Path, .. Lines("differ.changed", now.Changed, now.ChangedCount), .. Lines("differ.added", now.Added, now.AddedCount), .. Lines("differ.gone", now.Gone, now.GoneCount), .. Lines("copy.unread", now.Unread, now.UnreadCount)]).Button(Look.Link));
    }

    private static IEnumerable<string> Lines(string key, string[] names, long all) => all == 0 ? [] : ["", Lang.Count(key, all), .. names.Select(name => "  " + Names.Plain(name))];
}

/// <summary>Every backup of every disk. A disk without one stands here too, because that is what a person has to see.</summary>
internal sealed class AllBackupsPanel : SidePanel
{
    private readonly MainWindow window;
    private readonly SearchField search = new(Lang.Say("all.find"));
    private readonly Stack lines = new();
    private BackedUp[] all = [];
    private SetView[] sets = [];

    public AllBackupsPanel(MainWindow window)
    {
        this.window = window;
        (Title, HelpSubject) = (Lang.Say("all.title"), "backups");
        Body = new Notice { IsRunning = true, Message = Lang.Say("backup.look") };
        search.TextChanged += (_, _) => Fill();
    }

    public async Task Begin()
    {
        (all, sets) = (await window.Work.AllBackups(), await window.Work.Sets());
        Detail = all.All(disk => disk.Backups.Length == 0) ? Lang.Say("all.empty") : Lang.Count("all.is", all.Sum(disk => disk.Backups.Length), Lang.Size(all.Sum(disk => disk.Backups.Sum(backup => backup.Bytes))));
        search.Visibility = all.Any(disk => disk.Backups.Length > 0) ? Visibility.Visible : Visibility.Collapsed;
        Body = new Stack(search, lines, new Cluster(new Command(Lang.Say("all.more"), More).Button(Look.Link), new Command(Lang.Say("all.file"), () => window.Restore()).Button(Look.Link)));
        SetCommands(new Command(Lang.Say("menu.several"), () => window.BackUpSeveral()) { Off = window.HasDisks ? null : Lang.Say("after.empty") });
        Fill();
    }

    private void Fill()
    {
        lines.Children.Clear();
        foreach (var set in sets.Where(set => search.Finds([set.Set.Name, .. set.Parts.Select(part => part.Disk.Title)])))
        {
            if (lines.Children.Count == 0) lines.Children.Add(Words.Section(Lang.Say("set.all")));
            lines.Children.Add(new LineButton(new Command(set.Set.Name, () => window.Open(new SetPanel(window, set) { Previous = this }), "archive"), Lang.Count(set.IsComplete ? "set.whole" : "set.broken", set.Parts.Count, Lang.When(set.Set.Moment.LocalDateTime), set.Parts.Count(part => part.Backup is not null))));
        }
        foreach (var disk in all)
        {
            var found = disk.Backups.Where(backup => search.Finds([disk.Name, backup.Path, Lang.When(backup.When.LocalDateTime)])).ToArray();
            if (found.Length == 0 && !(disk.Backups.Length == 0 && search.Finds([disk.Name]))) continue;
            lines.Children.Add(Words.Section(disk.Path is null ? Lang.Say("all.left", disk.Name) : disk.Name));
            var row = disk.Path is { } path ? window.Disks.FirstOrDefault(row => row.Path == path) : null;
            foreach (var backup in found) lines.Children.Add(new LineButton(new Command(Lang.When(backup.When.LocalDateTime, alone: true), () => window.Open(new BackupPanel(window, row, disk.Name, backup) { Previous = this }), "backup"), BackupsPanel.Said(backup)));
            // A disk without a backup is what this page is for.
            if (disk.Backups.Length == 0 && row is not null) lines.Children.Add(new PanelLine("warning", Lang.Say("all.none"), "", new Command(Lang.Say("list.backup"), () => window.Backups(row)).Button(Look.Link)) { IsBoxed = true, State = Tone.Caution });
        }
        if (lines.Children.Count == 0) lines.Children.Add(Words.Body(Lang.Say(all.Length == 0 && sets.Length == 0 ? "all.empty" : "all.nothing")));
    }

    /// <summary>Backups that the app does not know, for example from another PC.</summary>
    internal async Task More()
    {
        if (FileChoice.OpenFolder("backups", Lang.Say("all.more"), window.Work.Preferences.Backups) is not { } folder) return;
        int found = await window.Work.FindBackups(folder);
        await window.Refresh();
        await Begin();
        Notices.Tell(found > 0 ? Outcome.Verified : Outcome.Information, found > 0 ? Lang.Count("all.found", found) : Lang.Say("all.foundNone", folder));
    }
}

/// <summary>One backup takes the place of the disk. It says what is lost and what stays.</summary>
internal sealed class PutBackPanel : CarePanel
{
    private readonly Backup backup;
    private readonly PathField? place;
    /// <summary>A file that takes the place of another one is connected again as before. One that was missing waits until the person connects it.</summary>
    private readonly bool isNew;

    /// <param name="state">Null for a disk that is not in the list, because only the backup is left of it.</param>
    /// <param name="proposal">The folder for the file, when the old place is gone.</param>
    public PutBackPanel(MainWindow window, Row row, Backup backup, State? state, string? proposal) : base(window, row)
    {
        (this.backup, isNew) = (backup, state is null or State.FileMissing or State.DriveMissing);
        if (proposal is not null) place = new PathField(Lang.Say("put.place"), PathMode.Folder, "disks") { IsWritten = true, MayBeNew = true, Needs = backup.Bytes, Value = proposal };
        (Title, Detail, HelpSubject) = (Lang.Say("put.title", row.Title), state is null ? "" : row.Path, "backups");
        string when = Lang.When(backup.When.LocalDateTime);
        string where = state switch { State.DriveMissing => Lang.Say("put.away", row.Drive, row.Title), State.FileMissing => Lang.Say("put.lost", row.Path), null => Lang.Say("put.only"), _ => Lang.Say("put.stays", row.Title) };
        Body = new Stack([new PanelLine("backup", Lang.When(backup.When.LocalDateTime, alone: true), Lang.Say("find.where", backup.Path, Lang.Size(backup.Bytes))) { IsBoxed = true }, .. Users,
            Words.Body(Lang.Say("put.goes", row.Title, when)), Words.Body(where), .. place is null ? Array.Empty<UIElement>() : [place]]);
        SetCommands(new Command(Lang.Say("put.now"), Put));
    }

    private Task Put()
    {
        string? folder = place?.Value;  // The work runs beside the window and cannot read its fields.
        return Do(Lang.Say("put.title", Row.Title), () => Lang.Say("put.done", Row.Title, Lang.When(backup.When.LocalDateTime)), Lang.Say("put.stop"),
            [("check", Lang.Say("put.check")), ("copy", Lang.Say("put.copy")), ("compare", Lang.Say("backup.compare")), .. isNew ? Array.Empty<(string, string)>() : [("connect", Lang.Say("put.connect", Row.Title))]],
            (tell, stop) => Work.PutBack(Row.Path, backup, folder, tell, stop), isNew ? new Command(Lang.Say(IsPlaced ? "do.connect" : "do.place"), () => Window.Next(File)) : null);
    }

    /// <summary>Whether Linux and folder of the disk are known. If not, connecting begins with this choice, as in its row.</summary>
    private bool IsPlaced => Window.View(Row.Path) is { } view && Rows.Saved(view) is not null;

    /// <summary>Where the disk is afterwards.</summary>
    private string File => place is null ? Row.Path : Rules.Join(place.Value, Rules.File(Row.Path));
}

