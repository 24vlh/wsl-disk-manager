using System.Windows;
using System.Windows.Controls;
using Jsy.Desktop;

namespace WslDisks.App;

/// <summary>Every Linux with the disks that it has now, also those that something else connected. Looking starts no Linux and changes nothing.</summary>
internal sealed class LinuxPanel : SidePanel
{
    private readonly MainWindow window;

    public LinuxPanel(MainWindow window)
    {
        this.window = window;
        (Title, HelpSubject) = (Lang.Say("inside.title"), "connect");
        SetCommands(new Command(Lang.Say("find.again"), Again));
        Draw();
    }

    private async Task Again()
    {
        await window.Refresh();
        Draw();
    }

    /// <summary>What this Linux said in place of its disks.</summary>
    private static Result? Refused(DistributionView view) => view.Code.Length > 0 ? new(WslDisks.End.Refused, view.Code, Facts: view.Facts) : null;

    internal void Draw(params UIElement[] said)
    {
        var all = window.Seen!.Overview;
        Body = new Stack([.. said, .. all.Distributions.SelectMany(view => Of(view, all)), Words.Small(Lang.Say("inside.only"))]);
    }

    private IEnumerable<UIElement> Of(DistributionView view, Overview all)
    {
        var linux = view.Distribution;
        bool isRunning = linux.Running == true;
        yield return Words.Section(Lang.Say(linux.Version != 2 ? "inside.old" : isRunning ? "inside.runs" : "inside.sleeps", linux.Name));
        if (linux.Version != 2)
        {
            yield return Words.Small(Lang.Say("inside.oldIs"));
            yield break;
        }
        if (!isRunning)
        {
            var own = all.Disks.Where(disk => disk.Home.Distribution == linux.Id && !Rows.IsShown(disk)).ToArray();
            foreach (var disk in own) yield return new PanelLine("disk", Rows.Title(disk.Disk), Lang.Say(disk.Returns == true ? "inside.back" : "inside.waits", disk.Home.Folder ?? "", linux.Name)) { IsBoxed = true };
            yield return new PanelLine("terminal", linux.Name, Lang.Say(own.Length > 0 ? "inside.asleep" : "inside.empty"), new Command(Lang.Say("inside.start"), () => Start(linux)).Button()) { IsBoxed = true };
            yield break;
        }
        if (!view.Answered && Refused(view) is { } refused && InstallPanel.Command(window, refused, Again) is { } install)
        {
            yield return new Notice { Outcome = Outcome.Warning, Message = new Problem(refused).Message, Action = install.Button() };
            yield break;
        }
        if (!view.Answered)
        {
            yield return new PanelLine("warning", Lang.Say("inside.silent", linux.Name), Lang.Say("inside.silentIs")) { IsBoxed = true, State = Tone.Caution };
            yield break;
        }
        foreach (var disk in all.Disks.Where(disk => disk.Linux is { IsConnected: true } && disk.Distribution?.Id == linux.Id))
            yield return disk.IsForeign
                ? new PanelLine("disk", Rows.Title(disk.Disk), Lang.Say("inside.foreign", disk.Linux!.Folder ?? ""), new Command(Lang.Say("inside.keep"), () => Keep(linux, disk.Linux!, disk.Disk.Path)).Button()) { IsBoxed = true }
                : new PanelLine("disk", Rows.Title(disk.Disk), Lang.Say("inside.listed", disk.Linux!.Folder ?? "")) { IsBoxed = true, State = Tone.Active };
        foreach (var (_, disk) in all.Others.Where(other => other.Distribution.Id == linux.Id && other.Disk.IsConnected))
            yield return new PanelLine("disk", Called(disk), Lang.Say("inside.foreign", disk.Folder ?? ""), new Command(Lang.Say("inside.keep"), () => Keep(linux, disk, null)).Button()) { IsBoxed = true };
        yield return new PanelLine("disk", Lang.Say("inside.own", linux.Name), Lang.Say("inside.ownIs")) { IsBoxed = true };
    }

