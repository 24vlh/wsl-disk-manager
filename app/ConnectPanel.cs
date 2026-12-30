using System.Windows;
using System.Windows.Controls;
using Jsy.Desktop;

namespace WslDisks.App;

/// <summary>Opens only when a disk could not be connected for a reason that another folder does not solve. It says why and has the one step that helps.</summary>
internal sealed class ConnectPanel : SidePanel
{
    private readonly MainWindow window;
    private readonly Row row;

    public ConnectPanel(MainWindow window, Row row, LinuxPlace? place, Problem problem)
    {
        (this.window, this.row) = (window, row);
        (Title, Detail, HelpSubject) = (row.Title, row.Path, "connect");
        Status = new StateLabel(Lang.Say("row.off"), Tone.Inactive);
        if (problem.Result.Code == Codes.Access)
        {
            Permission(place);
            return;
        }
        Body = new Stack(new Notice { Outcome = Outcome.Warning, Title = Lang.Say("connect.failed"), Message = problem.Message, Details = problem.Result.Detail },
            new Command(Lang.Say("menu.how"), () => window.How([row.Path]), "adjustments").Button(Look.Link));
        // A restart helps a Linux that does not answer, a WSL that still counts the file as connected, and a disk that Linux still shows from before.
        bool isSilent = problem.Result.Code is Codes.Start or Codes.Timeout or Codes.Attach or Codes.Held or Codes.CutOff or "timeout";
        Task Again() => window.Connect(row, place);
        // After "Not now" the button says what the next try needs.
        var again = InstallPanel.Command(window, problem.Result, Again) ?? new Command(Lang.Say("connect.again"), Again);
        if (isSilent) SetCommands(new Command(Lang.Say("restart.wsl"), () => window.RestartWsl(row)), again);
        else SetCommands(again);
    }

    private void Permission(LinuxPlace? place)
    {
        var step = AdministratorStep.Ask(Lang.Say("connect.allow"), async () =>
        {
            var result = await window.Work.Allow(row.Path);
            return result.Ok || (result.Code == Codes.Refused ? false : throw new Problem(result));
        });
        step.DoneWords = Lang.Say("connect.allowed");
        step.DeclinedWords = Lang.Say("connect.declined");
        step.StateChanged += () => { if (step.State == AdministratorState.Done) _ = window.Connect(row, place); };
        Body = new Stack(new Notice { Outcome = Outcome.Warning, Title = Lang.Say("connect.right"), Message = Lang.Say("connect.rightWhy") }, step);
    }
}
