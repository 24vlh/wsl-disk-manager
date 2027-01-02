using System.IO;
using System.Windows.Controls;
using Jsy.Desktop;

namespace WslDisks.App;

/// <summary>A shortcut on the desktop that connects these disks, and the same order for a script.</summary>
internal sealed class ShortcutPanel : SidePanel
{
    public ShortcutPanel(MainWindow window, Row[] rows, string? group = null)
    {
        (Title, Detail, HelpSubject) = (Lang.Say("shortcut.title"), group ?? string.Join(", ", rows.Select(row => row.Title)), "connect");
        string words = StartOrder.Behind([.. rows.Select(row => window.View(row.Path)!.Disk)], window.Saved, group), command = window.Work.CommandLine(words + " " + StartOrder.NoWindow);
        string called = Lang.Say("shortcut.called", group ?? (rows.Length == 1 ? rows[0].Title : Lang.Count("shortcut.disks", rows.Length)));
        var name = new TextBox { Text = string.Concat(called.Split(Path.GetInvalidFileNameChars())) };
        var field = new Field(Lang.Say("shortcut.name"), name, Lang.Say("shortcut.nameIs"));
        var script = new PanelLine("terminal", Lang.Say("shortcut.script"), Lang.Say("shortcut.scriptIs"), new CopyButton(command, () => command, Lang.Say("wsl.copy"))) { IsBoxed = true };
        Body = new Form(Words.Body(Lang.Say(group is null ? "shortcut.is" : "shortcut.isGroup")), field, script);
        SetCommands(new Command(Lang.Say("shortcut.make"), async () =>
        {
            string wanted = name.Text.Trim();
            field.Error = wanted.Length == 0 ? Lang.Say("shortcut.needsName") : wanted.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || wanted.EndsWith('.') ? Lang.Say("shortcut.badName") : "";
            if (field.Error.Length == 0)
                try
                {
                    if (await window.Work.MakeShortcut(wanted, words))
                    {
                        window.ClosePanel();
                        window.Tell(Outcome.Verified, Lang.Say("shortcut.made", wanted));
                        return;
                    }
                    field.Error = Lang.Say("shortcut.taken");
                }
                catch (Exception error) when (error is IOException or UnauthorizedAccessException or System.Runtime.InteropServices.COMException) { field.Error = Lang.Say("shortcut.refused"); }
            name.Focus();
        }));
    }
}
