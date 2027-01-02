using System.Windows;
using System.Windows.Controls;
using Jsy.Desktop;

namespace WslDisks.App;

/// <summary>Work on several disks in one go. It waits until nothing uses them, and each disk gets an answer of its own.</summary>
internal abstract class ManyPanel(MainWindow window) : SidePanel
{
    private static readonly TimeSpan Pause = TimeSpan.FromSeconds(1);
    private readonly CancellationTokenSource gone = new();
    private bool isHeard;

    protected MainWindow Window { get; } = window;
    protected IDiskWork Work => Window.Work;

    /// <summary>The disks that take part, once no program uses one of them. A person can leave one out meanwhile. Null when the panel was closed, and then nothing has changed.</summary>
    protected async Task<Row[]?> AllFree(Row[] rows)
    {
        if (!isHeard) Closed += (_, _) => gone.Cancel();
        isHeard = true;
        var left = new HashSet<string>();
        string before = "";
        try
        {
            while (true)
            {
                rows = [.. rows.Where(row => !left.Contains(row.Path))];
                if (rows.Length == 0) return null;
                var busy = new List<(Row Row, Holder[] Holders)>();
                foreach (var row in rows)
                    if (await Work.Holders(row.Path, gone.Token) is { Length: > 0 } holders) busy.Add((row, holders));
                if (busy.Count == 0) return rows;
                string now = string.Join('|', busy.Select(item => item.Row.Path + string.Join(',', item.Holders.Select(holder => holder.Id))));
                if (now != before) Show(busy, left);
                before = now;
                await Task.Delay(Pause, gone.Token);
            }
        }
        catch (OperationCanceledException) { return null; }
        catch (Refusal refusal)
        {
            Body = new Stack(Parts.Bad(Result.Of(refusal, false)));
            SetCommands(new Command(Lang.Say("care.keep"), Window.ClosePanel));
            return null;
        }
    }

    private void Show(List<(Row Row, Holder[] Holders)> busy, HashSet<string> left)
    {
        Body = new Stack([Words.Section(Lang.Count("set.busy", busy.Count)),
            .. busy.Select(item => new PanelLine("activity", item.Row.Title, Lang.Say("several.uses", Rows.Names(item.Holders)), new Cluster([.. new[]
            {
                item.Holders.Where(holder => holder.CanEnd).ToArray() is { Length: > 0 } some ? new Command(Lang.Say("set.end"), () => Work.EndHolders(item.Row.Path, some, false, gone.Token)) : null,
                new Command(Lang.Say("set.leave"), () => { left.Add(item.Row.Path); return Task.CompletedTask; })
            }.OfType<Command>().Select(command => command.Button(Look.Link))])) { IsBoxed = true }),
            new Notice { Outcome = Outcome.Information, IsRunning = true, Title = Lang.Say("use.waiting"), Message = Lang.Say("set.then") }, Words.Small(Lang.Say("set.lost"))]);
        SetCommands(new Command(Lang.Say("care.keep"), Window.ClosePanel));
    }

    /// <summary>Several disks, one after another. One that cannot be done is named with its reason, and the others go on.</summary>
    protected async Task<(Row Row, Result Result)[]> Each(string title, Row[] rows, string stop, Func<int, string> done, Func<Row, Action<Progress>, CancellationToken, Task<Result>> work)
    {
        var all = new List<(Row Row, Result Result)>();
        await Run(title, rows, stop, async (job, steps, cancel) =>
        {
            // One answer about a Linux counts for all of its disks here.
            AskingWork.AskOnce();
            foreach (var row in rows)
            {
                // A stop ends the present work where it can be stopped. Whatever is done stays done.
                if (cancel.IsCancellationRequested || job.StopsLater) break;
                steps[row.Path].Begin();
                AskingWork.WhenItGoesOn(() => steps[row.Path].Begin());
                Turn();
                var result = await work(row, progress => { if (progress.Total > 0) job.Report(progress.Done, progress.Total); }, cancel);
                if (result.End == WslDisks.End.Stopped) break;
                all.Add((row, result));
                if (result.Ok) steps[row.Path].End();
                else steps[row.Path].Fail(new Problem(result).Message);
            }
            End(job, rows.Length, all.Count(item => item.Result.Ok), all.Count(item => !item.Result.Ok), done);
        });
        return [.. all];
    }

    private void Turn() => Window.Dispatcher.InvokeAsync(Window.Refresh);

    /// <summary>One sentence for all: everything done, stopped on the way, or done except for some.</summary>
    protected static void End(Job job, int all, int good, int bad, Func<int, string> done)
    {
        job.DoneWords = done(good);
        job.CanRetry = false;
        if (good + bad < all) job.EndAs(JobState.Stopped, Lang.Count("several.stopped", good, all));
        else if (bad > 0) job.EndAs(JobState.Partly, (good > 0 ? job.DoneWords + " " : "") + Lang.Count("several.partly", bad));
    }

