using System.Windows;
using System.Windows.Controls;
using Jsy.Desktop;

namespace WslDisks.App;

/// <summary>Restarts WSL and proves that every disk that was connected is back. What did not come back is named with the reason and the one step that helps.</summary>
/// <param name="wanted">The disk that could not be connected or disconnected before. It is what the person really wants.</param>
internal sealed class RestartPanel : SidePanel
{
    private readonly MainWindow window;
    private readonly Row? wanted;

    public RestartPanel(MainWindow window, Row? wanted)
    {
        (this.window, this.wanted) = (window, wanted);
        (Title, HelpSubject) = (Lang.Say("restart.verb"), "connect");
    }

    private Task Connect(SavedDisk disk) => window.Disks.FirstOrDefault(row => row.Path == disk.Path) is { } row ? window.Connect(row) : Task.CompletedTask;

    public async Task Begin()
    {
        Restarted? back = null;
        var job = new Job(Title, async (job, _) =>
        {
            JobStep[] steps = [job.AddStep(Lang.Say("free.written")), job.AddStep(Lang.Say("restart.ended")), job.AddStep(Lang.Say("restart.back"))];
            int at = 0;
            steps[0].Begin();
            back = await window.Work.RestartWsl(progress =>
            {
                // Before WSL ends, so the line never says that everything is written when it is not.
                if (progress.Step == "unsure") steps[0].Fail(Lang.Say("free.unsure"));
                int next = progress.Step switch { "stop" => 1, "back" => 2, _ => 0 };
                while (at < next)
                {
                    if (steps[at].State == StepState.Running) steps[at].End();
                    steps[++at].Begin();
                }
            });
            if (!back.Result.Ok) throw Problem.In(job, back.Result);
            while (at < 2) steps[at++].End();
            string unsure = Rows.All([.. back.Unconfirmed.Select(Rows.Title)]);
            var away = back.Disks.Where(item => !item.Result.Ok).ToArray();
            if (unsure.Length > 0) steps[0].Fail(Lang.Say("restart.unsure", unsure));
            if (away.Length > 0) steps[2].Fail(Lang.Count("restart.away", away.Length)); else steps[2].End();
            job.DoneWords = back.Disks.Length > 0 ? Lang.Count("restart.done", back.Disks.Length, Rows.Names([.. back.Disks.Select(item => Rows.Title(item.Disk))])) : Lang.Say("restart.none");
            if (unsure.Length == 0 && away.Length == 0) return;
            // Another restart would end every program again and bring nothing back.
            job.CanRetry = false;
            job.EndAs(JobState.Partly, Lang.Say("restart.runs") + (unsure.Length > 0 ? " " + Lang.Say("restart.check", unsure) : ""));
        });
        var stack = new Stack(new JobView(job));
        Body = stack;
        SetButtons();
        window.Jobs.Start(job);
        await job.Ended;
        await window.Refresh();
        List<UIElement> wrong = [], free = [];
        foreach (var (disk, result) in back?.Disks.Where(item => !item.Result.Ok) ?? []) wrong.Add(new PanelLine("disk", Rows.Title(disk), new Problem(result).Message, InstallPanel.Command(window, result, () => Connect(disk))?.Button()));
        foreach (var (disk, result) in back?.Freed ?? []) (result.Ok ? free : wrong).Add(new Notice { Outcome = result.Ok ? Outcome.Verified : Outcome.Warning, Message = result.Ok ? Lang.Say("free.done", Rows.Title(disk)) : new Problem(result).Message, Details = result.Detail });
        Parts.Tell(stack, wrong);
        free.ForEach(notice => stack.Children.Add(notice));
        if (wanted is null || back?.Result.Ok != true || back.Disks.Any(item => item.Disk.Path == wanted.Path && item.Result.Ok)) return;
        // A disk that WSL would not give back is free by this, and it stays disconnected.
        if (back.Freed.Any(item => item.Disk.Path == wanted.Path)) SetButtons(new Command(Lang.Say("free.show"), () => window.Work.ShowFile(wanted.Path)).Button());
        else SetCommands(new Command(Lang.Say("care.connect", wanted.Title), () => { _ = window.Connect(wanted); }));
    }
}
