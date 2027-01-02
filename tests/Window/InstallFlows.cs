using System.Windows.Controls;
using Jsy.Desktop;
using Jsy.Desktop.Testing;
using WslDisks;
using WslDisks.App;
using WslDisks.App.Tests;
using static Jsy.Desktop.Testing.Checks;
using static WslDisks.App.Tests.Sample;

/// <summary>A Linux that lacks Python 3 or the tools for disks: what the person is told, what comes only with their press, and how the work that waited goes on.</summary>
internal static partial class Tests
{
    private static Sample NoPython() => new() { Lacks = { [Ubuntu.Name] = Codes.Python } };
    /// <summary>The same with what stops at a place, so that a picture shows it.</summary>
    private static Sample NoPython(double at) => new() { HoldAt = at, Lacks = { [Ubuntu.Name] = Codes.Python } };
    private static Screen Wanting(Screen screen) => New(screen, "music").Wait(900).Push("Create and connect").Wait(600);

    private static (string Name, Func<Sample> Pc, Action<Screen> Way)[] InstallScreens =>
    [
        ("new-disk-no-python", () => NoPython(), screen => New(screen, "music").Wait(900)),
        ("install", () => NoPython(), screen => Wanting(screen)),
        ("install-gets", () => NoPython(.1), screen => Wanting(screen).Push("Install Python 3").Wait(500)),
        ("install-must-end", () => NoPython(.2), screen => Wanting(screen).Push("Install Python 3").Wait(500)),
        ("install-offline", () => new() { Lacks = { [Ubuntu.Name] = Codes.Python }, InstallFails = [Codes.Offline] }, screen => Wanting(screen).Push("Install Python 3").Wait(700)),
        ("install-goes-on", () => NoPython(.3), screen => { Aged(Wanting(screen).Push("Install Python 3").Wait(900), 70_000); screen.Wait(1300); }),
        ("install-not-now", () => NoPython(), screen => Wanting(screen).Push("Not now").Wait(500)),
        ("install-tools", () => new() { Lacks = { [Ubuntu.Name] = Codes.Tools } }, screen => Wanting(screen)),
        ("linux-no-python", () => NoPython(), screen => More(screen, "Disks in Linux…"))
    ];

