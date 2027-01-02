using System.Windows;
using System.Windows.Controls;
using Jsy.Desktop;

namespace WslDisks.App;

/// <summary>What WSL may take of this PC. It is one file for every Linux, and other programs change it too, so only what the person changed is written.</summary>
internal sealed class LimitsPanel : SidePanel
{
    private readonly MainWindow window;

    public LimitsPanel(MainWindow window, params UIElement[] said)
    {
        this.window = window;
        (Title, Detail, HelpSubject) = (Lang.Say("limits.title"), Lang.Say("limits.is"), "limits");
        var byHand = new Command(Lang.Say("limits.open"), window.Work.OpenSettings).Button(Look.Link);
        if (window.Work.Limits is not { } seen)
        {
            Body = new Stack([.. said, new Notice { Outcome = Outcome.Warning, Message = Lang.Say("limits.unread", window.Work.SettingsFile), Action = byHand }]);
            return;
        }
        var (most, count) = window.Work.Pc;
        TextBox memory = new() { Text = Shown(seen.Memory) }, processors = new() { Text = seen.Processors ?? "" }, swap = new() { Text = Shown(seen.Swap) };
        Field memoryField = new(Lang.Say("limits.memory"), memory, Lang.Say("limits.memoryIs", most, Math.Max(1, most / 2))),
            processorsField = new(Lang.Say("limits.processors"), processors, Lang.Say("limits.processorsIs", count)),
            swapField = new(Lang.Say("limits.swap"), swap, Lang.Say("limits.swapIs"));
        string network = seen.Network?.ToLowerInvariant() ?? "";
        var ways = new List<(RadioButton Pick, string Value)>
        {
            (Choice.Pick("network", Lang.Say("limits.usual"), Lang.Say("limits.usualIs")), ""),
            (Choice.Pick("network", Lang.Say("limits.mirrored"), Lang.Say("limits.mirroredIs")), "mirrored"),
            (Choice.Pick("network", Lang.Say("limits.none"), Lang.Say("limits.noneIs")), "none")
        };
        // Somebody wrote another word into the file. It stays as long as nobody chooses something else.
        if (network == "nat") network = "";
        else if (ways.All(way => way.Value != network)) ways.Add((Choice.Pick("network", seen.Network!, Lang.Say("limits.other")), network));
        foreach (var (pick, value) in ways) pick.IsChecked = value == network;
        var form = new Form(memoryField, processorsField, swapField, Choice.Group(Lang.Say("limits.network"), [.. ways.Select(way => (UIElement)way.Pick)]));
        form.Check(memoryField, () => Wrong(memory.Text, Shown(seen.Memory), 1, most, Lang.Say("limits.memoryWrong", most)));
        form.Check(processorsField, () => Wrong(processors.Text, seen.Processors ?? "", 1, count, Lang.Say("limits.processorsWrong", count)));
        form.Check(swapField, () => Wrong(swap.Text, Shown(seen.Swap), 0, 9999, Lang.Say("limits.swapWrong")));
        Body = new Stack([.. said, form, Words.Small(Lang.Say("limits.kept", window.Work.SettingsFile)), byHand]);
        SetCommands(form.Submit(Lang.Say("how.save"), async () =>
        {
            string chosen = ways.First(way => way.Pick.IsChecked == true).Value;
            var wanted = new Limits(Size(memory.Text, seen.Memory), processors.Text.Trim() is { Length: > 0 } some ? some : null, Size(swap.Text, seen.Swap), chosen == network ? seen.Network : chosen.Length > 0 ? chosen : null);
            var result = await window.Work.SetLimits(seen, wanted);
            window.Open(new LimitsPanel(window, result.Ok
                ? new Notice { Outcome = Outcome.Verified, Title = Lang.Say("limits.saved"), Message = Lang.Say("after.awakeFrom"), Action = new Command(Lang.Say("restart.wsl"), () => window.RestartWsl()).Button() }
                : new Notice { Outcome = Outcome.Warning, Message = new Problem(result).Message, Details = result.Detail }));
        }));
    }

    /// <summary>In GB where the file says whole GB, and otherwise as it stands there.</summary>
    private static string Shown(string? size) => Limits.Whole(size)?.ToString() ?? size ?? "";

    private static string? Size(string typed, string? before) => typed.Trim() == Shown(before) ? before : typed.Trim() switch { "" => null, "0" => "0", var size => $"{int.Parse(size)}GB" };

    private static string? Wrong(string typed, string before, int least, int most, string words) =>
        typed.Trim() is "" || typed.Trim() == before || int.TryParse(typed.Trim(), System.Globalization.NumberStyles.None, null, out int count) && count >= least && count <= most ? null : words;
}
