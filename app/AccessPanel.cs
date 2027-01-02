using System.Windows;
using Jsy.Desktop;

namespace WslDisks.App;

/// <summary>Files on a disk that belong to another account: gives the own account the right to use them, or takes it back. The disk stays connected, and nobody has to leave it.</summary>
internal sealed class AccessPanel : CarePanel
{
    private readonly bool gives;
    private readonly string linux;

    public AccessPanel(MainWindow window, Row row, bool gives) : base(window, row)
    {
        (this.gives, linux) = (gives, Rows.Linux(window.View(row.Path)!)!);
        Title = Lang.Say(gives ? "give.title" : "give.backTitle", row.Title);
        HelpSubject = "access";
        Body = gives
            ? new Stack(Words.Body(Lang.Say("give.is", linux)), new Fact(Lang.Say("give.stays"), Lang.Say("give.staysIs")), new Fact(Lang.Say("give.new"), Lang.Say("give.newIs")), new Fact(Lang.Say("give.undo"), Lang.Say("give.undoIs")))
            : new Stack(Words.Body(Lang.Say("give.backIs", linux)), Words.Small(Lang.Say("give.backKeeps")));
        SetCommands(new Command(Lang.Say(gives ? "give.now" : "give.backNow"), Begin));
    }

    protected override bool NeedsDisk => false;
    protected override string Stopped => Lang.Say(gives ? "give.stopped" : "give.backStopped", Row.Title);
    /// <summary>A disk that Linux itself opened only for reading cannot take a right. A check finds out why.</summary>
    protected override Command? Way(string code) => code == "readonly" ? new Command(Lang.Say("menu.check"), () => Window.Check(Row)) : null;

    protected override IEnumerable<UIElement> Found(Result result)
    {
        if (result.Shared is { Left: > 0 and var left }) yield return new Fact(Lang.Count("give.left", left), Lang.Say("give.leftIs"));
    }

    private Task Begin() => Do(Title, () => Lang.Say(gives ? "give.done" : "give.backDone", linux, Row.Title), Lang.Say("give.stop"), [(gives ? "give" : "ungive", Lang.Say(gives ? "give.step" : "give.backStep"))],
        (tell, stop) => Work.Share(Row.Path, gives, tell, stop), gives ? new Command(Lang.Say("facts.open"), () => Window.Work.ShowFolder(linux, Window.Folder(Row)), "openFolder") : null, gives ? null : new Command(Lang.Say("give.again"), () => Window.Open(new AccessPanel(Window, Row, true))));
}
