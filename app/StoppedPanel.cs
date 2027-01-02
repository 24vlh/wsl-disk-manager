using Jsy.Desktop;

namespace WslDisks.App;

/// <summary>Work that the app or the PC left in the middle, whatever it was. Both ways out are safe. A move has more to say, so it has its own panel.</summary>
internal sealed class StoppedPanel : SidePanel
{
    private readonly MainWindow window;
    private readonly Row row;

    public StoppedPanel(MainWindow window, Row row, Work work)
    {
        (this.window, this.row) = (window, row);
        (Title, Detail, HelpSubject) = (row.Title, row.Path, "start");
        Status = new StateLabel(row.Linux, row.Tone);
        var words = new Stack(Words.Body(Rows.Half(work, row.Title)), new PanelLine("check", Lang.Say("half.safe"), work.Kind == Kind.Create ? "" : Lang.Say("half.off", row.Title)) { State = Tone.Active });
        Body = words;
        Offer(words, work);
    }

    /// <summary>The ways out of this work, each with what it does.</summary>
    private void Offer(Stack words, Work work)
    {
        bool isNew = work.Kind == Kind.Create, canUndo = Engine.CanUndo(work), canSettle = Engine.CanSettle(work);
        words.Children.Add(Words.Body(Lang.Say("half.goIs")));
        if (canUndo) words.Children.Add(Words.Body(Lang.Say(isNew ? "half.undoNew" : work.Kind == Kind.Backup ? "half.undoBackup" : "half.undoIs", row.Title)));
        if (canSettle) words.Children.Add(Words.Body(Lang.Say("half.settleIs")));
        var go = new Command(Lang.Say("stopped.go"), () => Follow(tell => window.Work.Continue(work.Id, tell), "half.done"));
        var undo = new Command(Lang.Say("half.undo"), () => Follow(tell => window.Work.Undo(work.Id, tell), isNew ? "half.gone" : "half.undone"));
        // Offered only after "Go on" could not do it, for example because the file or its Linux is gone.
        var settle = new Command(Lang.Say("half.settle"), () => Follow(_ => window.Work.Settle(work.Id), "half.settled"));
        SetCommands([.. new[] { canSettle ? settle : null, canUndo ? undo : null, go }.OfType<Command>()]);
    }

    private async Task Follow(Func<Action<Progress>, Task<Result>> work, string done)
    {
        string? stays = null;
        var job = new Job(row.Title, async (job, _) =>
        {
            var result = await work(progress => { if (progress.Total > 0) job.Report(progress.Done, progress.Total); });
            stays = MainWindow.Stays(result);
            // The list hears of it before the panel says the end. Otherwise "It is finished" stands beside "Stopped halfway".
            await Task.WhenAny(await window.Dispatcher.InvokeAsync(window.Refresh), Task.Delay(MainWindow.Pauses.Patience));
            if (!result.Ok) throw Problem.In(job, result);
        }) { Records = [row.Path], DoneWords = Lang.Say(done, row.Title), CanRetry = false };
        var words = new Stack(new JobView(job));
        Body = words;
        SetCommands();
        window.Jobs.Start(job);
        await job.Ended;
        Status = null;
        if (stays is not null) words.Children.Add(new Notice { Outcome = Outcome.Information, Message = stays });
        if (job.State != JobState.Done && window.Open(row) is { } left) Offer(words, left);
        if (job.State != JobState.Done || done != "half.done" || window.View(row.Path) is not { } view) return;
        // The work is over. Whether the disk is well is another question, and only the disk itself answers it.
        if (view.State is State.Connected or State.Off or State.Asleep) words.Children.Add(new PanelLine("check", Lang.Say("half.fine", row.Title)) { State = Tone.Active });
        if (view.State != State.HasErrors) return;
        words.Children.Add(new Notice { Outcome = Outcome.Warning, Message = Lang.Say(Rows.StillWrites(view) ? "errors.whatWrites" : "errors.what", row.Title) });
        SetCommands(new Command(Lang.Say("repair.open"), () => window.Repair(row)));
    }
}
