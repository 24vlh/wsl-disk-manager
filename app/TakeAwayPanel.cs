using Jsy.Desktop;

namespace WslDisks.App;

/// <summary>Disconnects a disk. The steps are the proof that nothing holds it any more and that its name is gone from Linux.</summary>
internal sealed class TakeAwayPanel : DiskPanel
{
    private static readonly Dictionary<string, int> Which = new() { ["flush"] = 1, ["disconnect"] = 2, ["auto"] = 2, ["names"] = 2, ["detach"] = 3, ["save"] = 3 };
    private readonly string folder, linux;

    public TakeAwayPanel(MainWindow window, Row row, string folder, string linux) : base(window, row)
    {
        (this.folder, this.linux) = (folder, linux);
        (Title, Detail, HelpSubject) = (row.Title, row.Path, "take-away");
        Status = Lang.Say("free.busy");
        Body = new Notice { IsRunning = true, Message = Lang.Say("free.look") };
    }

    protected override string Then => Lang.Say("use.then", Row.Title);
    protected override string Keep => Lang.Say("use.keep");

    public async Task Begin()
    {
        if (!await IsFree()) return;
        Result? held = null;
        var job = new Job(Lang.Say("free.title", Row.Title), async (job, _) =>
        {
            JobStep[] steps = [job.AddStep(Lang.Say("free.programs")), job.AddStep(Lang.Say("free.written")), job.AddStep(Lang.Say("free.name", folder, linux)), job.AddStep(Lang.Say("free.file"))];
            Result result;
            try { result = await Follow(job, steps, Which, tell => Work.Disconnect(Row.Path, tell, default)); }
            catch (Problem problem) when (Release.Is(problem.Result))
            {
                // Linux let go of it, so nothing is lost. Only WSL still has the file, and the next panel goes on until it is free.
                held = problem.Result;
                foreach (var step in steps[..3]) step.End();
                steps[3].Fail(Lang.Say("stuck.still"));
                job.CanRetry = false;
                job.EndAs(JobState.Partly, Lang.Say("stuck.title", Row.Title));
                return;
            }
            job.DoneWords = Window.Freed(Row);
            // Its Linux did not start. The disk is free, and only the name waits there.
            if (result.Names.Any(name => name.State == "unknown"))
            {
                steps[2].Fail(Lang.Say("free.nameWaits", linux));
                job.CanRetry = false;
                job.EndAs(JobState.Partly, job.DoneWords);
            }
            if (!result.Lost) return;
            // The disk is free all the same, but the proof has a gap, and it stays visible. Doing it again would not close it.
            steps[1].Fail(Lang.Say("free.unsure"));
            job.CanRetry = false;
            job.EndAs(JobState.Partly, Lang.Say("free.check", job.DoneWords));
        }) { Records = [Row.Path] };
        // The words of the end say it all. "Partly done" above them would sound as if the disk were not free.
        Body = new Stack(new JobView(job) { SaysState = false });
        SetCommands();
        Window.Jobs.Start(job);
        await job.Ended;
        await Window.Refresh();
        if (held is not null)
        {
            Window.Free(Row, held);
            return;
        }
        if (job.State is not (JobState.Done or JobState.Partly)) return;
        Status = new StateLabel { State = job.State == JobState.Done ? Tone.Active : Tone.Caution, Label = Lang.Say("free.since", DateTime.Now.ToString("HH:mm", Lang.Culture)) };
        SetButtons(new Command(Lang.Say("free.show"), () => Work.ShowFile(Row.Path)).Button(), new Command(Lang.Say("free.again"), () => Window.Next(Row.Path)).Button());
    }
}
