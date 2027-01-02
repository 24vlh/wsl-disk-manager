using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using Jsy.Desktop;
using Jsy.Desktop.Testing;
using WslDisks;
using WslDisks.App;
using WslDisks.App.Tests;
using static Jsy.Desktop.Testing.Checks;
using static WslDisks.App.Tests.Sample;

/// <summary>The files on a disk, backups and sets, checks and repairs, a new WSL: each flow as a person walks it, with what can go wrong on the way.</summary>
internal static partial class Tests
{
    private static string Archive => On("E", @"Disks\archive.vhdx");
    private static string Letters => On("E", @"Backups\letters-20261130-190000.zip");
    private static readonly Changes Four = new(4, 1, ["shop/src/cart.ts", "shop/package.json", "notes.txt", "invoices/2026-12.pdf"]);

    private static (string Name, Func<Sample> Pc, Action<Screen> Way)[] FileScreens =>
    [
        // The panel of a disk
        ("disk-rename", () => new Sample().WithBackups(), screen => Chosen(screen, 0).Push("Another name").Wait(200)),
        ("disk-details", () => new Sample().WithBackups(), screen => Chosen(screen, 0).Push("Details").End().Wait(200)),
        ("disk-part", () => new Sample().WithRest(), screen => Chosen(screen, 1).End().Wait(200)),
        ("disk-part-remove", () => new Sample().WithRest(), screen => Chosen(screen, 1).Push("Remove it…").Wait(300)),
        ("clone", () => new Sample().WithoutPrograms(), screen => Chosen(screen, 0).Push("Details").Wait(200).Push("Make an independent copy…").Wait(400)),
        ("clone-done", () => new Sample().WithoutPrograms(), screen => Chosen(screen, 0).Push("Details").Wait(200).Push("Make an independent copy…").Wait(400).Push("Connect it afterwards").Push("Make the disk").Wait(700)),

        // Files from one disk to another
        ("copy-to", () => new Sample().WithoutPrograms(), screen => CopyTo(screen)),
        ("copy-chosen", () => new Sample().WithoutPrograms(), screen => Some(CopyTo(screen))),
        ("copy-choose", () => new Sample().WithoutPrograms(), screen => Mark(CopyTo(screen).Push("Chosen files and folders").Push("Choose…").Wait(500), "invoices", "notes.txt")),
        ("copy-linux", () => new Sample().WithoutPrograms().WithoutChoice(), screen => CopyTo(screen)),
        ("copying", () => new Sample { HoldAt = .6, Pace = TimeSpan.FromMilliseconds(20) }.WithoutPrograms(), screen => Passed(CopyTo(screen).Push("Copy 214,806 files").Wait(1200))),
        ("copy-done", () => new Sample().WithoutPrograms(), screen => CopyTo(screen).Push("Copy 214,806 files").Wait(900)),
        ("copy-names", () => new Sample { Taken = Two }.WithoutPrograms(), screen => Asked(screen)),
        ("copy-names-each", () => new Sample { Taken = Two }.WithoutPrograms(), screen => Asked(screen).Push("Decide for single names").Wait(200).End()),
        ("copy-both", () => new Sample { Taken = Two }.WithoutPrograms(), screen => Asked(screen).Push("Copy them").Wait(900)),
        ("copy-loss", () => new Sample { HasLoss = true }.WithBackups().WithoutPrograms(), screen => CopyTo(screen).Push("Copy 214,806 files").Wait(900)),
        ("copy-stopped", () => new Sample { HoldAt = .4, Pace = TimeSpan.FromMilliseconds(10) }.WithoutPrograms(), screen => CopyTo(screen).Push("Copy 214,806 files").Wait(700).Push("Stop copying").Wait(600)),
        ("copy-left-list", () => new Sample().CopyLeft(), _ => { }),
        ("copy-left", () => new Sample().CopyLeft(), screen => Row(screen, 2, "Go on…").Wait(400)),

        // Look inside, and take files out
        ("inside-disk", () => new(), screen => screen.Menu(0).Pick("Look inside…").Wait(500)),
        ("inside-folder", () => new Sample { IsBehind = true }, screen => Enter(screen.Menu(0).Pick("Look inside…").Wait(500), "shop")),
        ("inside-chosen", () => new(), screen => Mark(screen.Menu(0).Pick("Look inside…").Wait(500), "invoices", "notes.txt")),
        ("inside-no-python", () => new Sample { Hides = Codes.Python, Manager = "" }, screen => screen.Menu(0).Pick("Look inside…").Wait(500)),
        ("inside-backup", () => new Sample().WithBackups(), screen => Backup(screen).Push("Look inside…").Wait(500)),
        ("take", () => new Sample().WithBackups().WithoutPrograms(), screen => Take(screen)),
        ("take-windows", () => new Sample().WithBackups().WithoutPrograms(), screen => Take(screen).Push("To a folder on Windows").Wait(200)),
        ("take-done", () => new Sample().WithBackups().WithoutPrograms(), screen => Take(screen).Push("Take them out").Wait(900)),
        ("take-loss", () => new Sample { HasLoss = true }.WithBackups().WithoutPrograms(), screen => Take(screen).Push("To a folder on Windows").Type(Speech.Now("Folder on Windows"), On("D", "Rescued")).Push("Take them out").Wait(900)),

        // A copy to look at, then the change, and the way back
        ("move-new", () => new Sample().WithoutPrograms(), screen => ToNew(screen)),
        ("move-when", () => new Sample().WithoutPrograms(), screen => ToNew(screen).End()),
        ("move-copying", () => new Sample { HoldAt = .6, Pace = TimeSpan.FromMilliseconds(20) }, screen => Passed(ToNew(screen).Push("Move everything").Wait(1500))),
        ("move-ready", () => new Sample().WithoutPrograms(), screen => ToNew(screen).Push("Move everything").Wait(1200)),
        ("move-ready-changed", () => new Sample { Written = Four }.Copied(), screen => Row(screen, 0, "Go on…").Wait(500)),
        ("move-ready-delete", () => new Sample().Copied(), screen => Row(screen, 0, "Go on…").Wait(500).Push("Delete the copy…").Wait(300)),
        ("move-switched", () => new Sample().Copied(), screen => Row(screen, 0, "Go on…").Wait(500).Push("Switch to it").Wait(900)),
        ("go-back", () => new Sample().Copied(), screen => Row(screen, 0, "Go on…").Wait(500).Push("Switch to it").Wait(900).Push("Go back to the old one…").Wait(500)),
        ("go-back-changed", () => new Sample { Written = Four }.Copied(), screen => Row(screen, 0, "Go on…").Wait(500).Push("Switch to it").Wait(900).Push("Go back to the old one…").Wait(500)),
        ("go-back-done", () => new Sample().Copied(), screen => Row(screen, 0, "Go on…").Wait(500).Push("Switch to it").Wait(900).Push("Go back to the old one…").Wait(500).Push("Go back to it").Wait(900)),

        // Backups
        ("backup-one", () => new Sample().WithBackups(), screen => Backup(screen)),
        ("backup-form", () => new Sample().WithBackups().WithoutPrograms(), screen => screen.Menu(0).Pick("Backups…").Wait(300).Push("Another folder…").Wait(300)),
        ("backup-compare", () => new Sample().WithBackups().WithoutPrograms(), screen => Backup(screen).Push("Compare it with projects…").Wait(300)),
        ("backup-same", () => new Sample().WithBackups().WithoutPrograms(), screen => Backup(screen).Push("Compare it with projects…").Wait(300).Push("Compare").Wait(900)),
        ("backup-different", () => new Sample { Differs = Other }.WithBackups().WithoutPrograms(), screen => Backup(screen).Push("Compare it with projects…").Wait(300).Push("Compare").Wait(900)),
        ("backup-second", () => new Sample().WithBackups(), screen => Backup(screen).Push("Make a second disk from it…").Wait(400)),
        ("backups-all", () => new Sample().WithSet(true).WithLeft(), screen => More(screen, "All backups…")),
        ("backups-all-none", () => new(), screen => More(screen, "All backups…")),
        ("backup-left", () => new Sample().WithBackups().WithLeft(), screen => More(screen, "All backups…").End().Press(At(11, 30, 19, 0)).Wait(300)),
        ("leave", () => new Sample().WithBackups().WithoutPrograms(), screen => screen.Menu(0).Pick("Back up and remove…").Wait(300)),
        ("leave-done", () => new Sample().WithBackups().WithoutPrograms(), screen => screen.Menu(0).Pick("Back up and remove…").Wait(300).Push("Back up and remove").Wait(900)),

        // Several disks at one moment
        ("set", () => new Sample().WithBackups(), screen => More(screen, "Back up several disks…")),
        ("set-in-use", () => new Sample().WithBackups(), screen => More(screen, "Back up several disks…").Push("Back up 3 disks").Wait(500)),
        ("set-running", () => new Sample { HoldAt = .6, Pace = TimeSpan.FromMilliseconds(20) }.WithBackups().WithoutPrograms(), screen => More(screen, "Back up several disks…").Push("Back up 3 disks").Wait(1500)),
        ("set-done", () => new Sample().WithBackups().WithoutPrograms(), screen => More(screen, "Back up several disks…").Push("Back up 3 disks").Wait(1200)),
        ("set-partly", () => new Sample { Fails = ("copy", Codes.NoRoom) }.WithBackups().WithoutPrograms(), screen => More(screen, "Back up several disks…").Push("Back up 3 disks").Wait(1200)),
        ("set-whole", () => new Sample().WithSet(true).WithoutPrograms(), screen => More(screen, "All backups…").Press("Before the update").Wait(400)),
        ("set-missing", () => new Sample().WithSet(false).WithoutPrograms(), screen => More(screen, "All backups…").Press("Before the update").Wait(400)),
        ("set-put", () => new Sample().WithSet(true).WithoutPrograms(), screen => More(screen, "All backups…").Press("Before the update").Wait(400).Push("Put the set back").Wait(400)),
        ("set-put-done", () => new Sample().WithSet(true).WithoutPrograms(), screen => More(screen, "All backups…").Press("Before the update").Wait(400).Push("Put the set back").Wait(400).Push("Put 2 disks back").Wait(1200)),

        // Checks and repairs
        ("check", () => new Sample().WithoutPrograms(), screen => screen.Menu(0).Pick("Check…").Wait(300)),
        ("check-running", () => new Sample { HoldAt = .5, Pace = TimeSpan.FromMilliseconds(10) }.WithoutPrograms(), screen => screen.Menu(0).Pick("Check…").Wait(300).Push("Check it").Wait(1000)),
        ("check-done", () => new Sample().WithoutPrograms(), screen => screen.Menu(0).Pick("Check…").Wait(300).Push("Check it").Wait(900)),
        ("check-no-right", () => new Sample { Barred = ("", "rights") }.WithoutPrograms(), screen => screen.Menu(0).Pick("Check…").Wait(300).Push("Check it").Wait(900)),
        ("check-faults", () => new Sample().WithBackups().Broken(), screen => screen.Menu(0).Pick("Check…").Wait(300).Push("Check it").Wait(900)),
        ("repair-healthy", () => new Sample().WithBackups().WithoutPrograms(), screen => screen.Menu(0).Pick("Repair…").Wait(400)),
        ("repair-covered", () => new Sample { IsSafe = true }.WithBackups().Broken(), screen => Row(screen, 0, "Repair…").Wait(400)),
        ("repair-last", () => new Sample().Broken(), screen => Row(screen, 0, "Repair…").Wait(400).End()),
        ("repair-no-room", () => new Sample { Fails = ("copy", Codes.NoRoom) }.WithBackups().Broken(), screen => Row(screen, 0, "Repair…").Wait(400).Push("Copy, then repair").Wait(900)),
        ("repair-running", () => new Sample { HoldAt = .5, Pace = TimeSpan.FromMilliseconds(10) }.WithBackups().Broken(), screen => { Aged(Row(screen, 0, "Repair…").Wait(400).Push("Copy, then repair").Wait(1500), 120_000); screen.Wait(1300); }),
        ("repair-without", () => new Sample().Broken(), screen => Row(screen, 0, "Repair…").Wait(400).Push("Repair without a copy…").Wait(300)),
        ("repair-without-yes", () => new Sample().Broken(), screen => { Row(screen, 0, "Repair…").Wait(400).Push("Repair without a copy…").Wait(300); screen.All<CheckBox>().Last().IsChecked = true; screen.Wait(200); }),
        ("room-in-file", () => new Sample().NearlyFull().WithoutPrograms(), screen => { screen.Menu(0).Pick("Change the size…").Wait(400); screen.Option(screen.All<RadioButton>().First()); }),

        // Any file that holds a disk
        ("restore", () => new(), screen => { ((MainWindow)screen.Window).Restore(); screen.Wait(300); }),
        ("restore-backup", () => new Sample().WithBackups(), screen => { _ = ((MainWindow)screen.Window).Restore(On("E", @"Backups\projects-20261224-180200.vhdx")); screen.Wait(500); }),

        // Before and after a new WSL
        ("prepare", () => new Sample().WithBackups().WithoutPrograms(), screen => More(screen, "Prepare for a new WSL…")),
        ("prepare-done", () => new Sample().WithBackups().WithoutPrograms(), screen => More(screen, "Prepare for a new WSL…").Push("Prepare 3 disks").Wait(1200)),
        ("bring-back-waits", () => new Sample().Rebuilt(), _ => { }),
        ("bring-back", () => new Sample().Rebuilt(), screen => More(screen, "Bring them back…")),
        ("bring-back-other", () => new Sample().Rebuilt(isOther: true), screen => More(screen, "Bring them back…")),
        ("bring-back-lost", () => new Sample().Rebuilt(isLost: true), screen => More(screen, "Bring them back…")),
        ("bring-back-done", () => new Sample().Rebuilt(), screen => More(screen, "Bring them back…").Push("Connect 3 disks").Wait(1200))
    ];

