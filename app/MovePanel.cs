using System.Windows;
using System.Windows.Controls;
using Jsy.Desktop;

namespace WslDisks.App;

/// <summary>Moves everything of one disk to another place, as one job with a check at the end. The person only says where to.</summary>
internal sealed class MovePanel : DiskPanel
{
    private static readonly Dictionary<string, int> Which = new() { ["copy"] = 1, ["files"] = 1, ["compare"] = 2, ["connect"] = 3, ["save"] = 3 };
    private readonly string folder;
    private Destination? chosen;
    private Command start = null!;
    private readonly RadioButton look = Choice.Pick("when", Lang.Say("move.lookFirst"), ""), once = Choice.Pick("when", Lang.Say("move.once"), Lang.Say("move.onceIs"));
    private PathField? place;
    private Field? named;
    private Func<string?> wrong = () => null;
    private Places? places;
    /// <summary>The size of the file that is left behind, for a copy that waited: its places were asked for on another day.</summary>
    private readonly long before;

    /// <summary>The file that the content goes to.</summary>
    public string To { get; private set; } = "";

    public MovePanel(MainWindow window, Row row, string folder) : base(window, row)
    {
        this.folder = folder;
        before = window.View(row.Path)?.File.Length ?? 0;
        (Title, HelpSubject) = (Lang.Say("move.title", row.Title), "move");
        Body = new Notice { IsRunning = true, Message = Lang.Say("move.look") };
    }

    protected override string Then => Lang.Say("move.then", Row.Title);
    protected override string Keep => Lang.Say("move.keep");

    public async Task Begin()
    {
        Holder[] users;
        try { (places, users) = (await Work.Places(Row.Path), await Work.Holders(Row.Path)); }
        catch (Refusal refusal)
        {
            var result = Result.Of(refusal, false);
            Body = new Stack(new Notice { Outcome = Outcome.Warning, Message = new Problem(result).Message, Details = result.Detail });
            SetCommands(new Command(Lang.Say("connect.again"), Begin));
            return;
        }
        Detail = Lang.Say("move.what", Row.Path, Lang.Size(places.FileBytes), places is { Files: { } files, Bytes: { } bytes } ? Lang.Count("move.files", files, Lang.Size(bytes)) : Lang.Say("move.unknown"));
        var ways = places.All.OrderBy(to => to.IsOff).ThenBy(to => to.Missing > 0).ThenBy(to => Order.IndexOf(to.Way)).Select(Choose).ToArray();
        Choice.Explain(look, Lang.Say("move.lookIs", Row.Title));
        look.IsChecked = true;
        // On a disk that is used already nothing changes places, so there is nothing to look at first. A whole file keeps its content.
        when = Choice.Group(Lang.Say("move.when"), look, once);
        when.Visibility = Visibility.Collapsed;
        var form = new Form([.. users.Length > 0 ? [Using(users)] : Array.Empty<UIElement>(), Choice.Group(Lang.Say("move.where"), ways), when, Words.Body(Lang.Say("move.rules", Row.Title))]);
        if (named is not null) form.Check(named, () => chosen?.Way == Way.NewDisk ? wrong() : null);
        start = form.Submit(Lang.Say("move.start"), Start);
        start.Off = Lang.Say("move.choose");
        Body = form;
        SetCommands(start);
    }

    private FrameworkElement when = null!;
    private bool CanLook => chosen is { Way: Way.EmptyDisk or Way.NewDisk };

    /// <summary>First what keeps the folder in Linux, last what makes the person change programs.</summary>
    private static readonly List<Way> Order = [Way.EmptyDisk, Way.Drive, Way.NewDisk, Way.UsedDisk];

