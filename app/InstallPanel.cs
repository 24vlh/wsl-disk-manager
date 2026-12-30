using System.Windows;
using System.Windows.Controls;
using Jsy.Desktop;

namespace WslDisks.App;

/// <summary>
/// A Linux lacks something that the app needs there. The panel says what and where it comes from, installs it after a press, and stays until it is there or the person does not want it.
/// What was refused waits meanwhile, see <see cref="AskingWork"/>.
/// </summary>
internal sealed class InstallPanel : SidePanel
{
    private readonly MainWindow window;
    private readonly Lack lack;
    private readonly TaskCompletionSource<bool> answer = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private Job? job;
    private int waiting;

    private InstallPanel(MainWindow window, Lack lack)
    {
        (this.window, this.lack) = (window, lack);
        (Title, HelpSubject) = (Say("need.titlePython", "need.titleTools"), "connect");
        // The command stands there for whoever prefers it. When it was typed meanwhile, the button finds everything there and the work goes on.
        Body = new Stack(Words.Body(Say("need.isPython", "need.isTools")), new Fact(Lang.Say("need.self", lack.Name), lack.Typed) { CanCopy = true }, Words.Small(Lang.Say("need.waits")));
        SetCommands(No, new Command(Verb(lack), Install));
        Closed += (_, _) => { if (job is not { IsActive: true }) End(false); };
    }

    private static string Verb(Lack lack) => Lang.Say(lack.Kit == Kit.Python ? "need.verbPython" : "need.verbTools");
    private string Say(string python, string tools) => Lang.Say(lack.Kit == Kit.Python ? python : tools, lack.Name);
    /// <summary>It stands in the window, also below another panel.</summary>
    private bool IsOpen
    {
        get
        {
            for (var panel = window.Panel; panel is not null; panel = panel.Previous) if (panel == this) return true;
            return false;
        }
    }
    private Command No => new(Lang.Say("care.keep"), Leave);

    /// <summary>Asks, from any thread. Several jobs that wait for the same thing share one question.</summary>
    /// <param name="stop">The work that waits was stopped. Then nobody has to answer any more.</param>
    /// <param name="isMeant">The person pressed a button that says it already, so nobody asks a second time.</param>
    public static async Task<bool> Ask(MainWindow window, Lack lack, CancellationToken stop, bool isMeant = false) => await await window.Dispatcher.InvokeAsync(async () =>
    {
        if (stop.IsCancellationRequested) return false;
        if (!window.Installing.TryGetValue((lack.Linux, lack.Kit), out var panel)) window.Installing[(lack.Linux, lack.Kit)] = panel = new(window, lack);
        // The panel that waits stays below with everything in it.
        if (!panel.IsOpen)
        {
            panel.Previous = window.Panel;
            if (!window.Open(panel)) panel.End(false);
        }
        panel.waiting++;
        if (isMeant && panel.job is null) _ = panel.Install();
        try { return await panel.answer.Task.WaitAsync(stop); }
        catch (OperationCanceledException)
        {
            if (panel.waiting == 1 && panel.job is not { IsActive: true }) panel.Leave();
            return false;
        }
        finally { panel.waiting--; }
    });

    /// <summary>The button for a message that came without a press. Null when the app cannot install what is missing.</summary>
    /// <param name="again">What goes on afterwards.</param>
    public static Command? Command(MainWindow window, Result? result, Func<Task> again) => Lack.Of(result) is { } lack ? new(Verb(lack), async () =>
    {
        if (await Ask(window, lack, default, isMeant: true)) await again();
    }) : null;

    /// <summary>A place for such a message beside a field. Nothing was refused yet, so it is no warning, and it takes no room while nothing is missing.</summary>
    public static Notice Place()
    {
        var place = new Notice { Visibility = Visibility.Collapsed };
        // It was installed from another place meanwhile, for example from the question that stood above this panel.
        place.Loaded += (_, _) => { if (place.Tag is Func<bool> look && look()) place.Tag = null; };
        return place;
    }
    public static void Show(Notice place, MainWindow window, Result? result, Func<Task> again)
    {
        var command = Command(window, result, again);
        place.Tag = Lack.Of(result) is { } lack ? () =>
        {
            if (!window.Installed.Contains((lack.Linux, lack.Kit))) return false;
            _ = again();
            return true;
        } : (Func<bool>?)null;
        place.Visibility = command is null ? Visibility.Collapsed : Visibility.Visible;
        (place.Message, place.Action) = (command is null ? "" : new Problem(result!).Message, command?.Button());
    }

    private async Task Install()
    {
        var run = job = new Job(Title, async (job, stop) =>
        {
            JobStep[] steps = [job.AddStep(Lang.Say("need.fetch")), job.AddStep(Lang.Say("need.install")), job.AddStep(Lang.Say("need.check"))];
            await DiskPanel.Follow(this, window, job, steps, new Dictionary<string, int> { ["install"] = 1, ["check"] = 2 }, async tell =>
            {
                var result = await window.Work.Install(lack.Linux, lack.Kit, progress =>
                {
                    if (!progress.CanStop) DiskPanel.HasToFinish(job, Lang.Say("need.finishes", lack.Name), stop);
                    tell(progress);
                }, stop);
                // Nobody knows how far it came. Another try finds out and finishes it.
                return result.End == WslDisks.End.Unknown ? throw new Problem(result, Lang.Say("need.unsure")) : result;
            });
        }) { Records = ["linux " + lack.Linux], StopWords = Lang.Say("new.stop"), StoppedWords = Lang.Say("need.stopped"), DoneWords = Say("need.donePython", "need.doneTools"), CanRetry = false };
        var view = new JobView(run);
        Body = new Stack(view);
        SetButtons(view.StopButton());
        window.Jobs.Start(run);
        await run.Ended;
        await window.Refresh();
        if (run.State == JobState.Done) End(true);
        else if (IsOpen) SetCommands(No, new Command(run.State == JobState.Stopped ? Verb(lack) : Lang.Say("connect.again"), Install));
        else
        {
            // The person went elsewhere meanwhile, and what waited for it ends now.
            if (run.Error is Problem problem) window.Tell(Outcome.Failure, problem.Message, null, problem.Result.Detail);
            End(false);
        }
    }

    private void Leave()
    {
        if (window.Panel == this) window.ClosePanel();
        End(false);
    }

    private void End(bool isThere)
    {
        window.Installing.Remove((lack.Linux, lack.Kit));
        // The answer comes first. A panel that closes without one means no.
        answer.TrySetResult(isThere);
        if (isThere) window.Installed.Add((lack.Linux, lack.Kit));
        if (isThere && window.Panel == this) window.ClosePanel();
    }
}
