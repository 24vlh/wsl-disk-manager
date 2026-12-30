using System.Windows;
using System.Windows.Controls;
using Jsy.Desktop;

namespace WslDisks.App;

/// <summary>
/// Linux let go of a disk, and WSL still has its file. The app goes on trying while this panel is open, also behind the one that says why.
/// The person can try now, look for the reason, or restart WSL.
/// </summary>
internal sealed class FreePanel : SidePanel
{
    private readonly MainWindow window;
    private readonly Row row;
    private readonly Release release;
    private readonly CancellationTokenSource gone = new();
    private readonly Notice said = new() { Outcome = Outcome.Warning };
    private readonly Fact file = new(Lang.Say("stuck.windows"), Lang.Say("stuck.still"));
    private readonly Command again;

    public FreePanel(MainWindow window, Row row, Result first)
    {
        (this.window, this.row, release) = (window, row, new(window.Work, row.Path, first));
        (Title, Detail, HelpSubject) = (row.Title, row.Path, "take-away");
        Status = new StateLabel(Lang.Say("row.waits"), Tone.Caution);
        again = new Command(Lang.Say("connect.again"), release.Now);
        Body = new Stack(said, new Fact(Lang.Say("column.linux"), Lang.Say("stuck.linux")), file, new Command(Lang.Say("stuck.why"), Why, "search").Button(Look.Link));
        SetCommands(new Command(Lang.Say("restart.wsl"), () => window.RestartWsl(row)), again);
        release.Changed += Draw;
        Closed += (_, _) => gone.Cancel();
        Draw();
    }

    public async Task Begin()
    {
        try { await End(await release.Run(gone.Token)); }
        catch (OperationCanceledException) { }
    }

    private void Draw()
    {
        // A stopped try leaves the panel as it is, because nobody sees it any more.
        if (gone.IsCancellationRequested) return;
        (said.Title, said.IsRunning) = (Lang.Say("stuck.title", row.Title), release.IsTrying);
        said.Message = release.IsTrying ? Lang.Say("stuck.tries") : Lang.Count("stuck.tried", release.Count, release.Since.LocalDateTime.ToString("HH:mm", Lang.Culture));
        again.Off = release.IsTrying ? Lang.Say("stuck.tries") : null;
    }

    private async Task End(Result result)
    {
        if (gone.IsCancellationRequested) return;
        await window.Refresh();
        if (window.Panel is WhyPanel why && why.Previous == this) window.ClosePanel();
        if (!result.Ok)
        {
            // Another reason, for example a program that opened the disk again. Trying by itself would only meet it once more.
            Body = new Stack(new Notice { Outcome = Outcome.Warning, Title = Lang.Say("stuck.failed", row.Title), Message = new Problem(result).Message, Details = result.Detail });
            SetCommands(new Command(Lang.Say("restart.wsl"), () => window.RestartWsl(row)), new Command(Lang.Say("connect.again"), () => window.Next(row.Path)));
            return;
        }
        Status = new StateLabel { State = Tone.Active, Label = Lang.Say("free.since", DateTime.Now.ToString("HH:mm", Lang.Culture)) };
        Body = new Stack(new Notice { Outcome = Outcome.Verified, Message = window.Freed(row) });
        SetButtons(new Command(Lang.Say("free.show"), () => window.Work.ShowFile(row.Path)).Button(), new Command(Lang.Say("free.again"), () => window.Next(row.Path)).Button());
    }

    private async Task Why()
    {
        var panel = new WhyPanel(window, row) { Previous = this };
        if (window.Open(panel)) await panel.Begin();
    }
}

/// <summary>What holds a disk that should be free. It only looks: no Linux starts for it, and nothing changes.</summary>
internal sealed class WhyPanel : SidePanel
{
    private readonly MainWindow window;
    private readonly Row row;
    private readonly CancellationTokenSource gone = new();

