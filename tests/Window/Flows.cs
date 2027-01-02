using System.IO;
using System.Windows;
using System.Windows.Controls;
using Jsy.Desktop;
using Jsy.Desktop.Testing;
using WslDisks;
using WslDisks.App;
using Wsl = WslDisks.App.Wsl;
using WslDisks.App.Tests;
using static Jsy.Desktop.Testing.Checks;
using static WslDisks.App.Tests.Sample;

/// <summary>From an empty window to a disk that stays connected: each flow as a person walks it, with what can go wrong on the way.</summary>
internal static partial class Tests
{
    private static string Music => On("D", @"Disks\music.vhdx");
    private static string Later => On("E", @"Old\music-later.vhdx");

    /// <summary>One of each kind that a person can choose by mistake.</summary>
    private static string[] Mixed => [Music, On("D", @"Disks\projects.vhdx"), On("E", @"Backups\projects-20261224-180200.vhdx"), On("D", @"Other\windows.vhdx"), On("D", @"Other\empty.vhdx"), On("D", @"Other\locked.vhdx"), On("D", @"Other\text.vhdx")];

    private static (string Name, Func<Sample> Pc, Action<Screen> Way)[] FlowScreens =>
    [
        ("first", () => new Sample().Empty(), screen => screen.Wait(300)),
        ("first-inside", () => new Sample().WithStrangers().Empty(), screen => screen.Wait(300)),
        ("find", () => new(), screen => Find(screen)),
        ("find-folder", () => new(), screen => { Find(screen); Folder(screen, Gone); screen.Push("Search").Wait(400); }),
        ("find-drives", () => new Sample { SilentDrive = "E" }, screen => Find(screen).Push("On a drive").Wait(200)),
        ("find-running", () => new Sample { SearchHolds = 2, OnThisPc = Three }.Empty(), screen => Search(screen)),
        ("find-stopped", () => new Sample { SearchHolds = 2, OnThisPc = Three }.Empty(), screen => Search(screen).Push("Stop searching").Wait(400)),
        ("find-closed", () => new Sample { Closed = 3 }, screen => Search(screen)),
        ("find-added", () => new Sample { OnThisPc = Three }.Empty(), screen => Search(screen).Push("Add 3").Wait(500)),
        ("files-one", () => new(), screen => Look(screen, Music)),
        ("files-listed", () => new(), screen => Look(screen, On("D", @"Disks\projects.vhdx"))),
        ("files-moved", () => new Sample().Lost(), screen => Look(screen, On("E", @"Disks\projects.vhdx"))),
        ("files-locked", () => new(), screen => Look(screen, On("D", @"Other\locked.vhdx"))),
        ("files-several", () => new(), screen => Look(screen, Mixed)),
        ("files-compare", () => new(), screen => Look(screen, Music, Later).Push("Compare two…").Wait(400)),
        ("files-different", () => new(), screen => Look(screen, Music, On("E", @"Old\films.vhdx")).Push("Compare two…").Wait(400)),
        ("not-a-backup", () => new(), screen => { _ = ((MainWindow)screen.Window).Restore(Music); screen.Wait(300); }),
        ("connect-how", () => new Sample().WithRestart(), screen => screen.Menu(2).Pick("Linux, folder and restart…").Wait(400)),
        ("connect-how-connected", () => new Sample().WithoutPrograms(), screen => screen.Menu(0).Pick("Linux, folder and restart…").Wait(400)),
        ("connect-how-once", () => new(), screen => screen.Menu(2).Pick("Linux, folder and restart…").Wait(400).Push("Use it once").Wait(200)),
        ("connect-how-old-linux", () => new Sample { SilentLinux = ["CentOS-10"] }.WithOldLinux(), screen => { screen.Menu(2).Pick("Linux, folder and restart…").Wait(400); screen.All<Picker<Guid>>().First().Open(); screen.Wait(300); }),
        ("connect-choose", () => new Sample().WithoutChoice(), screen => Row(screen, 2, "Connect…").Wait(400)),
        ("disk-once", () => new Sample().Once(), screen => Chosen(screen, 0)),
        ("disk-borrowed", () => new Sample().Borrowed(), screen => Chosen(screen, 1)),
        ("disk-no-choice", () => new Sample().WithoutChoice(), screen => Chosen(screen, 2)),
        ("disk-closed", () => new Sample().WithRareStates(), screen => Chosen(screen, 8)),
        ("disk-unsure", () => new Sample().WithRareStates(), screen => Chosen(screen, 9)),
        ("disk-read-only", () => new Sample().WithRareStates(), screen => Chosen(screen, 10)),
        ("disk-not-back", () => new Sample().Late(), screen => Chosen(screen, 2)),
        ("disks-cut-off", () => new Sample().CutOff(), _ => { }),
        ("disk-cut-off", () => new Sample().CutOff(), screen => Chosen(screen, 1)),
        ("connect-cut-off", () => new Sample().CutOff(), screen => Row(screen, 2, "Connect").Wait(500)),
        ("restart-cut-off", () => new Sample().CutOff(), screen => { _ = ((MainWindow)screen.Window).RestartWsl(((MainWindow)screen.Window).Disks[1]); screen.Wait(300); }),
        ("restarted-cut-off", () => new Sample().CutOff(), screen => { _ = ((MainWindow)screen.Window).RestartWsl(((MainWindow)screen.Window).Disks[1]); screen.Wait(300); screen.Push("Restart WSL").Wait(700); }),
        ("linux-gone", () => new Sample().WithoutTheirLinux(), screen => Chosen(screen, 2)),
        ("linux-gone-choose", () => new Sample().WithoutTheirLinux(), screen => Row(screen, 2, "Choose Linux…").Wait(500)),
        ("linux-gone-unknown", () => new Sample { KnowsGone = false }.WithoutTheirLinux(), screen => Row(screen, 2, "Choose Linux…").Wait(500)),
        ("stuck", () => new Sample().Stuck(), screen => Row(screen, 0, "Free it…").Wait(600)),
        ("stuck-list", () => new Sample().Stuck(), _ => { }),
        ("stuck-why", () => new Sample().Stuck(), screen => Row(screen, 0, "Free it…").Wait(300).Push("Find out why…").Wait(400)),
        ("stuck-program", () => new Sample { Because = Taken }.Stuck(), screen => Row(screen, 0, "Free it…").Wait(300).Push("Find out why…").Wait(400)),
        ("stuck-restart", () => new Sample().Stuck(), screen => Row(screen, 0, "Free it…").Wait(300).Push("Restart WSL…").Wait(300)),
        ("stuck-restarted", () => new Sample().Stuck(), screen => Row(screen, 0, "Free it…").Wait(300).Push("Restart WSL…").Wait(300).Push("Restart WSL").Wait(700)),
        ("after", () => new(), screen => More(screen, "After a restart…")),
        ("after-missed", () => new Sample().Late(), screen => More(screen, "After a restart…")),
        ("after-drive-away", () => new Sample().Late().WithoutDrive("E"), screen => More(screen, "After a restart…")),
        ("after-paused", () => new Sample { SilentLinux = ["CentOS-10"] }.Paused(), screen => More(screen, "After a restart…")),
        ("after-end", () => new Sample().WithoutTheirLinux(), screen => More(screen, "After a restart…").End()),
        ("inside", () => new Sample().WithStrangers(), screen => More(screen, "Disks in Linux…")),
        ("inside-asleep", () => new Sample().WithOldLinux().Sleeping("CentOS-10"), screen => More(screen, "Disks in Linux…")),
        ("inside-silent", () => new Sample { SilentLinux = ["CentOS-10"] }, screen => More(screen, "Disks in Linux…")),
        ("inside-keep", () => new Sample().WithStrangers(), screen => More(screen, "Disks in Linux…").Push("Keep…").Wait(400)),
        ("inside-keep-unknown", () => new Sample().WithStrangers(), screen => { More(screen, "Disks in Linux…"); Press(screen, "Keep…", 1); screen.Wait(400); }),
        ("list-long", () => new Sample().WithMany(), screen => screen.Tick(0, 2, 3).Wait(200)),
        ("list-compact", () => { var pc = new Sample().WithMany(); pc.Preferences = pc.Preferences with { IsCompact = true }; return pc; }, _ => { }),
        ("list-none", () => new Sample().WithMany(), screen => { screen.All<TextBox>().First().Text = "nowhere"; screen.Wait(200); }),
        ("several-backup", () => new Sample().WithMany(), screen => Several(screen.Tick(0, 1, 3), "Back up…")),
        ("several-disconnect", () => new Sample().WithMany(), screen => Several(screen.Tick(0, 1), "Disconnect")),
        ("several-connect", () => new Sample().WithMany().WithGroup("Travel", 2, 4).WithoutChoice(), screen => Several(screen.Tick(0, 1), "Connect").Wait(1500)),
        ("disks-ticked", () => new Sample(), screen => screen.Tick(1, 2)),
        ("disks-groups", () => new Sample().WithMany().WithGroup("Family", 1, 4).WithGroup("Work", 0, 2, 5), _ => { }),
        ("groups", () => new Sample().WithMany().WithGroup("Family", 1, 4).WithGroup("Work", 0, 2, 5), screen => screen.Press(Speech.Now("Groups")).Wait(300)),
        ("group-new", () => new Sample(), screen => screen.Menu(0).Pick("Group…").Wait(300)),
        ("group-choose", () => new Sample().WithGroup("Family", 1), screen => screen.Menu(1).Pick("Group…").Wait(300)),
        ("shortcut", () => new Sample().WithGroup("Family", 1, 2), screen => screen.Menu(1).Pick("Make a shortcut…").Wait(300)),
        ("page-menu", () => new(), screen => PageMenu(screen)),
        ("new-disk-work", () => new Sample { HoldAt = 0 }, screen => New(screen, "music").Wait(900).Push("Create and connect").Wait(300)),
        ("backups-folder", () => new Sample().WithBackups(), screen => screen.Menu(0).Pick("Backups…").Wait(300).Push("Another folder…").Wait(300)),
        ("close-while-working", () => new Sample { HoldAt = 0 }, screen => { New(screen, "music").Wait(900).Push("Create and connect").Wait(300); screen.Window.Close(); screen.Wait(300); }),
        ("commands", () => new(), screen => { CommandSearch.Open((MainWindow)screen.Window); screen.Wait(300); }),
        ("backups-own", () => { var pc = new Sample().WithBackups(); _ = pc.SetBackupsOf(Projects, Own); return pc; }, screen => screen.Menu(0).Pick("Backups…").Wait(300))
    ];