    private UIElement Choose(Destination to)
    {
        if (to.IsOff)
        {
            var off = Choice.Pick("where", to.Name, Lang.Say("to.off"));
            off.IsEnabled = false;
            return new Stack(off, new Command(Lang.Say("to.connect", to.Name), () => Connect(to)).Button(Look.Link));
        }
        var (title, detail) = to.Way switch
        {
            Way.Drive => (Lang.Say("to.drive", to.Path[..2]), Lang.Say("to.driveIs", Lang.Size(to.Free))),
            Way.EmptyDisk => (to.Name, Lang.Say("to.empty", Lang.Size(to.Capacity), to.Folder)),
            Way.UsedDisk => (to.Name, Lang.Say("to.used", Lang.Size(to.Free), to.Folder)),
            _ => (Lang.Say("to.new"), Lang.Say("to.newIs"))
        };
        // A new disk goes where the person says, so little room in the usual folder is no reason against it.
        bool isLittle = to.Missing > 0 && to.Way != Way.NewDisk;
        var pick = Choice.Pick("where", title, isLittle ? Lang.Say("to.little", Lang.Size(to.Free), Lang.Size(to.Free + to.Missing)) : detail);
        pick.IsEnabled = !isLittle;
        pick.Checked += (_, _) =>
        {
            (chosen, start.Off) = (to, null);
            when.Visibility = CanLook ? Visibility.Visible : Visibility.Collapsed;
        };
        if (to.Way == Way.UsedDisk && to.Missing == 0) return Choice.With(pick, Words.Small(Lang.Say("to.change", folder, to.Folder), muted: false));
        if (to.Way != Way.NewDisk) return pick;
        var name = new TextBox { Text = Row.Title + "2" };
        var size = new NumberField(Lang.Say("new.size"), 1, 65536, "GB") { Value = (int)(to.Capacity >> 30) };
        place = new PathField(Lang.Say("new.place"), PathMode.Folder, "disks") { IsWritten = true, MayBeNew = true, Needs = places!.Bytes ?? places.FileBytes, Value = to.Place ?? "" };
        written = () => to with { Name = name.Text.Trim(), Capacity = (long)(size.Value ?? 1) << 30, Place = place.Value };
        named = new Field(Lang.Say("new.name"), name);
        wrong = () => name.Text.Trim() is not { Length: > 0 } wanted ? Lang.Say("new.needsName") : Window.Called(wanted) is { } other ? Lang.Say("new.taken", other.Title, other.Drive) : null;
        return Choice.With(pick, new Stack(named, size, place));
    }

    /// <summary>The other disk is connected here, so nobody has to leave the question for it.</summary>
    private async Task Connect(Destination to)
    {
        Body = new Notice { IsRunning = true, Message = Lang.Say("connect.title", to.Name) };
        SetCommands();
        var result = await Work.Connect(to.Path);
        await Window.Refresh();
        await Begin();
        if (!result.Ok && Body is Stack stack) Parts.Tell(stack, isFirst: true, result: new Notice { Outcome = Outcome.Warning, Title = Lang.Say("connect.failed"), Message = new Problem(result).Message, Details = result.Detail });
    }

    private async Task Start()
    {
        var to = (chosen!.Way == Way.NewDisk ? written() : chosen) with { OldName = Lang.Say("move.oldName", Row.Title) };
        SetCommands();
        if (CanLook && look.IsChecked == true)
        {
            await Copy(to);
            return;
        }
        if (!await IsFree()) return;
        Follow(to.Way == Way.Drive ? Row.Title : to.Name, to, tell => Work.MoveAll(Row.Path, to, false, tell, stopping.Token));
    }

    // Look first, then switch

    private static readonly Dictionary<string, int> Copying = new() { ["copy"] = 1, ["files"] = 1, ["compare"] = 2 }, Switching = new() { ["files"] = 1, ["compare"] = 1, ["connect"] = 2, ["save"] = 2 };

    /// <summary>The copy is made while the disk stays in use. What is written to it meanwhile comes along at the switch.</summary>
    private async Task Copy(Destination to)
    {
        var job = await Run([Lang.Say("move.reads", Row.Title), Lang.Say("move.copied"), Lang.Say("move.compared")], Copying, Lang.Say("move.stop"),
            (tell, stop) => Work.MoveAll(Row.Path, to, true, tell, stop), result => result.Copied is { } copied ? Lang.Count("move.copiedAll", copied.Files, Lang.Size(copied.Bytes)) : Lang.Say("look.isReady", Row.Title));
        if (job.State == JobState.Done && Window.View(Row.Path)?.Unfinished is { Step: "look" } open) await ShowReady(open);
        else if (job.State == JobState.Stopped && Window.Stopped(Row) is { } half) ShowStopped(half, byPerson: true);
        else if (Window.Stopped(Row) is { } rest) OfferWays((Stack)Body!, rest);
        else SetButtons(new Command(Lang.Say("move.other"), Begin).Button());
    }

