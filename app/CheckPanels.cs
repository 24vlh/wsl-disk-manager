using System.Windows;
using System.Windows.Controls;
using Jsy.Desktop;

namespace WslDisks.App;

/// <summary>Looks through a disk and changes nothing. It says how the disk is, with numbers, and tries whether the account can read and write.</summary>
internal sealed class CheckPanel : CarePanel
{
    private readonly LinuxChoice linux;
    private bool isShown;
    private Trial? trial;

    public CheckPanel(MainWindow window, Row row) : base(window, row)
    {
        linux = new(window, row.Path);
        (Title, Detail, HelpSubject) = (Lang.Say("check.title", row.Title), row.Path, "errors");
        var after = Words.Small(" ");
        Body = new Stack([.. Users, Words.Body(Lang.Say("check.is")), linux.Field, after]);
        window.Follow(this, () => { if (Window.View(Row.Path) is { } view) after.Text = Rows.ComesBack(view) ? Lang.Say("care.meanwhile", Row.Title) : Lang.Say("check.notConnected", Row.Title); });
        SetCommands(new Command(Lang.Say("check.now"), Check, "checklist"));
    }

    private async Task Check()
    {
        (trial, isShown) = (null, Rows.ComesBack(Window.View(Row.Path)!));
        var reader = linux.Chosen;
        var result = await Do(Title, () => Lang.Say("check.done", Row.Title), Lang.Say("check.stop"),
            [("check", Lang.Say("backup.free", Row.Title)), ("examine", Lang.Say("check.look")), .. isShown ? [("connect", Lang.Say("check.back", Row.Title)), ("try", Lang.Say("check.try"))] : Array.Empty<(string, string)>()],
            async (tell, stop) =>
            {
                var result = await Work.Check(Row.Path, reader, progress => tell(progress.Step == "check" ? progress with { Step = "examine" } : progress), stop);
                // Only a connected disk can say what the account may do. One with errors stays out of Linux.
                if (!result.Ok || !isShown || result.Health is not { IsDamaged: false }) return result;
                tell(new("try", 0, 0));
                var tried = await Work.Try(Row.Path, stop);
                trial = tried.Trial;
                return result;
            });
        if (result?.Health is not { } health) return;
        if (health.IsDamaged) SetCommands(new Command(Lang.Say("repair.takeOut"), () => Window.Open(new InsidePanel(Window, Source.Of(Row)) { Previous = this })), new Command(Lang.Say("repair.open"), () => Window.Repair(Row)));
        else SetButtons();
    }

    private static string Wrong(Health health) => health.Faults > 0 ? Lang.Count("check.faults", health.Faults) : Lang.Say("check.noted");
    protected override string Warns(Result result) => result.Health is { IsDamaged: true } health ? Wrong(health) + ". " + Lang.Say("check.unchanged") : "";

    protected override IEnumerable<UIElement> Found(Result result)
    {
        if (result.Health is not { } health) yield break;
        if (health.IsDamaged)
        {
            yield return new Fact(Lang.Say("check.means"), Lang.Say("check.meansIs"));
            if (isShown) yield return Words.Body(Lang.Say("check.staysOut", Row.Title));
            if (health.Files.Length > 0) yield return Parts.Names("file", Lang.Count("check.files", health.Files.Length), Lang.Say("check.filesIs"), health.Files);
            if (Window.LastBackup(Row) is { } when) yield return new PanelLine("backup", Lang.Say("errors.backed", Lang.When(when.LocalDateTime)), Lang.Say("repair.newCopy"), new Command(Lang.Say("menu.backups"), () => Window.Backups(Row)).Button()) { IsBoxed = true };
            else yield return new PanelLine("backup", Lang.Say("errors.notBacked"), Lang.Say("repair.firstCopy")) { IsBoxed = true, State = Tone.Caution };
        }
        else
        {
            yield return new Fact(Lang.Say("check.system"), Lang.Say("check.healthy")) { State = Tone.Active };
            if (trial is { } now) yield return new Fact(Lang.Say("check.account", now.Account), Tried(now)) { State = now is { Read: "", Write: "" } ? Tone.Active : Tone.Caution };
        }
        if (health.Total > 0)
        {
            yield return new Fact(Lang.Say("check.size"), Lang.Size(health.Total));
            yield return new Fact(Lang.Say("check.free"), Lang.Say("check.freeIs", Lang.Size(health.Available), Lang.Size(health.Free)));
        }
        if (health.Noted > 0) yield return new Fact(Lang.Say("check.written"), Lang.Count("check.writtenIs", health.Noted));
        if (health.Report.Length > 0) yield return new LineDisclosure("report", Lang.Say("check.report"), Lang.Say("check.reportIs"), Words.Small(health.Report.Trim(), muted: false));
        yield return new Cluster(Parts.Save(Window, Title, () => Report(health)).Button(Look.Link));
    }