    /// <summary>"projects" to "archive", which nothing uses.</summary>
    private static Screen CopyTo(Screen screen)
    {
        screen.Menu(0).Pick("Copy files to another disk…").Wait(400);
        return screen.Take(screen.All<Picker<string>>().First(), "archive");
    }

    /// <summary>Two names instead of everything.</summary>
    private static readonly Health Faulty = new("damaged", 100L << 30, 40L << 30, 35L << 30) { Faults = 3 };
    private static Screen Some(Screen screen) => Mark(screen.Push("Chosen files and folders").Push("Choose…").Wait(500), "invoices", "notes.txt").Push("Take these").Wait(400);

    /// <summary>A copy that meets names which are there already, and asks.</summary>
    private static Screen Asked(Screen screen) => CopyTo(screen).Push("Skip it when it is the same, otherwise ask").Push("Copy 214,806 files").Wait(700);

    /// <summary>A name in the open folder. With large text it can lie below the edge, where a person scrolls to it.</summary>
    private static ListBoxItem Name(Screen screen, string name)
    {
        var picker = screen.All<ContentPicker>().First();
        ListBoxItem? Shown() => Parts<ListBoxItem>(picker).FirstOrDefault(row => Parts<TextBlock>(row).Any(text => text.Text == name));
        if (Shown() is { } there) return there;
        var list = Parts<ListBox>(picker).First();
        foreach (object item in list.Items)
        {
            list.ScrollIntoView(item);
            list.UpdateLayout();
            if (Shown() is { } found) return found;
        }
        throw new InvalidOperationException($"There is no \"{name}\" here.");
    }

