using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using Jsy.Desktop;
using Jsy.Desktop.Testing;
using WslDisks;
using WslDisks.App;
using WslDisks.App.Tests;
using static Jsy.Desktop.Testing.Checks;
using State = WslDisks.State;
using Tone = Jsy.Desktop.State;
using Verdict = Jsy.Desktop.Answer;
using Wsl = WslDisks.App.Wsl;
using static WslDisks.App.Tests.Sample;

/// <summary>Uses the window as a person does, or photographs its screens: pictures FOLDER [1/3]. widths [1/4] gives each screen every width, several can run side by side. tour FILE goes through each with Tab. "try" opens it with the invented PC. "real" uses real disks, see Real.cs.</summary>
internal static partial class Tests
{
    /// <summary>Every screen with the PC that it shows and the way to it.</summary>
    private static readonly (string Name, Func<Sample> Pc, Action<Screen> Way)[] Screens =
    [
        ("disks", () => new(), _ => { }),
        ("disks-loading", () => new Sample { IsSlow = true }, _ => { }),
        ("disks-many", () => new Sample().WithMany(), _ => { }),
        ("disks-attention", () => new Sample().WithBackups("photos").WithoutDrive("E"), _ => { }),
        ("disks-looking", () => new Sample { AnswersOnce = true }.WithFreeDrive(), screen => Back(screen)),
        ("disks-no-answer", () => new Sample { AnswersOnce = true }.WithFreeDrive(), screen => Chosen(Back(screen, 100), 2)),
        ("disks-drive-unclear", () => new Sample().WithSilentDisk(), screen => Chosen(screen, 2)),
        ("disks-three-away", () => new Sample().WithSilentDisk().WithoutDrive("E"), _ => { }),
        ("disks-rare", () => new Sample().WithRareStates(), screen => { }),
        ("disks-full", () => new Sample().NearlyFull(), screen => { }),
        ("work-stopped", () => new Sample().Halfway(Kind.Backup), screen => Row(screen, 0, "Go on…").Wait(300)),
        ("drive-lost", () => new Sample().WithBackups().WithoutDrive("D").WithoutPrograms(), _ => { }),
        ("free", () => new(), screen => Row(screen, 1, "Disconnect").Wait(600)),
        ("in-use", () => new(), screen => Row(screen, 0, "Disconnect").Wait(300)),
        ("in-use-stayed", () => new Sample { Stubborn = ["node"] }, screen => Row(screen, 0, "Disconnect").Wait(300).Push("Ask both to end").Wait(400)),
        ("in-use-container", () => new Sample().WithContainer(), screen => Row(screen, 0, "Disconnect").Wait(300)),
        ("in-use-podman", () => new Sample().WithPodman("web", "db"), screen => Row(screen, 0, "Disconnect").Wait(300)),
        ("stop-podman", () => new Sample().WithPodman("web", "db"), screen => Row(screen, 0, "Disconnect").Wait(300).Push("Stop Podman…").Wait(300)),
        ("stop-podman-idle", () => new Sample().WithPodman(), screen => Row(screen, 0, "Disconnect").Wait(300).Push("Stop Podman…").Wait(300)),
        ("in-use-podman-stayed", () => new Sample { Stubborn = ["Podman"] }.WithPodman(), screen => Row(screen, 0, "Disconnect").Wait(300).Push("Stop Podman…").Wait(300).Push("Stop Podman").Wait(400)),
        ("end-by-force", () => new Sample { Stubborn = ["node"] }, screen => Row(screen, 0, "Disconnect").Wait(300).Push("Ask both to end").Wait(400).Push("End node by force…").Wait(300)),
        ("move-to", () => new Sample().WithEmptyDisk(), screen => Choose(Move(screen), "scratch")),
        ("move-to-used", () => new Sample().WithEmptyDisk(), screen => Choose(Move(screen), "photos")),
        ("moving", () => new Sample { HoldAt = .6, Pace = TimeSpan.FromMilliseconds(20) }.WithEmptyDisk().WithoutPrograms(), screen => Passed(Choose(Move(screen), "scratch").Push("Move everything").Wait(1500))),
        ("moved", () => new Sample().WithEmptyDisk().WithoutPrograms(), screen => Choose(Move(screen), "scratch").Push("Move everything").Wait(1200)),
        ("delete-old", () => new Sample().WithEmptyDisk().WithoutPrograms(), screen => Choose(Move(screen), "scratch").Push("Move everything").Wait(1200).Push("Switch to it").Wait(900).Push("Delete the old disk…").Wait(300)),
        ("move-stopped", () => new Sample().WithEmptyDisk().Stopped(), screen => Row(screen, 0, "Go on…").Wait(300)),
        ("move-undone-copy", () => new Sample { IsCopied = true }.WithEmptyDisk().Stopped(), screen => Row(screen, 0, "Go on…").Wait(300).Push("Undo the move").Wait(500)),
        ("move-failed", () => new Sample { Fails = ("files", "hostspace") }.WithEmptyDisk().WithoutPrograms(), screen => Choose(Move(screen), "photos").Push("Move everything").Wait(1200)),
        ("old-names", () => new(), screen => screen.Push("Show the names").Wait(300)),
        ("old-names-ticked", () => new(), screen => { screen.Push("Show the names").Wait(300); TickName(screen.Window); screen.Wait(); }),
        ("old-names-done", () => new(), screen => { screen.Push("Show the names").Wait(300); TickName(screen.Window); screen.Wait().Push("Remove /music").Wait(400); }),
        .. FlowScreens,
        .. FileScreens,
        .. InstallScreens,
        ("first-found", () => new Sample { OnThisPc = Three }.Empty(), screen => Search(screen)),
        ("first-none", () => new Sample().Empty(), screen => Search(screen)),
        ("first-backup", () => new Sample { OnThisPc = Three[1..2], OnlyBackups = Rescued }.Empty(), screen => Search(screen)),
        ("first-backup-put", () => new Sample { OnlyBackups = Rescued }.Empty(), screen => Search(screen).Push("Put back…").Wait(300)),
        ("first-backup-done", () => new Sample { OnlyBackups = Rescued }.Empty(), screen => Search(screen).Push("Put back…").Wait(300).Push("Put it back").Wait(600)),
        ("first-unclear", () => new Sample { Unclear = [new(On("D", @"Disks\archive.vhdx"), Codes.Access), new(On("D", @"Machines\linux.vhdx"), Codes.InUse)] }.Empty(), screen => Search(screen)),
        ("first-unfinished", () => new Sample { OnThisPc = Three[..1], Rests = [new(On("D", @"Disks\~5b0c19e47ad24f0c8d5c2f6b9a3e71d8.vhdx"), 212L << 30, "1", On("E", @"Disks\photos.vhdx"), true), new(On("E", @"Backups\~c27de8f1093b4a6e9f1d4c5a7b60e2f3.vhdx"), 9L << 30, "2", null, true)] }.Empty(), screen => Search(screen)),
        ("first-unfinished-delete", () => new Sample { OnThisPc = Three[..1], Rests = [new(On("D", @"Disks\~5b0c19e47ad24f0c8d5c2f6b9a3e71d8.vhdx"), 212L << 30, "1", On("E", @"Disks\photos.vhdx"), true), new(On("E", @"Backups\~c27de8f1093b4a6e9f1d4c5a7b60e2f3.vhdx"), 9L << 30, "2", null, true)] }.Empty(), screen => Search(screen).Push("Delete…").Wait(300)),
        ("list-aside", () => new Sample { PutAside = ["disks-unreadable-20261225-093000-000.json"], OnThisPc = Three }.Empty(), screen => screen.Wait(300)),
        ("no-linux", () => new Sample { Wsl = Wsl.NoLinux }.Empty(), screen => screen.Wait(300)),
        ("name-waits", () => new Sample().WithWaitingName(), screen => Chosen(screen, 2).End().Wait(200)),
        ("work-hopeless", () => new Sample { Hopeless = Codes.Other }.Halfway(Kind.Backup), screen => Row(screen, 0, "Go on…").Wait(300)),
        ("old-names-silent", () => new Sample { SilentLinux = ["CentOS-10"] }, screen => screen.Push("Show the names").Wait(300)),
        ("new-disk", () => new(), screen => screen.Push("New disk").Wait(400)),
        ("new-disk-only", () => new(), screen => New(screen, "music").Push("Connect it when it is ready").Wait(300)),
        ("new-disk-exists", () => new(), screen => New(screen, "photos").Wait(600).Push("Create and connect").Wait(600)),
        ("new-disk-done", () => new(), screen => New(screen, "music").Push("Create and connect").Wait(600)),
        ("connect-folder", () => new Sample { Refuses = Codes.Occupied, Full = "/archive" }, screen => Row(screen, 2, "Connect").Wait(500)),
        ("access", () => new Sample().WithRareStates(), screen => Chosen(screen, 8).Wait(300).Push("Give access…").Wait(300)),
        ("access-given", () => { var pc = new Sample().WithRareStates(); pc.Share(On("D", @"Disks\mail.vhdx"), true).Wait(); return pc; }, screen => Chosen(screen, 8).Wait(300)),
        ("plan", () => new Sample(), screen => { var app = (MainWindow)screen.Window; app.Open(new PlanPanel(app, app.Disks[0])); screen.Wait(400); }),
        ("plan-on", () => new Sample().WithPlan(0, new(On("E", "Backups"), 7, 3, DateTimeOffset.Now) { Last = DateTimeOffset.Now.AddDays(-2) }), screen => { var app = (MainWindow)screen.Window; _ = app.Backups(app.Disks[0]); screen.Wait(600); }),
        ("connect-permission", () => new Sample { Refuses = Codes.Access }, screen => Row(screen, 2, "Connect").Wait(500)),
        ("connect-silent", () => new Sample { Refuses = Codes.Timeout }, screen => Row(screen, 2, "Connect").Wait(500)),
        ("restart-wsl", () => new Sample { Refuses = Codes.Timeout }, screen => Row(screen, 2, "Connect").Wait(500).Push("Restart WSL…").Wait(300)),
        ("restarted", () => new Sample { Refuses = Codes.Timeout }, screen => Restart(screen)),
        ("restarted-partly", () => new Sample { Refuses = Codes.Timeout, Away = "photos", Silent = "projects" }, screen => Restart(screen)),
        ("backups", () => new Sample().WithBackups(), screen => screen.Menu(0).Pick("Backups…").Wait(300)),
        ("backups-to-check", () => new Sample().WithBackupsToCheck(), screen => screen.Menu(0).Pick("Backups…").Wait(300)),
        ("backups-same-drive", () => new Sample().WithBackups(isApart: false), screen => screen.Menu(0).Pick("Backups…").Wait(300)),
        ("backup-checked", () => new Sample().WithBackups(), screen => Backup(screen).Push("Check the backup").Wait(600)),
        ("backup-bad", () => new Sample { HasBadBackup = true }.WithBackups(), screen => Backup(screen).Push("Check the backup").Wait(600)),
        ("backup-running", () => new Sample { HoldAt = .6, Pace = TimeSpan.FromMilliseconds(20) }.WithBackups().WithoutPrograms(), screen => screen.Menu(0).Pick("Backups…").Wait(300).Push("Back up now").Wait(1300)),
        ("backup-done", () => new Sample().WithBackups().WithoutPrograms(), screen => screen.Menu(0).Pick("Backups…").Wait(300).Push("Back up now").Wait(600)),
        ("backup-failed", () => new Sample { Fails = ("check", Codes.NoRoom) }.WithBackups().WithoutPrograms(), screen => screen.Menu(0).Pick("Backups…").Wait(300).Push("Back up now").Wait(600)),
        ("disk-lost", () => new Sample().WithBackups().Lost(), _ => { }),
        ("put-back", () => new Sample().WithBackups().Lost(), screen => Row(screen, 0, "Put back…").Wait(300)),
        ("put-back-over", () => new Sample().WithBackups().WithoutPrograms(), screen => Backup(screen).Push("Put it back over projects…").Wait(300)),
        ("put-back-done", () => new Sample().WithBackups().WithoutPrograms(), screen => Backup(screen).Push("Put it back over projects…").Wait(300).Push("Put it back").Wait(600)),
        ("put-back-elsewhere", () => new Sample().WithBackups().WithoutDrive("D").WithoutPrograms(), screen => Backup(screen).Push("Put it back over projects…").Wait(300)),
        ("room-smaller", () => new Sample().WithoutPrograms(), screen => Smaller(screen)),
        ("room-done", () => new Sample().WithoutPrograms(), screen => Smaller(screen).Push("Give 18\u00a0GB back").Wait(600)),
        ("delete-before", () => new Sample().WithoutPrograms(), screen => Smaller(screen).Push("Give 18\u00a0GB back").Wait(600).Push("Delete it…").Wait(300)),
        ("old-names-other", () => new(), screen => screen.Push("Show the names").Wait(300).Push("Another folder…").Wait(200)),
        ("room", () => new(), screen => { screen.Menu(0).Pick("Change the size…").Wait(300); screen.Option(screen.All<RadioButton>().First()); }),
        ("errors", () => new Sample().WithBackups().Broken(), screen => Row(screen, 0, "Repair…").Wait(300)),
        ("errors-no-backup", () => new Sample().Broken(), screen => Row(screen, 0, "Repair…").Wait(300)),
        ("errors-done", () => new Sample().WithBackups().Broken(), screen => Row(screen, 0, "Repair…").Wait(300).Push("Copy, then repair").Wait(600)),
        ("errors-stay", () => new Sample { Fails = ("repair", Codes.Manual) }.WithBackups().Broken(), screen => Row(screen, 0, "Repair…").Wait(300).Push("Copy, then repair").Wait(600)),
        ("free-damaged", () => new Sample().WithBackups().Broken(), screen => screen.Menu(0).Pick("Disconnect").Wait(600)),
        ("version-new", () => new() { Newer = "1.0.1" }, screen => screen.Push("Settings").Wait(300).Push("Look now").Wait(300)),
        ("no-wsl-runs", () => new Sample { Wsl = Wsl.Missing }.Empty(), screen => screen.Wait(300).Push("Install WSL and Ubuntu").Wait(300)),
        ("no-wsl-restart", () => new Sample { Wsl = Wsl.NeedsRestart }.Empty(), screen => screen.Wait(300)),
        ("no-wsl", () => new Sample { Wsl = Wsl.Missing }.Empty(), screen => screen.Wait(300)),
        ("menu", () => new Sample().WithBackups(), screen => screen.Menu(0)),
        ("menu-off", () => new Sample().WithBackups().NotConnected(), screen => screen.Menu(0)),
        ("forget", () => new(), screen => screen.Menu(2).Pick("Remove only from the list…").Wait(300)),
        ("disk", () => new Sample().WithBackups(), screen => Chosen(screen, 0)),
        ("disk-off", () => new(), screen => Chosen(screen, 2)),
        ("settings", () => new(), screen => screen.Push("Settings").Wait(300)),
        ("limits", () => new(), screen => screen.Push("Settings").Wait(300).Push("Set limits…").Wait(400)),
        ("settings-more", () => new(), screen => screen.Push("Settings").Wait(300).End().Wait(200)),
        ("help", () => new(), screen => screen.Push("Help").Wait(500)),
        ("help-about", () => new(), screen => screen.Push("Help").Wait(500).Push("All subjects").Wait(300).Push("Version and licences").Wait(300)),
        ("old-names-left", () => new(), screen => screen.Push("Show the names").Wait(300).Push("Leave these").Wait(300).Push("Settings").Wait(300).Push("Show the names").Wait(300))
    ];