    private static Held Taken => new([new(7, 1, "smbd", "/projects", Began, Distribution: Ubuntu.Id)], [("CentOS-10", "/projects")], "/dev/sdd", Began, true, []);

    /// <summary>The question where to look. With a disk in the list it stands in the menu of the button that opens files.</summary>
    private static Screen Find(Screen screen)
    {
        _ = ((MainWindow)screen.Window).Find();
        return screen.Wait(300);
    }

    /// <summary>A folder that is on no PC.</summary>
    private static readonly string Gone = On("D", "Old disks");

    /// <summary>Type the folder of the search.</summary>
    private static void Folder(Screen screen, string folder) => screen.All<TextBox>().First(box => box.IsVisible).Text = folder;

    private static Screen Search(Screen screen, string where = "On this whole PC") => Find(screen).Push(where).Push("Search").Wait(500);

    private static Screen Look(Screen screen, params string[] files)
    {
        _ = ((MainWindow)screen.Window).LookInto(files);
        return screen.Wait(400);
    }

    private static bool IsOn(TestWindow window, string name) =>
        window.Steps.All<CheckBox>().Single(box => box.IsVisible && System.Windows.Automation.AutomationProperties.GetName(box) == name).IsChecked == true;

    /// <summary>
    /// Files are held over an element and let go there, in the two events with which Windows hands them over. That a real pointer brings them is a test of JSY Desktop, because it needs the desktop for itself.
    /// </summary>
    /// <returns>Whether the window took them.</returns>
    private static bool Drop(TestWindow window, UIElement over, params string[] files)
    {
        var held = Raise(DragDrop.PreviewDragOverEvent);
        if (!held.Handled || held.Effects == DragDropEffects.None) return false;
        Raise(DragDrop.PreviewDropEvent);
        window.Render();
        return true;

        DragEventArgs Raise(RoutedEvent what)
        {
            var args = (DragEventArgs)Activator.CreateInstance(typeof(DragEventArgs), System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic, null,
                [new DataObject(DataFormats.FileDrop, files), DragDropKeyStates.None, DragDropEffects.Copy | DragDropEffects.Move, over, new Point(5, 5)], null)!;
            args.RoutedEvent = what;
            over.RaiseEvent(args);
            return args;
        }
    }

    internal static Screen PageMenu(Screen screen)
    {
        screen.All<MenuButton>().First(menu => System.Windows.Automation.AutomationProperties.GetName(menu) == Lang.Say("list.menu") || Equals(menu.Content, Lang.Say("list.menu"))).Open();
        return screen.Wait(250);
    }

    /// <summary>A folder for the backups of one disk.</summary>
    private static string Projects => On("D", @"Disks\projects.vhdx");
    private static readonly string Own = On("E", @"Archive\Projects");

    private static Screen More(Screen screen, string words) => PageMenu(screen).Pick(words).Wait(400);

    /// <summary>A button of the bar for the ticked disks. The rows have one with the same words.</summary>
    private static Screen Several(Screen screen, string words)
    {
        var bar = screen.All<SelectionBar>().First(bar => bar.IsVisible);
        if (Parts<Button>(bar).FirstOrDefault(button => button.IsVisible && Equals(button.Content, Speech.Now(words))) is { } shown) shown.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        else
        {
            Parts<MenuButton>(bar).First(menu => menu.IsVisible).Open();
            screen.Wait(250).Pick(words);
        }
        return screen.Wait(400);
    }