    private static string Tried(Trial now) => now switch
    {
        { Read: "", Write: "" } => Lang.Say("check.works"),
        { Read: "" } => Lang.Say("check.onlyReads", Why(now.Write, now)),
        _ => Lang.Say("check.closed", Why(now.Read, now))
    };

    private static string Why(string code, Trial now) => code switch
    {
        "rights" => Lang.Say("check.rights", now.Folder, now.Owner), "readonly" => Lang.Say("check.readonly"), "full" => Lang.Say("check.full"), _ => Lang.Say("check.disk")
    };

    private IEnumerable<string> Report(Health health) =>
    [
        Title, Row.Path, DateTime.Now.ToString("yyyy-MM-dd HH:mm"), "", health.IsDamaged ? Wrong(health) : Lang.Say("check.healthy"),
        .. trial is { } now ? [$"{Lang.Say("check.account", now.Account)}: {Tried(now)}"] : Array.Empty<string>(),
        $"{Lang.Say("check.size")}: {Lang.Size(health.Total)}", $"{Lang.Say("check.free")}: {Lang.Say("check.freeIs", Lang.Size(health.Available), Lang.Size(health.Free))}",
        .. health.Files.Select(file => "  " + WslDisks.Names.Plain(file)), "", health.Report.Trim()
    ];
}

/// <summary>
/// Corrects a disk. A copy that is compared comes first, so whatever the repair does can be taken back. Without a copy it happens only after a decision of its own.
/// </summary>
internal sealed class RepairPanel : CarePanel
{
    private readonly PathField place = new(Lang.Say("repair.place"), PathMode.Folder, "backups") { IsWritten = true, MayBeNew = true };
    private readonly FormChoice kind = new();
    private readonly LinuxChoice linux;
    private readonly DateTimeOffset? backed;

    public RepairPanel(MainWindow window, Row row, DateTimeOffset? backed) : base(window, row)
    {
        this.backed = backed;
        linux = new(window, row.Path);
        (Title, Detail, HelpSubject) = (Lang.Say(HasErrors ? "errors.title" : "repair.title", row.Title), row.Path, "errors");
        if (HasErrors) Status = new StateLabel(Lang.Say("row.errors"), Tone.Caution);
        Body = new Notice { IsRunning = true, Message = Lang.Say("backup.look") };
        place.Value = window.Work.BackupsOf(row.Path);
        place.Needs = window.View(row.Path)?.File.Length ?? 0;
    }

    private bool HasErrors => Window.View(Row.Path)?.State == State.HasErrors;
    protected override string Finishes => Lang.Say("repair.finishes", Row.Title);
    protected override Command? Way(string code) => code is Codes.NoRoom or Codes.DriveMissing or Codes.NeedsBackup ? new Command(Lang.Say("repair.elsewhere"), Begin) : null;

    public async Task Begin()
    {
        bool isCovered = await Work.IsCovered(Row.Path);
        var form = new Form([.. Users, Words.Body(HasErrors ? Lang.Say(Rows.StillWrites(Window.View(Row.Path)!) ? "errors.whatWrites" : "errors.what", Row.Title) : Lang.Say("repair.none", Row.Title)),
            isCovered ? new PanelLine("backupVerified", Lang.Say("repair.covered"), Lang.Say("repair.coveredIs", Lang.When(backed?.LocalDateTime ?? DateTime.Now))) { IsBoxed = true, State = Tone.Active }
                : new PanelLine("backup", backed is { } when ? Lang.Say("errors.backed", Lang.When(when.LocalDateTime)) : Lang.Say("errors.notBacked"), Lang.Say(backed is null ? "repair.firstCopy" : "repair.newCopy")) { IsBoxed = true, State = Tone.Caution },
            Words.Body(isCovered ? Lang.Say("errors.repairIs") : Lang.Say("errors.repairIs") + " " + Lang.Say("repair.stays", Row.Title)), linux.Field, .. isCovered ? Array.Empty<UIElement>() : [place, kind.Parts],
            new Cluster(new Command(Lang.Say("repair.check"), () => Window.Check(Row)).Button(Look.Link), new Command(Lang.Say("repair.takeFirst"), () => Window.Open(new InsidePanel(Window, Source.Of(Row)) { Previous = this })).Button(Look.Link)),
            .. isCovered ? Array.Empty<UIElement>() : [Words.Section(Lang.Say("repair.last")), new LineButton(new Command(Lang.Say("repair.without"), Without, "warning"), Lang.Say("repair.withoutIs"))]]);
        Body = form;
        SetCommands(form.Submit(Lang.Say(isCovered ? "errors.repair" : "repair.now"), () => Repair(isCovered ? null : new BackupTo(place.Value, kind.IsPortable), false)));
    }