    /// <summary>The old folder names that can be ticked. The rows of the list have ticks too.</summary>
    private static IEnumerable<CheckBox> Names(Window window) => Parts<SidePanel>(window).SelectMany(Parts<CheckBox>).Where(box => box.IsVisible && box.IsEnabled);
    private static void TickName(Window window) => Names(window).First().IsChecked = true;

    /// <summary>The first page, one with many kinds of controls, and the settings where the colour is chosen.</summary>
    private static readonly string[] InColours = ["disks", "new-disk", "settings"];
    /// <summary>These are also drawn with large text.</summary>
    // The menu of a disk is longer than the usual window, and a picture ends where the window ends.
    private static readonly string[] InTall = ["menu", "menu-off"];
    private static readonly string[] InLarge = ["disks", "disks-attention", "in-use", "stuck", "connect-how", "list-long", "moving", "moved", "delete-old", "errors-no-backup", "settings"];

    private static Found[] Three =>
    [
        new(On("D", @"Disks\projects.vhdx"), "projects", 61L << 30, "/projects", true),
        new(On("E", @"Disks\photos.vhdx"), "photos", 301L << 30, "/photos", Copies: 1),
        new(On("E", @"Disks\archive.vhdx"), "archive", 90L << 30)
    ];

    private static Lost[] Rescued => [new("projects", On("D", @"Disks\projects.vhdx"), new(On("E", @"Backups\projects-20261224-180200.vhdx"), new DateTime(2026, 12, 24, 18, 2, 0), 60L << 30, false, true))];

    private static Screen New(Screen screen, string name)
    {
        screen.Push("New disk").Wait(300);
        // A long list has a search before it.
        screen.All<SidePanel>().SelectMany(Checks.Parts<TextBox>).First(box => box.IsVisible).Text = name;
        return screen.Wait(200);
    }

