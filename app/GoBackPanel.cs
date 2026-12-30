using System.Windows;
using Jsy.Desktop;

namespace WslDisks.App;

/// <summary>What was replaced gets its place back: the old disk after a move, or the disk of before after a backup was put back. The newer one stays complete beside it, so nothing is lost either way.</summary>
internal sealed class GoBackPanel : CarePanel
{
    private readonly Work open;

    public GoBackPanel(MainWindow window, Row row, Work open) : base(window, row)
    {
        this.open = open;
        // A disk that moved into another one is still in the list. Otherwise only its file waits.
        string old = open.Kind is Kind.Move or Kind.MoveAll ? open.Path : open.Kept;
        (Title, Detail, HelpSubject) = (Lang.Say("goback.title", row.Title), old, "move");
        var since = new Notice();
        var stack = new Stack([.. Users, new PanelLine("rollback", Lang.Say("goback.gets"), old) { IsBoxed = true, State = Tone.Active }, new PanelLine("disk", Lang.Say("goback.stays"), Lang.Say("goback.staysIs")) { IsBoxed = true }, since]);
        Body = stack;
        SetCommands(new Command(Lang.Say("goback.now"), Back));
        _ = Again();

        async Task Again()
        {
            (since.IsRunning, since.Message, since.Action) = (true, Lang.Say("goback.looks"), null);
            var result = await Work.Since(open.Id, Gone);
            since.IsRunning = false;
            if (result.Changes is not { } changes)
            {
                (since.Outcome, since.Message, since.Details) = (Outcome.Warning, Lang.Say("goback.unknown"), new Problem(result).Message);
                if (InstallPanel.Command(Window, result, Again) is { } install) (since.Message, since.Details, since.Action) = ($"{since.Message} {since.Details}", "", install.Button());
                return;
            }
            bool isSame = changes.Files + changes.Folders == 0;
            (since.Outcome, since.Message) = (isSame ? Outcome.Verified : Outcome.Warning, isSame ? Lang.Say("goback.same") : Lang.Count("goback.changed", changes.Files));
            if (changes.Names.Length > 0) stack.Children.Add(Parts.Names("revision", Lang.Count("since.files", changes.Files), Lang.Say("goback.namesIs"), changes.Names, changes.Files));
        }
    }

    private Task Back() => Do(Title, () => Lang.Say("goback.done", Row.Title), "", [("check", Lang.Say("goback.free")), ("connect", Lang.Say("goback.puts"))], (tell, stop) => Work.GoBack(open.Id, tell, stop));

    protected override IEnumerable<UIElement> Found(Result result) => [Words.Body(Lang.Say("goback.next"))];
}