    /// <summary>The only way to change a disk that nobody can bring back. Enter does not press it, and it needs a tick.</summary>
    private async Task Without()
    {
        var question = new ConfirmPanel(Lang.Say("repair.question", Row.Title), Lang.Say("repair.verb"), Lang.Say("repair.message")) { IsDeliberate = true, CancelText = Lang.Say("repair.not") }
            .Goes(Lang.Say("repair.goes", Row.Title)).Stays(Lang.Say("repair.keeps")).Backup(backed is { } when ? Lang.Say("errors.backed", Lang.When(when.LocalDateTime)) : Lang.Say("errors.notBacked"), Tone.Caution).Tick(Lang.Say("repair.know"));
        if (await Window.Ask(question)) await Repair(null, true);
    }

    private Task Repair(BackupTo? to, bool isAccepted)
    {
        string done = Lang.Say("errors.done", Row.Title);
        Title = Lang.Say("repair.title", Row.Title);
        bool isShown = Rows.ComesBack(Window.View(Row.Path)!);
        var worker = linux.Chosen;
        return Do(Lang.Say("errors.repair"), () => done, Lang.Say("new.stop"),
            [("linux", Lang.Say("backup.free", Row.Title)), .. to is null ? Array.Empty<(string, string)>() : [("copy", Lang.Say("backup.copy")), ("compare", Lang.Say("backup.compare"))],
                ("check", Lang.Say("errors.look")), ("repair", Lang.Say("errors.repairs")), ("verify", Lang.Say("errors.again")), .. isShown ? [("connect", Lang.Say("care.back", Row.Title))] : Array.Empty<(string, string)>()],
            async (tell, stop) =>
            {
                var result = await Work.Repair(Row.Path, to, isAccepted, worker, tell, stop);
                if (result.Health?.Outcome == "clean") done = Lang.Say("repair.clean", Row.Title);
                return result;
            }, new Command(Lang.Say("check.now"), () => Window.Check(Row)));
    }

    protected override IEnumerable<UIElement> Found(Result result) => result.Backup is { } file
        ? [new PanelLine("backup", Lang.Say("repair.copy"), Lang.Say("find.where", file.Output, Lang.Size(file.Bytes ?? 0)), new Command(Lang.Say("menu.file"), () => Work.ShowFile(file.Output)).Button()) { IsBoxed = true }] : [];
}

/// <summary>A larger disk, or less room on Windows. It happens on a copy where there is room for one, and in the file itself only when its files are safe elsewhere or the person takes the risk.</summary>
internal sealed class RoomPanel : CarePanel
{
    private readonly Command change;
    private readonly NumberField size;
    private readonly RadioButton larger, smaller, onCopy, inFile;
    private readonly CheckBox accepts;
    private readonly LinuxChoice linux;
    private readonly long? spare;
    private readonly bool hasErrors;
    private bool isCovered;
    private string done = "";

