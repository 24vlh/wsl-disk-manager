using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Jsy.Desktop;

namespace WslDisks.App;

/// <summary>A panel about one disk that has to be free first. It names the programs that hold the disk, and waits for them only while it is open.</summary>
internal abstract class DiskPanel : SidePanel
{
    private static readonly TimeSpan Pause = TimeSpan.FromSeconds(1);
    private readonly CancellationTokenSource gone = new();
    private readonly Dictionary<int, PanelLine> lines = [];
    private HashSet<int> asked = [], stayed = [];

    protected DiskPanel(MainWindow window, Row row)
    {
        (Window, Row) = (window, row);
        Closed += (_, _) => gone.Cancel();
    }

    /// <summary>Ends what only this panel still reads.</summary>
    protected CancellationToken Gone => gone.Token;
    protected MainWindow Window { get; }
    protected Row Row { get; }
    protected IDiskWork Work => Window.Work;

    /// <summary>The words that say what happens as soon as the programs are gone.</summary>
    protected abstract string Then { get; }
    protected abstract string Keep { get; }

    /// <summary>True once no program holds the disk. False when the person closed the panel, and then nothing has changed.</summary>
    protected async Task<bool> IsFree()
    {
        Holder[] before = [];
        try
        {
            while (true)
            {
                var now = await Work.Holders(Row.Path, gone.Token);
                if (now.Length == 0) return true;
                if (!now.SequenceEqual(before))
                {
                    Show(before = now);
                    await Window.Refresh();  // The list names the same programs.
                }
                await Task.Delay(Pause, gone.Token);
            }
        }
        catch (OperationCanceledException) { return false; }
        catch (Refusal refusal)
        {
            // Nobody can say who uses the disk, so nothing begins.
            var result = Result.Of(refusal, false);
            Body = new Stack(new Notice { Outcome = Outcome.Warning, Title = Lang.Say("use.unknown", Row.Title), Message = new Problem(result).Message, Details = result.Detail });
            // A restart brings no program that is missing.
            SetCommands([.. Lack.Of(result) is null ? [new Command(Lang.Say("restart.wsl"), () => Window.RestartWsl(Row))] : Array.Empty<Command>(), new Command(Keep, Window.ClosePanel)]);
            return false;
        }
    }

    private void Show(Holder[] holders)
    {
        Status = Lang.Say("use.status");
        lines.Clear();
        foreach (var holder in holders) lines[holder.Id] = new PanelLine(holder.Kind == HolderKind.Terminal ? "terminal" : "activity", holder.Name, Place(holder), End(holder));
        var wait = new Notice { Outcome = Outcome.Information, IsRunning = true, Title = Lang.Say("use.waiting"), Message = Then };
        Holder[] some = Askable(holders), left = Stayed(holders);
        // Each kind has its own way out, and only those that are there are named.
        string[] notes =
        [
            left.Length > 0 ? Lang.Say("use.refused", Rows.Names(left)) : some.Length > 0 ? Lang.Count("use.lost", some.Length) : "",
            holders.Any(holder => holder.Kind == HolderKind.Windows) ? Lang.Say("use.onlyWindows") : "", holders.Any(holder => holder.Kind == HolderKind.Container) ? Lang.Say("use.container") : ""
        ];
        // Each account has a Podman of its own. The one that did not stop needs the words first.
        var podman = holders.Where(holder => holder.Kind == HolderKind.Podman).OrderByDescending(holder => stayed.Contains(holder.Id)).FirstOrDefault();
        UIElement[] help = podman is null ? [] : !stayed.Contains(podman.Id) ? [Words.Small(Lang.Say("podman.why"))]
            : [Words.Small(Lang.Say("podman.refused", Migrate, Window.Linux(Row), podman.Account)), new CopyButton(Migrate, () => Migrate, Lang.Say("wsl.copy"))];
        UIElement[] said = notes.Any(note => note.Length > 0) ? [Words.Body(string.Join(" ", notes.Where(note => note.Length > 0)))] : [];
        Body = new Stack([Words.Section(Lang.Count("use.count", holders.Length)), .. lines.Values, wait, .. help, .. said]);
        Offer(holders);
    }