    /// <summary>One job with a step for each disk. The answer is the part below it, where the panel puts what follows.</summary>
    protected async Task<Stack> Run(string title, Row[] rows, string stop, Func<Job, Dictionary<string, JobStep>, CancellationToken, Task> work, string stopLater = "")
    {
        var job = new Job(title, (job, cancel) =>
        {
            var steps = rows.ToDictionary(row => row.Path, row => job.AddStep(row.Title));
            Window.Several = new(job, steps);
            Turn();
            return work(job, steps, cancel);
        }) { Records = [.. rows.Select(row => row.Path)], StopWords = stop };
        if (stopLater.Length > 0) job.StopLaterWords = stopLater;
        var view = new JobView(job);
        var stack = new Stack(view);
        Body = stack;
        SetButtons([.. stopLater.Length > 0 ? [view.StopLaterButton()] : Array.Empty<Button>(), view.StopButton()]);
        Window.Jobs.Start(job);
        await job.Ended;
        SetButtons();
        await Window.Refresh();
        return stack;
    }

    /// <summary>The engine says for which disk it works now. The step of the disk before is over then.</summary>
    protected Action<string, Progress> Steps(Job job, Row[] rows, Dictionary<string, JobStep> steps, Func<Progress, bool>? counts = null)
    {
        int at = -1;
        AskingWork.WhenItGoesOn(() => at = -1);  // A set begins with its first disk again.
        return (path, progress) =>
        {
            int now = Array.FindIndex(rows, row => row.Path == path);
            if (now > at && counts?.Invoke(progress) != false)
            {
                if (at >= 0) steps[rows[at].Path].End();
                steps[rows[at = now].Path].Begin();
                Turn();
            }
            if (progress.Total > 0) job.Report(progress.Done, progress.Total);
        };
    }

    /// <summary>Only the end says how each disk really went.</summary>
    protected static void Settle(Row[] rows, Dictionary<string, JobStep> steps, IEnumerable<DiskResult> all)
    {
        foreach (var (path, result) in all)
        {
            if (!steps.TryGetValue(path, out var step)) continue;
            if (result.Ok) step.End();
            else if (result.End != WslDisks.End.Stopped) step.Fail(new Problem(result).Message);
        }
    }
}

/// <summary>Several disks come to Linux, one after another, each at its saved place. The press before it was the yes, so it begins at once.</summary>
internal sealed class ConnectSeveralPanel : ManyPanel
{
    private readonly Row[] rows;

    public ConnectSeveralPanel(MainWindow window, Row[] rows) : base(window) => (this.rows, Title, HelpSubject) = (rows, Lang.Count("several.connect", rows.Length), "connect");

    public async Task Begin()
    {
        var all = await Each(Title, rows, Lang.Say("new.stop"), done => Lang.Count("several.connectDone", done), (row, tell, stop) => Work.Connect(row.Path, null, tell, stop));
        var bad = all.Where(item => !item.Result.Ok).ToArray();
        foreach (var (row, result) in bad)
            ((Stack)Body!).Children.Add(new PanelLine("disk", row.Title, Lang.Say("several.help"), new Command(Lang.Say(result.Code == Codes.NoChoice ? "do.place" : "answer.why"), () => Window.ShowWhy(row, result)).Button()) { IsBoxed = true });
        Window.Untick([.. all.Where(item => item.Result.Ok).Select(item => item.Row.Path)]);
    }
}

/// <summary>Several disks leave Linux, one after another. One that a program uses stays as it is.</summary>
internal sealed class SeveralPanel : ManyPanel
{
    private readonly Row[] rows;

    public SeveralPanel(MainWindow window, Row[] rows) : base(window)
    {
        this.rows = rows;
        (Title, HelpSubject) = (Lang.Count("several.disconnect", rows.Length), "take-away");
        var users = rows.Select(row => (Row: row, Names: Rows.Names(window.Users(row)))).ToArray();
        UIElement[] note = users.Any(user => user.Names.Length > 0) ? [new Notice { Title = Lang.Say("several.used"), Message = Lang.Say("several.usedIs") }] : [];
        Body = new Stack([.. note, .. users.Select(user => new PanelLine("disk", user.Row.Title, string.Join("\n", new[] { user.Row.LinuxDetail, user.Names.Length > 0 ? Lang.Say("several.uses", user.Names) : "" }.Where(words => words.Length > 0)))
            { IsBoxed = true, DetailState = user.Names.Length > 0 ? Tone.Caution : null }), Words.Small(Lang.Say("several.disconnectIs"))]);
        SetCommands(new Command(Title, Disconnect));
    }

    private async Task Disconnect()
    {
        var all = await Each(Title, rows, Lang.Say("new.stop"), done => Lang.Count("several.disconnectDone", done), async (row, tell, stop) =>
        {
            // Programs are asked in the panel of one disk, where the person sees which ones. Here such a disk stays as it is.
            try { if ((await Work.Holders(row.Path, stop)).Length > 0) return new(WslDisks.End.Refused, Codes.Busy); }
            catch (OperationCanceledException) { return new(WslDisks.End.Stopped); }
            catch (Refusal refusal) { return Result.Of(refusal, false); }
            return await Work.Disconnect(row.Path, tell, default);
        });
        var bad = all.Where(item => !item.Result.Ok).Select(item => item.Row).ToArray();
        foreach (var row in bad) ((Stack)Body!).Children.Add(new PanelLine("disk", row.Title, Lang.Say("several.alone"), new Command(Lang.Say("do.disconnect"), () => Window.TakeAway(row)).Button()) { IsBoxed = true });
        Window.Untick([.. rows.Select(row => row.Path).Except(bad.Select(row => row.Path))]);
    }
}