    public RoomPanel(MainWindow window, Row row, DiskView view) : base(window, row)
    {
        long whole = view.File.Capacity, room = view.Room?.Free ?? 0, needed = view.File.Length + Rules.Reserve;
        // Only Linux knows how much is really used. It tells it while the disk is connected, and writes it down when it lets the disk go.
        long? used = view.Linux?.Used ?? view.File.Volume?.Used;
        spare = used is { } content ? Math.Max(0, view.File.Allocated - content) : null;
        hasErrors = view.State == State.HasErrors;
        linux = new(window, row.Path);
        (Title, Detail, HelpSubject) = (Lang.Say("room.title", row.Title), row.Path, "room");
        size = new NumberField(Lang.Say("room.new"), (whole >> 30) + 1, 65536, "GB") { Value = 2 * (whole >> 30) };
        larger = Choice.Pick("room", Lang.Say("room.larger"), Lang.Say("room.largerIs", Lang.Size(whole), row.Drive, Lang.Size(room)));
        smaller = Choice.Pick("room", Lang.Say("room.smaller"), used is not { } inside ? Lang.Say("room.smallerMay", Lang.Size(view.File.Allocated)) : spare < 1L << 30 ? Lang.Say("room.nothing") : Lang.Say("room.smallerIs", Lang.Size(view.File.Allocated), Lang.Size(inside)));
        smaller.IsEnabled = spare is null or >= 1L << 30;
        onCopy = Choice.Pick("manner", Lang.Say("room.onCopy"), Lang.Say(room >= needed ? "room.onCopyIs" : "room.noCopy", row.Drive, Lang.Size(needed), Lang.Size(room)));
        inFile = Choice.Pick("manner", Lang.Say("room.inFile"), Lang.Say("room.inFileIs"));
        accepts = Choice.Tick(Lang.Say("room.accept"), Lang.Say("room.acceptIs", row.Title));
        onCopy.IsEnabled = room >= needed;
        (onCopy.IsChecked, inFile.IsChecked) = (room >= needed, room < needed);
        change = new Command(Lang.Say("room.change"), Change);
        foreach (var pick in new[] { larger, smaller, onCopy, inFile }) pick.Checked += (_, _) => Draw();
        accepts.Checked += (_, _) => Draw();
        accepts.Unchecked += (_, _) => Draw();
        Body = new Stack([.. Users, .. hasErrors ? [new Notice { Outcome = Outcome.Warning, Message = Lang.Say("room.errors", row.Title) }] : Array.Empty<UIElement>(),
            new Meter((double)(used ?? view.File.Allocated) / whole, Lang.Say(used is null ? "room.takes" : "room.used", Lang.Size(used ?? view.File.Allocated), Lang.Size(whole))),
            Choice.Group(Lang.Say("room.what"), Choice.With(larger, new Stack(size, Words.Small(Lang.Say("room.oneWay")))), smaller),
            Choice.Group(Lang.Say("room.how"), onCopy, Choice.With(inFile, accepts)), linux.Field, Words.Small(Lang.Say("care.meanwhile", row.Title))]);
        SetCommands([.. new[] { hasErrors ? new Command(Lang.Say("repair.open"), () => window.Repair(row)) : null, change }.OfType<Command>()]);
        Draw();
        Ask();
    }

    protected override string Finishes => Lang.Say("room.finishes");

    /// <summary>A backup of today's state makes the work in the file itself as safe as one on a copy.</summary>
    private async void Ask()
    {
        if (!await Work.IsCovered(Row.Path)) return;
        isCovered = true;
        accepts.Visibility = Visibility.Collapsed;
        Choice.Explain(inFile, Lang.Say("room.inFileSafe"));
        Draw();
    }

    private void Draw()
    {
        if (larger.IsChecked == true) change.Words = Lang.Say("room.makeLarger");
        if (smaller.IsChecked == true) change.Words = spare is { } most ? Lang.Say("room.give", Lang.Size(most)) : Lang.Say("room.smaller");
        change.Off = hasErrors ? Lang.Say("room.errors", Row.Title) : larger.IsChecked != true && smaller.IsChecked != true ? Lang.Say("room.choose") : inFile.IsChecked == true && !isCovered && accepts.IsChecked != true ? Lang.Say("room.needsYes") : null;
    }

    private Task Change()
    {
        bool isLarger = larger.IsChecked == true, isCopy = onCopy.IsChecked == true, isShown = Rows.ComesBack(Window.View(Row.Path)!);
        long wanted = (long)(size.Value ?? 1) << 30;
        var how = new Manner(isCopy, accepts.IsChecked == true, linux.Chosen);
        return Do(Lang.Say(isLarger ? "room.makeLarger" : "room.smaller"), () => isLarger ? Lang.Say("room.isLarger", Row.Title, Lang.Size(wanted)) : done, Lang.Say("room.stop"),
            [("linux", Lang.Say("room.check")), .. isCopy ? [("copy", Lang.Say("backup.copy")), ("compare", Lang.Say("make.compare"))] : Array.Empty<(string, string)>(),
                isLarger ? ("enlarge", Lang.Say("room.grow")) : ("compact", Lang.Say("room.compact")), .. isShown ? [("connect", Lang.Say("care.back", Row.Title))] : Array.Empty<(string, string)>()],
            isLarger ? (tell, stop) => Work.Enlarge(Row.Path, wanted, how, tell, stop) : (tell, stop) => GiveBack(how, tell, stop));
    }

    /// <summary>How much it really was is known only afterwards.</summary>
    private async Task<Result> GiveBack(Manner how, Action<Progress> tell, CancellationToken stop)
    {
        long before = await Taken();
        var result = await Work.GiveBack(Row.Path, how, tell, stop);
        done = Lang.Say("room.isSmaller", Row.Title, Lang.Size(await Taken()), Lang.Size(before));
        return result;
    }
    private async Task<long> Taken() => (await Work.Look()).Overview.Disks.First(view => view.Disk.Path == Row.Path).File.Allocated;
}