    /// <summary>One of several buttons that say the same.</summary>
    private static void Press(Screen screen, string words, int place) =>
        screen.All<Button>().Where(button => Equals(button.Content, Speech.Now(words))).ElementAt(place).RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));

    private static void Ready(TestWindow window, int disks) => Until(window, () => Parts<ListBoxItem>(window.Window).Count() == disks, () => "The list did not come: " + Shown(window));
    private static void Says(TestWindow window, string words, string otherwise) => Until(window, () => Shown(window).Contains(words), () => $"{otherwise}: {Shown(window)}");
    private static void SaysNot(TestWindow window, string words, string otherwise) => Check(!Shown(window).Contains(words), $"{otherwise}: {Shown(window)}");
    private static bool Has(TestWindow window, string button, bool isOn = true) => window.Steps.All<Button>().Any(one => one.IsEnabled == isOn && (Equals(one.Content, button) || System.Windows.Automation.AutomationProperties.GetName(one) == button));
    private static DiskView Seen(Sample pc, string name) => pc.Look().Result.Overview.Disks.Single(view => Rows.Title(view.Disk) == name);

    private static (string Name, Action Work)[] FlowTests(Func<Sample, MainWindow> Window) =>
    [
        ("An empty list searches nothing and offers four ways to begin", () =>
        {
            var pc = new Sample { OnThisPc = Three }.Empty();
            using var window = new TestWindow(Window(pc));
            Says(window, "No disk in the list yet", "The first page is something else");
            foreach (string way in new[] { "Open disk files…", "Create a disk…", "Find disks…", "Restore a backup…" }) Check(Has(window, way), $"{way} is missing: {Shown(window)}");
            window.Wait(TimeSpan.FromMilliseconds(400));
            Equal(0, pc.Searches, "It searched by itself");
            SaysNot(window, "projects", "It shows a disk that nobody looked for");
        }),
        ("A search needs a folder that is there, and says what is wrong with another one", () =>
        {
            var pc = new Sample { OnThisPc = Three };
            using var window = new TestWindow(Window(pc));
            Find(window.Steps).Press("Search");
            Says(window, "Choose a folder", "It says nothing about a missing folder");
            Folder(window.Steps, Gone);
            window.Steps.Press("Search");
            Says(window, "This folder does not exist.", "It says nothing about a folder that is gone");
            Equal(0, pc.Searches, "It searched in no folder");
            window.Steps.Press("On this whole PC").Press("Search");
            Until(window, () => pc.Searches == 1, () => "The wrong folder still counts after another choice: " + Shown(window));
        }),
        ("A search looks only where the person says, and what it finds comes into the list only when it is added", () =>
        {
            var pc = new Sample { OnThisPc = Three }.Empty();
            using var window = new TestWindow(Window(pc));
            Says(window, "No disk in the list yet", "The first page is something else");
            Find(window.Steps).Press("On a drive").Press("Search");
            Says(window, "Choose a drive.", "It searches without a place");
            Equal(0, pc.Searches, "It searched without a place");
            window.Steps.Press("Drive E:, external").Press("Search");
            Says(window, "photos", "It does not find the disks of the drive");
            SaysNot(window, "projects", "It looked on another drive too");
            Equal(0, pc.Titles.Count(), "It added a disk by itself");
            window.Invoke("Add 2");
            Until(window, () => pc.Titles.Count() == 2, () => "They did not come into the list: " + Shown(window));
            Check(!Rows.IsShown(Seen(pc, "photos")), "It connected a disk that was only added");
        }),
        ("A search that is stopped keeps what it found and goes on where it was", () =>
        {
            var pc = new Sample { OnThisPc = Three, SearchHolds = 2 }.Empty();
            using var window = new TestWindow(Window(pc));
            Says(window, "No disk in the list yet", "The first page is something else");
            Search(window.Steps);
            Says(window, "What was found stays when you stop.", "Nobody says what a stop does");
            var screen = (MainWindow)window.Window;
            screen.ClosePanel();
            Find(window.Steps);
            Says(window, "Stop searching", "The running search is lost when its panel is closed");
            Equal(1, pc.Searches, "A second search began");
            window.Invoke("Stop searching");
            Says(window, "You stopped the search.", "It does not end");
            Says(window, "projects", "What was found is gone");
            SaysNot(window, "archive", "It speaks of a place where nobody looked");
            window.Invoke("Go on searching");
            Says(window, "archive", "It does not go on");
            SaysNot(window, "You stopped the search.", "It still says that it was stopped");
        }),
        ("Chosen files are only looked into, and each says what it is", () =>
        {
            var pc = new Sample();
            using var window = new TestWindow(Window(pc));
            Ready(window, 3);
            Look(window.Steps, Mixed);
            foreach (string words in new[] { "The app looked into them. Nothing was changed.", "Linux disk, 120 GB of 200 GB used", "Is in the list already", "A backup that this app made", "It has partitions", "Empty, not even prepared for Linux", "Allow…", "Put back…" })
                Says(window, words, $"\"{words}\" is missing");
            Equal(3, pc.Titles.Count(), "Looking added a disk");
            window.Invoke("Add 1 disk");
            Until(window, () => pc.Titles.Contains("music"), () => "It was not added: " + Shown(window));
            Check(!Rows.IsShown(Seen(pc, "music")), "Adding connected it");
        }),
        ("Two files of one disk are told apart, and only one of them comes into the list", () =>
        {
            var pc = new Sample();
            using var window = new TestWindow(Window(pc));
            Ready(window, 3);
            Look(window.Steps, Music, Later).Press("Compare two…").Wait(300);
            Says(window, "The same disk at two moments.", "It does not see that they belong together");
            Says(window, "music-later.vhdx is the later one.", "It does not say which one is newer");
            Look(window.Steps, Music, Later).Press("Add 2 disks").Wait(300);
            Equal(1, pc.Titles.Count(title => title.StartsWith("music")), "Two copies of one disk are in the list");
            Says(window, new Problem(new(WslDisks.End.Refused, Codes.Twin)).Message, "Nobody says why the second one stayed out");
        }),
        ("A file that is added and connected asks for its Linux and folder first", () =>
        {
            var pc = new Sample();
            using var window = new TestWindow(Window(pc));
            Ready(window, 3);
            Look(window.Steps, Music).Press("Add and connect…").Wait(500);
            Says(window, "How music connects", "It does not ask");
            Check(!Rows.IsShown(Seen(pc, "music")), "It is connected at a place that nobody chose");
            window.Invoke("Save and connect");
            Until(window, () => Rows.IsShown(Seen(pc, "music")), () => "It does not connect: " + Shown(window));
            Equal((false, "/music"), (Seen(pc, "music").Returns == true, Seen(pc, "music").Home.Folder), "It returns although nobody said so, or it is at another place");
        }),
        ("A file that was moved by hand can be pointed at, and its disk keeps its row", () =>
        {
            var pc = new Sample().Lost();
            using var window = new TestWindow(Window(pc));
            Ready(window, 3);
            Equal(WslDisks.State.FileMissing, Seen(pc, "projects").State, "It starts otherwise");
            window.Invoke("Find it… · projects");
            Says(window, "Where do you want to look?", "It searches before anybody said where");
            Check(Has(window, "Choose a file…"), "The file can be chosen only after a search: " + Shown(window));
            Look(window.Steps, On("E", @"Disks\projects.vhdx"));
            Says(window, "In your list it is still at", "Nothing says that the row follows");
            window.Steps.Press("Add to the list");
            Until(window, () => Seen(pc, "projects") is { State: not WslDisks.State.FileMissing } view && view.Disk.Path == On("E", @"Disks\projects.vhdx"), () => "The row did not follow: " + Shown(window));
            Equal(3, pc.Titles.Count(), "There is a second row");
        }),
        ("Files dropped on the window are looked into together, and a saved list among them hides none", () =>
        {
            using var window = new TestWindow(Window(new Sample()));
            Ready(window, 3);
            var page = Parts<ListBoxItem>(window.Window).First();
            Check(!Drop(window, page, On("D", "Letter.docx"), Music) && !Parts<FilesPanel>(window.Window).Any(), "A letter was taken: " + Shown(window));
            Check(Drop(window, page, Music, On("E", @"Disks\projects.vhdx"), On("D", "My disks.json")), "The window does not take the files");
            Until(window, () => Shown(window).Contains("My disks.json", StringComparison.Ordinal), () => "Nothing happened with the files: " + Shown(window));
            Says(window, "music.vhdx", "The first file is missing");
            Says(window, "List of disks", "It does not say what the list is");
            Equal(3, Parts<ListBoxItem>(window.Window).Count(), "A file was added by dropping it");
            window.Steps.Press("Bring them back…");
            Until(window, () => Parts<BringBackPanel>(window.Window).Any(), () => "The list does not open: " + Shown(window));
        }),
        ("A file that is no backup says so, and can be opened as a disk", () =>
        {
            using var window = new TestWindow(Window(new Sample()));
            Ready(window, 3);
            _ = ((MainWindow)window.Window).Restore(Music);
            Says(window, "No description lies beside this file.", "It is silent");
            Says(window, "Linux disk, ext4, healthy", "It does not say what the file is");
            window.Steps.Press("Use this file itself").Press("Go on");
            Until(window, () => Parts<ListBoxItem>(window.Window).Count() == 4, () => "The disk does not come into the list: " + Shown(window));
        }),
        ("Choices are saved without connecting", () =>
        {
            var pc = new Sample().WithoutChoice();
            using var window = new TestWindow(Window(pc));
            Ready(window, 3);
            Says(window, "Linux and folder aren't chosen yet", "The row does not say what is missing");
            window.Invoke("Connect… · archive");
            Says(window, "How archive connects", "It does not ask");
            window.Steps.Type("Folder in Linux", "/old").Wait(400).Press("Save");
            Until(window, () => Seen(pc, "archive").Home.Folder == "/old", () => "Nothing was saved: " + Shown(window));
            Check(!Rows.IsShown(Seen(pc, "archive")), "Saving connected it");
            Check(Seen(pc, "archive").Returns != true, "It returns although nobody said so");
        }),
        ("A folder that cannot be used is refused before anything happens", () =>
        {
            var pc = new Sample { Full = "/full", Line = "/line" };
            using var window = new TestWindow(Window(pc));
            Ready(window, 3);
            window.Steps.Menu(2).Item("Linux, folder and restart…").Wait(300);
            foreach (var (folder, words) in new[] { ("/full", "There are 12 files in it"), ("/etc", "This folder can't be used in Linux"), ("/line", "This folder belongs to Linux itself"), ("/photos", "photos is connected there") })
            {
                window.Steps.Type("Folder in Linux", folder).Wait(500);
                Says(window, words, $"Nothing warns about {folder}");
                window.Steps.Press("Save and connect").Wait(300);
                Check(!Rows.IsShown(Seen(pc, "archive")) && Seen(pc, "archive").Home.Folder == "/archive", $"It was connected at {folder}");
            }
            // What belongs to Linux itself never fits. A folder that another disk has today can be free on the day it counts.
            foreach (string folder in new[] { "/etc", "/line" })
            {
                window.Steps.Type("Folder in Linux", folder).Wait(500).Press("Save").Wait(300);
                Equal("/archive", Seen(pc, "archive").Home.Folder, $"{folder} belongs to Linux itself and was saved");
            }
            window.Steps.Type("Folder in Linux", "/photos").Wait(500).Press("Save");
            Until(window, () => Seen(pc, "archive").Home.Folder == "/photos", () => "It cannot be saved for later: " + Shown(window));
            Check(!Rows.IsShown(Seen(pc, "archive")), "Saving connected it");
        }),
        ("Once is only for once: the saved choice stays, and comes back when the disk is disconnected", () =>
        {
            var pc = new Sample();
            using var window = new TestWindow(Window(pc));
            Ready(window, 3);
            window.Steps.Menu(2).Item("Linux, folder and restart…").Wait(300).Press("Use it once").Type("Folder in Linux", "/look").Wait(400).Press("Connect once");
            Until(window, () => Seen(pc, "archive") is { Linux.Folder: "/look", IsOnce: true, Home.Folder: "/archive" }, () => "It is not connected for once: " + Shown(window));
            Says(window, "Connected for now", "The row does not say that it is only for now");
            window.Invoke("Disconnect · archive");
            Until(window, () => !Rows.IsShown(Seen(pc, "archive")), () => "It stays connected: " + Shown(window));
            Equal("/archive", Seen(pc, "archive").Home.Folder, "The saved choice is lost");
        }),
        ("What is connected for once can be kept like this", () =>
        {
            var pc = new Sample().Once();
            using var window = new TestWindow(Window(pc));
            Ready(window, 3);
            ((MainWindow)window.Window).ShowDiskOf(0);
            Says(window, "In Linux, for now", "The panel does not tell now and saved apart");
            Says(window, "/projects in Ubuntu-24.04", "The saved place is missing");
            window.Invoke("Keep it like this");
            Until(window, () => Seen(pc, "projects") is { IsOnce: false, Home.Folder: "/projects-test" }, () => "It was not kept: " + Shown(window));
        }),
        ("A disk whose Linux is gone waits, and another Linux is taken only when the person says so", () =>
        {
            var pc = new Sample().WithoutTheirLinux();
            using var window = new TestWindow(Window(pc));
            Ready(window, 4);
            Says(window, "Debian-12 isn't on this PC any more, so archive waits until you choose another Linux.", "The first line says something else");
            window.Invoke("Choose Linux…");
            Says(window, "Which Linux?", "It does not ask");
            window.Wait(TimeSpan.FromMilliseconds(600));
            Check(!Rows.IsShown(Seen(pc, "archive")) && Seen(pc, "archive").Home.Distribution == Debian.Id, "A Linux was taken that nobody chose");
            window.Steps.Press("CentOS-10").Press("Also for music").Press("Save and connect");
            Until(window, () => Seen(pc, "archive").Distribution?.Name == "CentOS-10" && Rows.IsShown(Seen(pc, "archive")), () => "It does not connect there: " + Shown(window));
            Until(window, () => Seen(pc, "music").Home.Distribution == CentOS.Id, () => "The second one was forgotten: " + Shown(window));
        }),
        ("A disk that WSL still holds is not called free, and the app goes on until it is", () =>
        {
            var pc = new Sample { HoldsFor = 2 }.WithoutPrograms();
            using var window = new TestWindow(Window(pc));
            Ready(window, 3);
            window.Invoke("Disconnect · projects");
            Says(window, "Windows can't have projects yet.", "It does not say that the file is still held");
            SaysNot(window, "projects is free.", "It is called free");
            window.Invoke("Try again");
            Until(window, () => pc.HoldsFor == 1, () => "It does not try: " + Shown(window));
            Until(window, () => Has(window, "Try again"), () => "The next try is not offered: " + Shown(window));
            window.Invoke("Try again");
            Says(window, "projects is free.", "It does not see that the disk is free");
        }),
        ("What holds a disk is looked at without changing anything", () =>
        {
            var pc = new Sample { Because = Taken }.Stuck();
            using var window = new TestWindow(Window(pc));
            Ready(window, 3);
            window.Invoke("Free it…");
            Says(window, "Find out why…", "It offers no diagnosis");
            window.Invoke("Find out why…");
            Says(window, "smbd", "The program is not named");
            Says(window, "CentOS-10", "The other Linux is not named");
            Says(window, "This only looks. No Linux starts for it, and nothing changes.", "It does not say that it only looks");
            Check(Rows.IsStuck(Seen(pc, "projects")), "The disk changed by looking");
        }),
        ("A restart of WSL frees a disk that it held, and does not connect it again", () =>
        {
            var pc = new Sample().Stuck().Sleeping("CentOS-10");
            using var window = new TestWindow(Window(pc));
            Ready(window, 3);
            window.Invoke("Free it…");
            Says(window, "Restart WSL…", "It offers no way out");
            // It was started since the window looked. Its programs are closed too, so the question has to name it.
            pc.Start(CentOS.Id).Wait();
            window.Invoke("Restart WSL…");
            Says(window, "projects is free afterwards and stays disconnected.", "The question promises something else");
            Says(window, "Every program that runs in Ubuntu-24.04 and CentOS-10 is closed.", "It does not name a Linux whose programs it closes");
            window.Invoke("Restart WSL");
            Says(window, "projects is free.", "Nobody says that it is free");
            Check(!Rows.IsShown(Seen(pc, "projects")), "It is connected again");
        }),
        ("Disks that did not come back are named and can be connected now, and one that cannot says why", () =>
        {
            var pc = new Sample().Late();
            using var window = new TestWindow(Window(pc));
            Ready(window, 3);
            More(window.Steps, "After a restart…");
            Says(window, "archive didn't come back when Linux started.", "It does not say that one is missing");
            pc.Refuses = Codes.Timeout;
            window.Invoke("Connect them now");
            Says(window, "1 disk didn't come back", "A failure is not told");
            pc.Refuses = "";
            window.Invoke("Connect them now");
            Until(window, () => Rows.IsShown(Seen(pc, "archive")), () => "It does not connect: " + Shown(window));
            Says(window, "1 disk is connected again.", "It does not say that it worked");
        }),
        ("A pause keeps every switch and changes nothing that is connected", () =>
        {
            var pc = new Sample();
            using var window = new TestWindow(Window(pc));
            Ready(window, 3);
            More(window.Steps, "After a restart…").Press("Pause all");
            Says(window, "Paused since", "The pause is not shown");
            Check(Rows.IsShown(Seen(pc, "photos")) && Seen(pc, "photos").Returns == true, "The pause disconnected a disk or changed its switch");
            ((MainWindow)window.Window).ClosePanel();
            Says(window, "After a restart nothing comes back, because you paused that.", "The first line hides the pause");
            More(window.Steps, "After a restart…").Press("Go on");
            Until(window, () => pc.Look().Result.Overview.Pause.Since is null && Has(window, "Pause all"), () => "It does not go on: " + Shown(window));
        }),
        ("The limits of WSL take what was typed, refuse what this PC does not have, and say when another program was faster", () =>
        {
            var pc = new Sample();
            using var window = new TestWindow(Window(pc));
            Ready(window, 3);
            window.Steps.Press("Settings").Wait(300).Press("Set limits…").Wait(300);
            window.Steps.Type("Memory in GB", "64").Wait(200).Press("Save").Wait(300);
            Says(window, "Write a whole number from 1 to 32", "It takes more memory than this PC has");
            Equal("8GB", pc.Limits!.Memory, "A wrong number was written");
            window.Steps.Type("Memory in GB", "12").Type("Swap in GB", "0").Press("The same network as Windows").Press("Save");
            Until(window, () => Shown(window).Contains("Saved."), () => "It does not say that it is saved: " + Shown(window));
            Equal(new Limits("12GB", null, "0", "mirrored"), pc.Limits, "Something else was written");
            pc.Fails = ("limits", Codes.SettingsChanged);
            window.Steps.Type("Memory in GB", "").Press("Save");
            Until(window, () => Shown(window).Contains("Another program has changed the same value"), () => "The refusal is not told: " + Shown(window));
            pc.Limits = null;
            window.Steps.Press("Settings").Wait(300).Press("Set limits…").Wait(300);
            Says(window, "so it changes nothing there", "It offers to change a file that it cannot read");
            window.Steps.Press("Open the file by hand").Wait(100);
            Equal(1, pc.Opened, "The file does not open");
        }),
        ("A disk that is closed for the account opens with one question, and the access goes back", () =>
        {
            var pc = new Sample { Protected = 2 }.WithRareStates();
            using var window = new TestWindow(Window(pc));
            Ready(window, 11);
            string mail = On("D", @"Disks\mail.vhdx");
            ((MainWindow)window.Window).ShowDisk(mail);
            window.Wait(TimeSpan.FromMilliseconds(300));
            window.Steps.Press("Give access…").Wait(300);
            Says(window, "The files keep their owner", "The panel does not say what stays");
            Equal(WslDisks.State.Closed, Seen(pc, "mail").State, "Opening the panel changed something");
            window.Steps.Press("Give access");
            Until(window, () => Shown(window).Contains("can use every file on mail"), () => "It does not say that it is done: " + Shown(window));
            Says(window, "2 files stayed as they were", "What was left is not told");
            Equal(WslDisks.State.Connected, Seen(pc, "mail").State, "The disk is still closed");
            ((MainWindow)window.Window).ShowDisk(mail);
            window.Wait(TimeSpan.FromMilliseconds(300));
            window.Steps.Press("Take it back…").Wait(300).Press("Take it back");
            Until(window, () => Shown(window).Contains("has the rights it had before"), () => "It does not say that the access is gone: " + Shown(window));
            Equal(WslDisks.State.Closed, Seen(pc, "mail").State, "The access is still there");
        }),
        ("Automatic backups are turned on, changed and off, and one that fails is told at the top", () =>
        {
            var pc = new Sample();
            using var window = new TestWindow(Window(pc));
            Ready(window, 3);
            var app = (MainWindow)window.Window;
            app.ShowDisk(app.Disks[0].Path);
            _ = app.Backups(app.Disks[0]);
            Until(window, () => Shown(window).Contains("Automatic backups"), () => "The backups do not say that there are automatic ones: " + Shown(window));
            window.Steps.Press("Turn on…").Wait(300);
            Equal(null, pc.PlanOf("projects"), "Opening the panel turned them on");
            window.Steps.Press("Every day").Press("Turn on");
            Until(window, () => Shown(window).Contains("Automatic backups: Every day"), () => "It does not say that they are on: " + Shown(window));
            Equal((1, 3), (pc.PlanOf("projects")!.Days, pc.PlanOf("projects")!.Keep), "Something else was kept");
            window.Steps.Press("Change…").Wait(300).Press("Turn off");
            Until(window, () => pc.PlanOf("projects") is null, () => "They stay on: " + Shown(window));
            pc = new Sample().WithPlan(0, new(On("E", @"Backups"), 7, 3, DateTimeOffset.Now) { Code = Codes.DriveMissing, WaitsSince = DateTimeOffset.Now });
            using var late = new TestWindow(Window(pc));
            Until(late, () => Shown(late).Contains("The automatic backup of projects can't be made"), () => "Nobody hears of a backup that fails: " + Shown(late));
        }),
        ("A PC without WSL or without a Linux gets both from here", () =>
        {
            foreach (var (lacks, button, comes, says) in new (Wsl, string, Wsl?, string)[]
            {
                (Wsl.Missing, "Install WSL and Ubuntu", Wsl.NeedsRestart, "Restart Windows once"), (Wsl.TooOld, "Update WSL", Wsl.Ready, "New disk"),
                (Wsl.NoLinux, "Install Ubuntu", Wsl.Ready, "New disk"), (Wsl.NoLinux, "Install Ubuntu", null, "ended without installing it")
            })
            {
                var pc = new Sample { Wsl = lacks, Gets = comes }.Empty();
                using var window = new TestWindow(Window(pc));
                window.Wait(TimeSpan.FromMilliseconds(300));
                window.Steps.Press(button).Wait(200);
                Says(window, "The window of WSL is open", "It does not say where it goes on");
                pc.Got.SetResult();
                Until(window, () => Shown(window).Contains(says) && !Shown(window).Contains("The window of WSL is open"), () => $"After {lacks} it does not say {says}: {Shown(window)}");
            }
        }),
        ("A new version is looked for only when the person wants it, and a start without internet says nothing", () =>
        {
            var pc = new Sample { Newer = "1.0.1" };
            using (var window = new TestWindow(Window(pc)))
            {
                Ready(window, 3);
                Equal(0, pc.VersionLooks, "It asked GitHub without a word of the person");
                window.Steps.Press("Settings").Wait(300).Press("Look now").Wait(300);
                Says(window, "Version 1.0.1 is there.", "The new version is not told");
                window.Steps.Press("Look for a new version when the app opens").Wait(200);
                Check(pc.Preferences.LooksForVersions, "The switch is not kept");
            }
            (pc.HasInternet, pc.HasBegun) = (false, false);
            using (var window = new TestWindow(Window(pc)))
            {
                Ready(window, 3);
                window.Wait(TimeSpan.FromMilliseconds(400));
                Equal(2, pc.VersionLooks, "It does not look when the app opens");
                SaysNot(window, "GitHub didn't answer", "A start without internet complains");
                window.Steps.Press("Settings").Wait(300).Press("Look now").Wait(300);
                Says(window, "GitHub didn't answer", "The person who pressed hears nothing");
            }
        }),
        ("The switch that keeps Linux awake shows what is true, also when it could not be changed", () =>
        {
            var pc = new Sample { Fails = ("awake", Codes.Settings) };
            using var window = new TestWindow(Window(pc));
            Ready(window, 3);
            More(window.Steps, "After a restart…").Press("For every Linux on this PC").Wait(400);
            Equal(false, pc.KeepsRunning, "It was changed all the same");
            Says(window, new Problem(new(WslDisks.End.Refused, Codes.Settings)).Message, "The refusal is not told");
            Check(window.Steps.All<CheckBox>().Single(box => System.Windows.Automation.AutomationProperties.GetName(box) == "For every Linux on this PC").IsChecked == false, "The switch says that it is on");
            pc.Fails = null;
            window.Steps.Press("For every Linux on this PC").Wait(400);
            Equal(true, pc.KeepsRunning, "It cannot be turned on");
        }),
        ("A new disk returns only when the person says so, and can be made without connecting it", () =>
        {
            var pc = new Sample();
            using var window = new TestWindow(Window(pc));
            Ready(window, 3);
            New(window.Steps, "music").Press("Create and connect");
            Says(window, "music is ready at /music in Ubuntu-24.04.", "It was not made");
            Check(Rows.IsShown(Seen(pc, "music")) && Seen(pc, "music").Returns != true, "It returns although nobody said so");
            New(window.Steps, "films").Press("Connect it when it is ready").Wait(300).Press("Create the disk");
            Says(window, "films is ready. It is in the list and not connected.", "It was not made without connecting");
            Check(!Rows.IsShown(Seen(pc, "films")), "It is connected all the same");
        }),
        ("A disk that is new comes into view, also at the end of a long list", () =>
        {
            using var window = new TestWindow(Window(new Sample().WithMany()));
            // Only the rows in sight are drawn, so they cannot be counted.
            Says(window, "6 of 15 disks are connected.", "The list did not come");
            ListBoxItem? Row() => Parts<ListBoxItem>(window.Window).FirstOrDefault(row => Parts<TextBlock>(row).Any(text => text.Text == "films"));
            New(window.Steps, "films").Press("Create and connect");
            Says(window, "films is ready at /films in Ubuntu-24.04.", "It was not made");
            var list = Parts<ListBox>(window.Window).First(list => list.Items.Count > 10);
            Until(window, () => Row() is { IsSelected: true } row && row.TranslatePoint(new(0, row.ActualHeight), list).Y <= list.ActualHeight + 1 && row.TranslatePoint(new(), list).Y >= -1, () => "The new disk is out of sight");
        }),
        ("A new disk that is stopped leaves nothing, and a folder with files stops it before anything is made", () =>
        {
            var pc = new Sample { Full = "/music", Pace = TimeSpan.FromMilliseconds(700) };
            using var window = new TestWindow(Window(pc));
            Ready(window, 3);
            New(window.Steps, "music").Wait(900).Press("Create and connect").Wait(300);
            Says(window, "There are 12 files in it", "Nothing warns about the folder");
            Check(!pc.Titles.Contains("music"), "The disk was made for a folder that it cannot use");
            window.Steps.Type("Folder in Linux", "/songs").Wait(900).Press("Create and connect");
            Until(window, () => Has(window, "Stop"), () => "It cannot be stopped: " + Shown(window));
            window.Invoke("Stop");
            Says(window, "Stopped. Nothing is left of the new disk.", "It does not stop");
            Check(!pc.Titles.Contains("music"), "Something is left");
        }),
        ("After a refusal the new disk can be tried again at once, also while the list still looks", () =>
        {
            var (pc, late) = (new Sample { Fails = ("create", Codes.Python), Manager = "" }, new TaskCompletionSource());
            using var window = new TestWindow(Window(pc));
            Ready(window, 3);
            New(window.Steps, "music").Wait(300);
            pc.Held = late.Task;
            window.Steps.Press("Create and connect");
            Says(window, "sudo apt install python3", "It does not say what is missing");
            window.Steps.Press("Create and connect");
            Until(window, () => pc.Titles.Contains("music"), () => "The second press did nothing: " + Shown(window));
            late.SetResult();
        }),
        ("The first disk comes into the list as soon as it is made, beside the panel that made it", () =>
        {
            var pc = new Sample().Empty();
            using var window = new TestWindow(Window(pc));
            Says(window, "No disk in the list yet", "The first page is something else");
            window.Steps.Press("Create a disk…").Wait(300).Press("Create and connect");
            Says(window, "is ready at", "It is not made");
            Until(window, () => window.Steps.All<ListBoxItem>().Any(row => row.IsVisible && Parts<TextBlock>(row).Any(text => text.Text.Contains("Connected"))), () => "It is not in the list: " + Shown(window));
            SaysNot(window, "No disk in the list yet", "The first page still says that there is none");
        }),
        ("A look that began before the disk was made and ends after it does not take the disk out of the list again", () =>
        {
            var pc = new Sample().Empty();
            using var window = new TestWindow(Window(pc));
            Says(window, "No disk in the list yet", "The first page is something else");
            var late = new TaskCompletionSource();
            pc.Held = late.Task;
            _ = ((MainWindow)window.Window).Refresh();
            window.Steps.Press("Create a disk…").Wait(300).Press("Create and connect");
            Says(window, "is ready at", "It is not made");
            bool IsThere() => window.Steps.All<ListBoxItem>().Any(row => row.IsVisible && Parts<TextBlock>(row).Any(text => text.Text.Contains("Connected")));
            Until(window, IsThere, () => "It is not in the list: " + Shown(window));
            late.SetResult();
            window.Wait(TimeSpan.FromMilliseconds(300));
            Check(IsThere(), "The old answer took it away: " + Shown(window));
        }),
        ("A new disk has a free name from the start, and a name that is taken is refused", () =>
        {
            var pc = new Sample();
            using var window = new TestWindow(Window(pc));
            Ready(window, 3);
            window.Steps.Push("New disk").Wait(300);
            var name = window.Steps.All<TextBox>().First(box => box.IsVisible);
            Check(name.Text.Length > 0 && !pc.Titles.Contains(name.Text), "No free name is proposed: " + name.Text);
            Equal(name.Text, name.SelectedText, "Writing another name does not replace it");
            name.Text = "photos";
            window.Steps.Wait(300).Press("Create and connect").Wait(300);
            Equal(3, pc.Titles.Count(), "A second disk took a name that is taken");
            Says(window, "photos is a disk already, on drive E:", "Nothing says why");
        }),
        ("A folder for backups counts for one time, for one disk or for all, as the person says", () =>
        {
            var pc = new Sample().WithBackups().WithoutPrograms();
            using var window = new TestWindow(Window(pc));
            Ready(window, 3);
            string all = pc.Preferences.Backups, disk = Projects, other = Seen(pc, "photos").Disk.Path;
            void To(string which)
            {
                window.Steps.Menu(0).Pick("Backups…").Wait(300).Push("Another folder…").Wait(300);
                window.Steps.All<TextBox>().First(box => box.IsVisible).Text = Own;
                window.Steps.Wait(900).Press(which).Wait(100).Press("Back up now");
                Until(window, () => pc.Look().Result.Overview.Disks.Length == 3 && Has(window, "Show all backups"), () => $"{which}: it was not backed up: " + Shown(window));
            }
            To("Only this time");
            Equal((all, all), (pc.BackupsOf(disk), pc.Preferences.Backups), "Once changed what is set");
            To("Always for projects");
            Equal((Own, all), (pc.BackupsOf(disk), pc.Preferences.Backups), "It does not count for this disk alone");
            Equal(all, pc.BackupsOf(other), "It counts for another disk too");
            window.Steps.Menu(0).Pick("Backups…").Wait(300).Press($"Use the folder of all disks, {all}").Wait(300);
            Equal(all, pc.BackupsOf(disk), "Nothing leads back");
            To("For all disks");
            Equal((Own, Own), (pc.BackupsOf(other), pc.Preferences.Backups), "It does not count for all");
        }),
        ("What is set for new disks is what the next one gets", () =>
        {
            var pc = new Sample();
            using var window = new TestWindow(Window(pc));
            Ready(window, 3);
            window.Invoke("Settings");
            Check(!pc.Preferences.Returns, "New disks return although nobody said so");
            window.Steps.Press("Connect it again after a restart").Wait(200);
            Check(pc.Preferences.Returns, "The setting is not kept");
            New(window.Steps, "music").Press("Create and connect");
            Until(window, () => pc.Titles.Contains("music") && Seen(pc, "music").Returns == true, () => "The new disk does not follow it: " + Shown(window));
        }),
        ("The menu of the page looks again and shows what changed outside", () =>
        {
            var pc = new Sample();
            using var window = new TestWindow(Window(pc));
            Ready(window, 3);
            pc.WithoutDrive("E");
            window.Steps.Wait(300);
            SaysNot(window, "Drive E: isn't plugged in", "It is shown before anybody looked");
            More(window.Steps, "Look again");
            Says(window, "Drive E: isn't plugged in", "It still shows the old state");
        }),
        ("The details of a disk open its folder, and their switch is saved also without a click", () =>
        {
            var pc = new Sample();
            using var window = new TestWindow(Window(pc));
            Ready(window, 3);
            Chosen(window.Steps, 0);
            Equal(true, Seen(pc, "projects").Returns, "It starts otherwise");
            // A screen reader changes a switch without a press on the mouse or a key.
            window.Toggle("Connect it again after a restart");
            Until(window, () => Seen(pc, "projects").Returns == false, () => "The switch moved and nothing was saved: " + Shown(window));
            window.Invoke("Open the folder");
            Check(pc.Shown.Any(place => place.Contains("Ubuntu-24.04") && place.Contains("projects")), "It opens something else: " + string.Join(", ", pc.Shown));
        }),
        ("Both folders go back to the first ones, and that can be taken back", () =>
        {
            var pc = new Sample();
            pc.Preferences = pc.Preferences with { Disks = Own };
            using var window = new TestWindow(Window(pc));
            Ready(window, 3);
            window.Invoke("Settings");
            window.Invoke("Go back");
            Until(window, () => pc.Preferences.Disks == pc.First.Disks && pc.Preferences.Backups == pc.First.Backups, () => "A folder is still another one: " + Shown(window));
            Says(window, "Both folders are the first ones again.", "Nothing says what happened");
            window.Invoke("Undo");
            Until(window, () => pc.Preferences.Disks == Own && pc.Preferences.Backups == pc.First.Backups, () => "It cannot be taken back: " + Shown(window));
        }),
        ("The settings lead to new releases, and the place of the window is forgotten when the person says so", () =>
        {
            using var window = new TestWindow(Window(new()));
            Ready(window, 3);
            window.Invoke("Settings");
            window.Steps.Press("Look now").Wait(300);
            Check(Shown(window).Contains("You have the newest version") && Has(window, "See new releases"), "Nothing leads to the versions: " + Shown(window));
            var app = ((MainWindow)window.Window).App;
            Check(app.RemembersPlace, "It starts otherwise");
            window.Toggle("Remember the size and place of the window");
            Until(window, () => !app.RemembersPlace, () => "The place is still kept: " + Shown(window));
            window.Toggle("Remember the size and place of the window");
            Until(window, () => app.RemembersPlace, () => "It cannot be turned on again: " + Shown(window));
        }),
        ("Help names the version and the licences, and every licence is there without the internet", () =>
        {
            using var window = new TestWindow(Window(new()));
            Ready(window, 3);
            window.Invoke("Help");
            Until(window, () => Shown(window).Contains("Your disks"), () => "Help did not open: " + Shown(window));
            window.Steps.Press("All subjects");
            Until(window, () => Shown(window).Contains("Version and licences"), () => "It is not among the subjects: " + Shown(window));
            window.Steps.Press("Version and licences");
            Until(window, () => Written(window).Contains(((MainWindow)window.Window).App.Options.Version), () => "The version is missing: " + Written(window));
            foreach (string part in new[] { ".NET Runtime", "Windows Presentation Foundation", "JSY Desktop", "IBM Plex" }) Check(Written(window).Contains(part), $"The licence of {part} is not named: {Written(window)}");
        }),
        ("The look and the size of the text change at once, and go back to the first state", () =>
        {
            using var window = new TestWindow(Window(new()));
            Ready(window, 3);
            window.Invoke("Settings");
            Says(window, "Version ", "Nothing says which version this is");
            foreach (string line in new[] { "Language", "New disks go to" }) Says(window, line, "It is not among the settings");
            var app = ((MainWindow)window.Window).App;
            var (look, text) = (app.Look, app.TextSize);
            void Choose(string name, string words)
            {
                var box = window.Steps.All<ComboBox>().Single(box => System.Windows.Automation.AutomationProperties.GetName(box) == name);
                box.SelectedIndex = box.Items.Cast<object>().ToList().FindIndex(item => $"{item}".Contains(words) || item is ContentControl { Content: string said } && said == words);
            }
            Choose("Look", "Dark");
            Until(window, () => app.Look == Appearance.Dark, () => $"The look is {app.Look}");
            Choose("Text size", "150");
            Until(window, () => app.TextSize == 1.5, () => $"The size is {app.TextSize}");
            window.Invoke("Reset");
            Until(window, () => (app.Look, app.TextSize) == (app.Options.Look, 0d), () => $"It stays {app.Look} and {app.TextSize}");
            (app.Look, app.TextSize) = (look, text);
        }),
        ("Help opens with the subject of what is open, and a command is found by its name", () =>
        {
            using var window = new TestWindow(Window(new()));
            Ready(window, 3);
            window.Invoke("New disk");
            window.Invoke("Help");
            Says(window, "A new disk", "Help tells of something else");
            ((MainWindow)window.Window).ClosePanel();
            CommandSearch.Open((MainWindow)window.Window);
            window.Steps.Wait(300);
            // It floats over the window and is no part of its tree.
            var sheet = Parts<System.Windows.Controls.Primitives.Popup>(window.Window).Single(popup => popup.IsOpen).Child;
            Parts<SearchField>(sheet).Single().Text = "after a rest";
            window.Steps.Wait(200);
            Equal("After a restart…", string.Join(", ", Parts<TextBlock>(sheet).Where(text => text.IsVisible && text.Text.StartsWith("After")).Select(text => text.Text)), "The command is not found");
            CommandSearch.Open((MainWindow)window.Window);
        }),
        ("The window asks before it closes while something runs, and can stay", () =>
        {
            var pc = new Sample { HoldAt = 0 };
            using var window = new TestWindow(Window(pc));
            Ready(window, 3);
            New(window.Steps, "music").Wait(900).Press("Create and connect");
            Until(window, () => Has(window, "Stop"), () => "It does not begin: " + Shown(window));
            window.Window.Close();
            window.Steps.Wait(300);
            Check(window.Window.IsVisible, "It closed in the middle of the work");
            window.Invoke("Keep the window open");
            Check(window.Window.IsVisible, "It closed although the person stays");
            ((MainWindow)window.Window).Jobs.Active.Single().Stop();
            Until(window, () => ((MainWindow)window.Window).Jobs.Active.Count == 0, () => "It does not stop: " + Shown(window));
        }),
        ("Backups on the drive of the disk are named as no protection against its loss", () =>
        {
            using var window = new TestWindow(Window(new Sample().WithBackups(isApart: false)));
            Ready(window, 3);
            window.Steps.Menu(0).Pick("Backups…").Wait(300);
            Says(window, "If the drive breaks, they are gone with the disk.", "Nobody warns");
        }),
        ("The search and the filters come with the fifth disk, and ticks with the second", () =>
        {
            using (var few = new TestWindow(Window(new Sample().WithEmptyDisk())))
            {
                Ready(few, 4);
                Check(few.Steps.All<CheckBox>().Count() == 5 && !few.Steps.All<TextBox>().Any(), "Four disks need no search, and each has its tick below the one for all");
            }
            var pc = new Sample().WithMany();
            using var window = new TestWindow(Window(pc));
            Until(window, () => Parts<ListBoxItem>(window.Window).Count() > 4, () => "The list did not come: " + Shown(window));
            window.Steps.All<TextBox>().First().Text = "photos";
            Until(window, () => window.Steps.All<ListBoxItem>().Count(row => row.Focusable) < pc.Titles.Count() && Shown(window).Contains("photos"), () => "The search finds nothing or everything: " + Shown(window));
            window.Steps.All<TextBox>().First().Text = "nowhere";
            Until(window, () => window.Steps.All<ListBoxItem>().All(row => !row.Focusable), () => "It shows disks that do not fit: " + Shown(window));
            Says(window, "Nothing fits the search or the filters.", "The empty list says nothing");
            window.Invoke("Clear search");
            Until(window, () => window.Steps.All<ListBoxItem>().Any(row => row.Focusable), () => "The disks do not come back: " + Shown(window));
        }),
        ("Several disks are disconnected one after another, and one that a program uses stays and says so", () =>
        {
            var pc = new Sample().WithMany();
            using var window = new TestWindow(Window(pc));
            Until(window, () => Parts<ListBoxItem>(window.Window).Count() > 4, () => "The list did not come: " + Shown(window));
            Several(window.Steps.Tick(0, 1), "Disconnect");
            Says(window, "Some of them are in use.", "Nobody says that one is used");
            window.Invoke("Disconnect 2 disks");
            Says(window, "1 disk is disconnected.", "The free one stays");
            Says(window, "1 disk stayed as it was.", "The used one is not named");
            Check(Rows.IsShown(Seen(pc, "projects")) && !Rows.IsShown(Seen(pc, "photos")), "The wrong one was disconnected");
        }),
        ("Ticked disks are connected one after another, and one that cannot be says what helps", () =>
        {
            var pc = new Sample().WithMany().WithGroup("Travel", 2, 4).WithoutChoice();
            using var window = new TestWindow(Window(pc));
            Until(window, () => Parts<ListBoxItem>(window.Window).Count() > 4, () => "The list did not come: " + Shown(window));
            Several(window.Steps.Tick(0, 1), "Connect");
            Says(window, "1 disk is connected.", "The good one is not named");
            Says(window, "1 disk stayed as it was.", "The other one is not named");
            Check(Rows.IsShown(Seen(pc, "photos-and-videos-of-the-family")) && !Rows.IsShown(Seen(pc, "archive")), "The wrong one was connected");
        }),
        ("A group is made in the menu of a disk, has its heading, and one press connects it", () =>
        {
            var pc = new Sample();
            using var window = new TestWindow(Window(pc));
            Ready(window, 3);
            Check(!Has(window, "Groups"), "There is a button for groups that nobody has");
            window.Steps.Menu(2).Pick("Group…").Wait(300);
            window.Steps.Press("Save").Wait(200);
            Says(window, "Give the group a name.", "A group without a name is taken");
            window.Steps.All<TextBox>().Last().Text = "Travel";
            window.Steps.Press("Save");
            Until(window, () => Has(window, "Groups"), () => "The group does not come: " + Shown(window));
            Equal("Travel", Seen(pc, "archive").Disk.Group, "Another group was kept");
            window.Invoke("Groups");
            Says(window, "0 of 1 disk connected", "The panel does not count");
            window.Steps.All<Button>().Last(button => Equals(button.Content, "Connect") && button.IsVisible).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Until(window, () => Rows.IsShown(Seen(pc, "archive")), () => "The group is not connected: " + Shown(window));
        }),
        ("A disk is connected when the app opens, once, and not while everything is paused", () =>
        {
            var pc = new Sample();
            using (var window = new TestWindow(Window(pc)))
            {
                Ready(window, 3);
                window.Steps.Menu(2).Pick("Linux, folder and restart…").Wait(400);
                window.Toggle("Connect it when this app opens");
                window.Steps.Press("Save").Wait(300);
                Check(Seen(pc, "archive").Disk.Opens && !Rows.IsShown(Seen(pc, "archive")), "The choice is not kept, or it was connected at once");
            }
            // The same start in another language.
            using (var window = new TestWindow(Window(pc)))
            {
                Ready(window, 3);
                window.Steps.Wait(600);
                Check(!Rows.IsShown(Seen(pc, "archive")), "A window in another language connects it");
            }
            pc.Paused().HasBegun = false;
            using (var window = new TestWindow(Window(pc)))
            {
                Ready(window, 3);
                window.Steps.Wait(600);
                Check(!Rows.IsShown(Seen(pc, "archive")), "It is connected although everything is paused");
            }
            pc.Resumed().HasBegun = false;
            using (var window = new TestWindow(Window(pc)))
                Until(window, () => Rows.IsShown(Seen(pc, "archive")), () => "It is not connected at the start: " + Shown(window));
        }),
        ("A shortcut connects its disks in the window that is open, and a name that fits nothing connects none", () =>
        {
            var pc = new Sample { Order = new(["archive"], false) };
            using var window = new TestWindow(Window(pc));
            Until(window, () => Rows.IsShown(Seen(pc, "archive")), () => "The disk of the shortcut is not connected: " + Shown(window));
            window.Steps.Menu(2).Pick("Make a shortcut…").Wait(300);
            window.Steps.All<TextBox>().Last().Text = "Taken";
            window.Steps.Press("Create the shortcut").Wait(200);
            Says(window, "The desktop has a shortcut with this name.", "It writes over another shortcut, or says nothing");
            window.Steps.All<TextBox>().Last().Text = "My archive";
            window.Steps.Press("Create the shortcut").Wait(200);
            Equal("My archive>--connect \"archive\"", pc.Shown.Last(), "The shortcut asks for something else");
        }),
        ("A shortcut whose disk left the list connects nothing and says so", () =>
        {
            var pc = new Sample { Order = new(["nobody"], false) };
            using var window = new TestWindow(Window(pc));
            Ready(window, 3);
            window.Steps.Wait(600);
            Check(!Rows.IsShown(Seen(pc, "archive")), "It connects another disk");
            Says(window, "nobody", "It does not say what is missing");
        }),
        ("A disk that something else connected becomes one of the list, and only its own file is taken", () =>
        {
            var pc = new Sample().WithStrangers();
            using var window = new TestWindow(Window(pc));
            Ready(window, 3);
            More(window.Steps, "Disks in Linux…");
            Says(window, "Something else connected it", "It is not named");
            Says(window, "The disk of Ubuntu-24.04 itself", "The own disk of Linux is not told apart");
            Press(window.Steps, "Keep…", 1);
            Says(window, "The app didn't find its file", "It claims to know the file");
            Check(IsOn(window, "Connect it again after a restart"), "It came back until now, and keeping it would end that");
            // The field looks for a real file.
            string wrong = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"wrong-{Environment.ProcessId}.vhdx");
            System.IO.File.WriteAllText(wrong, "");
            try
            {
                window.Steps.All<TextBox>().First(box => box.IsVisible).Text = wrong;
                window.Steps.Wait(400).Press("Keep it").Wait(400);
            }
            finally { System.IO.File.Delete(wrong); }
            Says(window, new Problem(new(WslDisks.End.Refused, Codes.Changed)).Message, "The wrong file is not refused");
            Equal(3, pc.Titles.Count(), "The wrong file came into the list");
            ((MainWindow)window.Window).ClosePanel();
            More(window.Steps, "Disks in Linux…").Press("Keep…").Wait(400);
            Check(!IsOn(window, "Connect it again after a restart"), "A disk that did not come back is changed unasked");
            window.Steps.Press("Keep it");
            Until(window, () => pc.Titles.Contains("music") && Rows.IsShown(Seen(pc, "music")), () => "It did not come into the list: " + Shown(window));
        }),
        ("An empty list names the disks that Linux uses already, and leads to them", () =>
        {
            var pc = new Sample().Empty();
            using var window = new TestWindow(Window(pc));
            Until(window, () => Has(window, "Find disks…"), () => "The ways to begin do not come: " + Shown(window));
            Check(!Has(window, "Disks in Linux…"), "It offers disks that are not there");
            pc.WithStrangers();
            window.Press(System.Windows.Input.Key.F5);
            Until(window, () => Shown(window).Contains("2 disks are connected already and aren't in this list"), () => "It does not name them: " + Shown(window));
            Equal(0, pc.Searches, "It searched for them");
            window.Steps.Push("Disks in Linux…").Wait(400);
            Says(window, "Something else connected it", "The way leads somewhere else");
        }),
        ("A Linux that sleeps is started only by its button, and one that does not answer says so", () =>
        {
            var pc = new Sample().Sleeping("CentOS-10");
            using var window = new TestWindow(Window(pc));
            Ready(window, 3);
            More(window.Steps, "Disks in Linux…");
            Says(window, "CentOS-10", "It is not named");
            Check(pc.Look().Result.Overview.Distributions.Single(view => view.Distribution.Id == CentOS.Id).Distribution.Running == false, "Looking started it");
            window.Invoke("Start and check");
            Until(window, () => pc.Look().Result.Overview.Distributions.Single(view => view.Distribution.Id == CentOS.Id).Distribution.Running == true, () => "It does not start: " + Shown(window));
            Until(window, () => !Has(window, "Start and check"), () => "It still offers to start it: " + Shown(window));
            // It ends by itself while the panel is closed. The next time the panel says what holds then.
            ((MainWindow)window.Window).ClosePanel();
            pc.Sleeping("CentOS-10");
            More(window.Steps, "Disks in Linux…");
            Says(window, "Start and check", "It repeats what the last look saw");
        }),
        ("A disk of the list that something else connected is kept with one step from the first line", () =>
        {
            var pc = new Sample().Borrowed();
            using var window = new TestWindow(Window(pc));
            Ready(window, 3);
            Says(window, "photos is connected only for now, because something else did it.", "The first line says that all is well");
            window.Invoke("Keep…");
            Says(window, "Keep photos", "It does not ask");
            window.Steps.Wait(300).Press("Keep it");
            Until(window, () => Seen(pc, "photos") is { IsForeign: false } view && Rows.IsShown(view), () => "It was not kept: " + Shown(window));
        }),
        ("A disk that did not come back says so with the reason, and one click connects it", () =>
        {
            var pc = new Sample().Late();
            using var window = new TestWindow(Window(pc));
            Ready(window, 3);
            Says(window, "archive didn't come back when Linux started. Its files are safe.", "The first line says that all is well");
            Says(window, "It didn't come back when Linux started", "The row does not say it");
            ((MainWindow)window.Window).ShowDiskOf(2);
            Says(window, "This disk didn't come back when Linux started.", "The page of the disk does not say it");
            window.Invoke("Show details");
            Check(Parts<TextBox>(window.Window).Any(box => box.IsVisible && box.Text.Contains("is being used by another process")), "Nobody learns what Linux noted: " + Shown(window));
            window.Invoke("Connect");
            Until(window, () => Seen(pc, "archive") is { State: WslDisks.State.Connected, NotBack: null }, () => "It was not connected: " + Shown(window));
            Until(window, () => !Shown(window).Contains("didn't come back"), () => "The window still says it: " + Shown(window));
        }),
        ("A disk whose drive was away is connected again, and WSL goes on", () =>
        {
            var pc = new Sample().CutOff(isAll: true);
            using var window = new TestWindow(Window(pc));
            Ready(window, 3);
            Says(window, "Linux lost photos and archive while their drive was away. Connect them again to use them.", "The first line says that all is well");
            Row(window.Steps, 1, "Connect");
            Until(window, () => Rows.IsShown(Seen(pc, "photos")), () => "It is not back: " + Shown(window));
            Check(!Rows.IsShown(Seen(pc, "archive")) && !Shown(window).Contains("Restart WSL"), "More happened than somebody asked for: " + Shown(window));
        }),
        ("When Linux keeps a disk whose drive was away, a restart of WSL helps, says what is lost and brings all back", () =>
        {
            var pc = new Sample { Pace = TimeSpan.FromMilliseconds(200), Keeps = true }.CutOff(isAll: true);
            using var window = new TestWindow(Window(pc));
            Ready(window, 3);
            Says(window, "Linux lost photos and archive while their drive was away. Connect them again to use them.", "The first line says that all is well");
            foreach (string words in new[] { "Its drive was away", "Linux can't read it any more. Its last changes may be missing" }) Says(window, words, "The row does not say it");
            Check(!Shown(window).Contains("copy", StringComparison.OrdinalIgnoreCase), "It speaks of a copy that nobody has seen: " + Shown(window));
            Row(window.Steps, 1, "Connect").Wait(700);
            Says(window, "Linux still shows this disk", "Nobody says why it does not connect");
            window.Invoke("Restart WSL…");
            Says(window, "is closed. photos and archive come back afterwards. What Linux couldn't write to them any more is lost.", "The question does not say what is lost");
            window.Invoke("Restart WSL");
            Says(window, "Linux couldn't confirm this", "While WSL ends it looks as if everything were written");
            Check(!Shown(window).Contains("WSL runs again."), "It came only after the end");
            Until(window, () => Rows.IsShown(Seen(pc, "archive")) && Rows.IsShown(Seen(pc, "photos")), () => "They did not come back: " + Shown(window));
            Says(window, "Linux didn't confirm this for photos and archive", "It does not name the disks that lost something");
            Says(window, "Check the files on photos and archive that you changed last.", "Nobody says what to do now");
            Check(!Shown(window).Contains("Connect photos"), "It offers to connect a disk that is back");
            Check(Rows.All(["photos", "archive", "projects"]) == "photos, archive and projects", "It leaves out the name of a disk that lost something: " + Rows.All(["photos", "archive", "projects"]));
        }),
        ("A disk whose drive was away and that Linux cannot judge leads to a restart of WSL, and one that Linux cannot judge says so first", () =>
        {
            var pc = new Sample().CutOff();
            using var window = new TestWindow(Window(pc));
            Ready(window, 3);
            Says(window, "Linux lost photos while its drive was away. Connect it again to use it.", "The first line says that all is well");
            Says(window, "Linux still shows it. Connect it again, or restart WSL", "The row does not say it");
            Row(window.Steps, 2, "Connect").Wait(500);
            Says(window, "Linux still shows this disk, though nothing in Windows uses its file.", "Nobody says why it does not connect");
            Check(!Rows.IsShown(Seen(pc, "archive")), "It is connected although nobody knows what Linux shows");
            window.Invoke("Restart WSL…");
            Says(window, "photos and archive come back afterwards.", "The button above the list leads somewhere else");
            window.Invoke("Restart WSL");
            Until(window, () => Rows.IsShown(Seen(pc, "archive")) && Rows.IsShown(Seen(pc, "photos")), () => "They did not come back: " + Shown(window));
        }),
        ("A restart of WSL does not wait for a drive that is still away, and names its disk", () =>
        {
            var pc = new Sample { Pace = TimeSpan.FromMilliseconds(50) }.WithoutDrive("D");
            using var window = new TestWindow(Window(pc));
            Ready(window, 3);
            _ = ((MainWindow)window.Window).RestartWsl();
            Says(window, "Restart WSL?", "The question did not come");
            window.Invoke("Restart WSL");
            Says(window, "1 disk didn't come back", "It does not end, or it says that all is well");
            Says(window, new Problem(new(WslDisks.End.Refused, Codes.DriveMissing)).Message, "Nobody says why");
        }),
        ("A disk that the account cannot open or change is never simply connected", () =>
        {
            var pc = new Sample().WithRareStates();
            using var window = new TestWindow(Window(pc));
            Until(window, () => Parts<ListBoxItem>(window.Window).Count() > 4, () => "The list did not come: " + Shown(window));
            var screen = (MainWindow)window.Window;
            foreach (var (place, words) in new[] { (8, "Your account in Ubuntu-24.04 can't open this folder."), (9, "Ubuntu-24.04 doesn't say whether you can use this disk."), (10, "You can read its files, and change nothing.") })
            {
                screen.ShowDiskOf(place);
                Says(window, words, "The panel does not say it");
            }
        })
    ];
}