    private static Screen Chosen(Screen screen, int place)
    {
        // A long list has only the rows that are seen.
        if (screen.All<ListBoxItem>().Count(row => row.Focusable) <= place)
        {
            ((MainWindow)screen.Window).ShowDiskOf(place);
            return screen.Wait(300);
        }
        var list = screen.All<ListBoxItem>().Where(row => row.Focusable).ElementAt(place);
        list.Focus();
        screen.Wait();
        list.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(list)!, 0, Key.Enter) { RoutedEvent = Keyboard.KeyDownEvent });
        return screen.Wait(300);
    }

    /// <summary>
    /// In a picture the copy has run for three and a half minutes. JSY Desktop has no clock for tests, so the start of the job is moved back,
    /// and its own arithmetic then says the time so far and the time left. A missing field ends the test.
    /// </summary>
    private static Screen Passed(Screen screen)
    {
        const long whole = 43L << 30;
        var job = Aged(screen, 214_000);
        long from = (long)Field(job, "began").GetValue(job)!;
        object pace = Field(job, "pace").GetValue(job)!;
        foreach (string name in new[] { "first", "time" }) Field(pace, name).SetValue(pace, from);
        foreach (string name in new[] { "speed", "start", "last" }) Field(pace, name).SetValue(pace, 0d);
        job.Report(whole * .61, whole);
        return screen.Wait(400);
    }

    /// <summary>The running job and its running step began so many milliseconds ago. Otherwise a picture would show how busy the PC was.</summary>
    private static Job Aged(Screen screen, long time)
    {
        var job = screen.All<JobView>().Single().Job;
        long from = Environment.TickCount64 - time;
        Field(job, "began").SetValue(job, from);
        foreach (var step in job.Steps.Where(step => step.State == StepState.Running)) Field(step, "began").SetValue(step, from);
        return job;
    }
    private static System.Reflection.FieldInfo Field(object owner, string name) => owner.GetType().GetField(name, System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance) ?? throw new MissingFieldException(owner.GetType().Name, name);

    /// <summary>The person comes back to the window. Otherwise the app looks by itself only in the tests about it, so no picture depends on the time.</summary>
    private static readonly MainWindow.Looks Still = new(TimeSpan.FromHours(1), TimeSpan.FromHours(1), TimeSpan.FromSeconds(10));
    private static Screen Back(Screen screen, int patience = 10_000)
    {
        MainWindow.Pauses = Still with { Least = TimeSpan.Zero, Patience = TimeSpan.FromMilliseconds(patience) };
        try { ToFront(screen.Window); }
        finally { MainWindow.Pauses = Still; }
        return screen.Wait(400);
    }
    private static void ToFront(Window window) => typeof(Window).GetMethod("OnActivated", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.Invoke(window, [EventArgs.Empty]);

    /// <summary>Press the button in a row of the list.</summary>
    private static void Restart(Screen screen) => Row(screen, 2, "Connect").Wait(500).Push("Restart WSL…").Wait(300).Push("Restart WSL").Wait(900);
    private static Screen Row(Screen screen, int place, string words)
    {
        var row = screen.All<ListBoxItem>().Where(row => row.Focusable).ElementAt(place);
        var button = Parts<Button>(row).First(button => button.IsVisible && Equals(button.Content, Speech.Now(words)));
        button.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        return screen.Wait();
    }

    private static Screen Move(Screen screen) => screen.Menu(0).Pick("Move everything…").Wait(300);

    private static Screen Smaller(Screen screen)
    {
        screen.Menu(0).Pick("Change the size…").Wait(300);
        return screen.Push("Give unused room back to Windows");
    }

    private static Screen Choose(Screen screen, string name) => screen.Option(screen.All<RadioButton>().First(pick => Parts<TextBlock>(pick).Any(text => text.Text == name)));

    /// <summary>The message says what is there at the end of the wait. <see cref="TestWindow.Until"/> takes one that is made before it.</summary>
    private static void Until(TestWindow window, Func<bool> met, Func<string> otherwise)
    {
        try { window.Until(met, ""); }
        catch (Exception) when (!met()) { Check(false, otherwise()); }
    }

    /// <summary>A moment of this year as the window writes it, with its spaces that never break.</summary>
    private static string At(int month, int day, int hour, int minute) => Lang.When(new DateTime(2026, month, day, hour, minute, 0), alone: true);

    /// <summary>What the help says. Its lists, tables and links are built from pieces, which the plain text of a block leaves out.</summary>
    private static string Written(TestWindow window) => string.Join(" | ", Parts<TextBlock>(window.Window).Where(text => text.IsVisible).Select(text => new System.Windows.Documents.TextRange(text.ContentStart, text.ContentEnd).Text.Trim().Replace('\u00a0', ' ')).Where(text => text.Length > 0));
    private static string Shown(TestWindow window) => string.Join(" | ", Parts<TextBlock>(window.Window).Where(text => text.IsVisible && text.Text.Length > 0).Select(text => text.Text)).Replace('\u00a0', ' ').Replace("\ufeff", "").Replace("\u200b", "");

    [STAThread]
    private static int Main(string[] arguments)
    {
        var usual = MainWindow.Pauses;
        MainWindow.Pauses = Still;
        // Otherwise a "…" comes out in the old alphabet of the computer.
        Console.OutputEncoding = System.Text.Encoding.UTF8;
        var place = Directory.CreateTempSubdirectory();
        try
        {
            var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
            var started = AppStart.Begin(app, WslDisks.App.Program.Options with { DataFolder = place.FullName, LanguageCode = "en", ShowError = Unexpected }, [])!;
            // The window says only that something did not work. A test needs to know where.
            // A command tells the person of every error. One of the program itself is no message for a person, so it fails the test.
            Command.Failed += error =>
            {
                Console.WriteLine("Message " + error);
                if (error is FormatException or NullReferenceException or InvalidOperationException or ArgumentException or InvalidCastException or KeyNotFoundException or IndexOutOfRangeException) Unexpected(error);
            };
            bool isLow = false;
            MainWindow Window(Sample sample)
            {
                var window = new MainWindow(started, sample);
                Opened.Add((window, new InView(window)));
                if (isLow) window.Height = InView.Low;
                return window;
            }
            if (arguments is ["try"])
            {
                app.ShutdownMode = ShutdownMode.OnLastWindowClose;
                return app.Run(Window(new Sample { Pace = TimeSpan.FromMilliseconds(400), Stubborn = ["node"] }.WithEmptyDisk()));
            }

            // The real engine keeps its lists in the folder of the run, because the parts belong together and Windows restarts between them.
            if (arguments is ["real", var stage, var kept, var linux, var second])
            {
                var data = new AppData(Path.Combine(kept, "Data"));
                // With real disks the app looks by itself, as it does for a person.
                MainWindow.Pauses = usual;
                return new Real(ready => new MainWindow(started, LateWork.After(ready, WslDisks.App.Program.Real(data))), Path.Combine(kept, "pictures"), linux, second).Run(stage);
            }

            Pictures One(int number, string language = "en", string? links = null, Accent? accent = null, Sizes size = Sizes.Wide)
            {
                var (name, pc, way) = Screens[number];
                string picture = name + (accent is { } other ? "-" + other.ToString().ToLowerInvariant() : "");
                return new Pictures(() =>
                {
                    (started.LanguageCode, started.Accent) = (language, accent ?? started.Options.Accent);
                    return Window(pc());
                }, (colours, text) => (started.Look, started.TextSize) = (colours, text)).Add(picture, screen =>
                {
                    // A narrow window is as low as a small screen. Its menu needs the room as well.
                    if (!isLow && size != Sizes.Wide && InTall.Contains(name)) screen.Window.Height = 960;
                    double high = screen.Window.Height;
                    if (isLow) (screen.Window.Height, Opened[^1].Eyes.IsFromTheEnd) = (InView.Low, true);
                    // A list keeps rows below its view as wide as they were, and lays them out again before they show. What nobody sees is no fault, so only the rows in view stay.
                    bool inEveryWidth = arguments is ["widths", ..];
                    if (isLow || inEveryWidth) foreach (var rows in screen.All<ListBox>()) VirtualizingPanel.SetCacheLength(rows, new VirtualizationCacheLength(0));
                    screen.Wait(150);
                    way(screen);
                    if (inEveryWidth)
                    {
                        // The way can open another list.
                        foreach (var rows in screen.All<ListBox>()) { VirtualizingPanel.SetCacheLength(rows, new VirtualizationCacheLength(0)); rows.Items.Refresh(); }
                        screen.Wait(150);
                    }
                    if (isLow)
                    {
                        InSight(Opened[^1].Eyes);
                        screen.Window.Height = high;
                        screen.Wait(150);
                        foreach (var rows in screen.All<ListBox>()) rows.Items.Refresh();
                        screen.Wait(150);
                    }
                    // The window tells an error of its own code in a notice. In a picture that is a mistake, however tidy it looks.
                    string didNotWork = Lang.Say("command.failed", "\n").Split('\n')[1];
                    var broken = screen.All<TextBlock>().FirstOrDefault(text => text.IsVisible && text.Text.Contains(didNotWork));
                    Check(broken is null, "The window shows an error: " + broken?.Text);
                    NoFault((MainWindow)screen.Window);
                    var open = screen.All<TextBlock>().FirstOrDefault(text => text.IsVisible && System.Text.RegularExpressions.Regex.IsMatch(text.Text, @"\{\d"));
                    Check(open is null, "A place for a name or a number stayed empty: " + open?.Text);
                    // The low window draws other rows of a long list. Their looks belong to the pictures in the usual one.
                    if (!isLow) WholeWords(screen);
                    // The settings show where they are kept. The folder of this run tells nobody anything, and it can hold the name of an account.
                    foreach (var kept in screen.All<SettingLine>().Where(line => line.Detail == started.Data.Folder)) kept.Detail = On("D", @"Apps\WSL Disk Manager\Data");
                    screen.Wait(20);
                    // The same names as those of the pictures.
                    var shot = new Shot(picture, size, started.Look switch { Appearance.Dark => Looks.Dark, Appearance.Contrast => Looks.Contrast, _ => Looks.Light }, language);
                    // A message that comes into a panel by itself reaches the person, so it is read here too, not only in the picture.
                    if (shot is { Size: Sizes.Wide, Look: Looks.Light })
                        foreach (var notice in screen.All<NoticeBar>().SelectMany(bar => Parts<Notice>(bar)).Where(notice => notice.IsVisible)) Console.WriteLine($"Message {shot}: {notice.Title} {notice.Message}");
#if INWINE
                    if (links is not null) Drawn.Save(screen.Window, Path.Combine(links, $"{shot}.drawn"));
#endif
                    if (links is not null) Links.Later(screen.Window, Path.Combine(links, $"{shot}.json"));
                }, size, height: InTall.Contains(name) ? 860 : 754);
            }
            // Every screen in every language and look, or with a language behind the names only the plain picture in it, and three of them in every colour that a person can choose. "review" leaves out the large text that the reviewer does not get. The parts of a run get the same number of pictures.
            if (arguments is ["pictures", var folder, .. var part])
            {
                int[] share = part is [var one, ..] ? [.. one.Split('/').Select(int.Parse)] : [1, 1];
                Directory.CreateDirectory(folder);
                // The morning after the invented PC was started. Only the words of JSY Desktop for a day, such as "today", still follow the real one.
                Clock.Fixed = new(2026, 12, 25, 10, 24, 0);
                var wanted = Enumerable.Range(0, Screens.Length).Where(number => part.Length < 2 || part[1] is "all" or "review" || part[1].Split(',').Contains(Screens[number].Name)).ToArray();
                var all = (from number in wanted
                           from language in Lang.Known
                           where part.Length < 3 || part[2] == language
                           from size in part.Length > 2 ? new[] { Sizes.Wide } : part is not [_, "review"] ? [Sizes.Wide, Sizes.Narrow, Sizes.LargeText, Sizes.LargestText] : InLarge.Contains(Screens[number].Name) ? [Sizes.Wide, Sizes.Narrow, Sizes.LargeText] : [Sizes.Wide, Sizes.Narrow]
                           from look in part.Length > 2 ? [Looks.Light] : size == Sizes.Wide ? new[] { Looks.Light, Looks.Dark, Looks.Contrast } : [Looks.Light]
                           select (number, language, accent: (Accent?)null, size, look))
                    .Concat(from number in wanted
                            where part.Length < 3 && InColours.Contains(Screens[number].Name)
                            from accent in Enum.GetValues<Accent>()
                            where accent != started.Options.Accent
                            from look in new[] { Looks.Light, Looks.Dark }
                            select (number, language: "en", accent: (Accent?)accent, size: Sizes.Wide, look)).ToArray();
                return all.Where((_, place) => place % share[1] == share[0] - 1).GroupBy(one => (one.number, one.language, one.accent, one.size))
                    .Sum(screen => One(screen.Key.number, screen.Key.language, folder, screen.Key.accent, screen.Key.size).Run(folder, "1/1", screen.Aggregate(default(Looks), (looks, one) => looks | one.look), Sizes.All, screen.Key.language));
            }
            if (arguments is ["widths" or "tour", ..])
            {
                int[] share = arguments[^1].Contains('/') ? [.. arguments[^1].Split('/').Select(int.Parse)] : [1, 1];
                var mine = Enumerable.Range(0, Screens.Length).Where(number => number % share[1] == share[0] - 1);
                // A person cannot make the window narrower than 480.
                if (arguments[0] == "widths") return mine.Sum(number => One(number).Widths(from: 480));
                return mine.Sum(number =>
                {
                    string file = Path.Combine(place.FullName, "tour.txt");
                    int wrong = One(number).Tour(file);
                    File.AppendAllText(arguments[1], File.ReadAllText(file) + Environment.NewLine);
                    File.Delete(file);
                    return wrong;
                });
            }

            isLow = true;
            // The ways to the screens meet refusals that no test looks for. One width is enough here. A test may take 100 seconds, and a part stays far below that also on a busy PC.
            const int parts = 24;
            var ways = Enumerable.Range(0, parts).Select(part => ($"On the way to every screen nobody misses what went wrong, part {part + 1} of {parts}", (Action)(() =>
                Equal(0, Enumerable.Range(0, Screens.Length).Where(number => number % parts == part).Sum(number => One(number).Widths(from: 1440, to: 1440)), "Screens with a mistake, each with its reason above"))));
            return Run(arguments, before: null, [.. new[] { FlowTests(Window), FileTests(Window), InstallTests(Window), Older(Window) }.SelectMany(tests => tests).Select(Alone), .. ways]);
        }
        finally { place.Delete(true); }
    }

    /// <summary>
    /// A window refuses to close while its work runs. A test that ends in the middle of work would leave it there, and the next one would press the buttons of the wrong window.
    /// </summary>
    private static (string Name, Action Work) Alone((string Name, Action Work) test) => (test.Name, () =>
    {
        Opened.Clear();
        var before = Application.Current.Windows.Cast<Window>().ToHashSet();
        test.Work();
        Check(Application.Current.Windows.Cast<Window>().All(before.Contains), "The test ended while its window still worked, so the window stayed open. End the work first.");
        Opened.ForEach(one => NoFault(one.Window));
        Opened.ForEach(one => InSight(one.Eyes));
    });

    private static readonly List<(MainWindow Window, InView Eyes)> Opened = [];

    private static void InSight(InView eyes) => Check(eyes.Missed.Count == 0, "The person does not see what went wrong. " + string.Join(" | ", eyes.Missed));

    /// <summary>Work that ends with a mistake of the app itself looks almost like a refusal, so nobody who only looks at the panel finds it.</summary>
    private static void NoFault(MainWindow window)
    {
        var job = window.Jobs.All.FirstOrDefault(job => job.Error is { } error && MainWindow.IsFault(error));
        Check(job is null, $"\"{job?.Title}\" ended with a mistake of the app: {job?.Error}");
    }

    /// <summary>The names in the list and what is with them can wrap, but only between words. A column that is too narrow breaks "projects" into "projec" and "ts".</summary>
    private static void WholeWords(Screen screen)
    {
        foreach (var words in screen.All<RecordTitle>().Cast<DependencyObject>().Concat(screen.All<RowState>()).Select(cell => Parts<TextBlock>(cell).FirstOrDefault(text => text.IsVisible && text.Text.Length > 0)).OfType<TextBlock>())
            foreach (System.Text.RegularExpressions.Match word in System.Text.RegularExpressions.Regex.Matches(words.Text, @"[^\s-]+"))
            {
                double Line(int letter) => words.ContentStart.GetPositionAtOffset(letter + 1, System.Windows.Documents.LogicalDirection.Forward).GetCharacterRect(System.Windows.Documents.LogicalDirection.Forward).Top;
                Check(Math.Abs(Line(word.Index) - Line(word.Index + word.Length - 1)) < 1, $"The list breaks \"{word.Value}\" in the middle, because its column is too narrow.");
            }
    }

    /// <summary>What the window did before it was drawn anew, and still does.</summary>
    private static (string Name, Action Work)[] Older(Func<Sample, MainWindow> Window) =>
    [
                ("Every text has both languages", () =>
                {
                    Equal("", string.Join(", ", Lang.Differences()), "Texts are missing");
                    Equal("", string.Join(", ", Codes.All.Where(code => Lang.Say("problem." + code) is var words && (words.Length == 0 || words.StartsWith("problem.")))), "The engine can give a reason that has no words");
                    Equal("", string.Join(", ", new HelpSubjects(typeof(MainWindow).Assembly) { Files = Path.Combine(AppData.AppFolder, "Licences") }.Differences()), "Help is missing");
                }),
                ("No text of the app takes the place of one of the library", () =>
                    Equal("", string.Join(", ", Speech.Keys(typeof(MainWindow).Assembly).Intersect(Speech.Keys(typeof(Lang).Assembly))), "Both use these names. The library then says the words of the app")),
                ("A move that the person stops keeps what is copied and can be undone", () =>
                {
                    using var window = new TestWindow(Window(new Sample { HoldAt = .4, Pace = TimeSpan.FromMilliseconds(10) }.WithEmptyDisk().WithoutPrograms()));
                    var screen = (MainWindow)window.Window;
                    Until(window, () => Parts<ListBoxItem>(screen).Count() == 4, () => "The list did not come.");
                    _ = screen.MoveOf(0);
                    Until(window, () => Parts<RadioButton>(screen).Any(pick => pick.IsVisible), () => "The places did not come.");
                    Parts<RadioButton>(screen).First(pick => Parts<TextBlock>(pick).Any(text => text.Text == "scratch")).IsChecked = true;
                    window.Render();
                    window.Invoke("Move everything");
                    Until(window, () => Shown(window).Contains("40"), () => "The move did not run: " + Shown(window));
                    window.Invoke("Stop moving");
                    Until(window, () => Shown(window).Contains("You stopped the move. 40 % was copied."), () => "The person is not asked: " + Shown(window));
                    window.Invoke("Undo the move");
                    Until(window, () => Shown(window).Contains("2 of 4 disks are connected"), () => "The old disk did not come back: " + Shown(window));
                }),
                ("A stopped move into a new disk says that undoing it removes that disk too", () =>
                {
                    using var window = new TestWindow(Window(new Sample { HoldAt = .4, Pace = TimeSpan.FromMilliseconds(10) }.WithoutPrograms()));
                    Until(window, () => Parts<ListBoxItem>(window.Window).Count() == 3, () => "The list did not come.");
                    Choose(Move(window.Steps), "A new disk").Wait(200).Type("Name", "later").Press("Switch at once").Wait(200).Press("Move everything").Wait(700).Press("Stop moving");
                    Until(window, () => Shown(window).Contains("removes the new disk later with the copied part and connects projects at /projects again."), () => "It does not say it: " + Shown(window));
                }),
                ("A move that fails halfway can go on, and never begins a second time", () =>
                {
                    var pc = new Sample { Fails = ("files", "hostspace") }.WithEmptyDisk().WithoutPrograms();
                    using var window = new TestWindow(Window(pc));
                    Until(window, () => Parts<ListBoxItem>(window.Window).Count() == 4, () => "The list did not come.");
                    var steps = window.Steps;
                    Choose(Move(steps), "scratch").Press("Move everything");
                    Until(window, () => Shown(window).Contains("too full for this copy"), () => "It does not say why: " + Shown(window));
                    Until(window, () => Shown(window).Contains("projects is complete") && Shown(window).Contains("Undo the move"), () => "It offers no way out: " + Shown(window));
                    Check(!Shown(window).Contains("Try again"), "It offers a second move beside the one that is left.");
                    Check(Shown(window).Contains("It stays in use"), "It does not say that projects is still in use: " + Shown(window));
                    window.Invoke("Go on");
                    // It was begun as a copy to look at first, so it ends with the question and not with the change.
                    Until(window, () => Shown(window).Contains("The new projects is ready"), () => "It does not go on: " + Shown(window));
                    window.Invoke("Switch to it");
                    Until(window, () => Shown(window).Contains("The new projects is in use."), () => "It does not switch: " + Shown(window));
                }),
                ("A backup without room offers another folder and leaves the disk as it was", () =>
                {
                    var pc = new Sample { Fails = ("check", Codes.NoRoom) }.WithBackups().WithoutPrograms();
                    using var window = new TestWindow(Window(pc));
                    Until(window, () => Parts<ListBoxItem>(window.Window).Count() == 3, () => "The list did not come.");
                    window.Steps.Menu(0).Item("Backups…").Wait(300).Press("Back up now");
                    Until(window, () => Shown(window).Contains("isn't enough room") && Shown(window).Contains("Another folder…"), () => "It says no way out: " + Shown(window));
                    Check(Shown(window).Contains("57 GB of 100 GB") || Shown(window).Contains("/projects in Ubuntu-24.04"), "The disk is no longer connected: " + Shown(window));
                    window.Invoke("Try again");
                    Until(window, () => Shown(window).Contains("is complete, no difference"), () => "The second try does not work: " + Shown(window));
                }),
                ("The names that the person leaves are quiet on the first page and stay in Settings", () =>
                {
                    using var window = new TestWindow(Window(new Sample()));
                    Until(window, () => Shown(window).Contains("2 old folder names in Linux aren't needed any more."), () => "The line above the list is wrong: " + Shown(window));
                    window.Invoke("Show the names");
                    Until(window, () => Shown(window).Contains("/data2 in CentOS-10"), () => "The names did not come: " + Shown(window));
                    window.Invoke("Leave these");
                    Until(window, () => !Shown(window).Contains("old folder name"), () => "The first page still speaks of them: " + Shown(window));
                    window.Invoke("Settings");
                    window.Invoke("Show the names");
                    Until(window, () => Shown(window).Contains("You chose to keep it") && Shown(window).Contains("/data2 in CentOS-10"), () => "Settings do not show them: " + Shown(window));
                    Check(!Shown(window).Contains("Leave these"), "It asks again.");
                }),
                ("Enter in the panel of a used disk asks no program to end", () =>
                {
                    var pc = new Sample();
                    using var window = new TestWindow(Window(pc));
                    Until(window, () => Parts<ListBoxItem>(window.Window).Count() == 3, () => "The list did not come.");
                    window.Invoke("Disconnect · projects");
                    Until(window, () => Parts<Button>(window.Window).Any(button => button.IsVisible && Equals(button.Content, "Ask both to end")), () => "The programs are not named.");
                    window.Press(Key.Enter);
                    window.Wait(TimeSpan.FromMilliseconds(500));
                    Equal(2, pc.Holders(On("D", @"Disks\projects.vhdx")).Result.Length, "A program was asked to end.");
                    Check(!Parts<Button>(window.Window).Any(button => button.IsVisible && button.IsDefault), "A button takes Enter.");
                }),
                ("Disconnect ends with the proof", () =>
                {
                    using var window = new TestWindow(Window(new Sample { Pace = TimeSpan.FromMilliseconds(50) }.WithoutPrograms()));
                    Until(window, () => Parts<ListBoxItem>(window.Window).Count() == 3, () => "The list did not come.");
                    window.Invoke("Disconnect · projects");
                    var heard = new List<string>();
                    Until(window, () => { heard.AddRange(window.Heard()); return heard.Any(words => words.Contains("projects is free")); },
                        () => "Nobody said that the disk is free. Heard: " + string.Join(" | ", heard) + ". Shown: " + Shown(window));
                }),
                ("The file from before a backup is asked about at the end and later", () =>
                {
                    var pc = new Sample().WithBackups().WithoutPrograms();
                    using var window = new TestWindow(Window(pc));
                    var screen = (MainWindow)window.Window;
                    Until(window, () => Parts<ListBoxItem>(screen).Count() == 3, () => "The list did not come.");
                    _ = screen.BackupsOf(0);
                    window.Invoke(At(12, 24, 18, 2));
                    Until(window, () => Shown(window).Contains("projects-20261224-180200.vhdx"), () => "The backup did not come: " + Shown(window));
                    window.Invoke("Put it back over projects…");
                    Until(window, () => Shown(window).Contains("Nothing is deleted: projects as it is now stays beside it"), () => "It does not say what happens to the file of today: " + Shown(window));
                    window.Invoke("Put it back");
                    Until(window, () => Shown(window).Contains("projects as it was before is still there") && Shown(window).Contains(".before-"), () => "The old file is not named: " + Shown(window));
                    screen.ClosePanel();
                    screen.ShowDiskOf(0);
                    Until(window, () => Shown(window).Contains("projects as it was before is still there"), () => "Whoever closed the question does not find it again: " + Shown(window));
                    window.Invoke("Delete it…");
                    Until(window, () => Shown(window).Contains("Delete the old file?"), () => "It goes without a yes: " + Shown(window));
                    window.Invoke("Delete it");
                    Until(window, () => pc.Look().Result.Overview.Disks[0].Unfinished is null, () => "The question is still open.");
                }),
                ("A restart ends with the proof and names a disk that did not come back", () =>
                {
                    using var window = new TestWindow(Window(new Sample { Away = "photos", Silent = "projects", Pace = TimeSpan.FromMilliseconds(50) }));
                    var screen = (MainWindow)window.Window;
                    Until(window, () => Parts<ListBoxItem>(screen).Count() == 3, () => "The list did not come.");
                    var panel = new RestartPanel(screen, null);
                    screen.Open(panel);
                    _ = panel.Begin();
                    Until(window, () => Shown(window).Contains("1 disk didn't come back") && Shown(window).Contains("Linux didn't confirm this for projects") && Shown(window).Contains("Check the files on projects"), () => "It does not say what is wrong: " + Shown(window));
                    Check(!Shown(window).Contains("Try again"), "It offers to end every program once more.");
                }),
                ("A restart without a fault says so, and nothing else", () =>
                {
                    using var window = new TestWindow(Window(new Sample { Pace = TimeSpan.FromMilliseconds(50) }));
                    var screen = (MainWindow)window.Window;
                    Until(window, () => Parts<ListBoxItem>(screen).Count() == 3, () => "The list did not come.");
                    var panel = new RestartPanel(screen, null);
                    screen.Open(panel);
                    _ = panel.Begin();
                    Until(window, () => Shown(window).Contains("WSL runs again. projects and photos are back."), () => "It does not end well: " + Shown(window));
                    Check(!Shown(window).Contains("Try again") && !Shown(window).Contains("didn't") && !Shown(window).Contains("couldn't"), "It speaks of a fault that is not there: " + Shown(window));
                }),
                ("Podman stops without a container too, and the disk is free", () =>
                {
                    using var window = new TestWindow(Window(new Sample().WithPodman()));
                    Until(window, () => Parts<ListBoxItem>(window.Window).Count() == 3, () => "The list did not come.");
                    window.Invoke("Disconnect · projects");
                    Until(window, () => Shown(window).Contains("Stop Podman…"), () => "It offers nothing: " + Shown(window));
                    window.Invoke("Stop Podman…");
                    Until(window, () => Shown(window).Contains("so nothing is lost."), () => "The question did not come: " + Shown(window));
                    window.Invoke("Stop Podman");
                    Until(window, () => Shown(window).Contains("projects is free."), () => "The disk is not free: " + Shown(window));
                }),
                ("A connection that failed stays in the first line until it works", () =>
                {
                    var pc = new Sample { Refuses = Codes.Occupied, Full = "/archive" };
                    using var window = new TestWindow(Window(pc));
                    var screen = (MainWindow)window.Window;
                    Until(window, () => Parts<ListBoxItem>(screen).Count() == 3, () => "The list did not come.");
                    window.Invoke("Connect · archive");
                    Until(window, () => Shown(window).Contains("There are 12 files in it"), () => "It does not say what is in the folder: " + Shown(window));
                    Check(!Shown(window).Contains("Everything is in order"), "Beside the failure it says that all is well.");
                    screen.ClosePanel();
                    Until(window, () => Shown(window).Contains("archive couldn't be connected."), () => "The first line forgets it: " + Shown(window));
                    window.Invoke("See why");
                    pc.Refuses = "";
                    window.Invoke("Save and connect");
                    Until(window, () => Shown(window).Contains("Everything is in order. 3 of 3"), () => "It still speaks of the failure: " + Shown(window));
                }),
                ("The names without a tick can be left right after the others are gone", () =>
                {
                    using var window = new TestWindow(Window(new Sample()));
                    Until(window, () => Shown(window).Contains("Show the names"), () => "The first page does not speak of them.");
                    window.Invoke("Show the names");
                    Until(window, () => Names(window.Window).Any(), () => "The names did not come.");
                    TickName(window.Window);
                    window.Render();
                    window.Invoke("Remove /music");
                    Until(window, () => Shown(window).Contains("Leave /data2"), () => "The rest is forgotten: " + Shown(window));
                    window.Invoke("Leave /data2");
                    Until(window, () => !Shown(window).Contains("old folder name"), () => "The first page still speaks of them: " + Shown(window));
                }),
                ("A disk whose drive is away waits for it, and its backup is in the menu", () =>
                {
                    using var window = new TestWindow(Window(new Sample().WithBackups().WithoutDrive("D").WithoutPrograms()));
                    Until(window, () => Parts<ListBoxItem>(window.Window).Count() == 3, () => "The list did not come.");
                    Until(window, () => Shown(window).Contains("Plug it in, and projects is there again."), () => "It does not say what helps: " + Shown(window));
                    Check(!Shown(window).Contains("Put back…"), "The first thing it offers is an older state of the files.");
                    window.Steps.Menu(0).Item("Backups…").Wait(300);
                    window.Invoke(At(12, 24, 18, 2));
                    window.Invoke("Put it back over projects…");
                    Until(window, () => Shown(window).Contains("Drive D: isn't plugged in. If you still have it, plug it in"), () => "It does not lead to the backup: " + Shown(window));
                }),
                ("A backup offers only what is right for it now", () =>
                {
                    using var window = new TestWindow(Window(new Sample().WithBackupsToCheck()));
                    Until(window, () => Parts<ListBoxItem>(window.Window).Count() == 3, () => "The list did not come.");
                    window.Steps.Menu(0).Item("Backups…").Wait(300);
                    bool? Can(string words) => Parts<LineButton>(window.Window).Where(line => line.IsVisible && Parts<TextBlock>(line).Any(text => text.Text == words)).Select(line => (bool?)line.IsEnabled).SingleOrDefault();
                    (bool? Over, bool? Second, bool? Files, bool? Check) Ways(string when)
                    {
                        window.Steps.Menu(0).Item("Backups…").Wait(300);
                        window.Invoke(when);
                        return (Can("Put it back over projects…"), Can("Make a second disk from it…"), Can("Look inside…"), Can("Check the backup"));
                    }
                    // The first is right, the second was found again and has to be read first, another program has the third open, and the fourth is another file than before.
                    Equal((true, true, true, true), Ways(At(12, 24, 18, 2)), "Wrong ways for a good backup: " + Shown(window));
                    Equal((false, false, true, true), Ways(At(12, 10, 17, 40)), "Wrong ways for a backup that nobody has read: " + Shown(window));
                    Equal((null, null, null, null), Ways(At(11, 26, 9, 5)), "Wrong ways for a backup that is open elsewhere: " + Shown(window));
                    Check(Shown(window).Contains("Another program has it open"), "It does not say who has the third one: " + Shown(window));
                    Equal((null, null, true, true), Ways(At(11, 12, 20, 10)), "Wrong ways for a backup that has changed: " + Shown(window));
                }),
                ("A file that another program has open is not called damaged, and no older state is offered", () =>
                {
                    using var window = new TestWindow(Window(new Sample().WithRareStates().WithBackups("letters")));
                    Until(window, () => Shown(window).Contains("Another program has its file open"), () => "It does not say so: " + Shown(window));
                    Check(!Shown(window).Contains("Put back…"), "It offers to replace a disk that is all right.");
                }),
                ("An unfinished file goes only after a yes, and the app says when it is the only one", () =>
                {
                    var pc = new Sample { Rests = [new(On("D", @"Disks\~5b0c19e47ad24f0c8d5c2f6b9a3e71d8.vhdx"), 212L << 30, "1", On("E", @"Disks\photos.vhdx"), true)] }.Empty();
                    using var window = new TestWindow(Window(pc));
                    Search(window.Steps);
                    Until(window, () => Shown(window).Contains("An unfinished file takes up room"), () => "The search does not show it: " + Shown(window));
                    window.Invoke("Delete…");
                    Until(window, () => Shown(window).Contains("Delete this unfinished file?") && Shown(window).Contains("The whole disk at"), () => "It does not say what stays: " + Shown(window));
                    Equal(1, pc.Rests.Length, "It went without a yes.");
                    window.Invoke("Delete the file");
                    Until(window, () => pc.Rests.Length == 0 && !Shown(window).Contains("takes up room"), () => "It is still there: " + Shown(window));
                    pc.Rests = [new(On("E", @"Backups\~c27de8f1093b4a6e9f1d4c5a7b60e2f3.vhdx"), 9L << 30, "2", null, true)];
                    window.Steps.Press("Look again");
                    Until(window, () => Shown(window).Contains("takes up room"), () => "The second one does not come: " + Shown(window));
                    window.Invoke("Delete…");
                    Until(window, () => Shown(window).Contains("No whole file of this disk was found"), () => "It does not say that nothing else is left of the disk: " + Shown(window));
                }),
                ("A program in a container is named as one", () =>
                {
                    using var window = new TestWindow(Window(new Sample().WithContainer()));
                    Until(window, () => Parts<ListBoxItem>(window.Window).Count() == 3, () => "The list did not come.");
                    window.Invoke("Disconnect · projects");
                    Until(window, () => Shown(window).Contains("In a container, which sees it at /usr/share/nginx/html") && Shown(window).Contains("It is best to stop a container where you started it."), () => "It does not say where the program is: " + Shown(window));
                }),
                ("Podman stops only after a yes that names its containers, and then the disk is free", () =>
                {
                    using var window = new TestWindow(Window(new Sample().WithPodman("web", "db")));
                    Until(window, () => Parts<ListBoxItem>(window.Window).Count() == 3, () => "The list did not come.");
                    window.Invoke("Disconnect · projects");
                    Until(window, () => Shown(window).Contains("Stop Podman…"), () => "It offers nothing: " + Shown(window));
                    Check(!Shown(window).Contains("Ask Podman"), "It offers to end a program in which containers run.");
                    window.Invoke("Stop Podman…");
                    Until(window, () => Shown(window).Contains("The containers web and db of ana stop too.") && Shown(window).Contains("podman system migrate"), () => "The question hides what stops: " + Shown(window));
                    window.Invoke("Stop Podman");
                    Until(window, () => Shown(window).Contains("projects is free."), () => "The disk is not free: " + Shown(window));
                }),
                ("If another container runs by the time of the yes, nothing stops and the app asks again", () =>
                {
                    var pc = new Sample().WithPodman("web");
                    using var window = new TestWindow(Window(pc));
                    Until(window, () => Parts<ListBoxItem>(window.Window).Count() == 3, () => "The list did not come.");
                    window.Invoke("Disconnect · projects");
                    Until(window, () => Shown(window).Contains("Stop Podman…"), () => "It offers nothing: " + Shown(window));
                    window.Invoke("Stop Podman…");
                    Until(window, () => Shown(window).Contains("The container web of ana stops too."), () => "The question did not come: " + Shown(window));
                    pc.WithPodman("web", "mail");
                    window.Invoke("Stop Podman");
                    Until(window, () => Shown(window).Contains("web and mail") && Shown(window).Contains("Stop Podman…"), () => "It does not ask about the new one: " + Shown(window));
                    Equal(1, pc.Holders(On("D", @"Disks\projects.vhdx")).Result.Length, "Podman was stopped with a container that nobody agreed to");
                }),
                ("With two accounts the app speaks only of the containers of the one that stops", () =>
                {
                    using var window = new TestWindow(Window(new Sample().WithPodman().AndPodmanOf("ben", "web")));
                    Until(window, () => Parts<ListBoxItem>(window.Window).Count() == 3, () => "The list did not come.");
                    window.Invoke("Disconnect · projects");
                    Until(window, () => Shown(window).Contains("although no container of ana runs") && Shown(window).Contains("for the container web of ben"), () => "It does not say whose they are: " + Shown(window));
                    window.Invoke("Stop Podman…");
                    Until(window, () => Shown(window).Contains("No container of ana runs now, so nothing is lost."), () => "The question does not name the account: " + Shown(window));
                    window.Invoke("Stop Podman");
                    Until(window, () => !Shown(window).Contains("container of ana") && Shown(window).Contains("Stop Podman…"), () => "It does not go on to the other one: " + Shown(window));
                    Check(!Shown(window).Contains("projects is free."), "It is called free while the other Podman keeps it.");
                    window.Invoke("Stop Podman…");
                    Until(window, () => Shown(window).Contains("The container web of ben stops too."), () => "The second question hides what stops: " + Shown(window));
                    window.Invoke("Stop Podman");
                    Until(window, () => Shown(window).Contains("projects is free."), () => "The disk is not free: " + Shown(window));
                }),
                ("Each state of a disk has its own words, and none says that all is well", () =>
                {
                    foreach (var state in Enum.GetValues<State>().Except([State.Connected, State.Off, State.Asleep, State.Unfinished]))
                    {
                        var view = new DiskView(new SavedDisk(On("D", @"Disks\one.vhdx"), "", Guid.NewGuid(), 1, null, null, null, "/one"), new DiskFile(On("D", @"Disks\one.vhdx")), state);
                        var seen = new Seen(new([view], [], []));
                        var row = Rows.Of(seen, new Dictionary<string, string>()).Single();
                        Check(row.Linux.Length > 0 && row.Tone != Tone.Active, $"{state} looks as if all were well.");
                        Check(state == State.Unknown || row.Linux != Lang.Say("row.unknown"), $"{state} says that nobody knows, but the engine does.");
                        Check(Rows.Answer(seen, new Dictionary<string, string>(), "").Answer != Verdict.Yes, $"{state} is in order, says the first line.");
                    }
                }),
                ("A disk that a terminal connects is not called free when the person comes back", () =>
                {
                    var pc = new Sample().WithFreeDrive();
                    using var window = new TestWindow(Window(pc));
                    Ready(window, 3);
                    Says(window, "Yes, eject E: in Windows first", "The free disk is not called free");
                    pc.ConnectOutside("photos");
                    pc.ConnectOutside("archive");
                    int looked = pc.Looked;
                    ToFront(window.Window);
                    Equal(looked, pc.Looked, "It looks again right after the last look");
                    var late = new TaskCompletionSource();
                    pc.Held = late.Task;
                    Back(window.Steps);
                    Says(window, "Looking", "Nothing says that the app looks");
                    SaysNot(window, "Yes, eject", "It calls a disk free that it did not look at");
                    late.SetResult();
                    Until(window, () => window.Steps.All<ListBoxItem>().Count(row => Parts<TextBlock>(row).Any(text => text.Text.StartsWith("Disconnect first"))) == 2, () => "The list does not show what the terminal did: " + Shown(window));
                }),
                ("While the window only stands there it looks by itself", () =>
                {
                    MainWindow.Pauses = Still with { Least = TimeSpan.Zero, Every = TimeSpan.FromMilliseconds(300) };
                    try
                    {
                        var pc = new Sample().WithFreeDrive();
                        using var window = new TestWindow(Window(pc));
                        Ready(window, 3);
                        pc.ConnectOutside("photos");
                        Says(window, "Its file, yes, drive E: not yet: photos is connected", "It still says that the drive is free");
                        window.Window.WindowState = WindowState.Minimized;
                        window.Wait(TimeSpan.FromMilliseconds(400));
                        int looked = pc.Looked;
                        window.Wait(TimeSpan.FromMilliseconds(900));
                        Equal(looked, pc.Looked, "It looks although nobody can see it");
                    }
                    finally { MainWindow.Pauses = Still; }
                }),
                ("Without an answer no disk is called free, and the next answer says it again", () =>
                {
                    var pc = new Sample().WithFreeDrive();
                    using var window = new TestWindow(Window(pc));
                    Ready(window, 3);
                    var never = new TaskCompletionSource();
                    pc.Held = never.Task;
                    Back(window.Steps, 200);
                    Says(window, "Can't tell yet, there is no answer", "It does not say that it does not know");
                    SaysNot(window, "Yes, eject", "It calls a disk free without an answer");
                    SaysNot(window, "Everything is in order", "The first line calls all well without an answer");
                    Chosen(window.Steps, 2);
                    Says(window, "The app can't tell at the moment whether archive is free. Don't unplug drive E: yet.", "The panel says something else than the row");
                    SaysNot(window, "No other disk on E:", "The panel calls the drive free");
                    window.Steps.Window.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(window.Window)!, 0, Key.F5) { RoutedEvent = Keyboard.KeyDownEvent });
                    Says(window, "Yes, eject E: in Windows first", "The next answer changes nothing");
                    never.SetResult();
                }),
                ("A disk that gives no answer keeps its drive from being called free", () =>
                {
                    using var window = new TestWindow(Window(new Sample().WithSilentDisk()));
                    Ready(window, 4);
                    Says(window, "Its file, yes, drive E: not yet: music is unclear", "The row calls the drive free");
                    Chosen(window.Steps, 2);
                    Says(window, "music is on drive E: too, and the app can't tell whether it is connected.", "The panel does not name the disk");
                    SaysNot(window, "No other disk on E:", "The panel calls the drive free");
                }),
                ("Every missing disk counts, and every drive that is away has its name", () =>
                {
                    using (var window = new TestWindow(Window(new Sample().WithSilentDisk().WithoutDrive("E"))))
                        Says(window, "Drive E: isn't plugged in, so photos, archive and 1 more are missing.", "One of the three is left out");
                    using (var window = new TestWindow(Window(new Sample().WithoutDrive("E").WithoutDrive("D"))))
                        Says(window, "The drives D: and E: aren't plugged in, so projects, photos and 1 more are missing.", "One of the drives is left out");
                }),
                ("Undoing a move says when a finished copy stays, and says nothing when none does", () =>
                {
                    foreach (bool isCopied in new[] { true, false })
                    {
                        using var window = new TestWindow(Window(new Sample { IsCopied = isCopied }.WithEmptyDisk().Stopped()));
                        Ready(window, 4);
                        Row(window.Steps, 0, "Go on…").Wait(300);
                        window.Invoke("Undo the move");
                        Until(window, () => !Shown(window).Contains("stopped halfway"), () => "The move is still open: " + Shown(window));
                        window.Wait(TimeSpan.FromMilliseconds(200));
                        Equal(isCopied, Shown(window).Contains("The copy had already finished, so it stays on scratch."), "What stays is said wrongly");
                    }
                }),
                ("The list shows the end of stopped work before the panel calls it finished", () =>
                {
                    var pc = new Sample().Halfway(Kind.Backup);
                    using var window = new TestWindow(Window(pc));
                    Ready(window, 3);
                    window.Invoke("Go on…");
                    Says(window, "finishes it.", "Nobody says what helps");
                    var late = new TaskCompletionSource();
                    pc.Held = late.Task;
                    window.Steps.Press("Go on");
                    window.Wait(TimeSpan.FromMilliseconds(500));
                    SaysNot(window, "It is finished.", "The panel is ahead of the list");
                    late.SetResult();
                    Until(window, () => Shown(window).Contains("It is finished."), () => "It did not end: " + Shown(window));
                    SaysNot(window, "opped halfway", "The list still calls it stopped");
                }),
                ("The help names the exact build of the library", () =>
                {
                    using var window = new TestWindow(Window(new Sample()));
                    var app = ((MainWindow)window.Window).App;
                    string text = About.Add(new HelpSubjects(app.Options.From), app).Text(About.Subject)!;
                    Check(System.Text.RegularExpressions.Regex.IsMatch(text, @"JSY Desktop \| \d+\.\d+\.\d+(-rc\.\d+)?\.build\.\d+ "), "The build is not named: " + text);
                }),
                ("The first line names the disks that cannot be used, not only one of them", () =>
                {
                    using var window = new TestWindow(Window(new Sample().WithRareStates()));
                    Until(window, () => Shown(window).Contains("photos, videos and 4 more can't be used now. Their rows say why."), () => "It says something else: " + Shown(window));
                }),
                ("The menu of each disk offers what works in its state, and says why the rest does not", () =>
                {
                    foreach (var (sample, title, open, move, forget) in new[]
                    {
                        (new Sample().WithRareStates(), "projects", "", "", "Disconnect it first."), (new Sample().WithRareStates(), "music", "Connect it first.", "", "Disconnect it first."),
                        (new Sample().WithRareStates(), "photos", "Connect it first.", "", ""), (new Sample().WithRareStates(), "videos", "Connect it first.", "", "Disconnect it first."),
                        (new Sample().WithRareStates(), "notes", "Connect it first.", "", ""), (new Sample().CutOff(), "photos", "Connect it first.", "Connect it again first.", "Connect it again first."), (new Sample().CutOff(), "archive", "Connect it first.", "", ""),
                        (new Sample().Halfway(Kind.Backup), "projects", "Connect it first.", "Finish or undo the stopped work first.", "Finish or undo the stopped work first.")
                    })
                    {
                        using var window = new TestWindow(Window(sample));
                        var screen = (MainWindow)window.Window;
                        Until(window, () => Parts<ListBoxItem>(screen).Any(), () => "The list did not come.");
                        var menu = screen.OthersOf(sample.Titles.ToList().IndexOf(title)).OfType<Command>().ToDictionary(command => command.Words, command => command.Off ?? "");
                        Equal(open, menu["Open the folder in Windows"], title + ", open");
                        Equal("", menu["Show the file"], title + ", file");
                        Equal(move, menu["Move everything…"], title + ", move");
                        Equal(move, menu["Change the size…"], title + ", size");
                        Equal(forget, menu["Remove only from the list…"], title + ", forget");
                    }
                }),
                ("Whatever stopped halfway can go on or be undone", () =>
                {
                    foreach (var (kind, press, then) in new[] { (Kind.Backup, "Go on", "projects is in order"), (Kind.Connect, "Undo", "projects is as it was before.") })
                    {
                        using var window = new TestWindow(Window(new Sample().Halfway(kind)));
                        Until(window, () => Shown(window).Contains("stopped halfway. Nothing is lost."), () => "The first line does not speak of it: " + Shown(window));
                        window.Invoke("Go on…");
                        Until(window, () => Shown(window).Contains("finishes it."), () => "Nobody says what helps: " + Shown(window));
                        Equal(Engine.CanUndo(new Work(Guid.NewGuid(), kind, "", DateTimeOffset.Now, Guid.NewGuid(), "", 0)), Shown(window).Contains("as it was before."), "Undo is offered where it does not work, or missing where it does");
                        window.Steps.Press(press);
                        Until(window, () => Shown(window).Contains(then) && !Shown(window).Contains("stopped halfway"), () => "It did not end: " + Shown(window));
                    }
                }),
                ("Work that is finished does not call a disk with errors in order", () =>
                {
                    foreach (bool writes in new[] { false, true })
                    {
                        using var window = new TestWindow(Window(new Sample().Broken(writes).Halfway(Kind.Backup)));
                        Until(window, () => Shown(window).Contains("stopped halfway. Nothing is lost."), () => "The first line does not speak of it: " + Shown(window));
                        window.Invoke("Go on…");
                        Until(window, () => Shown(window).Contains("finishes it."), () => "Nobody says what helps: " + Shown(window));
                        window.Steps.Press("Go on");
                        Until(window, () => Shown(window).Contains("It is finished."), () => "It did not end: " + Shown(window));
                        Until(window, () => Shown(window).Contains(writes ? "still writes to it, so they can get worse" : "It takes no more changes, so nothing gets worse"), () => "The errors are not named: " + Shown(window));
                        Check(!Shown(window).Contains("is in order"), "A disk with errors is called in order: " + Shown(window));
                        window.Steps.Press("Repair…");
                        Until(window, () => Shown(window).Contains("Errors on projects"), () => "The way to the repair is closed: " + Shown(window));
                    }
                }),
                ("The list says whether Linux still writes to a disk with errors", () =>
                {
                    foreach (bool writes in new[] { false, true })
                    {
                        using var window = new TestWindow(Window(new Sample().Broken(writes)));
                        Until(window, () => Shown(window).Contains("Has errors"), () => "The errors are not named: " + Shown(window));
                        Equal(writes, Shown(window).Contains("Linux still writes to it"), "The row about writing");
                        Equal(!writes, Shown(window).Contains("Linux writes nothing more to it"), "The row about not writing");
                        Equal(writes, Shown(window).Contains("Repair it before you go on using it."), "The first line");
                    }
                }),
                ("The size of a disk with errors changes only after its repair", () =>
                {
                    using var window = new TestWindow(Window(new Sample().Broken()));
                    Until(window, () => Shown(window).Contains("Has errors"), () => "The list did not come: " + Shown(window));
                    ((MainWindow)window.Window).OthersOf(0).Single(item => item?.Words == "Change the size…")!.Run();
                    Until(window, () => Shown(window).Contains("Repair it first, then change its size."), () => "Nobody says that a repair comes first: " + Shown(window));
                    Has(window, "Make it larger", false);
                    window.Steps.Press("Repair…");
                    Until(window, () => Shown(window).Contains("Errors on projects"), () => "The way to the repair is closed: " + Shown(window));
                }),
                ("A drive that is nearly full is said before Linux loses anything", () =>
                {
                    using var window = new TestWindow(Window(new Sample().NearlyFull()));
                    Until(window, () => Shown(window).Contains("Drive D: has only 3 GB left."), () => "Nobody warns: " + Shown(window));
                }),
                ("A damaged disk can be taken away, and nobody claims that everything was written", () =>
                {
                    using var window = new TestWindow(Window(new Sample().Broken()));
                    var screen = (MainWindow)window.Window;
                    Until(window, () => Parts<ListBoxItem>(screen).Count() == 3, () => "The list did not come.");
                    screen.OthersOf(0).First()!.Run();
                    Until(window, () => Shown(window).Contains("Linux couldn't confirm this") && Shown(window).Contains("projects is free. You can copy or move its file. Connect it again and check the files that you changed last."), () => "The gap in the proof is hidden: " + Shown(window));
                    Check(!Shown(window).Contains("Try again"), "It offers to disconnect a free disk again.");
                    Equal("Connect", screen.OthersOf(0).First()!.Words, "It cannot be connected again to save files");
                }),
                ("Without WSL the window offers nothing that cannot work", () =>
                {
                    using var window = new TestWindow(Window(new Sample { Wsl = Wsl.Missing }.Empty()));
                    Until(window, () => Shown(window).Contains("WSL isn't installed"), () => "It does not say so: " + Shown(window));
                    Check(!Parts<Button>(window.Window).Any(button => button.IsVisible && button.IsEnabled && Equals(button.Content, "New disk")), "New disk can be pressed.");
                })
    ];
}
