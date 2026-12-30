using System.Windows;
using Jsy.Desktop;

namespace WslDisks.App;

/// <summary>What comes back after a restart, for the whole list: what is there since WSL started, one switch for each disk, one press that pauses all of them and one that connects them now.</summary>
internal sealed class ReturnPanel : SidePanel
{
    private readonly MainWindow window;

    public ReturnPanel(MainWindow window)
    {
        this.window = window;
        (Title, HelpSubject) = (Lang.Say("after.title"), "connect");
        Draw();
    }

    private Overview Now => window.Seen!.Overview;

    internal void Draw(params UIElement[] said)
    {
        var (since, words, tone) = Rows.Back(Now);
        UIElement[] top;
        if (Now.Pause.Since is { } paused)
            top = [new Notice { Title = Lang.Say("after.paused", Lang.When(paused.LocalDateTime)), Message = Lang.Say("after.pausedIs"), Action = new Command(Lang.Say("after.go"), () => Pause(false)).Button() },
                .. Now.Pause.Silent is { Length: > 0 } silent ? [Words.Small(Lang.Say("after.silent", Rows.Names(silent)))] : Array.Empty<UIElement>()];
        else
        {
            var bring = new Command(Lang.Say("after.now"), BringBack) { Off = Now.Disks.Any(Rows.IsMissed) ? null : Lang.Say("after.nothing") };
            var pause = new Command(Lang.Say("after.pause"), () => Pause(true)) { Off = Now.Disks.Any(view => view.Returns == true) ? null : Lang.Say("after.none") };
            top = [new Fact(since, words) { State = tone }, new Cluster(bring.Button(), pause.Button())];
        }
        UIElement[] disks = Now.Disks.Length == 0 ? [Words.Body(Lang.Say("after.empty"))] : [.. Now.Disks.Select(Line), Words.Small(Lang.Say(Now.Pause.Since is null ? "after.which" : "after.stay"))];
        var fresh = Choice.Switch(Lang.Say("after.fresh"), Lang.Say("after.freshIs"), () => window.Work.Preferences.Returns, on => window.Work.Preferences = window.Work.Preferences with { Returns = on });
        bool? keeps = window.Work.KeepsRunning;
        var awake = Choice.Switch(Lang.Say("after.awake"), Lang.Say(keeps == true ? "after.awakeIs" : "after.awakeNot"), () => window.Work.KeepsRunning == true, KeepAwake);
        awake.IsEnabled = keeps is not null;
        Body = new Stack([.. said, .. top, Words.Section(Lang.Say("after.these")), .. disks, Words.Section(Lang.Say("after.new")), fresh, Words.Section(Lang.Say("after.keep")), awake,
            new Notice { Title = Lang.Say("after.one"), Message = Lang.Say(keeps is null ? "after.oneUnread" : "after.oneIs") }]);
    }

    /// <summary>The switch says what the person wants. Its second line says what stands in the way today.</summary>
    private UIElement Line(DiskView view)
    {
        string place = Rows.Saved(view) ?? Lang.Say("row.noPlace"), waits = view.Returns == true ? Rows.Waits(view) : "";
        return Choice.Switch(Rows.Title(view.Disk), waits.Length > 0 ? Lang.Say("after.line", place, waits) : place, () => window.View(view.Disk.Path)?.Returns == true, async on =>
        {
            var result = await window.Work.SetReturns(view.Disk.Path, on);
            await window.Refresh();
            if (!result.Ok) Draw(Bad(result));
        });
    }

    private static Notice Bad(Result result) => new() { Outcome = Outcome.Warning, Message = new Problem(result).Message, Details = result.Detail };

    private async Task KeepAwake(bool on)
    {
        var result = await window.Work.SetKeepsRunning(on);
        if (result.Ok) Draw(new Notice { Outcome = Outcome.Verified, Message = Lang.Say("after.awakeFrom") });
        else Draw(Bad(result));
    }

    private async Task Pause(bool on)
    {
        var result = await window.Work.Pause(on);
        await window.Refresh();
        if (result.Ok) Draw();
        else Draw(Bad(result));
    }

    private async Task BringBack()
    {
        Returned? back = null;
        var job = new Job(Lang.Say("after.now"), async (job, stop) =>
        {
            back = await window.Work.BringBack(null, stop);
            var bad = back.Disks.Where(item => !item.Result.Ok).ToArray();
            job.DoneWords = Lang.Count("after.back", back.Disks.Length - bad.Length);
            if (bad.Length > 0) job.EndAs(JobState.Partly, Lang.Count("restart.away", bad.Length));
            job.CanRetry = false;
        }) { Records = [.. Now.Disks.Where(Rows.IsMissed).Select(view => view.Disk.Path)] };
        Body = new JobView(job);
        window.Jobs.Start(job);
        await job.Ended;
        await window.Refresh();
        var left = back?.Disks.Where(item => !item.Result.Ok).ToArray() ?? [];
        UIElement[] said = left.Length > 0 ? [new Notice { Outcome = Outcome.Partial, Title = Lang.Count("restart.away", left.Length) }, .. left.Select(item => new PanelLine("disk", Rows.Title(item.Disk), new Problem(item.Result).Message) { IsBoxed = true })]
            : job.Error is Problem problem ? [Bad(problem.Result)] : [new Notice { Outcome = Outcome.Verified, Message = Lang.Count("after.back", back?.Disks.Length ?? 0) }];
        Draw(said);
    }
}