    /// <summary>What Linux calls it, because the app has no name for it yet: the label, or the last part of its folder.</summary>
    internal static string Called(LinuxDisk disk) => disk.Label is { Length: > 0 } label ? label : disk.Folder?.Split('/')[^1] is { Length: > 0 } last ? last : disk.Name ?? "disk";

    private async Task Start(Distribution linux)
    {
        Body = new Notice { IsRunning = true, Message = Lang.Say("inside.starting", linux.Name) };
        var result = await window.Work.Start(linux.Id);
        await window.Refresh();
        if (result.Ok) Draw();
        else Draw(new Notice { Outcome = Outcome.Warning, Message = new Problem(result).Message, Details = result.Detail });
    }

    private async Task Keep(Distribution linux, LinuxDisk disk, string? path)
    {
        var panel = new KeepPanel(window, linux, disk, path) { Previous = this };
        if (window.Open(panel)) await panel.Begin();
    }
}

/// <summary>Keeps a disk that something else connected: it comes into the list and stays connected, and from now on the app brings it back.</summary>
internal sealed class KeepPanel : SidePanel
{
    private readonly MainWindow window;
    private readonly Distribution linux;
    private readonly LinuxDisk disk;
    private readonly string? known;
    private readonly CancellationTokenSource gone = new();
    private readonly string name;

    /// <param name="known">The file, when the disk is in the list already.</param>
    public KeepPanel(MainWindow window, Distribution linux, LinuxDisk disk, string? known)
    {
        (this.window, this.linux, this.disk, this.known) = (window, linux, disk, known);
        name = known is not null && window.View(known) is { } view ? Rows.Title(view.Disk) : LinuxPanel.Called(disk);
        (Title, HelpSubject) = (Lang.Say("keep.title", name), "connect");
        Closed += (_, _) => gone.Cancel();
    }

    private Fact Where => new(Lang.Say("keep.now"), Lang.Say("row.where", disk.Folder ?? "", linux.Name));

    public async Task Begin()
    {
        string? path = known;
        if (path is null)
        {
            // Linux knows the disk only by its number. The file with that number is on Windows.
            Body = new Stack(Where, new Notice { IsRunning = true, Message = Lang.Say("keep.look") });
            try { path = await window.Work.FileOf(disk, gone.Token); }
            catch (OperationCanceledException) { return; }
        }
        Show(path);
    }

    private void Show(string? path)
    {
        var file = new PathField(Lang.Say("facts.file"), PathMode.File, "disk", new FileKind(Lang.Say("find.kind"), "vhdx")) { Value = path ?? "" };
        if (path is null) file.Help = Lang.Say("keep.file");
        // A folder of WSL itself goes with it. The name of the disk is a good one for a place that stays.
        string now = disk.Folder ?? "", wanted = Rules.IsLinuxFolder(now) ? now : "/" + EngineWork.Plain(name);
        var folder = new TextBox { Text = wanted };
        var field = new Field(Lang.Say("new.folder"), folder);
        var returns = Choice.Switch(Lang.Say("new.returns"), Lang.Say("new.returnsIs"));
        // A disk that comes back already goes on doing so. Only the person ends that.
        returns.IsChecked = disk.Auto || window.Work.Preferences.Returns;
        UIElement where = path is null ? file : new Fact(Lang.Say("facts.file"), path) { CanCopy = true };
        var form = new Form(Where, where, field, returns, Words.Small(Lang.Say("keep.is")));
        bool isSame = false;
        form.CheckLater(field, async cancel =>
        {
            string at = folder.Text.Trim();
            if (isSame = at == now) return null;
            return PlaceFields.Words(await window.Work.CheckFolder(known, linux.Id, at, cancel)) is { Length: > 0 } wrong ? wrong : null;
        }, () => Lang.Say(isSame ? "how.own" : "how.free", linux.Name));
        Body = form;
        SetCommands(form.Submit(Lang.Say("keep.verb"), async () =>
        {
            var result = await window.Work.Keep(path ?? file.Value, disk, new(linux.Id, folder.Text.Trim(), returns.IsChecked == true));
            if (!result.Ok)
            {
                form.Error = new Problem(result).Message;
                return;
            }
            await window.Refresh();
            window.ShowDisk(result.Disk?.Path ?? path ?? file.Value);
        }));
    }
}
