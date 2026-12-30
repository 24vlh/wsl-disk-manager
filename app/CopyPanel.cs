using System.Windows;
using System.Windows.Controls;
using Jsy.Desktop;

namespace WslDisks.App;

/// <summary>Files from one disk to another. Both stay as they are, except for what is added.</summary>
internal sealed class CopyPanel : SidePanel
{
    private readonly MainWindow window;
    private readonly Source source;
    private readonly Picker<string> to = new(Lang.Say("copy.pick"));
    private readonly LinuxChoice linux;
    private readonly TextBox folder = new();
    private readonly RadioButton all, some, both, ask, replace;
    private readonly Command copy;
    private readonly Stack route = new();
    private readonly PanelLine chosen;
    private readonly Notice lacks = InstallPanel.Place();
    private string[]? picks;
    private int counting;
    private CancellationTokenSource counted = new();

    public CopyPanel(MainWindow window, Source source, string[]? picks = null)
    {
        (this.window, this.source, this.picks) = (window, source, picks);
        (Title, HelpSubject) = (Lang.Say("copy.title", source.Title), "inside");
        // A disk that works or has no file now cannot take anything.
        to.Options = [.. window.Disks.Where(row => !row.Path.Equals(source.Path, StringComparison.OrdinalIgnoreCase)).Select(row => new Option<string>(row.Path, row.Title) { Glyph = "disk", Detail = window.CannotTake(row) ?? row.Linux })];
        folder.Text = Plain(source.Name);
        all = Choice.Pick("what", Lang.Say("copy.all"), Lang.Say("copy.counting"));
        some = Choice.Pick("what", Lang.Say("copy.some"), Lang.Say("copy.someIs"));
        chosen = new PanelLine("checklist", Lang.Say("copy.none"), "", new Command(Lang.Say("copy.choose"), Choose).Button(Look.Link));
        both = Choice.Pick("names", Lang.Say("clash.both"), Lang.Say("clash.bothIs"));
        ask = Choice.Pick("names", Lang.Say("clash.ask"), Lang.Say("clash.askIs"));
        replace = Choice.Pick("names", Lang.Say("clash.replace"), Lang.Say("clash.replaceIs"));
        both.IsChecked = true;
        (picks is null ? all : some).IsChecked = true;
        linux = new(window, null);
        Field disk = new(Lang.Say("copy.to"), to), into = new(Lang.Say("copy.into"), folder, Lang.Say("copy.intoIs"));
        var form = new Form(route, Choice.Group(Lang.Say("copy.what"), all, Choice.With(some, chosen)), lacks, disk, linux.Field, into, Choice.Group(Lang.Say("clash.when"), both, ask, replace));
        form.Check(disk, () => to.Chosen is not { } one ? Lang.Say("copy.pick") : window.Disks.FirstOrDefault(row => row.Path == one.Value) is { } row ? window.CannotTake(row) : null);
        copy = form.Submit(Lang.Say("copy.go"), Copy);
        to.Changed += _ => Draw();
        Closed += (_, _) => counted.Cancel();
        all.Checked += (_, _) => _ = Count();
        some.Checked += (_, _) => _ = Count();
        Body = form;
        SetCommands(copy);
        Draw();
        _ = Count();
    }

    /// <summary>A folder name that Linux takes without quotes.</summary>
    private static string Plain(string name) => string.Concat(name.Where(letter => letter is not ('/' or '\\' or '\0'))).Trim();

    private void Draw()
    {
        route.Children.Clear();
        var target = window.Disks.FirstOrDefault(row => row.Path == to.Chosen?.Value);
        route.Children.Add(new Route(new PanelLine(source.IsDisk ? "disk" : "backup", source.Name, source.Path), new PanelLine("disk", target?.Title ?? Lang.Say("copy.other"), target?.Path ?? "")) { Text = Lang.Say("copy.stay") });
        // Every other disk says itself which Linux writes to it.
        linux.For(target?.Path);
    }

    private void Choose() => window.Open(new InsidePanel(window, source, now =>
    {
        picks = now;
        some.IsChecked = true;
        window.Open(this);
        _ = Count();
    }) { Previous = this });