    /// <summary>Tick names in the open folder, as a screen reader does.</summary>
    private static Screen Mark(Screen screen, params string[] names)
    {
        foreach (string name in names) ((IToggleProvider)UIElementAutomationPeer.CreatePeerForElement(Parts<CheckBox>(Name(screen, name)).First()).GetPattern(PatternInterface.Toggle)).Toggle();
        return screen.Wait(200);
    }

    private static Screen Enter(Screen screen, string folder)
    {
        var row = Name(screen, folder);
        row.Focus();
        row.RaiseEvent(new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice, PresentationSource.FromVisual(row)!, 0, System.Windows.Input.Key.Enter) { RoutedEvent = System.Windows.Input.Keyboard.KeyDownEvent });
        return screen.Wait(400);
    }

    /// <summary>The good backup of "projects".</summary>
    private static Screen Backup(Screen screen) => screen.Menu(0).Pick("Backups…").Wait(300).Press(At(12, 24, 18, 2)).Wait(300);

    /// <summary>Two names of the backup, on their way out.</summary>
    private static Screen Take(Screen screen) => Mark(Backup(screen).Push("Look inside…").Wait(500), "invoices", "notes.txt").Push("Take out…").Wait(400);

    private static Screen ToNew(Screen screen)
    {
        Move(screen).Push("A new disk").Wait(200);
        return screen;
    }

    private static (string Name, Action Work)[] FileTests(Func<Sample, MainWindow> Window) =>
    [
        // The panel of a disk
        ("A disk gets another name, and a name that is taken is refused", () =>
        {
            var pc = new Sample();
            using var window = new TestWindow(Window(pc));
            Ready(window, 3);
            Chosen(window.Steps, 0).Press("Another name").Wait(200).Type("Name in the list", "photos").Wait(300);
            Says(window, "photos", "The other disk is not named");
            window.Steps.Press("Save the name").Wait(300);
            Check(Seen(pc, "photos").Disk.Path.Contains("photos") && Seen(pc, "projects") is not null, "Two disks have one name now");
            window.Steps.Type("Name in the list", "work").Wait(300).Press("Save the name");
            Until(window, () => pc.Look().Result.Overview.Disks.Any(view => Rows.Title(view.Disk) == "work"), () => "The disk keeps its name: " + Shown(window));
        }),
        ("A copy with identifiers of its own is a second disk, and the first stays as it is", () =>
        {
            var pc = new Sample().WithoutPrograms();
            using var window = new TestWindow(Window(pc));
            Ready(window, 3);
            Chosen(window.Steps, 0).Press("Details").Wait(200).Press("Make an independent copy…").Wait(400).Press("Connect it afterwards").Press("Make the disk");
            Says(window, "projects copy is complete and in the list.", "The copy did not come to its end");
            Ready(window, 4);
            Check(Rows.IsShown(Seen(pc, "projects")), "The first disk is not connected any more");
        }),
        ("What a copy left on a disk is named and goes only when the person says so", () =>
        {
            var pc = new Sample().WithRest();
            using var window = new TestWindow(Window(pc));
            Ready(window, 3);
            Chosen(window.Steps, 1).Press("Remove it…").Wait(300);
            Check(Seen(pc, "photos").Linux?.Partial is not null, "It was removed before anybody agreed");
            window.Invoke("Remove");
            Until(window, () => Seen(pc, "photos").Linux?.Partial is null, () => "It is still there: " + Shown(window));
        }),

        // Files from one disk to another
        ("Files are copied from one disk to another, and both stay", () =>
        {
            var pc = new Sample().WithoutPrograms();
            using var window = new TestWindow(Window(pc));
            Ready(window, 3);
            CopyTo(window.Steps).Press("Copy 214,806 files");
            Says(window, "214,806 files were copied", "The copy did not come to its end");
            Says(window, "/projects on archive", "It does not say where the files are");
            Ready(window, 3);
            Check(Rows.IsShown(Seen(pc, "projects")), "The first disk is not connected any more");
            Check(Has(window, "Done"), "Nothing closes the panel");
        }),
        ("Only the chosen names are copied", () =>
        {
            using var window = new TestWindow(Window(new Sample().WithoutPrograms()));
            Ready(window, 3);
            Some(CopyTo(window.Steps));
            Says(window, "2 names chosen", "It does not say how much is chosen");
            window.Invoke("Copy 2 files");
            Says(window, "2 files were copied", "Something else was copied");
        }),
        ("Names that are there already are asked for before anything is copied, and each can have its own answer", () =>
        {
            using var window = new TestWindow(Window(new Sample { Taken = Two }.WithoutPrograms()));
            Ready(window, 3);
            Asked(window.Steps);
            Says(window, "2 names are already there", "Nobody is asked");
            Says(window, "Nothing was copied yet.", "It does not say that nothing happened yet");
            Says(window, "1,204 other files are already there with the same content.", "It does not say what needs no answer");
            window.Steps.Press("Decide for single names").Wait(200);
            window.Steps.Take(window.Steps.All<Picker<Clash>>().First(picker => picker.IsVisible), "Replace it").Press("Copy them");
            Says(window, "1 file was replaced", "The answer for one name does not count");
            Says(window, "1 name twice, both kept", "The answer for all does not count for the other one");
        }),
        ("A copy that is stopped leaves both disks as they were, goes on or goes away, and never begins a second time", () =>
        {
            var pc = new Sample { HoldAt = .4, Pace = TimeSpan.FromMilliseconds(10) }.WithoutPrograms();
            using var window = new TestWindow(Window(pc));
            Ready(window, 3);
            CopyTo(window.Steps).Press("Copy 214,806 files");
            Until(window, () => Has(window, "Stop copying"), () => "It cannot be stopped: " + Shown(window));
            window.Wait(TimeSpan.FromMilliseconds(300));
            window.Invoke("Stop copying");
            Says(window, "You stopped the copy. Nothing in the folders has changed.", "It does not say what a stop means");
            Until(window, () => Has(window, "Go on") && Has(window, "Remove what was copied"), () => "The two ways out are missing: " + Shown(window));
            Check(!Has(window, "Start again") && !Has(window, "Try again"), "It offers a second copy beside the one that is left: " + Shown(window));
            Until(window, () => Shown(window).Contains("Stopped halfway"), () => "The list does not show it: " + Shown(window));
            window.Invoke("Remove what was copied");
            Until(window, () => Seen(pc, "archive").Unfinished is null && Seen(pc, "projects").Unfinished is null, () => "The rest is still there: " + Shown(window));
        }),
        ("A copy that was left on another day goes on from its row", () =>
        {
            var pc = new Sample().CopyLeft();
            using var window = new TestWindow(Window(pc));
            Ready(window, 3);
            Says(window, "Copying files from projects stopped halfway. Nothing is lost.", "The first line does not say it");
            Row(window.Steps, 2, "Go on…").Wait(400);
            Says(window, "The copy from projects to archive stopped halfway. Both disks are as they were.", "The panel says something else");
            window.Invoke("Go on");
            Says(window, "214,806 files were copied", "It does not go on");
            Check(Seen(pc, "archive").Unfinished is null, "The row still says that it stopped");
        }),
        ("A file that cannot be read is named, and all others are copied", () =>
        {
            using var window = new TestWindow(Window(new Sample { HasLoss = true }.WithBackups().WithoutPrograms()));
            Ready(window, 3);
            CopyTo(window.Steps).Press("Copy 214,806 files");
            Says(window, "214,805 of 214,806 files are copied", "It says that everything came along");
            Says(window, "1 file could not be read", "The file is not mentioned");
            Says(window, "shop/src/cart.ts", "The file is not named");
            Check(Has(window, "Look in another backup…"), "Nothing leads to a good copy of it");
        }),
        ("A copy without enough room says so and offers its two ways out", () =>
        {
            var pc = new Sample { Fails = ("files", Codes.NoRoom) }.WithoutPrograms();
            using var window = new TestWindow(Window(pc));
            Ready(window, 3);
            CopyTo(window.Steps).Press("Copy 214,806 files");
            Says(window, "There isn't enough room", "It does not say why");
            Until(window, () => Has(window, "Go on") && Has(window, "Remove what was copied"), () => "The two ways out are missing: " + Shown(window));
            Check(!Has(window, "Try again"), "It offers a second copy beside the one that is left");
        }),

        // Look inside, and take files out
        ("A disk opens like a folder, and only what is ticked can be taken", () =>
        {
            using var window = new TestWindow(Window(new Sample { IsBehind = true }));
            Ready(window, 3);
            window.Steps.Menu(0).Item("Look inside…").Wait(500);
            Says(window, "Read only. Nothing on the disk changes.", "It does not say that looking is safe");
            Says(window, "files of the last seconds can be missing here", "It does not say that the disk is in use");
            Check(Has(window, "Take out…", isOn: false), "Something can be taken out although nothing is ticked");
            Enter(window.Steps, "shop");
            Says(window, "package.json", "The folder does not open");
            Mark(window.Steps, "package.json");
            Until(window, () => Has(window, "Take out…"), () => "A ticked file cannot be taken: " + Shown(window));
        }),
        ("A Linux whose way to install programs is unknown says what is missing and how it comes, and promises nothing", () =>
        {
            using var window = new TestWindow(Window(new Sample { Hides = Codes.Python, Manager = "" }));
            Ready(window, 3);
            window.Steps.Menu(0).Item("Look inside…").Wait(500);
            Says(window, "sudo apt install python3", "It does not say what the person can do");
            Check(!Has(window, "Install Python 3"), "It offers what it cannot do");
        }),
        ("Files of a backup go to a folder on Windows, and only a whole path is taken", () =>
        {
            using var window = new TestWindow(Window(new Sample().WithBackups().WithoutPrograms()));
            Ready(window, 3);
            Take(window.Steps).Press("To a folder on Windows").Type("Folder on Windows", "Rescued").Wait(500).Press("Take them out").Wait(300);
            SaysNot(window, "were copied", "Files went to a folder that nobody can find");
            window.Steps.Type("Folder on Windows", On("D", "Rescued")).Wait(500).Press("Take them out");
            Says(window, "files were copied", "The files did not come");
            Says(window, On("D", "Rescued"), "It does not say where they are");
        }),
        ("Files go back into a disk that no Linux had yet, and the Linux is asked for only on that way", () =>
        {
            foreach (var (asks, pc) in new[] { (true, new Sample().WithBackups("archive").WithoutChoice()), (false, new Sample().WithBackups("archive").WithoutChoice().WithOneLinux()) })
            {
                using var window = new TestWindow(Window(pc));
                Ready(window, 3);
                Mark(window.Steps.Menu(2).Item("Backups…").Wait(300).Press(At(12, 24, 18, 2)).Wait(300).Push("Look inside…").Wait(500), "invoices", "notes.txt").Push("Take out…").Wait(400);
                bool Asks() => Shown(window).Contains("is not connected there for good", StringComparison.Ordinal);
                Equal(asks, Asks(), "The question about the Linux is wrong here: " + Shown(window));
                window.Steps.Press("To a folder on Windows").Wait(200);
                Check(!Asks(), "Windows needs no Linux, and the panel asks for one");
                window.Steps.Press("Back into archive").Wait(200).Press("Take them out");
                Says(window, "files were copied", "The files did not come back into the disk");
            }
        }),
        ("What Windows cannot hold is named with its reason", () =>
        {
            using var window = new TestWindow(Window(new Sample { HasLoss = true }.WithBackups().WithoutPrograms()));
            Ready(window, 3);
            Take(window.Steps).Press("To a folder on Windows").Type("Folder on Windows", On("D", "Rescued")).Wait(500).Press("Take them out");
            Says(window, "2 names were left out", "It does not say that something stayed behind");
            Says(window, "a link, which this place cannot hold", "The reason is missing");
            Says(window, "1 name was changed", "A new name is not mentioned");
        }),
        ("Taking files out can be stopped, and what is finished stays", () =>
        {
            using var window = new TestWindow(Window(new Sample { HoldAt = .4, Pace = TimeSpan.FromMilliseconds(10) }.WithBackups().WithoutPrograms()));
            Ready(window, 3);
            Take(window.Steps).Press("To a folder on Windows").Type("Folder on Windows", On("D", "Rescued")).Wait(500).Press("Take them out").Wait(500);
            window.Invoke("Stop copying");
            Says(window, "You stopped it. The files that are finished stay in their folder.", "It does not say what a stop means");
        }),

        // A copy to look at, then the change, and the way back
        ("A new disk is looked at first, takes over only by its button, and the old one can come back", () =>
        {
            var pc = new Sample().WithoutPrograms();
            using var window = new TestWindow(Window(pc));
            Ready(window, 3);
            ToNew(window.Steps).Press("Move everything");
            Says(window, "The new projects is ready", "It does not wait for a look");
            Says(window, "projects stays in use until you switch", "It does not say which disk is in use");
            Ready(window, 4);
            Check(Rows.IsShown(Seen(pc, "projects")), "The old disk was taken away before anybody agreed");
            window.Invoke("Switch to it");
            Says(window, "The new projects is in use.", "It does not take over");
            SaysNot(window, "0 B", "The size of the old disk is missing");
            Until(window, () => Has(window, "Keep the old disk") && Has(window, "Delete the old disk…"), () => "Nobody decides about the old disk: " + Shown(window));
            window.Steps.Press("Go back to the old one…");
            Says(window, "Nothing was written since the change.", "It does not say what would stay behind");
            window.Invoke("Go back to it");
            Says(window, "The old projects is in use again.", "The old disk does not come back");
            Says(window, "Disconnect the newer disk", "The step names the wrong disk");
            Ready(window, 4);
            // The sentence at the end sends the person to this row.
            Chosen(window.Steps, 3);
            Until(window, () => Has(window, "Delete it…"), () => "The newer disk cannot be deleted from its row: " + Shown(window));
        }),
        ("What was written since is counted before the switch and before the way back", () =>
        {
            using var window = new TestWindow(Window(new Sample { Written = Four }.Copied()));
            Ready(window, 4);
            Row(window.Steps, 0, "Go on…").Wait(500);
            Says(window, "4 files of projects changed since the copy. The switch takes them along.", "The changes are not counted");
            window.Invoke("Switch to it");
            Says(window, "The new projects is in use.", "It does not take over");
            window.Steps.Press("Go back to the old one…");
            Says(window, "4 files were written since the change. They are only on the newer one.", "It does not say what the old disk lacks");
        }),
        ("A copy that nobody wants is deleted after a question, and the disk stays in use", () =>
        {
            var pc = new Sample().Copied();
            using var window = new TestWindow(Window(pc));
            Ready(window, 4);
            Row(window.Steps, 0, "Go on…").Wait(500).Press("Delete the copy…").Wait(300);
            Ready(window, 4);
            window.Invoke("Delete the copy");
            Ready(window, 3);
            Check(Rows.IsShown(Seen(pc, "projects")), "The disk itself is not connected any more");
        }),
        ("A switch that fails leaves the old disk in use and the copy complete", () =>
        {
            var pc = new Sample { Fails = ("detach", Codes.InUse) }.Copied();
            using var window = new TestWindow(Window(pc));
            Ready(window, 4);
            Row(window.Steps, 0, "Go on…").Wait(500).Press("Switch to it");
            Until(window, () => Has(window, "Back to the copy"), () => "Nothing leads back to the copy: " + Shown(window));
            Check(Rows.IsShown(Seen(pc, "projects")), "The old disk is not in use any more");
            window.Invoke("Back to the copy");
            Until(window, () => Has(window, "Switch to it"), () => "The switch is not offered again: " + Shown(window));
        }),

        // Backups
        ("A backup is compared with the disk of today, and the names that differ are given", () =>
        {
            using var window = new TestWindow(Window(new Sample { Differs = Other }.WithBackups().WithoutPrograms()));
            Ready(window, 3);
            Backup(window.Steps).Press("Compare it with projects…").Wait(300).Press("Compare");
            Says(window, "projects is different from this backup.", "It does not say that they differ");
            Says(window, "1 file is gone", "It does not say what only the backup has");
            Says(window, "website/index.html", "A few files are named only after a click");
        }),
        ("A second disk is made from a backup, and the disk of today stays", () =>
        {
            var pc = new Sample().WithBackups();
            using var window = new TestWindow(Window(pc));
            Ready(window, 3);
            Backup(window.Steps).Press("Make a second disk from it…").Wait(400);
            Says(window, "The backup stays as it is.", "It does not say what happens to the backup");
            window.Steps.Type("Name", "photos").Wait(300);
            Says(window, "photos", "A name that is taken is not refused");
            window.Steps.Type("Name", "projects of December").Wait(300).Press("Make the disk");
            // It is to be connected afterwards, and nobody has said yet where.
            Says(window, "How projects of December connects", "The disk was not made");
            SaysNot(window, "This folder can't be used in Linux", "The folder that is proposed is no folder of Linux");
            Ready(window, 4);
            Check(Rows.IsShown(Seen(pc, "projects")), "The disk of today is not connected any more");
        }),
        ("A disk of which only a backup is left comes back to the folder that the person chose", () =>
        {
            var pc = new Sample { OnlyBackups = Rescued }.Empty();
            using var window = new TestWindow(Window(pc));
            Until(window, () => Has(window, "Find disks…"), () => "The empty list does not offer the search: " + Shown(window));
            Search(window.Steps).Push("Put back…").Wait(300).Push("Put it back");
            Says(window, "is back, with its files from", "The disk did not come back");
            Ready(window, 1);
            Check(!Has(window, "Connect"), "The panel promises to connect, although the Linux is not chosen yet");
            window.Invoke("Connect…");
            Says(window, "How projects connects", "The choice of the Linux does not open");
        }),
        ("A disk whose drive is gone comes back to another one", () =>
        {
            var pc = new Sample().WithBackups().WithoutDrive("D").WithoutPrograms();
            using var window = new TestWindow(Window(pc));
            Ready(window, 3);
            Backup(window.Steps).Push("Put it back over projects…").Wait(300).Push("Put it back");
            Says(window, "projects is back, with its files from", "The disk did not come back");
        }),
        ("A disk without a Linux of its own is checked, repaired, resized and copied, and only several of them make a question", () =>
        {
            foreach (var (asks, pc) in new[]
            {
                (true, new Sample { Finds = Faulty }.WithoutChoice()), (false, new Sample { Finds = Faulty }.WithoutChoice().WithOneLinux()), (true, new Sample { Finds = Faulty }.WithoutTheirLinux()),
                (true, new Sample { Finds = Faulty }.WithoutTheirLinux().WithOneLinux())  // Nothing takes the place of its own Linux in silence.
            })
            {
                using var window = new TestWindow(Window(pc));
                Until(window, () => Shown(window).Contains("archive", StringComparison.Ordinal), () => "The list is not there: " + Shown(window));
                Panel(window.Steps.Menu(2).Item("Check…").Wait(300)).Press("Check it");
                Says(window, "3 faults in the file system. Nothing was changed.", "The check did not come to its end");
                Panel(window.Steps.Push("Repair…").Wait(400)).Push("Copy, then repair");
                Says(window, "archive has no errors any more.", "The repair did not come to its end");
                Panel(Chosen(window.Steps, 2).Push("Details").Wait(200).Push("Make an independent copy…").Wait(400)).Push("Make the disk");
                Says(window, "How archive copy connects", "The copy did not come to its end");

                Screen Panel(Screen screen)
                {
                    Equal(asks, Shown(window).Contains("is not connected there for good", StringComparison.Ordinal), "The question about the Linux is wrong here: " + Shown(window));
                    return screen;
                }
            }
        }),
        ("Every backup of this PC is in one list, also of a disk that is not in the list any more", () =>
        {
            using var window = new TestWindow(Window(new Sample().WithSet(true).WithLeft()));
            Ready(window, 3);
            More(window.Steps, "All backups…");
            Says(window, "letters, not in the list any more", "A disk that left the list has no backups here");
            Says(window, "Before the update", "The set is missing");
            Says(window, "It has no backup", "It does not say which disk has none");
            window.Steps.Type("Find a backup", "letters").Wait(300);
            SaysNot(window, "Before the update", "The search leaves everything in place");
            window.Steps.Type("Find a backup", "nowhere").Wait(300);
            Says(window, "No backup matches your search.", "An empty result says nothing");
        }),
        ("A disk leaves the list only after a good backup, and comes back with one button", () =>
        {
            var pc = new Sample { Fails = ("copy", Codes.NoRoom) }.WithBackups().WithoutPrograms();
            using var window = new TestWindow(Window(pc));
            Ready(window, 3);
            window.Steps.Menu(0).Item("Back up and remove…").Wait(300).Press("Back up and remove");
            Says(window, "There isn't enough room on the drive.", "It does not say why");
            Ready(window, 3);
            window.Invoke("Back up and remove");
            Says(window, "projects is backed up and out of the list.", "The second try does not work");
            Ready(window, 2);
            window.Invoke("Put it back in the list");
            Ready(window, 3);
        }),

        // Several disks at one moment
        ("Several disks are backed up as one set, and the whole set can be put back", () =>
        {
            var pc = new Sample().WithBackups().WithoutPrograms();
            using var window = new TestWindow(Window(pc));
            Ready(window, 3);
            More(window.Steps, "Back up several disks…").Press("Back up 3 disks");
            Says(window, "3 of 3 disks are backed up.", "The set did not come to its end");
            window.Steps.Press("Open the set");
            Says(window, "Every disk has its backup.", "The set is not complete");
            window.Invoke("Put the set back");
            Says(window, "Every disk goes back to", "It does not say what happens to each disk");
            window.Invoke("Put 3 disks back");
            Says(window, "3 disks are as they were then.", "The set was not put back");
        }),
        ("While several disks are backed up, only the one whose turn it is shows how far it is", () =>
        {
            var pc = new Sample { HoldAt = .6, Pace = TimeSpan.FromMilliseconds(10) }.WithBackups().WithoutPrograms();
            using var window = new TestWindow(Window(pc));
            Ready(window, 3);
            More(window.Steps, "Back up several disks…").Press("Back up 3 disks");
            string Rows() => string.Join(" | ", Parts<RowState>(window.Window).Select(state => state.IsRunning ? "runs" : state.Label));
            Until(window, () => Rows() == "Connected | runs | Waits for its turn", () => "The rows say something else: " + Rows());
            pc.LetGo();
            Says(window, "disks are backed up", "The set does not end");
        }),
        ("A set without a name or without a disk does not begin", () =>
        {
            var pc = new Sample().WithBackups().WithoutPrograms();
            using var window = new TestWindow(Window(pc));
            Ready(window, 3);
            More(window.Steps, "Back up several disks…").Type("Name of the set", "a/b").Wait(300).Press("Back up 3 disks").Wait(300);
            SaysNot(window, "disks are backed up", "A set with a name that no folder can have was made");
            window.Steps.Press("projects").Press("photos").Press("archive").Wait(300);
            Check(!Has(window, "Back up 3 disks") && window.Steps.All<Button>().All(button => !button.IsEnabled || !$"{button.Content}".StartsWith("Back up ")), "It can begin without a disk: " + Shown(window));
        }),
        ("A set waits for a program, and that disk can be left out", () =>
        {
            var pc = new Sample().WithBackups();
            using var window = new TestWindow(Window(pc));
            Ready(window, 3);
            More(window.Steps, "Back up several disks…").Press("Back up 3 disks");
            Says(window, "1 disk is in use", "It does not say what is in the way");
            Says(window, "Nothing has changed yet.", "It does not say that nothing happened");
            window.Invoke("Leave it out");
            Says(window, "2 of 2 disks are backed up.", "The others are not backed up");
            Check(Rows.IsShown(Seen(pc, "projects")), "The disk that was left out is not connected any more");
        }),
        ("A disk that could not be backed up is missing in the set and can be added later", () =>
        {
            using var window = new TestWindow(Window(new Sample { Fails = ("copy", Codes.NoRoom) }.WithBackups().WithoutPrograms()));
            Ready(window, 3);
            More(window.Steps, "Back up several disks…").Press("Back up 3 disks");
            Says(window, "2 of 3 disks are backed up.", "It says that all are backed up");
            Says(window, "The set is not complete.", "It does not say that the set lacks a disk");
            window.Steps.Press("Back it up…").Wait(400);
            Says(window, "It is of a later moment than the others, and the set says so.", "It does not say what a later backup means");
        }),

        // Checks and repairs
        ("A check changes nothing and says what it found", () =>
        {
            // A disk whose Linux is off comes back as well, because the check starts that Linux.
            foreach (var pc in new[] { new Sample().WithoutPrograms(), new Sample().WithoutPrograms().Sleeping("Ubuntu-24.04") })
            {
                using var window = new TestWindow(Window(pc));
                Ready(window, 3);
                window.Steps.Menu(0).Item("Check…").Wait(300).Press("Check it");
                Says(window, "projects was checked.", "The check did not come to its end");
                Says(window, "Reading and writing work.", "It does not say whether the person can use the disk");
                Says(window, "together with the reserve of Linux", "The numbers are missing");
                Check(Rows.IsShown(Seen(pc, "projects")), "The disk did not come back after the check");
            }
        }),
        ("A check that finds faults calls nothing good, and leads to the files and to the repair", () =>
        {
            using var window = new TestWindow(Window(new Sample().WithBackups().Broken()));
            Ready(window, 3);
            window.Steps.Menu(0).Item("Check…").Wait(300).Press("Check it");
            Says(window, "3 faults in the file system. Nothing was changed.", "The faults are not counted");
            Says(window, "projects was not connected again", "Where the disk is now is not said");
            Equal(2, Shown(window).Split("Not started").Length - 1, "Steps that did not happen look done");
            SaysNot(window, "projects was checked.", "It calls the disk checked beside its faults");
            Until(window, () => Has(window, "Take files out…") && Has(window, "Repair…"), () => "Nothing leads further: " + Shown(window));
        }),
        ("A repair makes a copy first, and without one it needs a tick of its own", () =>
        {
            var pc = new Sample().WithBackups().Broken();
            using var window = new TestWindow(Window(pc));
            Ready(window, 3);
            Row(window.Steps, 0, "Repair…").Wait(400).Press("Repair without a copy…").Wait(300);
            Check(Has(window, "Repair without a copy", isOn: false), "A repair without a copy needs no word: " + Shown(window));
            window.Invoke("Don't repair");
            Until(window, () => Has(window, "Copy, then repair"), () => "The way with a copy is gone: " + Shown(window));
            Check(Seen(pc, "projects").State == WslDisks.State.HasErrors, "The disk was repaired although nobody agreed");
            window.Invoke("Copy, then repair");
            Says(window, "projects has no errors any more.", "The repair did not come to its end");
            Says(window, "The disk as it was before", "It does not say where the copy is");
        }),
        ("A repair without a copy begins after the tick", () =>
        {
            var pc = new Sample().Broken();
            using var window = new TestWindow(Window(pc));
            Ready(window, 3);
            Row(window.Steps, 0, "Repair…").Wait(400).Press("Repair without a copy…").Wait(300).Press("I know that files can be lost and that nothing brings them back").Wait(200).Press("Repair without a copy");
            Says(window, "projects has no errors any more.", "The repair did not begin");
        }),
        ("A repair can be stopped before its first change, and from then on it says that it has to finish", () =>
        {
            using (var window = new TestWindow(Window(new Sample { HoldAt = 0 }.WithBackups().Broken())))
            {
                Ready(window, 3);
                Row(window.Steps, 0, "Repair…").Wait(400).Press("Copy, then repair").Wait(500);
                window.Invoke("Stop");
                Says(window, "Start again", "It cannot be stopped before the first change");
            }
            var pc = new Sample { HoldAt = .5, Pace = TimeSpan.FromMilliseconds(5) }.WithBackups().Broken();
            using (var window = new TestWindow(Window(pc)))
            {
                Ready(window, 3);
                Row(window.Steps, 0, "Repair…").Wait(400).Press("Copy, then repair");
                Says(window, "The repair has begun. From here on it has to finish", "It does not say that it has to finish");
                Check(window.Steps.All<Button>().All(button => !Equals(button.Content, "Stop") || !button.IsVisible || !button.IsEnabled), "It can be stopped in the middle of a repair");
                Says(window, "Working on projects. Everything else can be used.", "The first line does not say that the disk is being repaired");
                SaysNot(window, "Linux found errors on projects", "The first line still asks for the repair that runs");
                pc.LetGo();
                Says(window, "projects has no errors any more.", "The repair does not end");
            }
        }),
        ("A panel that opened while a disk was at work follows it when the work ends", () =>
        {
            // On a busy computer a look at the disks takes seconds. Whoever is quicker than that opens a panel with the state of before.
            bool Can(TestWindow window, string words) => Parts<LineButton>(window.Window).Where(line => line.IsVisible && Parts<TextBlock>(line).Any(text => text.Text == words)).Select(line => line.IsEnabled)
                .Concat(Parts<RadioButton>(window.Window).Where(pick => pick.IsVisible && Parts<TextBlock>(pick).Any(text => text.Text == words)).Select(pick => pick.IsEnabled)).Concat([Has(window, words)]).Any(isOn => isOn);
            foreach (var (what, open, wanted) in new (string, Action<Screen>, string[])[]
            {
                ("the backups", screen => screen.Menu(0).Pick("Backups…").Wait(300), ["Back up now", "Another folder…"]),
                ("one backup", screen => Backup(screen), ["Put it back over projects…", "Compare it with projects…"]),
                ("a backup from its file", screen => { _ = ((MainWindow)screen.Window).Restore(On("E", @"Backups\projects-20261224-180200.vhdx")); screen.Wait(500); }, ["Put it back over projects…"]),
                ("the details", screen => Chosen(screen, 0).Push("Details").Wait(200), ["Change…"])
            })
            {
                var pc = new Sample().WithBackups().Halfway(Kind.Check);
                using var window = new TestWindow(Window(pc));
                Ready(window, 3);
                open(window.Steps);
                foreach (string words in wanted) Check(!Can(window, words), $"{what}: \"{words}\" is offered while the work is not finished");
                var late = new TaskCompletionSource();
                _ = pc.Continue(Seen(pc, "projects").Unfinished!.Id);
                pc.Held = late.Task;
                _ = ((MainWindow)window.Window).Refresh();
                window.Wait(TimeSpan.FromMilliseconds(200));
                late.SetResult();
                foreach (string words in wanted) Until(window, () => Can(window, words), () => $"{what}: \"{words}\" stays off although the work has ended: " + Shown(window));
            }
        }),
        ("A name that somebody is writing stays when the list is read anew, and the fold-out stays open", () =>
        {
            var pc = new Sample().WithoutPrograms();
            using var window = new TestWindow(Window(pc));
            Ready(window, 3);
            Chosen(window.Steps, 0).Push("Details").Wait(200);
            foreach (var part in Parts<LineDisclosure>(window.Window).Where(part => part.IsVisible)) part.IsExpanded = true;
            window.Wait(TimeSpan.FromMilliseconds(200));
            var box = window.Steps.All<TextBox>().First(box => box.IsVisible && box.Text == "projects");
            box.Text = "proj";
            _ = pc.Disconnect(Projects);
            _ = ((MainWindow)window.Window).Refresh();
            Says(window, "Not connected", "The details do not follow the list");
            Check(window.Steps.All<TextBox>().Any(box => box.IsVisible && box.Text == "proj"), "What was written is gone");
            Check(Parts<LineDisclosure>(window.Window).Where(part => part.IsVisible).All(part => part.IsExpanded), "What was unfolded is folded again");
        }),
        ("The new size that somebody writes is the size that the disk gets", () =>
        {
            var pc = new Sample().WithoutPrograms();
            using var window = new TestWindow(Window(pc));
            Ready(window, 3);
            window.Steps.Menu(0).Item("Change the size…").Wait(400).Press("Make it larger").Wait(300).Type("New size, GB", "150").Wait(300).Press("Make it larger");
            Says(window, "holds up to 150 GB now", "It does not say the new size");
            Equal(150L << 30, Seen(pc, "projects").File.Capacity, "Another size reached the disk");
        }),
        ("Without room for a copy the size changes only with a backup or with a tick", () =>
        {
            using var window = new TestWindow(Window(new Sample().NearlyFull().WithoutPrograms()));
            Ready(window, 3);
            window.Steps.Menu(0).Item("Change the size…").Wait(400).Press("Make it larger").Wait(300);
            Says(window, "for a copy and has only", "It does not say why there is no copy");
            Check(Has(window, "Make it larger", isOn: false), "It changes the only copy of the files without a word");
            window.Steps.Press("Do it without a backup").Wait(200);
            Until(window, () => Has(window, "Make it larger"), () => "The tick changes nothing: " + Shown(window));
        }),

        // Any file that holds a disk
        ("A backup that is opened from its file offers its three ways and changes nothing by itself", () =>
        {
            var pc = new Sample().WithBackups();
            using var window = new TestWindow(Window(pc));
            Ready(window, 3);
            _ = ((MainWindow)window.Window).Restore(On("E", @"Backups\projects-20261224-180200.vhdx"));
            Says(window, "Put it back over projects…", "It cannot replace the disk");
            Says(window, "Make a second disk from it…", "It cannot become a second disk");
            Says(window, "Take single files out", "Single files cannot be taken out");
            Ready(window, 3);
            window.Steps.Press("Take single files out").Press("Go on");
            Says(window, "Read only. Nothing in the backup changes.", "The chosen way does not open");
        }),

        // Before and after a new WSL
        ("Disks are prepared for a new WSL, wait, and come back as they were", () =>
        {
            var pc = new Sample().WithBackups().WithoutPrograms();
            using var window = new TestWindow(Window(pc));
            Ready(window, 3);
            More(window.Steps, "Prepare for a new WSL…").Wait(400).Press("Prepare 3 disks");
            Says(window, "You can rebuild WSL now.", "It does not say when WSL can go");
            Check(pc.Look().Result.Overview.Disks.All(view => !Rows.IsShown(view)), "A disk is still connected");
            window.Invoke("Bring them back…");
            Says(window, "Bring 3 disks back", "The way back does not open");
            window.Invoke("Connect 3 disks");
            Says(window, "3 disks are connected.", "They do not come back");
            Equal("/projects", Seen(pc, "projects").Linux?.Folder, "projects has another folder now");
        }),
        ("A list that cannot be written stops before the first disk leaves", () =>
        {
            var pc = new Sample().WithBackups().WithoutPrograms();
            using var window = new TestWindow(Window(pc));
            Ready(window, 3);
            More(window.Steps, "Prepare for a new WSL…").Type("Keep the list in", "My disks").Wait(500).Press("Prepare 3 disks").Wait(300);
            Check(Rows.IsShown(Seen(pc, "projects")), "Disks left Linux although their list has no place");
        }),
        ("Another Linux is chosen for disks whose Linux is gone, and a lost file is named", () =>
        {
            var pc = new Sample().Rebuilt(isOther: true);
            using (var window = new TestWindow(Window(pc)))
            {
                Ready(window, 3);
                SaysNot(window, "waits until you choose another Linux", "It asks for a Linux for each disk");
                window.Steps.Press("Bring them back…").Wait(300);
                Says(window, "Ubuntu-24.04 isn't on this PC any more. Choose where the disks belong now.", "It does not say that the Linux is gone");
            }
            using (var window = new TestWindow(Window(new Sample().Rebuilt(isLost: true))))
            {
                Ready(window, 3);
                More(window.Steps, "Bring them back…").Wait(300);
                Says(window, "It isn't at", "The lost file is not named");
                window.Invoke("Connect 2 disks");
                Says(window, "2 disks are connected.", "The others do not come back");
            }
        })
    ];
}
