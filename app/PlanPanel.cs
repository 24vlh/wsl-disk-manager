using System.Windows.Controls;
using Jsy.Desktop;

namespace WslDisks.App;

/// <summary>Backups of one disk that are made by themselves: how often, where and how many stay.</summary>
internal sealed class PlanPanel : SidePanel
{
    private readonly MainWindow window;
    private readonly Row row;
    private readonly PathField place;
    private readonly RadioButton daily = Choice.Pick("plan", Lang.Say("plan.daily"), ""), weekly = Choice.Pick("plan", Lang.Say("plan.weekly"), ""), monthly = Choice.Pick("plan", Lang.Say("plan.monthly"), "");
    private readonly NumberField keep = new(Lang.Say("plan.keep"), 1, 99, Lang.Say("plan.backups"), Lang.Say("plan.keepIs"));
    private readonly Form form;

    public PlanPanel(MainWindow window, Row row)
    {
        (this.window, this.row) = (window, row);
        var plan = window.View(row.Path)?.Plan;
        (Title, Detail, HelpSubject) = (Lang.Say("plan.title"), row.Title, "backups");
        place = new(Lang.Say("backup.folder"), PathMode.Folder, "backups") { IsWritten = true, MayBeNew = true, Needs = window.View(row.Path)?.File.Allocated ?? 0, Value = plan?.Folder ?? window.Work.BackupsOf(row.Path) };
        (plan?.Days switch { 1 => daily, 30 => monthly, _ => weekly }).IsChecked = true;
        keep.Value = plan?.Keep ?? 3;
        form = new(Choice.Group(Lang.Say("plan.often"), daily, weekly, monthly), place, keep,
            new Fact(Lang.Say("plan.when"), Lang.Say("plan.whenIs")), new Fact(Lang.Say("plan.busy"), Lang.Say("plan.busyIs", row.Title)));
        Body = form;
        SetCommands([.. new[] { plan is null ? null : new Command(Lang.Say("plan.end"), () => Save(null)), form.Submit(Lang.Say(plan is null ? "plan.begin" : "plan.save"), () => Save(place.Value)) }.OfType<Command>()]);
    }

    private async Task Save(string? folder)
    {
        var result = await window.Work.SetPlan(row.Path, folder, daily.IsChecked == true ? 1 : monthly.IsChecked == true ? 30 : 7, (int)(keep.Value ?? 3));
        await window.Refresh();
        if (!result.Ok) form.Error = new Problem(result).Message;
        else await window.Backups(row);
    }

    /// <summary>One line for a panel: how often, or what keeps the next one away.</summary>
    internal static (string Title, string Words, bool IsWrong) Said(BackupPlan? plan)
    {
        if (plan is null) return (Lang.Say("plan.title"), Lang.Say("plan.off"), false);
        string often = Lang.Say(plan.Days switch { 1 => "plan.daily", 30 => "plan.monthly", _ => "plan.weekly" });
        if (plan.Code.Length > 0) return (Lang.Say("plan.failed", Lang.When(plan.WaitsSince?.LocalDateTime ?? DateTime.Now)), Say(plan), true);
        if (plan.WaitsSince is { } since) return (Lang.Say("plan.waits", Lang.When(since.LocalDateTime)), Lang.Say("plan.waitsIs"), plan.IsLate(Clock.Now));
        return (Lang.Say("plan.on", often), plan.Last is { } last ? Lang.Count("plan.last", plan.Keep, Lang.When(last.LocalDateTime)) : Lang.Say("plan.soon"), false);
    }

    private static string Say(BackupPlan plan) => new Problem(new Result(End.Refused, plan.Code, Facts: new Dictionary<string, string> { ["path"] = plan.Folder, ["folder"] = plan.Folder })).Message;
}
