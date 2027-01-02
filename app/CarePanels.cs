using System.Windows;
using System.Windows.Controls;
using Jsy.Desktop;

namespace WslDisks.App;

/// <summary>Work on one disk that needs it for itself: it waits for programs, runs with its steps and ends with a sentence.</summary>
internal abstract class CarePanel(MainWindow window, Row row) : DiskPanel(window, row)
{
    protected override string Then => Lang.Say("care.then", Row.Title);
    protected override string Keep => Lang.Say("care.keep");

    /// <summary>What helps after the work failed for this reason, or null when only another try does.</summary>
    protected virtual Command? Way(string code) => null;

    /// <summary>False when the work only reads another file, so nobody has to leave the disk for it.</summary>
    protected virtual bool NeedsDisk => true;

    /// <summary>Why nobody can stop the work any more, once it changes something. Empty when it can be stopped to its end.</summary>
    protected virtual string Finishes => "";

    /// <summary>How the disk is after a stop.</summary>
    protected virtual string Stopped => Lang.Say("care.stopped", Row.Title);

    /// <summary>What a finished work has to say besides its sentence, for example what a check found.</summary>
    protected virtual IEnumerable<UIElement> Found(Result result) => [];

    /// <summary>What a finished work found that is no success, for example faults. Then this stands at its end instead of the green sentence.</summary>
    protected virtual string Warns(Result result) => "";

    /// <summary>Who uses the disk now, and that the work waits for them. Said before the press, not after it.</summary>
    protected UIElement[] Users => Window.Users(Row) is { Length: > 0 } users ? [Using(users)] : [];

    /// <summary>Why the last work failed, for a panel that goes back to its fields.</summary>
    protected Problem? Failure { get; private set; }

    protected async Task<Result?> Do(string title, Func<string> done, string stop, (string Step, string Words)[] parts, Func<Action<Progress>, CancellationToken, Task<Result>> work, params Command?[] next)
    {
        SetCommands();
        SetButtons();
        if (NeedsDisk && !await IsFree()) return null;
        Result? result = null;
        var job = new Job(title, async (job, cancel) =>
        {
            JobStep[] steps = [.. parts.Select(part => job.AddStep(part.Words))];
            result = await Follow(job, steps, parts.Select((part, at) => (part.Step, at)).Skip(1).ToDictionary(part => part.Step, part => part.at), tell => work(progress =>
            {
                if (!progress.CanStop && Finishes.Length > 0) HasToFinish(job, Finishes, cancel);
                tell(progress);
            }, cancel));
            job.DoneWords = done();
            if (Warns(result) is not { Length: > 0 } warning) return;
            job.CanRetry = false;
            job.EndAs(JobState.Partly, warning);
        }) { Records = [Row.Path], StopWords = stop, StoppedWords = Stopped };
        // The words of a warning say it all. "Partly done" above them would sound as if the work had not come to its end.
        var view = new JobView(job) { SaysState = false };
        var note = Words.Small(Lang.Say("care.goesOn"));
        var stack = new Stack(view, note);
        (Status, Body) = (null, stack);
        SetButtons(view.StopButton());
        Window.Jobs.Start(job);
        await job.Ended;
        stack.Children.Remove(note);
        Failure = job.Error as Problem;
        foreach (var doubt in Doubt(result)) Parts.Tell(stack, doubt);
        bool isOver = job.State is JobState.Done or JobState.Partly;
        if (isOver && result is not null) foreach (var part in Found(result)) stack.Children.Add(part);
        await Window.Refresh();
        if (job.State == JobState.Done && result?.Unfinished is not null && Window.OldFile(Row) is { } old)
        {
            // The new file is complete. What was there before takes room until the person decides.
            stack.Children.Add(Window.OldLine(Row, old));
            stack.Children.Add(Words.Small(Lang.Say("kept.room", old.Path[..2])));
            SetButtons([.. Window.AskOld(Row, old).Select(command => command.Button())]);
        }
        else if (job.Error is Problem { Result.Code: Codes.Manual or Codes.Unhealthy or Codes.Damaged } && Window.LastBackup(Row) is not null) SetButtons(new Command(Lang.Say("menu.backups"), () => Window.Backups(Row)).Button());
        else SetButtons([.. (isOver ? next : [job.Error is Problem problem ? Way(problem.Result.Code) : null]).OfType<Command>().Select(command => command.Button())]);
        return result;
    }
}