    /// <summary>One job with its steps. Its panel stays open for what comes after it.</summary>
    private async Task<Job> Run(string[] parts, IReadOnlyDictionary<string, int> which, string stop, Func<Action<Progress>, CancellationToken, Task<Result>> work, Func<Result, string> done)
    {
        var job = new Job(Lang.Say("move.title", Row.Title), async (job, cancel) =>
        {
            JobStep[] steps = [.. parts.Select(job.AddStep)];
            var result = await Follow(job, steps, which, tell => work(progress =>
            {
                if (!progress.CanStop) HasToFinish(job, Lang.Say("move.finishes"), cancel);
                tell(progress);
            }, cancel));
            job.DoneWords = done(result);
        }) { Records = [Row.Path], StopWords = stop, StoppedWords = Lang.Say("move.stopped", Row.Title) };
        var view = new JobView(job);
        var note = Words.Small(Lang.Say("care.goesOn"));
        var stack = new Stack(view, note);
        Body = stack;
        SetCommands();
        SetButtons(view.StopButton());
        Window.Jobs.Start(job);
        await job.Ended;
        stack.Children.Remove(note);
        SetButtons();
        await Window.Refresh();
        return job;
    }

    /// <summary>The new disk is complete and waits. The person can look into it, and only their word lets it take over.</summary>
    public async Task ShowReady(Work open)
    {
        string name = Window.Disks.FirstOrDefault(row => row.Path == open.To)?.Title ?? System.IO.Path.GetFileNameWithoutExtension(open.To!);
        (Title, Detail) = (Lang.Say("look.title", Row.Title), open.To!);
        var since = new Notice { IsRunning = true, Message = Lang.Say("look.compares", Row.Title) };
        var stack = new Stack(new Route(new PanelLine("disk", Row.Title, Row.Path), new PanelLine("disk", name, open.To!)) { Text = Lang.Say("look.route", Row.Title) },
            new LineButton(new Command(Lang.Say("look.inside"), () => { Window.Open(new InsidePanel(Window, new(open.To!, name, open.To)) { Previous = this }); }, "archive"), Lang.Say("look.insideIs")), since,
            Words.Small(Lang.Say("look.after")), new Command(Lang.Say("look.keep"), () => Window.End(Work.EndLook(open.Id, false))).Button(Look.Link));
        Body = stack;
        var go = new Command(Lang.Say("look.switch"), () => Switch(open, name));
        if (open.IsNewDisk) SetCommands(new Command(Lang.Say("look.delete"), () => DropCopy(open)), go);
        else SetCommands(go);
        var result = await Work.Since(open.Id, Gone);
        since.IsRunning = false;
        if (result.Changes is not { } changes)
        {
            (since.Outcome, since.Message, since.Details) = (Outcome.Warning, Lang.Say("look.unknown", Row.Title), new Problem(result).Message);
            if (InstallPanel.Command(Window, result, () => ShowReady(open)) is { } install) (since.Message, since.Details, since.Action) = ($"{since.Message} {since.Details}", "", install.Button());
            return;
        }
        bool isSame = changes.Files + changes.Folders == 0;
        (since.Outcome, since.Message) = (isSame ? Outcome.Verified : Outcome.Information, isSame ? Lang.Say("look.same", Row.Title) : Lang.Count("look.changed", changes.Files, Row.Title));
        if (changes.Names.Length > 0) stack.Children.Insert(3, Parts.Names("revision", Lang.Count("since.files", changes.Files), Lang.Say("look.comeAlong"), changes.Names, changes.Files));
    }

    private async Task Switch(Work open, string name)
    {
        if (!await IsFree())
        {
            await ShowReady(open);
            return;
        }
        Result? result = null;
        Title = Lang.Say("look.switchTitle", Row.Title);
        var job = await Run([Lang.Say("move.free"), Lang.Say("look.renews"), Lang.Say("move.leads", folder, name)], Switching, Lang.Say("look.stop"),
            async (tell, stop) => result = await Work.Switch(open.Id, tell, stop), _ => Lang.Say("look.done", Row.Title));
        if (job.State == JobState.Done && result?.Unfinished is { } old)
        {
            OfferOld((Stack)Body!, old, result, new(Way.EmptyDisk, open.To!, name, 0, folder));
            return;
        }
        // The copy is still complete when somebody had only stopped, or when somebody wrote to it.
        if (Window.View(Row.Path)?.Unfinished is { Step: "look" } waits) SetButtons(new Command(Lang.Say("look.again"), () => ShowReady(waits)).Button());
        else if (Window.Stopped(Row) is { } rest) OfferWays((Stack)Body!, rest);
    }