    private async Task Count()
    {
        int mine = ++counting;
        counted.Cancel();
        counted = new();
        bool isAll = all.IsChecked == true;
        copy.Off = !isAll && picks is null ? Lang.Say("copy.none") : null;
        copy.Words = Lang.Say("copy.go");
        if (!isAll && picks is null) return;
        var result = await window.Work.CountInside(source.Path, isAll ? null : picks, counted.Token);
        if (mine != counting) return;
        InstallPanel.Show(lacks, window, result, Count);
        // The message with the button says it once. Copying itself asks too.
        string words = result.Amount is { } amount ? Lang.Count("take.count", amount.Files, Lang.Size(amount.Bytes)) : Lack.Of(result) is null ? new Problem(result).Message : "";
        if (isAll) Choice.Explain(all, words);
        else (chosen.Title, chosen.Detail) = (Lang.Count("copy.picked", picks!.Length), words);
        if (result.Amount is { } known) copy.Words = Lang.Count("copy.goes", known.Files);
    }

    private void Copy()
    {
        var target = window.Disks.First(row => row.Path == to.Chosen!.Value);
        string place = string.Join('/', folder.Text.Split('/', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        var run = new TransferPanel(window, source, new(target.Path, target.Title, place), new(place, all.IsChecked == true ? null : picks, both.IsChecked == true ? Clash.Both : replace.IsChecked == true ? Clash.Replace : Clash.Ask), linux.Chosen) { Previous = this };
        if (window.Open(run)) _ = run.Begin();
    }
}

/// <summary>Where files go.</summary>
/// <param name="Disk">A disk of the list. Null for a folder on Windows.</param>
/// <param name="Folder">On that disk, from its top, or on Windows with its drive.</param>
internal sealed record Goal(string? Disk, string Name, string Folder);

/// <summary>Files on their way to a disk or to Windows: the steps, the question about names that are taken, and what became of every file.</summary>
internal sealed class TransferPanel : SidePanel
{
    private static readonly Dictionary<string, int> Which = new() { ["files"] = 1, ["copy"] = 1, ["compare"] = 2, ["names"] = 3 };
    private readonly MainWindow window;
    private readonly Source source;
    private readonly Goal goal;
    private readonly CopyChoice choice;
    private readonly Guid? linux;

    public TransferPanel(MainWindow window, Source source, Goal goal, CopyChoice choice, Guid? linux = null)
    {
        (this.window, this.source, this.goal, this.choice, this.linux) = (window, source, goal, choice, linux);
        (Title, Detail, HelpSubject) = (Lang.Say("copy.running", goal.Disk is null ? goal.Folder : goal.Name), source.Title, "inside");
    }

    /// <summary>The way back to this copy when it stopped halfway, also on another day.</summary>
    public static TransferPanel Of(MainWindow window, Work work, string from, string to) => new(window, new(work.Path, from, work.Path), new(work.To, to, work.Folder ?? ""), new(work.Folder ?? "", work.Picks, work.Names));

    public Task Begin() => Run(choice, null);

    /// <param name="open">A copy that is open already and goes on.</param>
    private async Task Run(CopyChoice what, Guid? open)
    {
        Result? result = null;
        Clashes? taken = null;
        var job = new Job(Title, async (job, stop) =>
        {
            JobStep[] steps = [job.AddStep(Lang.Say(goal.Disk is null ? "copy.readOne" : "copy.read")), job.AddStep(Lang.Say("copy.copies")), .. goal.Disk is null ? Array.Empty<JobStep>() : [job.AddStep(Lang.Say("copy.compares")), job.AddStep(Lang.Say("copy.places"))]];
            var which = Which.Where(step => step.Value < steps.Length).ToDictionary();
            try
            {
                result = await DiskPanel.Follow(this, window, job, steps, which, tell => open is { } work ? window.Work.Continue(work, tell, stop)
                    : goal.Disk is { } disk ? window.Work.CopyFiles(source.Path, disk, what, linux, tell, stop) : window.Work.TakeOut(source.Path, what.Picks, goal.Folder, tell, stop));
            }
            catch (Problem problem) when (problem.Result is { Clashes: { } clashes })
            {
                // Nothing was copied yet. The answers come first.
                taken = clashes;
                job.CanRetry = false;
                steps[0].End();
                job.EndAs(JobState.Stopped, Lang.Count("clash.found", clashes.Names.Length + clashes.More));
                return;
            }
            job.DoneWords = result.Copied is { } copied ? Lang.Count("copy.done", copied.Files) : Lang.Say("half.done", source.Name);
        }) { Records = goal.Disk is null ? [source.Path] : [source.Path, goal.Disk], StopWords = Lang.Say("copy.stop"), StopEffect = Lang.Say(goal.Disk is null ? "copy.stopOut" : "copy.stopIs"), StoppedWords = Lang.Say(goal.Disk is null ? "copy.stoppedOut" : "copy.stopped") };
        var view = new JobView(job);
        var stack = new Stack(view, Words.Small(Lang.Say("care.goesOn")));
        Body = stack;
        SetCommands();
        SetButtons(view.StopButton());
        window.Jobs.Start(job);
        await job.Ended;
        stack.Children.RemoveAt(1);
        SetButtons();
        await window.Refresh();
        if (taken is not null) Ask(taken);
        else if (job.State == JobState.Done && result?.Copied is { } done) Show(done);
        else if (goal.Disk is { } disk && window.Half(disk) is { Kind: Kind.CopyFiles } half) Offer(stack, half);
    }

    /// <summary>A copy that stopped. What it copied has no place yet, so both ways are safe.</summary>
    public void ShowStopped(Work half)
    {
        var stack = new Stack(Words.Body(Lang.Say("copy.half", source.Name, goal.Name)));
        Body = stack;
        Offer(stack, half);
    }

    private void Offer(Stack stack, Work half)
    {
        stack.Children.Add(Words.Body(Lang.Say("copy.goIs")));
        stack.Children.Add(Words.Body(Lang.Say("copy.dropIs", goal.Name)));
        SetCommands(new Command(Lang.Say("copy.drop"), () => window.End(window.Work.Undo(half.Id))), new Command(Lang.Say("stopped.go"), () => Run(choice, half.Id)));
    }

    // Names that are taken

    /// <summary>One answer for all of them, and another one for single files.</summary>
    private void Ask(Clashes taken)
    {
        const int most = 200;
        Title = Lang.Count("clash.title", taken.Names.Length + taken.More);
        RadioButton both = Choice.Pick("clash", Lang.Say("clash.both"), Lang.Say("clash.bothIs")), skip = Choice.Pick("clash", Lang.Say("clash.skip"), Lang.Say("clash.skipIs")), replace = Choice.Pick("clash", Lang.Say("clash.replace"), Lang.Say("clash.replaceIs"));
        both.IsChecked = true;
        var single = new Dictionary<string, Picker<Clash>>();
        var lines = new Stack();
        foreach (var name in taken.Names.Take(most))
        {
            var pick = single[name.Path] = new Picker<Clash>(Lang.Say("clash.asAll")) { Options = [new(Clash.Both, Lang.Say("clash.both")), new(Clash.Skip, Lang.Say("clash.skip")), new(Clash.Replace, Lang.Say("clash.replace"))] };
            System.Windows.Automation.AutomationProperties.SetName(pick, Names.Plain(name.Path));  // Whoever listens hears for which file it is.
            lines.Children.Add(new PanelLine(name.New.Kind == EntryKind.Link ? "link" : "file", Names.Plain(name.Path), Lang.Say("clash.facts", About(name.New), About(name.Old)), pick));
        }
        if (taken.Names.Length + taken.More - most is > 0 and var more) lines.Children.Add(Words.Small(Lang.Count("clash.more", more)));
        Body = new Stack([Words.Body(Lang.Say("clash.nothing")), .. taken.Same > 0 ? [Words.Small(Lang.Count("clash.same", taken.Same))] : Array.Empty<UIElement>(),
            Choice.Group(Lang.Say("clash.forAll"), both, skip, replace), new LineDisclosure("checklist", Lang.Say("clash.each"), Lang.Say("clash.eachIs"), lines)]);
        SetCommands(new Command(Lang.Say("clash.go"), () => Run(choice with
        {
            Names = both.IsChecked == true ? Clash.Both : skip.IsChecked == true ? Clash.Skip : Clash.Replace,
            Answers = single.Where(one => one.Value.Chosen is not null).ToDictionary(one => one.Key, one => one.Value.Chosen!.Value)
        }, null)));

        static string About(EntryFacts facts) => Lang.Say("find.where", Lang.When(DateTimeOffset.FromUnixTimeSeconds(facts.Time).LocalDateTime), facts.Kind == EntryKind.File ? Lang.Size(facts.Size) : Lang.Say("clash.noFile"));
    }

    // What became of them

    private void Show(CopiedFiles done)
    {
        long left = done.UnreadCount + done.LeftCount;
        Title = left > 0 ? Lang.Count("copy.partly", done.Files, (done.Files + left).ToString("N0", Lang.Culture)) : Lang.Count("copy.done", done.Files).TrimEnd('.');
        string where = goal.Disk is null ? goal.Folder : Lang.Say("copy.at", "/" + goal.Folder, goal.Name);
        var place = new Fact(Lang.Say("copy.where"), where);
        // A disk that is connected shows its folder in the Explorer. Another one has none now.
        if (goal.Disk is null) place.SetButtons(new Command(Lang.Say("copy.open"), () => Outside.Folder(goal.Folder), "openFolder").Button(Look.Link));
        else if (window.Shown(goal.Disk) is var (system, top)) place.SetButtons(new Command(Lang.Say("copy.open"), () => window.Work.ShowFolder(system, $"{top}/{goal.Folder}".TrimEnd('/')), "openFolder").Button(Look.Link));
        var parts = new List<UIElement>
        {
            left > 0 ? new Notice { Outcome = Outcome.Partial, Title = Lang.Count("copy.left", left), Message = Lang.Say("copy.leftIs") } : new Notice { Outcome = Outcome.Verified, Message = Lang.Say("copy.same") },
            place, new Fact(Lang.Say("copy.amount"), Lang.Size(done.Bytes))
        };
        if (done.Earlier is { } earlier) parts.Add(new Fact(Lang.Say("copy.compared"), Lang.Say("copy.comparedIs", Lang.When(DateTimeOffset.FromUnixTimeSeconds(earlier).LocalDateTime))));
        if (done.Same > 0) parts.Add(new Fact(Lang.Say("copy.known"), Lang.Count("copy.knownIs", done.Same)));
        if (done.Skipped > 0) parts.Add(new Fact(Lang.Say("copy.skipped"), Lang.Count("copy.skippedIs", done.Skipped)));
        if (done.UnreadCount > 0) parts.Add(Parts.Names("warning", Lang.Count("copy.unread", done.UnreadCount), Lang.Say("copy.unreadIs"), done.Unread, done.UnreadCount));
        if (done.LeftCount > 0) parts.Add(Parts.Names("link", Lang.Count("copy.others", done.LeftCount), Lang.Say("copy.othersIs"), [.. done.Left.Select(Why)], done.LeftCount));
        if (done.BothCount > 0) parts.Add(Parts.Names("clone", Lang.Count("copy.both", done.BothCount), Lang.Say("copy.bothIs", done.Stamp ?? ""), done.Both, done.BothCount));
        if (done.ReplacedCount > 0) parts.Add(Parts.Names("archive", Lang.Count("copy.replaced", done.ReplacedCount), Lang.Say("copy.replacedIs", "/" + done.Aside), done.Replaced, done.ReplacedCount));
        if (done.RenamedCount > 0) parts.Add(Parts.Names("edit", Lang.Count("copy.renamed", done.RenamedCount), Lang.Say("copy.renamedIs"), [.. done.Renamed.Select(name => $"{name.Path} → {name.Name}")], done.RenamedCount));
        if (source.IsDisk && goal.Disk is not null) parts.Add(new Fact(source.Name, Lang.Say("copy.untouched")));
        parts.Add(new Cluster(Parts.Save(window, Lang.Say("copy.title", source.Name), () => Report(done, where)).Button(Look.Link)));
        Body = new Stack([.. parts]);
        SetCommands([.. done.UnreadCount > 0 && source.Disk is not null ? [new Command(Lang.Say("copy.another"), () => window.BackupsAt(source.Disk))] : Array.Empty<Command>(), new Command(Lang.Say("parts.done"), window.ClosePanel)]);
    }

    private static string Why(LeftOut name) => Lang.Say("find.where", name.Path, Lang.Say("left." + name.Why));

    /// <summary>Every name that is known, so nobody has to look for them again.</summary>
    private IEnumerable<string> Report(CopiedFiles done, string where) =>
    [
        Lang.Say("copy.title", source.Title), source.Path, "", $"{Lang.Say("copy.where")}: {where}", Lang.Count("take.count", done.Files, Lang.Size(done.Bytes)),
        .. Section(Lang.Count("copy.unread", done.UnreadCount), done.Unread, done.UnreadCount), .. Section(Lang.Count("copy.others", done.LeftCount), done.Left.Select(Why), done.LeftCount), .. Section(Lang.Count("copy.both", done.BothCount), done.Both, done.BothCount),
        .. Section(Lang.Count("copy.replaced", done.ReplacedCount), done.Replaced, done.ReplacedCount), .. Section(Lang.Count("copy.renamed", done.RenamedCount), done.Renamed.Select(name => $"{name.Path} → {name.Name}"), done.RenamedCount)
    ];

    private static IEnumerable<string> Section(string title, IEnumerable<string> names, long all) => all == 0 ? [] : ["", title, .. names.Select(name => "  " + Names.Plain(name))];
}