    internal static PanelLine Using(Holder[] users) => new("activity", Lang.Count("care.used", users.Select(user => user.Name).Distinct().Count(), Rows.Names(users)), Lang.Count("care.usedThen", users.Length)) { IsBoxed = true };

    /// <summary>After the disk was disconnected without the word of Linux that everything is on it. Nothing may look complete then without this line.</summary>
    protected UIElement[] Doubt(Result? result) => result?.Lost == true ? [new Notice { Outcome = Outcome.Warning, Message = Lang.Say("care.unsure", Row.Title) }] : [];

    private static string Place(Holder holder)
    {
        string since = holder.Since.LocalDateTime.ToString("HH:mm", Lang.Culture);
        if (holder.Containers.Length > 0) return Lang.Count("podman.runs", holder.Containers.Length, Rows.Names(holder.Containers), since, holder.Account);
        if (holder.Kind == HolderKind.Podman) return Lang.Say("podman.idle", since, holder.Account);
        return Lang.Say(holder switch
        {
            { Kind: HolderKind.Windows } => "use.windows", { Kind: HolderKind.Copy } => "use.copy", { Place: "" } => "use.open",
            { Kind: HolderKind.Container } => "use.inside", { Kind: HolderKind.Terminal } => "use.terminal", _ => "use.works"
        }, holder.Place, since);
    }

    /// <summary>What Podman offers to end its helper. It is no word of a language.</summary>
    private const string Migrate = "podman system migrate";

    /// <summary>A Windows program is closed in Windows, and the helper of Podman by Podman.</summary>
    private static Holder[] Askable(Holder[] holders) => [.. holders.Where(holder => holder.CanEnd)];
    private Holder[] Stayed(Holder[] holders) => [.. Askable(holders).Where(holder => stayed.Contains(holder.Id))];

    private RowState? End(Holder holder) => stayed.Contains(holder.Id) ? new RowState { State = Tone.Caution, Label = Lang.Say("use.stayed") }
        : asked.Contains(holder.Id) ? new RowState { IsRunning = true, Label = Lang.Say("use.asked") } : null;

    private void Offer(Holder[] holders)
    {
        var keep = new Command(Keep, Window.ClosePanel);
        Holder[] left = Stayed(holders), some = Askable(holders);
        if (left.Length > 0) SetCommands(keep, new Command(Lang.Say("use.force", Rows.Names(left)), () => Force(holders, left)) { IsDanger = true });
        // Podman stops its containers itself, so nobody has to end them before.
        else if (some.All(holder => holder.Kind == HolderKind.Container) && holders.FirstOrDefault(holder => holder.Kind == HolderKind.Podman && !stayed.Contains(holder.Id)) is { } podman)
            SetButtons(new Command(Lang.Say("podman.stop"), () => Stop(holders, podman)).Button(), keep.Button());
        else if (some.Length > 0)
            // Waiting costs nothing, but a program that is asked to end can lose work. So neither button looks like the usual way.
            SetButtons(new Command(some.Length switch { 1 => Lang.Say("use.end", some[0].Name), 2 => Lang.Say("use.endBoth"), _ => Lang.Say("use.endAll", some.Length) }, () => Ask(holders, some, false)).Button(), keep.Button());
        else SetButtons(keep.Button());
    }

    private async Task Ask(Holder[] all, Holder[] programs, bool byForce)
    {
        (asked, stayed) = ([.. programs.Select(holder => holder.Id)], []);
        foreach (var holder in programs) lines[holder.Id].End = End(holder);
        var left = await Work.EndHolders(Row.Path, programs, byForce, gone.Token);
        stayed = [.. left.Select(holder => holder.Id)];
        if (left.Length == 0) return;
        Show([.. all.Where(holder => stayed.Contains(holder.Id))]);
        await Window.Refresh();
    }