    private static (string Name, Action Work)[] InstallTests(Func<Sample, MainWindow> Window) =>
    [
        ("Without Python 3 the new disk waits for one press and is made then with everything that was filled in", () =>
        {
            var pc = NoPython();
            using var window = new TestWindow(Window(pc));
            Ready(window, 3);
            New(window.Steps, "music").Type("Folder in Linux", "/songs").Wait(600).Press("Create and connect");
            Says(window, "Python 3 for Ubuntu-24.04", "It does not ask");
            Says(window, "from the internet", "It does not say where it comes from");
            Says(window, "sudo apt install python3", "It does not say what to type instead");
            Check(pc.Installed.Count == 0 && !pc.Titles.Contains("music"), "Something was done before the person said yes");
            window.Steps.Press("Install Python 3");
            Says(window, "is ready at", "The disk is not made afterwards");
            Equal("Ubuntu-24.04 Python", string.Join(", ", pc.Installed.Select(one => $"{one.Linux} {one.Kit}")), "What was installed");
            Equal("/songs", Seen(pc, "music").Home.Folder, "The folder that the person had typed");
        }),
        ("Not now installs nothing, leaves the reason in sight and everything in the form, and the next press asks again", () =>
        {
            var pc = NoPython();
            using var window = new TestWindow(Window(pc));
            Ready(window, 3);
            New(window.Steps, "music").Type("Folder in Linux", "/songs").Wait(600).Press("Create and connect");
            Says(window, "Python 3 for Ubuntu-24.04", "It does not ask");
            window.Steps.Press("Not now");
            Says(window, "Ubuntu-24.04 has no Python 3", "The reason is gone");
            Says(window, "Nothing was done, because Ubuntu-24.04 still lacks", "The press seems to do nothing");
            Check(window.Steps.All<TextBox>().Any(box => box.IsVisible && box.Text == "music") && window.Steps.All<TextBox>().Any(box => box.IsVisible && box.Text == "/songs"), "What was typed is gone: " + Shown(window));
            window.Steps.Wait(900).Press("Create and connect");
            Says(window, "Python 3 for Ubuntu-24.04", "The second press does not ask");
            Check(pc.Installed.Count == 0 && !pc.Titles.Contains("music"), "Something was done without a yes");
            window.Steps.Press("Install Python 3");
            Says(window, "is ready at", "The disk is not made afterwards");
        }),
        ("Every reason why an installation fails is said, and Try again goes on from there", () =>
        {
            (string Code, string Words)[] all = [(Codes.Offline, "There is no internet in this Linux"), (Codes.Source, "The package source of this Linux doesn't answer"), (Codes.ManagerBusy, "is installing something else"),
                (Codes.LinuxFull, "has no room for it"), (Codes.Half, "stopped in the middle"), (Codes.LinuxReadOnly, "can only be read"), (Codes.NotInstalled, "The installation didn't work"), (Codes.Timeout, "It is not clear how far")];
            var pc = new Sample { Lacks = { [Ubuntu.Name] = Codes.Python }, InstallFails = [.. all.Select(one => one.Code)] };
            using var window = new TestWindow(Window(pc));
            Ready(window, 3);
            New(window.Steps, "music").Wait(600).Press("Create and connect");
            Until(window, () => Has(window, "Install Python 3"), () => "It does not ask: " + Shown(window));
            window.Steps.Press("Install Python 3");
            foreach (var (code, words) in all)
            {
                Says(window, words, $"The reason \"{code}\" is not said");
                Check(pc.Installed.Count == 0 && !pc.Titles.Contains("music"), "Something counts as installed after " + code);
                Until(window, () => Has(window, "Try again"), () => "Nobody can try again: " + Shown(window));
                window.Steps.Press("Try again");
            }
            Says(window, "is ready at", "The disk is not made after the last try");
        }),
        ("The download can be stopped, and what already changes Linux has to finish", () =>
        {
            var pc = NoPython(.1);
            using var window = new TestWindow(Window(pc));
            Ready(window, 3);
            New(window.Steps, "music").Wait(600).Press("Create and connect");
            Until(window, () => Has(window, "Install Python 3"), () => "It does not ask: " + Shown(window));
            window.Steps.Press("Install Python 3");
            Until(window, () => Has(window, "Stop"), () => "It cannot be stopped: " + Shown(window));
            window.Steps.Press("Stop");
            Says(window, "Nothing was installed", "It does not stop");
            Check(pc.Installed.Count == 0, "It was installed after a stop");
            Until(window, () => Has(window, "Install Python 3"), () => "Nobody can begin again: " + Shown(window));
            window.Steps.Press("Not now");
            Says(window, "Ubuntu-24.04 has no Python 3", "The work that waited does not end");
            pc.LetGo();

            var late = NoPython(.2);
            using var other = new TestWindow(Window(late));
            Ready(other, 3);
            New(other.Steps, "music").Wait(600).Press("Create and connect");
            Until(other, () => Has(other, "Install Python 3"), () => "It does not ask: " + Shown(other));
            other.Steps.Press("Install Python 3");
            Says(other, "has to finish", "It does not say why it goes on");
            Check(!Has(other, "Stop"), "An installation can be cut in the middle");
            late.LetGo();
            Says(other, "is ready at", "The disk is not made afterwards");
        }),
        ("A folder that is only typed asks nobody, and the button there looks at the folder again", () =>
        {
            var pc = NoPython();
            using var window = new TestWindow(Window(pc));
            Ready(window, 3);
            New(window.Steps, "music").Wait(900);
            Says(window, "Ubuntu-24.04 has no Python 3", "The form does not say it");
            SaysNot(window, "Python 3 for Ubuntu-24.04", "A question came without a press");
            Check(pc.Installed.Count == 0, "Something was installed without a press");
            window.Steps.Press("Install Python 3");
            Until(window, () => pc.Installed.Count == 1 && Has(window, "Create and connect") && !Shown(window).Contains("has no Python 3"), () => "The form does not go on: " + Shown(window));
            Check(window.Steps.All<TextBox>().Any(box => box.IsVisible && box.Text == "music"), "The name is gone");
        }),
        ("Connecting from the list, looking inside and the tools for disks ask in the same way", () =>
        {
            var pc = NoPython();
            using (var window = new TestWindow(Window(pc)))
            {
                Ready(window, 3);
                Row(window.Steps, 2, "Connect");
                Until(window, () => Has(window, "Install Python 3"), () => "The row does not ask: " + Shown(window));
                window.Steps.Press("Install Python 3");
                Until(window, () => Seen(pc, "archive").State == WslDisks.State.Connected, () => "The disk is not connected afterwards: " + Shown(window));
            }
            pc = NoPython();
            using (var window = new TestWindow(Window(pc)))
            {
                Ready(window, 3);
                window.Steps.Menu(0).Item("Look inside…");
                Until(window, () => Has(window, "Install Python 3"), () => "Looking inside does not ask: " + Shown(window));
                window.Steps.Press("Install Python 3");
                Says(window, "invoices", "The files do not come afterwards");
            }
            pc = new() { Lacks = { [Ubuntu.Name] = Codes.Tools } };
            using (var window = new TestWindow(Window(pc)))
            {
                Ready(window, 3);
                New(window.Steps, "music").Wait(600).Press("Create and connect");
                Says(window, "sudo apt install e2fsprogs util-linux", "It does not name the tools");
                window.Steps.Press("Install the disk tools");
                Says(window, "is ready at", "The disk is not made afterwards");
                Equal(Kit.Tools, pc.Installed[0].Kit, "What was installed");
            }
        }),
        ("Several disks ask once about their Linux", () =>
        {
            var pc = new Sample { Lacks = { [Ubuntu.Name] = Codes.Python } }.WithMany().WithoutPrograms();
            using var window = new TestWindow(Window(pc));
            Until(window, () => Parts<ListBoxItem>(window.Window).Any(), () => "The list did not come: " + Shown(window));
            Several(window.Steps.Tick(0, 3, 6), "Disconnect");
            var ask = () => Has(window, "Install Python 3");
            Until(window, () => ask() || Has(window, "Disconnect them") || Has(window, "Disconnect"), () => "Nothing happens: " + Shown(window));
            for (int turn = 0; turn < 20 && !ask(); turn++)
            {
                if (window.Steps.All<SidePanel>().SelectMany(Parts<Button>).LastOrDefault(button => button.IsVisible && button.IsEnabled && button.Content is string words && words.StartsWith("Disconnect", StringComparison.Ordinal)) is { } go)
                    go.RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                window.Steps.Wait(300);
            }
            Check(ask(), "Several disks do not ask: " + Shown(window));
            window.Steps.Press("Not now").Wait(1200);
            Check(!ask(), "The next disk asks again: " + Shown(window));
            Check(pc.Installed.Count == 0, "Something was installed without a yes");
        }),
        ("The time of the question and of the installation is no time of the work", () =>
        {
            // The question stands there for three seconds. What the work itself needs here is far below that.
            TimeSpan stood = TimeSpan.FromSeconds(3);
            void Answer(TestWindow window)
            {
                Until(window, () => Has(window, "Install Python 3"), () => "It does not ask: " + Shown(window));
                window.Steps.Wait((int)stood.TotalMilliseconds).Press("Install Python 3");
            }
            void Short(TestWindow window, string title)
            {
                Job job = null!;
                Until(window, () => ((MainWindow)window.Window).Jobs.All.FirstOrDefault(one => one.Title.Contains(title, StringComparison.Ordinal)) is { IsActive: false } over && (job = over) is not null, () => $"\"{title}\" does not end: " + Shown(window));
                Check(job.Elapsed >= stood, $"\"{title}\" did not wait for the answer, so this proves nothing: {job.Elapsed}");
                foreach (var step in job.Steps) Check(step.State == StepState.Complete && step.Elapsed < stood, $"\"{step.Title}\" is {step.State} and counts the waiting: {step.Elapsed.TotalSeconds:0.0} s");
            }
            using (var window = new TestWindow(Window(NoPython())))
            {
                Ready(window, 3);
                New(window.Steps, "music").Wait(600).Press("Create and connect");
                Answer(window);
                Short(window, "music");
            }
            Sample All() => new Sample { Lacks = { [Ubuntu.Name] = Codes.Python } }.WithBackups().WithoutPrograms();
            using (var window = new TestWindow(Window(All())))
            {
                Ready(window, 3);
                More(window.Steps, "Back up several disks…").Press("Back up 3 disks");
                Answer(window);
                Short(window, "Disks ");
            }
            using (var window = new TestWindow(Window(All())))
            {
                Ready(window, 3);
                More(window.Steps, "Prepare for a new WSL…").Wait(400);
                window.Steps.Press("Prepare 3 disks");
                Answer(window);
                Short(window, "Prepare");
            }
            using (var window = new TestWindow(Window(new Sample { Lacks = { [Ubuntu.Name] = Codes.Python } }.WithMany().WithoutPrograms())))
            {
                Until(window, () => Parts<ListBoxItem>(window.Window).Any(), () => "The list did not come: " + Shown(window));
                Several(window.Steps.Tick(0, 3), "Disconnect");
                window.Steps.All<SidePanel>().SelectMany(Parts<Button>).Last(button => button.IsVisible && button.Content is string words && words.StartsWith("Disconnect", StringComparison.Ordinal)).RaiseEvent(new System.Windows.RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
                Answer(window);
                Short(window, "Disconnect 2");
            }
        }),
        ("The list of the Linux systems names the one without Python and installs it there", () =>
        {
            var pc = NoPython();
            using var window = new TestWindow(Window(pc));
            Ready(window, 3);
            More(window.Steps, "Disks in Linux…");
            Says(window, "Ubuntu-24.04 has no Python 3", "It does not say it");
            window.Steps.Press("Install Python 3");
            Until(window, () => pc.Installed.Count == 1 && !Shown(window).Contains("has no Python 3"), () => "It still says it: " + Shown(window));
        })
    ];
}