    private async Task DropCopy(Work open)
    {
        long size = Window.View(open.To!)?.File.Allocated ?? 0;
        if (await Window.Ask(new ConfirmPanel(Lang.Say("look.question"), Lang.Say("look.verb"), Lang.Say("delete.message")).Goes(Lang.Say("delete.goes", open.To!, Lang.Size(size))).Stays(Lang.Say("delete.staysFile", Row.Title, Row.Path))))
            await Window.End(Work.EndLook(open.Id, true));
    }

    private Func<Destination> written = () => throw new InvalidOperationException("No new disk was offered.");
    private readonly CancellationTokenSource stopping = new();

    private async void Follow(string place, Destination to, Func<Action<Progress>, Task<Result>> work)
    {
        To = to.Path;
        Result? result = null;
        var job = new Job(Lang.Say("move.title", Row.Title), async (job, stop) =>
        {
            using var _ = stop.Register(stopping.Cancel);
            JobStep[] steps = [job.AddStep(Lang.Say("move.free")), job.AddStep(Lang.Say("move.copied")), job.AddStep(Lang.Say("move.compared")), job.AddStep(to.Way == Way.UsedDisk ? Lang.Say("move.puts", to.Folder) : Lang.Say("move.leads", to.Folder, place))];
            result = await Follow(job, steps, Which, work);
            // To another drive the whole disk file goes, and nobody counts what is in it.
            job.DoneWords = result.Copied is { } copied ? Lang.Count("move.done", copied.Files, Lang.Size(copied.Bytes)) : Lang.Say("move.doneFile", Lang.Size(places?.FileBytes ?? before));
        }) { Records = [Row.Path], StopWords = Lang.Say("move.stop"), StoppedWords = Lang.Say("move.stopped", Row.Title) };
        var view = new JobView(job) { DoneAction = new Command(Lang.Say("move.open", to.Folder), () => Work.ShowFolder(Window.Linux(Row), to.Folder)).Button() };
        var note = Words.Small(Lang.Say("care.goesOn"));
        var stack = new Stack(view, note);
        Body = stack;
        SetButtons(view.StopButton());
        Window.Jobs.Start(job);
        await job.Ended;
        stack.Children.Remove(note);
        foreach (var doubt in Doubt(result)) Parts.Tell(stack, doubt);
        await Window.Refresh();
        // What is copied stays until the person decides.
        if (job.State == JobState.Stopped && Window.Stopped(Row) is { } half) ShowStopped(half, byPerson: true);
        else if (job.State != JobState.Done && Window.Stopped(Row) is { } rest) OfferWays(stack, rest);
        // Nothing was begun, so another place is as good as another try.
        else if (job.State != JobState.Done) SetButtons(new Command(Lang.Say("move.other"), Begin).Button());
        if (job.State == JobState.Done && result?.Unfinished is { } open) OfferOld(stack, open, result, to);
    }

    /// <summary>The new place is in use. What was there before waits for the person: keep it, delete it, or go back to it.</summary>
    private void OfferOld(Stack stack, Guid open, Result result, Destination to)
    {
        string file = result.Disk?.Path ?? to.Path;
        // The new disk has the name of the old one, but its file has another. In Explorer only the file says which is which.
        stack.Children.Add(new PanelLine("check", Lang.Say("move.new", Row.Title), file) { IsBoxed = true, State = Tone.Active });
        stack.Children.Add(new PanelLine("disk", Lang.Say("move.old"), Lang.Say("move.oldIs", Row.Path, Lang.Size(places?.FileBytes ?? before))) { IsBoxed = true });
        if ((Window.WayBack(Row) ?? Window.Disks.Select(row => Window.View(row.Path)?.Unfinished?.Id == open ? Window.WayBack(row) : null).OfType<Command>().FirstOrDefault()) is { } back) stack.Children.Add(new LineButton(back, Lang.Say("goback.goIs")));
        SetButtons(new Command(Lang.Say("move.keepOld"), async () => await End(open, false)).Button(), new Command(Lang.Say("move.delete"), () => Delete(open, to.Folder, file, result.Copied?.Files)).Button());
    }