    private async Task Stop(Holder[] all, Holder podman)
    {
        int run = podman.Containers.Length;
        string names = Rows.Names(podman.Containers), where = Window.Linux(Row);
        var question = new ConfirmPanel(Lang.Say("podman.question"), Lang.Say("podman.verb"), run > 0 ? Lang.Count("podman.message", run, names, Migrate, where, podman.Account) : Lang.Say("podman.messageIdle", Migrate, where, podman.Account), danger: run > 0);
        if (run > 0) question.Goes(Lang.Say("force.goes", names));
        if (!await Window.Ask(question.Stays(Lang.Say("force.stays", Row.Title)))) return;
        (asked, stayed) = ([podman.Id], []);
        lines[podman.Id].End = End(podman);
        if (await Work.EndPodman(Row.Path, podman, gone.Token) is not { } now) return;
        // The yes was for the containers of that moment. If others run now, the button is there again and asks about those.
        (asked, stayed) = ([], now.Equals(podman) ? [podman.Id] : []);
        Show([.. all.Select(holder => holder.Id == now.Id ? now : holder)]);
        await Window.Refresh();
    }

    private async Task Force(Holder[] all, Holder[] left)
    {
        string names = Rows.Names(left);
        if (await Window.Ask(new ConfirmPanel(Lang.Say("force.question", names), Lang.Say("force.verb", names), Lang.Say("force.message")).Goes(Lang.Say("force.goes", names)).Stays(Lang.Say("force.stays", Row.Title))))
            await Ask(all, left, true);
    }

    /// <summary>Turns the progress of the engine into the steps that the person reads. A step is ticked when the next one begins, so a tick is never a promise.</summary>
    protected Task<Result> Follow(Job job, JobStep[] steps, IReadOnlyDictionary<string, int> which, Func<Action<Progress>, Task<Result>> work) => Follow(this, Window, job, steps, which, work);

    /// <summary>
    /// From here on Linux or Windows has to finish, so the button to stop goes. Whoever pressed it a moment before is heard by the engine, which asks for it once more right after this message.
    /// Nothing is thrown here: after a stop the engine still puts the disk back, and that must not end halfway.
    /// </summary>
    internal static void HasToFinish(Job job, string why, CancellationToken stop)
    {
        if (stop.IsCancellationRequested || job.StopWords.Length == 0) return;
        try { job.MustFinish(why); }
        catch (OperationCanceledException) { }
    }

    internal static async Task<Result> Follow(SidePanel panel, MainWindow window, Job job, JobStep[] steps, IReadOnlyDictionary<string, int> which, Func<Action<Progress>, Task<Result>> work)
    {
        int at = 0;
        steps[0].Begin();
        AskingWork.WhenItGoesOn(() => steps[at].Begin());
        var result = await work(progress =>
        {
            if (which.TryGetValue(progress.Step, out int next) && next > at)
            {
                while (at < next) steps[at++].End();
                steps[at].Begin();
                panel.Dispatcher.InvokeAsync(window.Refresh);
            }
            if (progress.Total > 0) job.Report(progress.Done, progress.Total, progress.Step is "give" or "ungive" ? "files" : "bytes");
        });
        // What is left halfway waits in the row. Another try would only meet it, so its ways out are offered instead.
        if (!result.Ok && result.Unfinished is not null) job.CanRetry = false;
        if (result.End == WslDisks.End.Stopped) throw new OperationCanceledException();
        if (!result.Ok) throw Problem.In(job, result);
        // A disk with errors stays out of Linux, so what would come after the check does not happen.
        int last = result.Health is { IsDamaged: true } ? at + 1 : steps.Length;
        while (at < last) steps[at++].End();
        return result;
    }
}

/// <summary>The engine did not do it. The words say what happened, how things are now and what to do.</summary>
internal sealed class Problem(Result result, string? words = null) : Exception(words ?? Say(result))
{
    public Result Result { get; } = result;

    /// <summary>What is missing in a Linux has more to say: which Linux, that the app can install it, and what to type instead.</summary>
    private static string Say(Result result) => Lack.Of(result) is { } lack ? Lang.Say(lack.Kit == Kit.Python ? "need.python" : "need.tools", lack.Name, lack.Typed) : Lang.Say("problem." + result.Code);

    /// <summary>The exact words of Windows or Linux go into the log of the job, for whoever helps.</summary>
    public static Problem In(Job job, Result result)
    {
        if (result.Detail.Length > 0) job.Write(result.Detail);
        return new(result);
    }
}
