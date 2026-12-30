using System.Windows;
using Jsy.Desktop;

namespace WslDisks.App;

/// <summary>A backup first, compared with the disk, and only then the disk goes out of the list. When the backup is not good, the disk stays where it is.</summary>
internal sealed class LeavePanel : CarePanel
{
    private readonly PathField place = new(Lang.Say("backup.folder"), PathMode.Folder, "backups") { IsWritten = true, MayBeNew = true };
    private readonly FormChoice kind = new();
    private readonly Form form;
    private readonly Command go;
    private BackupRecord? made;

    public LeavePanel(MainWindow window, Row row) : base(window, row)
    {
        (Title, Detail, HelpSubject) = (Lang.Say("leaving.title", row.Title), row.Path, "backups");
        (place.Value, place.Needs) = (window.Work.BackupsOf(row.Path), window.View(row.Path)?.File.Length ?? 0);
        form = new Form([.. Users, Words.Body(Lang.Say("leaving.is", row.Title) + " " + Lang.Say("leaving.stays", row.Path)), place, kind.Parts]);
        go = form.Submit(Lang.Say("leaving.now"), Leave);
        Body = form;
        SetCommands(go);
    }

    private async Task Leave()
    {
        var to = new BackupTo(place.Value, kind.IsPortable);
        await Do(Title, () => Lang.Say("leaving.done", Row.Title), Lang.Say("backup.stop"),
            [("check", Lang.Say("backup.free", Row.Title)), ("copy", Lang.Say("backup.copy")), ("compare", Lang.Say("backup.compare")), ("list", Lang.Say("leaving.list", Row.Title))],
            async (tell, stop) =>
            {
                var result = await Work.BackUp(Row.Path, to, leaves: true, tell, stop);
                made = result.Backup;
                return result;
            }, new Command(Lang.Say("leaving.back"), () => Window.AddFiles([Row.Path])));
        if (Failure is not { Result.Unfinished: null } problem) return;
        Body = form;
        SetCommands(go);
        if (problem.Result.Code is Codes.NoRoom or Codes.NotLocal or Codes.Protected or Codes.DriveMissing) place.Error = problem.Message;
        else form.Error = Lang.Say("leaving.not", Row.Title) + " " + problem.Message;
    }

    protected override Command? Way(string code) => new(Lang.Say("backup.elsewhere"), () => { Body = form; SetCommands(go); });

    protected override IEnumerable<UIElement> Found(Result result)
    {
        if (made is { } file) yield return new PanelLine("backupVerified", Lang.Say("leaving.backup"), Lang.Say("find.where", file.Output, Lang.Size(file.Bytes ?? 0)), new Command(Lang.Say("menu.file"), () => Work.ShowFile(file.Output)).Button()) { IsBoxed = true };
        yield return new PanelLine("disk", Lang.Say("leaving.file"), Row.Path, new Command(Lang.Say("menu.file"), () => Work.ShowFile(Row.Path)).Button()) { IsBoxed = true };
        yield return Words.Small(Lang.Say("leaving.fileIs"));
    }
}