    private async Task Delete(Guid open, string place, string file, long? files)
    {
        if (await Window.Ask(new ConfirmPanel(Lang.Say("delete.question"), Lang.Say("delete.verb"), Lang.Say("delete.message"))
            .Goes(Lang.Say("delete.goes", Row.Path, Lang.Size(places?.FileBytes ?? before))).Stays(files is { } count ? Lang.Count("delete.stays", count, place, file) : Lang.Say("delete.staysFile", Row.Title, file)))) await End(open, true);
    }

    private Task End(Guid open, bool delete) => Window.End(Work.Old(open, delete));

    /// <summary>The move ended in the middle. Both ways out are safe, and the old disk is complete.</summary>
    /// <param name="byPerson">The person stopped it. Otherwise the app or the PC was turned off.</param>
    public void ShowStopped(Work open, bool byPerson = false)
    {
        int percent = open.Length > 0 ? (int)(100 * open.Copied / open.Length) : 0;
        Detail = Row.Path;
        var stack = new Stack(Words.Body(Lang.Say(byPerson ? "stopped.self" : "stopped.what", Lang.Percent(percent))));
        Body = stack;
        OfferWays(stack, open);
    }

    /// <summary>What the move left, and the two ways out of it.</summary>
    private void OfferWays(Stack stack, Work open)
    {
        // While a copy is made to look at first, the old disk stays in use. So nothing has to come back.
        bool isUsed = open.IsLook && !open.IsSwitching;
        // A disk that was made for this move has nothing else on it, so it goes too. Whoever undoes the move reads that before.
        string made = open.IsNewDisk ? Window.Disks.FirstOrDefault(row => row.Path == open.To)?.Title ?? System.IO.Path.GetFileNameWithoutExtension(open.To ?? "") : "";
        string undo = (isUsed, open.IsNewDisk) switch
        {
            (true, true) => Lang.Say("stopped.undoCopyNew", made),
            (true, false) => Lang.Say("stopped.undoCopy"),
            (false, true) => Lang.Say("stopped.undoNew", Row.Title, folder, made),
            _ => Lang.Say("stopped.undoIs", Row.Title, folder)
        };
        foreach (UIElement part in new UIElement[] { new PanelLine("check", Lang.Say("stopped.old", Row.Title), Lang.Say(isUsed ? "stopped.oldUsed" : "stopped.oldIs")) { State = Tone.Active }, Words.Body(Lang.Say("stopped.goIs")), Words.Body(undo) })
            stack.Children.Add(part);
        var to = new Destination(Way.EmptyDisk, open.To ?? "", System.IO.Path.GetFileNameWithoutExtension(open.To ?? ""), 0, folder);
        // A copy that was begun to look at first goes on in the same way, and then asks.
        if (isUsed)
        {
            SetCommands(new Command(Lang.Say("stopped.undo"), () => Window.End(Work.Undo(open.Id))), new Command(Lang.Say("stopped.go"), async () =>
            {
                var job = await Run([Lang.Say("move.reads", Row.Title), Lang.Say("move.copied"), Lang.Say("move.compared")], Copying, Lang.Say("move.stop"), (tell, stop) => Work.Continue(open.Id, tell, stop), _ => Lang.Say("look.isReady", Row.Title));
                if (job.State == JobState.Done && Window.View(Row.Path)?.Unfinished is { Step: "look" } ready) await ShowReady(ready);
                else if (Window.Stopped(Row) is { } left) OfferWays((Stack)Body!, left);
            }));
            return;
        }
        // After "Go on" has failed, for example because a drive is gone, there is a third way.
        var settle = Engine.CanSettle(open) ? new Command(Lang.Say("half.settle"), () => Window.End(Work.Settle(open.Id))) : null;
        if (settle is not null) stack.Children.Add(Words.Body(Lang.Say("half.settleIs")));
        SetCommands([.. settle is null ? Array.Empty<Command>() : [settle], new Command(Lang.Say("stopped.undo"), () => Window.End(Work.Undo(open.Id))),
            new Command(Lang.Say("stopped.go"), () => Follow(to.Name, to, tell => Work.Continue(open.Id, tell, stopping.Token)))]);
    }
}