    public WhyPanel(MainWindow window, Row row)
    {
        (this.window, this.row) = (window, row);
        (Title, Detail, HelpSubject) = (Lang.Say("why.title", row.Title), row.Path, "take-away");
        Closed += (_, _) => gone.Cancel();
    }

    public async Task Begin()
    {
        Body = new Notice { IsRunning = true, Message = Lang.Say("why.look") };
        SetCommands();
        Held held;
        try { held = await window.Work.Why(row.Path, gone.Token); }
        catch (OperationCanceledException) { return; }
        catch (Refusal refusal)
        {
            var result = Result.Of(refusal, false);
            Body = new Notice { Outcome = Outcome.Unknown, Title = Lang.Say("why.unknown"), Message = new Problem(result).Message, Details = result.Detail };
            SetCommands(new Command(Lang.Say("why.again"), Begin));
            return;
        }
        Show(held);
    }

    private void Show(Held held)
    {
        var steps = new StepList();
        bool isWsl = held.Device is not null, isWindows = held is { Device: null, InUse: true, Elsewhere.Length: 0, Programs.Length: 0 };
        Say("programs", held.Programs.Length > 0, held.Programs.Length > 0 ? Rows.Names(held.Programs) : Lang.Say("why.none"));
        Say("linux", held.Elsewhere.Length > 0 || held.Silent.Length > 0, held.Elsewhere.Length > 0 ? string.Join("\n", held.Elsewhere.Select(there => Lang.Say("row.where", there.Folder, there.Linux)))
            : held.Silent.Length > 0 ? Lang.Say("why.silent", Rows.Names(held.Silent)) : Lang.Say("why.none"));
        string device = held.Device?[(held.Device.LastIndexOf('/') + 1)..] ?? "";
        Say("wsl", isWsl, !isWsl ? Lang.Say("why.wslNone") : held.Since is { } since ? Lang.Say("why.device", device, since.LocalDateTime.ToString("HH:mm", Lang.Culture)) : Lang.Say("why.deviceNow", device));
        // Windows only says that somebody has the file. When it is none of the others, it is a program there.
        Say("windows", isWindows, Lang.Say(isWindows ? "why.windowsHas" : held.InUse is null ? "why.windowsSilent" : "why.none"));
        string which = held.IsFree ? "free" : held.Programs.Length > 0 ? "program" : held.Elsewhere.Length > 0 ? "elsewhere" : isWindows ? "window" : held.Silent.Length > 0 && !isWsl ? "quiet" : "self";
        var notice = new Notice { Outcome = held.IsFree ? Outcome.Verified : Outcome.Information, Title = Lang.Say($"why.{which}"), Message = Lang.Say($"why.{which}Then") };
        Body = new Stack(steps, notice, new Command(Lang.Say("why.save"), () => Report(steps, notice), "save").Button(Look.Link), Words.Small(Lang.Say("why.only")));
        var again = new Command(Lang.Say("why.again"), Begin);
        if (held.IsFree || which is "program" or "window") SetCommands(again);
        else SetCommands(again, new Command(Lang.Say("restart.wsl"), () => window.RestartWsl(row)));

        void Say(string key, bool isIt, string words)
        {
            var step = steps.Add(key, Lang.Say("why." + key + "Are"));
            (step.State, step.Message) = (isIt ? StepState.Failed : StepState.Complete, words);
        }
    }

    /// <summary>The library shows what will be in the file, and the person saves it.</summary>
    private void Report(StepList steps, Notice notice)
    {
        string text = string.Join("\r\n", [Title, DateTime.Now.ToString("s"), "", .. steps.Steps.Select(step => $"{step.Title}: {step.Message.Replace("\n", ", ")}"), "", notice.Title, notice.Message]);
        var file = new SupportFile(window.App);
        file.Add("disk.txt", () => text);
        file.LeaveOut(Lang.Say("why.path"), row.Path);
        var panel = new SidePanel { Title = Lang.Say("support.title"), Body = file, IsWide = true, Previous = this };
        panel.SetCommands(file.Save);
        window.Open(panel);
    }
}
