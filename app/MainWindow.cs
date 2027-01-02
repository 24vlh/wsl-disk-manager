using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using Jsy.Desktop;

namespace WslDisks.App;

/// <summary>One window with one list of disks. Everything about one disk opens in the panel beside it.</summary>
public sealed class MainWindow : AppShell
{
    /// <summary>With so many disks a person begins to look for one, and works on several at once.</summary>
    internal const int Long = 5;
    private const string Releases = "https://github.com/24vlh/wsl-disk-manager/releases";

    private readonly RecordList<Row> list = new(Lang.Say("disks"), row => row.Path, row => row.Title);
    private readonly ResultHeader answer = new() { IsSmall = true };
    private readonly Dictionary<string, MovePanel> moves = [];
    private readonly SearchField search = new(Lang.Say("list.find"));
    private readonly Filter connected, off, waits;
    private readonly FilterBar filters;
    private readonly SelectionBar ticked;
    private readonly Command groups;
    private readonly ListPage page;
    private Seen? seen;
    private int looks, newest;
    private Sight sight;
    private DateTime began, answered;
    private readonly System.Windows.Threading.DispatcherTimer timer = new() { Interval = Pauses.Every };
    /// <summary>
    /// Nothing tells the app that a terminal connected a disk. So it looks again when the window comes to the front and while the window can be seen.
    /// Linux ends by itself some 15 seconds after its last program, so looks that are further apart never keep it awake.
    /// </summary>
    /// <param name="Least">The least time between two looks that begin by themselves.</param>
    /// <param name="Every">The time between two looks while the window only stands there.</param>
    /// <param name="Patience">How long a look may take before the app says that it does not know.</param>
    internal sealed record Looks(TimeSpan Least, TimeSpan Every, TimeSpan Patience);
    internal static Looks Pauses { get; set; } = new(TimeSpan.FromSeconds(3), TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(10));
    private SidePanel? settings;
    private FindPanel? finding;
    private (int InLinux, EmptyPage? Page) nothing;
    private readonly Command open, quick, add, find, restore, after, inside, again, several, prepare, backups, back;
    private Job? watched;
    /// <summary>The last connection that did not work, until it works or the person looks again.</summary>
    private (string Path, LinuxPlace? Place, Problem Why)? failed;
    private string left = "";
    /// <summary>Work on several disks in one go. Only the disk whose turn it is shows how far it is.</summary>
    internal Turns? Several { get; set; }
    internal sealed record Turns(Job Job, IReadOnlyDictionary<string, JobStep> Steps);

    private readonly HashSet<Exception> faults = [];

    /// <summary>The app itself made a mistake. An answer of the engine and a stop are none. Only this goes into the log with the place in the program.</summary>
    internal static bool IsFault(Exception error) => error is not (Problem or OperationCanceledException);

    public MainWindow(AppStarted app, IDiskWork work) : base("WSL Disk Manager", BitmapFrame.Create(new Uri("pack://application:,,,/WSL Disk Manager;component/App.ico")))
    {
        (App, Work) = (app, AskingWork.Around(work, (lack, stop) => InstallPanel.Ask(this, lack, stop)));
        list.AddColumn(Lang.Say("column.disk"), _ => new RecordTitle("disk"), (cell, row) => (cell.Title, cell.Detail, cell.ToolTip) = (row.Title, row.IsCompact ? "" : row.Place, row.Path)).Width = 1.75;
        var linux = list.AddColumn(Lang.Say("column.linux"), _ => new RowState(), (cell, row) =>
        {
            (cell.State, cell.Label, cell.Detail) = (row.Tone, row.Linux, row.IsCompact ? "" : row.LinuxDetail);
            var job = Jobs.Find(row.Path) is { IsActive: true } active ? active : null;
            var turn = job is not null && Several is { } several && several.Job == job && several.Steps.TryGetValue(row.Path, out var step) ? step.State : (StepState?)null;
            if (turn == StepState.Waiting) (cell.State, cell.Label, cell.Detail) = (Tone.Inactive, Lang.Say("row.turn"), "");
            // It is stopped in its panel, which the button of the row opens again.
            cell.Follow(turn is null or StepState.Running or StepState.Stopping ? job : null, Lang.Say(row.Next == Do.Show ? "row.moving" : "row.working"), canStop: false);
        });
        linux.Width = 1.6;
        // In the smallest window it goes under the name. Beside it both would break in the middle of a word.
        linux.StackBelow = 520;
        // Calm on purpose: a disk that is in use is the normal case, not a warning.
        var away = list.AddText(Lang.Say("column.away"), row => row.AwayDetail.Length > 0 && !row.IsCompact ? Lang.Say("away.why", row.Away, row.AwayDetail) : row.Away);
        away.Width = 1.25;
        // Beside a panel in a small window the name of a disk file needs this room more.
        away.HideBelow = 620;
        var room = list.AddText(Lang.Say("column.free"), row => row.Free);
        room.FitTo("000 GB of 000 GB");
        room.HideBelow = 900;
        list.AddStep(row => row.Next == Do.None ? null : new NextStep(Way(row.Next), () => Next(row.Path), row.Next != Do.Show && Jobs.IsHeld(row.Path) ? Lang.Say("menu.working") : null),
            [.. Enum.GetValues<Do>().Where(next => next != Do.None).Select(Way)]);
        // People open the files of a connected disk more than anything else, so one press does it. Without room both are the first lines of the menu.
        var shows = list.AddActions(
            new RowAction<Row>("openFolder", Lang.Say("menu.open"), row => Work.ShowFolder(Linux(row), Folder(row))) { Shows = row => row.IsConnected },
            new RowAction<Row>("terminal", Lang.Say("menu.terminal"), row => Work.ShowTerminal(Linux(row), Folder(row))) { Shows = row => row.IsConnected });
        shows.HideBelow = 760;
        list.AddMenu(row => Lang.Say("row.more", row.Title), Others);
        list.Hint = row => row.Hint;
        list.Chosen += row => ShowDisk(row, Show);
        list.Activated += row => ShowDisk(row, Open);

        open = new Command(Lang.Say("open.files"), OpenFiles, "openFolder", "Ctrl+O");
        quick = new Command(Lang.Say("open.short"), OpenFiles, "openFolder");
        add = new Command(Lang.Say("new.disk"), NewDisk, "add", "Ctrl+N");
        find = new Command(Lang.Say("find.disks"), Find, "search");
        restore = new Command(Lang.Say("open.restore"), Restore, "restore");
        after = new Command(Lang.Say("open.after"), () => OpenFresh(() => new ReturnPanel(this), panel => panel.Draw()), "restart");
        inside = new Command(Lang.Say("open.inside"), () => OpenFresh(() => new LinuxPanel(this), panel => panel.Draw()), "terminal");
        several = new Command(Lang.Say("menu.several"), BackUpSeveral, "archive");
        backups = new Command(Lang.Say("menu.all"), AllBackups, "archive");
        prepare = new Command(Lang.Say("menu.prepare"), () => { Open(new PreparePanel(this, Fit)); }, "checklist");
        back = new Command(Lang.Say("rebuild.back"), BringDisksBack, "rollback") { IsHidden = true };
        again = new Command(Lang.Say("refresh"), () => { failed = null; return Refresh(); }, "refresh", "F5");
        // The four ways to begin stand side by side. None of them starts by itself.
        Filter all = new(Lang.Say("list.all"));
        connected = new(Lang.Say("row.connected"), () => Counted(row => row.IsConnected));
        off = new(Lang.Say("row.off"), () => Counted(row => !row.IsConnected));
        waits = new(Lang.Say("list.waits"), () => Counted(row => row.NeedsYou), Tone.Caution);
        filters = FilterBar.OneOf(all, connected, off, waits);
        search.TextChanged += (_, _) => Fill();
        filters.Changed += Fill;
        ticked = list.SelectionBar(count => Lang.Count("list.chosen", count), new Command(Lang.Say("do.connect"), ConnectSeveral, "attachDisk"), new Command(Lang.Say("do.disconnect"), DisconnectSeveral, "detachDisk"),
            new Command(Lang.Say("list.backup"), BackUpSeveral, "backup"), new Command(Lang.Say("menu.group"), () => { Open(new GroupPanel(this, [.. All().Where(row => list.Ticked.Contains(row.Path))])); }, "grid"),
            new Command(Lang.Say("shortcut.menu"), () => { Open(new ShortcutPanel(this, [.. All().Where(row => list.Ticked.Contains(row.Path))])); }, "link"));
        groups = new Command(Lang.Say("groups"), () => OpenFresh(() => new GroupsPanel(this), panel => panel.Draw()), "grid");
        // In a narrow window it stays a line in the menu beside it, as the symbols of a row do. Otherwise that menu would stand alone in a line of its own.
        var looks = new Border { Child = again.SymbolButton() };
        var tools = new Ends(Words.Title(Lang.Say("disks")), new Cluster(new SplitButton(quick, [open, find, restore], Look.Main), add.Button(), groups.Button(), looks, new MenuButton(Lang.Say("list.menu"), More)));
        page = new ListPage(list) { Tools = new Stack(tools, answer, search) };
        page.SizeChanged += (_, _) => looks.Visibility = page.ActualWidth < 500 ? Visibility.Collapsed : Visibility.Visible;

        var place = AddPage(Lang.Say("disks"), () => page);
        place.HelpSubject = "start";
        foreach (var command in new[] { open, add, find, restore, several, prepare, back, after, inside, backups }) place.Commands.Add(command);
        // The key alone would be known only to those who read about it, so the menu of the page has it too.
        place.Refresh = again;
        Jobs.StateChanged += Draw;
        Jobs.StateChanged += () => { foreach (var job in Jobs.All.Where(job => job.Error is { } error && IsFault(error) && faults.Add(error))) App.Data.Log(job.Error!, job.Title); };
        TakeFiles(Lang.Say("drop.title"), Lang.Say("drop.is"), files => _ = LookInto(files), files => files.All(file => Files.Endings.Contains(System.IO.Path.GetExtension(file).TrimStart('.'), StringComparer.OrdinalIgnoreCase)));

        Help = () => About.Add(new HelpSubjects(app.Options.From) { Files = System.IO.Path.Combine(AppData.AppFolder, "Licences") }, app);
        Command[] general =
        [
            new(Lang.Say("settings"), () => { Open(settings ??= Settings()); }, "adjustments", "Ctrl+,"),
            new(Lang.Say("help"), () => ShowHelp(), "help", "F1")
        ];
        Header.SetCommands(general);
        foreach (var command in general) Commands.Add(command);
        answer.Run(Lang.Say("answer.look"));
        // It reads its own list and what Linux shows now. It looks for nothing: that begins only with the person.
        Loaded += async (_, _) =>
        {
            await Refresh();
            // In another language the window is made again, and then nobody opened the app.
            if (Work.HasBegun) return;
            Work.HasBegun = true;
            await Begin();
            if (Work.Preferences.LooksForVersions) await LookForVersion(false);
        };
        Activated += (_, _) => LookAgain(isBack: true);
        // A shortcut brings the open window to the front, and this is what it came for.
        Activated += async (_, _) => { if (Work.HasBegun && seen is not null && Work.Asked() is { } order) await Follow(order); };
        timer.Tick += (_, _) => LookAgain(isBack: false);
        timer.Start();
        Closed += (_, _) => timer.Stop();
    }

    internal AppStarted App { get; }
    internal IDiskWork Work { get; }
    internal Seen? Seen => seen;
    /// <summary>What is asked for or installed now, for each Linux.</summary>
    internal Dictionary<(Guid Linux, Kit Kit), InstallPanel> Installing { get; } = [];
    /// <summary>What was installed since the app was opened. A message that says it is missing looks again then.</summary>
    internal HashSet<(Guid Linux, Kit Kit)> Installed { get; } = [];
    /// <summary>Of how many lists that could not be read the person knows already.</summary>
    private int aside;

    /// <summary>What the button of a row says.</summary>
    internal static string Way(Do next) => Lang.Say(next switch
    {
        Do.Connect => "do.connect", Do.Show => "do.show", Do.GoOn => "do.goOn", Do.PutBack => "do.putBack", Do.Repair => "do.repair", Do.Backups => "do.backups", Do.Find => "do.find", Do.Place => "do.place", Do.Choose => "do.choose", Do.Free => "do.free", Do.Keep => "inside.keep", _ => "do.disconnect"
    });

    /// <summary>The menu of the page: what belongs to all disks, and how the list looks.</summary>
    private IEnumerable<Command?> More()
    {
        bool isLong = HasLongList;
        return
        [
            several, prepare, .. Work.Waiting is null ? Array.Empty<Command?>() : [back], null,
            after, inside, backups, null,
            new(Lang.Say("list.compact"), () => Prefer(Work.Preferences with { IsCompact = !Work.Preferences.IsCompact }), Work.Preferences.IsCompact ? "check" : "reorder"),
            // A long list always has them.
            new(Lang.Say("list.search"), () => Prefer(Work.Preferences with { HasSearch = !Work.Preferences.HasSearch }), isLong || Work.Preferences.HasSearch ? "check" : "filter") { Off = isLong ? Lang.Say("list.always", Long) : null },
            again
        ];
    }

    /// <summary>How the list looks changes at once.</summary>
    private void Prefer(Preferences wanted)
    {
        Work.Preferences = wanted;
        Draw();
    }

    private bool HasLongList => seen is { Overview.Disks.Length: >= Long };

    /// <summary>Looks where the person says. A search that still runs, or whose result nobody has seen, comes back instead of a second one.</summary>
    internal async Task Find()
    {
        if (finding is { IsWaiting: true })
        {
            Open(finding);
            return;
        }
        finding = new FindPanel(this);
        if (Open(finding)) await finding.Begin();
    }

    /// <summary>The window of Windows for files opens at once and takes several.</summary>
    internal async Task OpenFiles()
    {
        var files = FileChoice.OpenFiles("disk", Files.All, Lang.Say("open.title"));
        if (files.Count > 0) await LookInto(files);
    }

    /// <summary>Says what these files are. Nothing is added or changed by it. A list of disks and a single backup have more to offer than a file, so each has its own panel.</summary>
    internal async Task LookInto(IReadOnlyCollection<string> files)
    {
        // Among other files a list is one line of the panel, because opening it at once would pass over the others.
        if (files.Count == 1 && Files.IsList(files.First()))
        {
            await OpenList(files.First());
            return;
        }
        if (files.Count == 1 && Rules.IsZip(files.First()))
        {
            await Restore(files.First());
            return;
        }
        var panel = new FilesPanel(this, files);
        if (Open(panel)) await panel.Begin();
    }

    /// <summary>A disk from a backup or from any disk file: first what it is, then every way that is open to it.</summary>
    internal void Restore() => Open(new RestorePanel(this));

    internal async Task Restore(string file)
    {
        var panel = new RestorePanel(this);
        if (Open(panel)) await panel.Look(file);
    }

    /// <summary>A list that was written before WSL was set up again. Its disks come into the list of the app and wait there.</summary>
    internal async Task OpenList(string file)
    {
        try
        {
            var saved = await Work.OpenList(file);
            await Refresh();
            Open(new BringBackPanel(this, saved));
        }
        catch (Refusal refusal) { Failed(Result.Of(refusal, false)); }
    }

    /// <summary>The disks that wait since WSL was set up again.</summary>
    internal void BringDisksBack()
    {
        if (Work.Waiting is { } saved) Open(new BringBackPanel(this, saved));
        else Tell(Outcome.Information, Lang.Say("rebuild.nothing"));
    }

    /// <summary>These files come into the list. One that cannot says why.</summary>
    internal async Task AddFiles(string[] files)
    {
        var answers = await Work.AddFiles(files);
        await Refresh();
        if (answers.FirstOrDefault(answer => !answer.Result.Ok) is { Result: { } bad }) Failed(bad);
        else ShowDisk(answers[0].Result.Disk?.Path ?? answers[0].Path);
    }

    private async Task NewDisk()
    {
        var panel = new NewDiskPanel(this);
        if (Open(panel)) await panel.Begin();
    }

    /// <summary>The disks that can be copied or prepared now.</summary>
    private Row[] Fit => seen is null ? [] : [.. All().Where(row => !Jobs.IsHeld(row.Path) && Rows.Blocked(View(row)) is null)];

    /// <summary>Several disks as one set. Those that are ticked in the list are ticked there too.</summary>
    internal void BackUpSeveral()
    {
        Row[] fit = Fit;
        if (list.Ticked.Count > 0 && fit.All(row => !list.Ticked.Contains(row.Path))) Tell(Outcome.Information, Lang.Say("several.noBackup"));
        else Open(new BackUpSetPanel(this, fit, [.. list.Ticked]));
    }

    /// <summary>What a shortcut asks for, or else the disks that somebody wants whenever the app opens. Those wait while everything is paused.</summary>
    private async Task Begin()
    {
        if (Work.Asked() is { } order) await Follow(order);
        else if (seen is { Overview.Pause.Since: null } && All().Where(row => !row.IsConnected && View(row).Disk.Opens).ToArray() is { Length: > 0 } rows) await ConnectAll(rows, isAsked: false);
    }

    private async Task Follow(StartOrder order)
    {
        if (seen is null) return;
        var (disks, unknown) = order.Pick([.. seen.Overview.Disks.Select(view => view.Disk)]);
        if (unknown.Length > 0)
        {
            Tell(Outcome.Warning, Lang.Say("shortcut.unknown", string.Join(", ", unknown)), null, Lang.Say("shortcut.unknownIs"));
            return;
        }
        Row[] away = [.. All().Where(row => !row.IsConnected && disks.Any(disk => disk.Path == row.Path))];
        if (away.Length > 0) await ConnectAll(away);
        else Tell(Outcome.Verified, Lang.Say("shortcut.there"));
    }

    /// <summary>One press connects them, one after another. Each says how it went.</summary>
    private Task ConnectSeveral() => ConnectAll([.. All().Where(row => list.Ticked.Contains(row.Path))]);

    internal async Task ConnectAll(Row[] rows, bool isAsked = true)
    {
        Row[] fit = [.. rows.Where(row => !Jobs.IsHeld(row.Path) && row.Next is Do.Connect or Do.Place or Do.Choose)];
        if (fit.Length == 0)
        {
            if (isAsked) Tell(Outcome.Information, Lang.Say("several.noneAway"));
            return;
        }
        var panel = new ConnectSeveralPanel(this, fit);
        if (Open(panel)) await panel.Begin();
    }

    internal void DisconnectAll(Row[] rows)
    {
        Row[] fit = [.. rows.Where(row => !Jobs.IsHeld(row.Path) && Rows.IsHeld(View(row)) && Stopped(row) is null)];
        if (fit.Length > 0) Open(new SeveralPanel(this, fit));
        else Tell(Outcome.Information, Lang.Say("several.noneConnected"));
    }

    internal SavedDisk[] Saved => seen is null ? [] : [.. seen.Overview.Disks.Select(view => view.Disk)];

    /// <summary>The disks that belong together, by the name of their group.</summary>
    internal (string Name, Row[] Rows)[] Groups => seen is null ? [] : [.. All().Where(row => row.Group.Length > 0).GroupBy(row => row.Group, StringComparer.CurrentCultureIgnoreCase).OrderBy(group => group.Key, StringComparer.CurrentCultureIgnoreCase).Select(group => (group.Key, group.ToArray()))];

    private void DisconnectSeveral()
    {
        DisconnectAll([.. All().Where(row => list.Ticked.Contains(row.Path))]);
    }

    /// <summary>What was done has no tick any more. What is left can be tried again.</summary>
    internal void Untick(string[] done) => list.SetTicked(list.Ticked.Except(done).ToArray());

    internal Task Refresh() => LookNow(false);

    /// <summary>Looks without being asked. Rows that call a disk free say that they are not sure until the answer is there.</summary>
    /// <param name="isBack">The person comes back to the window, so anything can have happened meanwhile.</param>
    private void LookAgain(bool isBack)
    {
        timer.Interval = Pauses.Every;
        if (seen is null || !IsVisible || WindowState == System.Windows.WindowState.Minimized) return;
        var since = DateTime.UtcNow - began;
        if (since < Pauses.Least)
        {
            // The last look may have missed what happened right after it.
            if (isBack && since >= TimeSpan.Zero) timer.Interval = Pauses.Least - since;
            return;
        }
        // One that still runs is given up only when its time is over.
        if (newest < looks && since < Pauses.Patience) return;
        // The PC can have slept since the last answer.
        if (sight == Sight.Sure && (isBack || DateTime.UtcNow - answered > 2 * Pauses.Every)) Doubt(Sight.Looking);
        _ = LookNow(true);
    }

    private void Doubt(Sight now)
    {
        if (sight == now) return;
        sight = now;
        Draw();
    }

    /// <summary>A look that takes too long leaves nobody with an old answer.</summary>
    private async Task Wait(int number)
    {
        await Task.Delay(Pauses.Patience);
        if (newest < number) Doubt(Sight.Silent);
    }

    /// <param name="isQuiet">Nobody asked for this look, so only the rows say that it failed.</param>
    private async Task LookNow(bool isQuiet)
    {
        // Looks overlap. One that began earlier and ends later saw an older state, so it changes nothing.
        int number = ++looks;
        began = DateTime.UtcNow;
        Seen answer;
        _ = Wait(number);
        try { answer = await Work.Look(); }
        catch (Refusal refusal)
        {
            if (number < newest) return;
            Doubt(Sight.Silent);
            if (isQuiet && seen is not null) return;
            // Without its own list the app knows no disk. It says so in place of an empty page.
            var result = Result.Of(refusal, false);
            Tell(Outcome.Failure, new Problem(result).Message, new Command(Lang.Say("refresh"), Refresh), result.Detail);
            this.answer.Show(Verdict.No, Lang.Say("answer.blind"));
            return;
        }
        if (number < newest) return;
        var known = seen?.Overview.Disks.Select(view => view.Disk.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
        (newest, seen, sight, answered) = (number, answer, Sight.Sure, DateTime.UtcNow);
        if (seen.PutAside.Length > aside)
        {
            aside = seen.PutAside.Length;
            Tell(Outcome.Warning, Lang.Say("answer.aside"), new Command(Lang.Say("find.disks"), Find), string.Join("\n", seen.PutAside));
        }
        Draw();
        // A disk that is new in the list may stand below the edge of the window, and then nobody sees that it came. Who is in the list with the keyboard keeps their place.
        if (known is not null && !list.IsKeyboardFocusWithin && All().FirstOrDefault(row => !known.Contains(row.Path)) is { } came) list.ChosenId = came.Path;
    }

    /// <summary>
    /// The last look can be hours old. What says which Linux runs, and what is lost when it ends, looks again first. A Linux that does not answer holds nobody up.
    /// </summary>
    /// <returns>The look. It may still go on.</returns>
    private async Task<Task> LookFirst()
    {
        var look = Refresh();
        await Task.WhenAny(look, Task.Delay(1500));
        return look;
    }

    /// <summary>Opens a panel about the state of Linux. When the look takes longer, the panel says what was known and is drawn again afterwards.</summary>
    private async Task OpenFresh<T>(Func<T> make, Action<T> renew) where T : SidePanel
    {
        var look = await LookFirst();
        if (seen is null) await look;
        if (seen is null) return;
        var panel = make();
        if (!Open(panel) || look.IsCompleted) return;
        var first = panel.Body;
        await look;
        // Something that the person began there meanwhile stays.
        if (ReferenceEquals(panel.Body, first)) renew(panel);
    }

    /// <summary>What the window knows about the disks and the work on them has changed. An open panel follows it with <see cref="Follow"/>.</summary>
    private event Action? Renewed;

    /// <summary>
    /// A panel says what holds for a disk, and that can change while it is open or lies behind another one. A look takes seconds on a busy computer,
    /// so a panel can also open before the newest one has ended. Without this it would keep "Wait until the work on it ends" for good.
    /// </summary>
    internal void Follow(SidePanel panel, Action renew)
    {
        void Begin()
        {
            Renewed -= renew;
            Renewed += renew;
            renew();
        }
        panel.Loaded += (_, _) => Begin();
        panel.Unloaded += (_, _) => Renewed -= renew;
        if (panel.IsLoaded) Begin();
    }

    /// <summary>The ways to begin. Linux may use a disk already, for example one that a script connected. Then this is the nearest way, and Linux has said it without a search.</summary>
    private EmptyPage Nothing()
    {
        int inLinux = seen!.Overview.Others.Count(other => other.Disk.IsConnected);
        if (nothing.Page is { } same && nothing.InLinux == inLinux) return same;
        LineButton[] ways = [new(open, Lang.Say("none.open")), new(new Command(Lang.Say("none.new"), NewDisk, "add"), Lang.Say("none.newIs")), new(find, Lang.Say("none.find")), new(restore, Lang.Say("none.restore"))];
        if (inLinux > 0) ways = [new(inside, Lang.Count("none.inside", inLinux)), .. ways];
        nothing = (inLinux, new("disk", Lang.Say("none.title"), Lang.Say("none.why") + "\n\n" + Lang.Say("none.text"), new ActionCards(ways), Words.Small(Lang.Say("none.drop"))));
        return nothing.Page!;
    }

    private void Draw()
    {
        if (seen is null) return;
        string lacks = WslWords;
        foreach (var command in new[] { open, quick, add, find, restore, after, inside, back }) command.Off = lacks.Length > 0 ? Lang.Say(lacks) : null;
        foreach (var command in new[] { several, prepare }) command.Off = lacks.Length > 0 ? Lang.Say(lacks) : HasDisks ? null : Lang.Say("list.none");
        back.IsHidden = Work.Waiting is null;
        // Without a disk there is nothing to say about them.
        list.Empty = lacks.Length == 0 ? Nothing() : Lacking(lacks);
        answer.Visibility = seen.Overview.Disks.Length > 0 ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;
        bool hasSearch = seen.Overview.Disks.Length > 0 && (HasLongList || Work.Preferences.HasSearch);
        search.Visibility = hasSearch ? System.Windows.Visibility.Visible : System.Windows.Visibility.Collapsed;
        // What nobody can see must not hide a disk.
        if (!hasSearch && page.Filters is not null)
        {
            search.Clear();
            filters.Clear();
        }
        page.Filters = hasSearch ? filters : null;
        // With two disks there is something to do for both of them in one go.
        bool canTick = seen.Overview.Disks.Length > 1;
        list.CanTick = canTick;
        page.Selection = canTick ? ticked : null;
        bool hasGroups = seen.Overview.Disks.Any(view => view.Disk.Group is not null);
        groups.IsHidden = !hasGroups;
        list.GroupBy(hasGroups ? row => row.Group.Length > 0 ? row.Group : Lang.Say("groups.none") : null,
            (one, other) => one.Group.Length == 0 || other.Group.Length == 0 ? other.Group.Length.CompareTo(one.Group.Length) : string.Compare(one.Group, other.Group, StringComparison.CurrentCultureIgnoreCase));
        Fill();
        Renewed?.Invoke();
        var going = Going();
        Watch(going.Keys.Select(path => Jobs.Find(path)).FirstOrDefault());
        left = watched?.Left ?? "";
        var (kind, words, next, path) = Rows.Answer(seen, going, left, Jobs.IsHeld);
        if (kind == Verdict.Running)
        {
            answer.Show(kind, "");  // The earlier answer is no longer true, so it does not stay.
            answer.Run(words);
            return;
        }
        if (kind == Verdict.Yes && sight == Sight.Silent)
        {
            answer.Show(Verdict.NeedsYou, Lang.Say("answer.silent"), next: new Command(Lang.Say("refresh"), Refresh));
            return;
        }
        if (kind == Verdict.Yes && failed is { } bad && All().FirstOrDefault(row => row.Path == bad.Path) is { Next: Do.Connect or Do.Place } away)
        {
            // Nothing is broken, but the person wanted something that is not there.
            answer.Show(Verdict.NeedsYou, Lang.Say("answer.failed", away.Title), next: new Command(Lang.Say("answer.why"), () => ShowProblem(away, bad.Place, bad.Why)));
            return;
        }
        // A Linux that was installed anew is another one for every disk. One button brings them all back, so nobody chooses it for each.
        if (Work.Waiting is { } waiting && (kind == Verdict.Yes && next == Do.None || next == Do.Choose && waiting.Disks.Any(disk => disk.Path == path)))
        {
            answer.Show(Verdict.NeedsYou, Lang.Count("answer.waiting", waiting.Disks.Length), next: new Command(Lang.Say("rebuild.back"), BringDisksBack));
            return;
        }
        bool names = kind == Verdict.Yes && next == Do.None && seen.OldNames > 0;
        var way = next switch
        {
            Do.GoOn or Do.PutBack or Do.Repair or Do.Backups or Do.Find or Do.Choose or Do.Free => new Command(Way(next), () => Next(path)),
            Do.Keep => new Command(Way(next), () => Keep(path)),
            // The drive is nearly full, and the quickest help is another drive.
            Do.Show => new Command(Lang.Say("menu.move"), () => Move(All().First(row => row.Path == path))) { Off = Jobs.IsHeld(path) ? Lang.Say("menu.working") : null },
            _ => null
        };
        answer.Show(kind, names ? words + " " + Lang.Count("answer.names", seen.OldNames) : words, next: way is not null ? way : names ? new Command(Lang.Say("answer.showNames"), Names) : null);
    }

    private int Counted(Func<Row, bool> which) => seen is null ? 0 : All().Count(row => search.Finds(row.Texts) && which(row));

    /// <summary>The rows that the search and the filter leave.</summary>
    private void Fill()
    {
        if (seen is null) return;
        bool isCompact = Work.Preferences.IsCompact;
        list.SetItems(All().Select(row => row with { Now = Jobs.Find(row.Path)?.State, IsCompact = isCompact }),
            row => search.Finds(row.Texts) && (!connected.IsOn || row.IsConnected) && (!off.IsOn || !row.IsConnected) && (!waits.IsOn || row.NeedsYou));
        filters.Refresh();
        page.Show(seen.Overview.Disks.Length > 0 && list.Items.Count == 0 ? ListState.NothingFound : ListState.Ready);
    }

    /// <summary>The line above the list says about how long the move still takes, so it changes with its job.</summary>
    private void Watch(Job? job)
    {
        if (watched == job) return;
        if (watched is not null) watched.Changed -= Tell;
        watched = job;
        if (job is not null) job.Changed += Tell;
    }

    private void Tell()
    {
        if (watched is not null && watched.Left != left) Draw();
    }

    /// <summary>What a disk can do besides the button of its row.</summary>
    internal IEnumerable<Command?> Others(Row row)
    {
        var view = View(row);
        string? blocked = CannotCopy(row), away = view.State is State.FileMissing or State.DriveMissing ? Lang.Say("menu.noFile") : null;
        // The button of such a disk leads to its question. It can still be taken away, or connected to save files.
        bool asks = row.Next == Do.Repair || view.Unfinished is { Step: "look" };
        return
        [
            .. !asks ? Array.Empty<Command?>() : row.IsAway ? [new(Lang.Say("do.connect"), () => Connect(row), "attachDisk"), null] : [new(Lang.Say("do.disconnect"), () => TakeAway(row), "detachDisk"), null],
            new(Lang.Say("menu.open"), () => Work.ShowFolder(Linux(row), Folder(row)), "openFolder") { Off = Rows.IsShown(view) ? null : Lang.Say("menu.notConnected") },
            new(Lang.Say("menu.terminal"), () => Work.ShowTerminal(Linux(row), Folder(row)), "terminal") { Off = Rows.IsShown(view) ? null : Lang.Say("menu.notConnected") },
            new(Lang.Say("menu.how"), () => How([row.Path]), "adjustments") { Off = CannotChoose(row) },
            View(row).State == State.CutOff ? new Command(Lang.Say("restart.wsl"), () => RestartWsl(row), "refresh") : null,
            new(Lang.Say("menu.file"), () => Work.ShowFile(row.Path), "search") { Off = away },
            new(Lang.Say("menu.group"), () => { Open(new GroupPanel(this, [row])); }, "grid"),
            new(Lang.Say("shortcut.menu"), () => { Open(new ShortcutPanel(this, [row])); }, "link"),
            null,
            new(Lang.Say("menu.copy"), () => { Open(new CopyPanel(this, Source.Of(row))); }, "copy") { Off = CannotTake(row) },
            new(Lang.Say("menu.inside"), () => { Open(new InsidePanel(this, Source.Of(row))); }, "archive") { Off = CannotTake(row) },
            new(Lang.Say("menu.backups"), () => Backups(row), "backup"),
            new(Lang.Say("menu.move"), () => Move(row), "remap") { Off = blocked },
            null,
            new(Lang.Say("menu.check"), () => Check(row), "driveCheck") { Off = blocked },
            new(Lang.Say("menu.repair"), () => Repair(row), "recovery") { Off = blocked },
            new(Lang.Say("menu.room"), () => Room(row), "freeSpace") { Off = blocked },
            null,
            new(Lang.Say("menu.leave"), () => Leave(row), "backupVerified") { Off = blocked },
            new(Lang.Say("menu.forget"), () => Forget(row), "close") { Off = away is not null ? null : blocked ?? (Rows.IsHeld(view) ? Lang.Say("menu.connected") : null) }
        ];
    }

    // What the panels ask about a disk

    internal Row[] Disks => seen is null ? [] : All();
    /// <summary>Why nobody can look into this disk or take files out of it now. A copy that waits for the person is no reason.</summary>
    internal string? CannotTake(Row row) => CannotCopy(row) ?? (View(row).State is State.Unusable or State.Twin or State.CutOff or State.OpenInWindows or State.NotAllowed or State.Unknown ? row.Linux : null);
    /// <summary>Why nothing can be done with the whole disk now.</summary>
    internal string? CannotCopy(Row row) => Jobs.IsHeld(row.Path) ? Lang.Say("menu.working") : Rows.Blocked(View(row));
    /// <summary>Why no backup can be put back over this disk now. A file that is gone is the best reason to do it.</summary>
    internal string? Holds(Row row) => Jobs.IsHeld(row.Path) || View(row).State == State.Working ? Lang.Say("menu.working") : View(row).Unfinished is { IsDone: false } ? Lang.Say("menu.unfinished") : null;
    /// <summary>
    /// The Linux that does work on this disk: its own, or the only one that there is. Null when the person has to say it.
    /// That is so with several of them, and also when the disk belongs to a Linux that is gone, because nothing takes its place in silence.
    /// </summary>
    internal Guid? Worker(string? disk) => (disk is null ? null : View(disk)?.Home.Distribution) is { } own ? Systems.FirstOrDefault(linux => linux.Id == own)?.Id : Systems.Length == 1 ? Systems[0].Id : null;
    /// <summary>What waits on this disk to be finished or taken back.</summary>
    internal Work? Half(string path) => View(path)?.Unfinished is { IsDone: false } work ? work : null;
    /// <summary>Where Linux shows its files now, or null.</summary>
    internal (string Linux, string Folder)? Shown(string path) => View(path) is { Linux: { IsConnected: true, Folder: { } folder } } view ? (Rows.Linux(view), folder) : null;

    internal void Check(Row row) => Open(new CheckPanel(this, row));
    internal void Leave(Row row) => Open(new LeavePanel(this, row));
    internal async Task Repair(Row row)
    {
        var panel = new RepairPanel(this, row, LastBackup(row));
        if (Open(panel)) await panel.Begin();
    }

    internal Task BackupsAt(string path) => Disks.FirstOrDefault(row => row.Path == path) is { } row ? Backups(row) : Task.CompletedTask;
    internal async Task AllBackups()
    {
        var panel = new AllBackupsPanel(this);
        if (Open(panel)) await panel.Begin();
    }

    /// <summary>All backups, and right away the question where else to look.</summary>
    internal async Task MoreBackups()
    {
        var panel = new AllBackupsPanel(this);
        if (!Open(panel)) return;
        await panel.Begin();
        await panel.More();
    }

    /// <summary>Why Linux and folder of this disk cannot be chosen now. A file or a drive that is away is no reason, because the choice is for later.</summary>
    internal string? CannotChoose(Row row) => View(row) is var view && (view.State == State.Working || Jobs.IsHeld(row.Path)) ? Lang.Say("menu.working") : view.Unfinished is { IsDone: false } ? Lang.Say("menu.unfinished") : null;

    internal DateTimeOffset? LastBackup(Row row) => seen!.Backed.TryGetValue(row.Path, out var when) ? when : null;

    internal async Task Backups(Row row)
    {
        var panel = new BackupsPanel(this, row);
        if (Open(panel)) await panel.Begin();
    }

    internal async Task PutBack(Row row, Backup backup)
    {
        var state = View(row).State;
        Open(new PutBackPanel(this, row, backup, state, state == State.DriveMissing ? (await Work.Plan(row.Title)).Place : null));
    }

    /// <summary>Its row comes only with the disk.</summary>
    internal void PutBack(Lost disk) => Open(new PutBackPanel(this, new Row(disk.Path, disk.Name, "", Tone.Inactive, "", "", "", "", false, "", Do.None), disk.Newest, null, Rules.Folder(disk.Path)));

    private void Room(Row row) => Open(new RoomPanel(this, row, View(row)));

    /// <summary>The last answer in a panel. It closes, and what could not be done is said above the list, because the question comes back in the row.</summary>
    internal async Task End(Task<Result> work)
    {
        var result = await work;
        ClosePanel();
        await Refresh();
        if (!result.Ok) Failed(result);
        else if (Stays(result) is { } stays) Tell(Outcome.Information, stays, new Command(Lang.Say("do.show"), () => ShowDisk(result.CopyOn!.Path)));
    }

    /// <summary>Undone work can leave a copy that had finished. Nobody would look for it, and it takes room.</summary>
    internal static string? Stays(Result result) => result.CopyOn is { } disk ? Lang.Say("undo.stays", Rows.Title(disk)) : null;

    internal void Failed(Result result) => Tell(Outcome.Failure, new Problem(result).Message, null, result.Detail);

    private async Task Forget(Row row)
    {
        if (!await Ask(new ConfirmPanel(Lang.Say("forget.question", row.Title), Lang.Say("forget.verb"), Lang.Say("forget.message"), danger: false).Goes(Lang.Say("forget.goes", row.Title)).Stays(row.Path))) return;
        await End(Work.Forget(row.Path));
    }

    /// <summary>A row shows its disk beside the list. One that moves shows its move.</summary>
    /// <param name="open">Show leaves the keyboard in the list, Open takes it along.</param>
    private void ShowDisk(Row row, Func<SidePanel, bool> open) => open(row.Next == Do.Show ? moves[row.Path] : new DiskFacts(this, row, View(row)));

    /// <summary>What is true about this disk now, after something was done with it. It is chosen in the list too.</summary>
    internal void ShowDisk(string path)
    {
        if (All().FirstOrDefault(row => row.Path == path) is not { } row) return;
        list.ChosenId = path;
        ShowDisk(row, Open);
    }

    /// <summary>The disks that move now, each with the file that its content goes to.</summary>
    private Dictionary<string, string> Going() => moves.Where(move => Jobs.Find(move.Key) is { IsActive: true }).ToDictionary(move => move.Key, move => move.Value.To);
    private Row[] All() => Rows.Of(seen!, Going(), sight);

    private DiskView View(Row row) => View(row.Path)!;
    internal DiskView? View(string path) => seen?.Overview.Disks.FirstOrDefault(view => view.Disk.Path.Equals(path, StringComparison.OrdinalIgnoreCase));
    /// <summary>Other disks that wait for the same Linux, which is gone. One answer can be for all of them.</summary>
    internal DiskView[] Alone(DiskView view) => [.. seen!.Overview.Disks.Where(other => other != view && other.State == State.LinuxGone && other.Home.Distribution == view.Home.Distribution)];
    internal string Folder(Row row) => View(row) is var view ? view.Linux?.Folder ?? view.Disk.Mount ?? "/" + EngineWork.Plain(row.Title) : "";

    /// <summary>What WSL lacks on this PC, as the key of its words. Empty when it is ready.</summary>
    private string WslWords => seen!.Wsl switch { Wsl.Missing => "wsl.missing", Wsl.TooOld => "wsl.old", Wsl.NoLinux => "wsl.none", Wsl.NeedsRestart => "wsl.restart", _ => "" };
    private string Install => seen!.Wsl == Wsl.TooOld ? "wsl --update" : "wsl --install";

    private bool isGetting;
    private Problem? notGot;

    /// <summary>What stands in place of the list on a PC that cannot use a disk yet, with the one step that helps.</summary>
    private EmptyPage Lacking(string lacks)
    {
        if (isGetting) return new EmptyPage("terminal", Lang.Say("wsl.runs"), Lang.Say("wsl.runsText")) { IsRunning = true };
        var again = new Command(Lang.Say("refresh"), Refresh);
        if (seen!.Wsl == Wsl.NeedsRestart) return new EmptyPage("refresh", Lang.Say(lacks), Lang.Say(lacks + "Text"), again.Button(Look.Main));
        var page = new EmptyPage("terminal", Lang.Say(lacks), notGot?.Message ?? Lang.Say(lacks + "Text"), new Command(Lang.Say(lacks + "Get"), GetWsl).Button(Look.Main), again.Button(),
            new CopyButton(Install, () => Install, Lang.Say("wsl.copy")));
        return page;
    }

    private async Task GetWsl()
    {
        (isGetting, notGot) = (true, null);
        Draw();
        try { if (await Work.GetWsl() is { Ok: false } refused) notGot = new Problem(refused); }
        finally { isGetting = false; }
        await Refresh();
        Draw();
    }

    internal bool HasDisks => seen is { Overview.Disks.Length: > 0 };
    internal Holder[] Users(Row row) => seen!.Overview.Disks.FirstOrDefault(view => view.Disk.Path == row.Path)?.Holders ?? [];
    /// <summary>The disk that has this name already, in any folder.</summary>
    internal Row? Called(string name) => All().FirstOrDefault(row => row.Title.Equals(name, StringComparison.CurrentCultureIgnoreCase));
    /// <summary>The disk that is connected at this folder in Linux.</summary>
    internal Row? Under(string folder) => All().FirstOrDefault(row => View(row) is { Linux: { IsConnected: true } linux } && linux.Folder == folder);

    /// <summary>What a free disk allows now, in one sentence with the next step. A drive is free only when no other disk on it is connected.</summary>
    internal string Freed(Row row) => View(row).Room is not { IsRemovable: true } ? Lang.Say("free.done", row.Title)
        : Rows.Beside(seen!, row.Path) is { } other ? Lang.Say(Rows.IsSilent(other) ? "free.doneSilent" : "free.doneFile", row.Title, row.Drive, Rows.Title(other.Disk)) : Lang.Say("free.doneDrive", row.Title, row.Drive);

    /// <summary>What to know before the drive is unplugged, or nothing for a drive inside the PC.</summary>
    internal string Drive(Row row)
    {
        if (View(row).Room is not { IsRemovable: true }) return "";
        if (row.IsDoubted) return Lang.Say("free.wait", row.Title, row.Drive);
        return Rows.Beside(seen!, row.Path) is not { } other ? Lang.Say("free.eject", row.Drive) : Lang.Say(Rows.IsSilent(other) ? "free.otherSilent" : "free.other", Rows.Title(other.Disk), row.Drive);
    }

    internal void Next(string path)
    {
        var row = All().First(row => row.Path == path);
        switch (row.Next)
        {
            case Do.Connect: _ = Connect(row); break;
            case Do.Place or Do.Choose: How([path]); break;
            // Closing the panel ended the tries. This one begins again with the work that is still open.
            case Do.Free: Free(row, new Result(WslDisks.End.Refused, Codes.Held, Unfinished: View(row).Unfinished?.Id)); break;
            case Do.GoOn: ShowStopped(row); break;
            case Do.PutBack: _ = PutBackNewest(row); break;
            case Do.Repair: _ = Repair(row); break;
            case Do.Backups: _ = Backups(row); break;
            case Do.Show: Open(moves[path]); break;
            case Do.Find: _ = Find(); break;
            case Do.Disconnect: _ = TakeAway(row); break;
        }
    }

    private async Task PutBackNewest(Row row)
    {
        if ((await Work.Backups(row.Path)).FirstOrDefault(backup => backup.Code.Length == 0) is { } newest) await PutBack(row, newest);
    }

    /// <summary>Asks which Linux and which folder, for the first of these disks, and then for the next one.</summary>
    internal void How(string[] paths, LinuxPlace? tried = null, Problem? why = null)
    {
        if (paths.Length == 0 || All().FirstOrDefault(row => row.Path.Equals(paths[0], StringComparison.OrdinalIgnoreCase)) is not { } row) return;
        var view = View(row);
        list.ChosenId = row.Path;
        Open(view.State == State.LinuxGone ? new GonePanel(this, row, view) : new HowPanel(this, row, view, tried, why, paths[1..]));
    }

    /// <summary>It runs in the row, at the saved place or at the one that the person gives. Only when it fails, a panel says why and what helps.</summary>
    /// <param name="more">Disks that wait for the same question. They are not forgotten when this one fails.</param>
    /// <returns>True when Linux shows it now.</returns>
    internal async Task<bool> Connect(Row row, LinuxPlace? place = null, string[]? more = null)
    {
        ClosePanel();
        failed = null;
        var job = new Job(Lang.Say("connect.title", row.Title), async (job, _) => { if (await Work.Connect(row.Path, place) is { Ok: false } refused) throw Problem.In(job, refused); }) { Records = [row.Path] };
        Jobs.Start(job);
        await job.Ended;
        if (job.Error is Problem why) failed = (row.Path, place, why);
        await Refresh();
        if (failed is { } bad) ShowProblem(row, bad.Place, bad.Why, more);
        return job.State == JobState.Done;
    }

    internal void ShowWhy(Row row, Result refused) => ShowProblem(row, null, new Problem(refused));

    /// <summary>Why a disk is not connected. A folder that is taken and a choice that is missing are answered in the panel that asks for them.</summary>
    private void ShowProblem(Row row, LinuxPlace? place, Problem why, string[]? more = null)
    {
        var view = View(row);
        if (why.Result.Code is Codes.NoChoice || view.State == State.LinuxGone) How([row.Path, .. more ?? []]);
        else if (why.Result.Code is Codes.Occupied or Codes.FolderFiles or Codes.FolderLine or Codes.Folder or Codes.Path)
            How([row.Path, .. more ?? []], place ?? new(view.Home.Distribution ?? Usual!.Value, Folder(row), view.Returns), why);
        else Open(new ConnectPanel(this, row, place, why));
    }

    /// <summary>The last way out. It names everything that ends with it.</summary>
    internal async Task RestartWsl(Row? wanted = null)
    {
        // A Linux that was started since the last look loses its programs too. Without a new answer the question names all of Linux.
        var before = seen;
        await LookFirst();
        string[] running = ReferenceEquals(seen, before) ? [] : [.. seen!.Overview.Distributions.Where(view => view.Distribution.Running == true).Select(view => view.Distribution.Name)];
        string where = running.Length > 0 ? Rows.Names(running) : "Linux";
        // A disk whose drive was away comes back by itself. What Linux could not write to it is lost, and the person hears that before the yes.
        SavedDisk[] lost = [.. (seen?.Overview.Disks ?? []).Where(view => view.Code == Codes.CutOff && (view.Disk.Connected || view.Linux?.Folder is not null)).Select(view => view.Disk)];
        string words = wanted is null || lost.Any(disk => disk.Path == wanted.Path) ? Lang.Say("restart.message", where) : Lang.Say(View(wanted.Path) is { Unfinished.Kind: Kind.Disconnect } ? "restart.messageFree" : "restart.messageFor", where, wanted.Title);
        if (lost.Length > 0) words += " " + Lang.Count("restart.lost", lost.Length, Rows.All([.. lost.Select(Rows.Title)]));
        if (!await Ask(new ConfirmPanel(Lang.Say("restart.question"), Lang.Say("restart.verb"), words).Goes(Lang.Say("restart.goes")).Stays(Lang.Say("restart.stays")))) return;
        var panel = new RestartPanel(this, wanted);
        if (Open(panel)) await panel.Begin();
    }

    internal async Task TakeAway(Row row)
    {
        var panel = new TakeAwayPanel(this, row, Folder(row), Linux(row));
        if (Open(panel)) await panel.Begin();
    }

    /// <summary>Something else connected this disk of the list. Keeping it makes it stay.</summary>
    /// <param name="from">The panel that leads here, for the way back.</param>
    internal async Task Keep(string path, SidePanel? from = null)
    {
        if (View(path) is not { Linux: { } disk, Distribution: { } linux } view) return;
        var panel = new KeepPanel(this, linux, disk, view.Disk.Path) { Previous = from };
        if (Open(panel)) await panel.Begin();
    }

    /// <summary>Linux let go of the disk and WSL did not. The app goes on trying while this panel is open.</summary>
    internal async void Free(Row row, Result first)
    {
        var panel = new FreePanel(this, row, first);
        if (Open(panel)) await panel.Begin();
    }

    /// <summary>The same as "Move everything" in the menu of a row.</summary>
    internal Task MoveOf(int place) => Move(All()[place]);
    internal IEnumerable<Command?> OthersOf(int place) => Others(All()[place]);
    internal Task BackupsOf(int place) => Backups(All()[place]);
    internal void ShowDiskOf(int place) => ShowDisk(All()[place], Open);

    private async Task Move(Row row)
    {
        var panel = moves[row.Path] = new MovePanel(this, row, Folder(row));
        if (Open(panel)) await panel.Begin();
    }

    /// <summary>The move of this disk that ended in the middle.</summary>
    internal Work? Stopped(Row row) => Rows.Stopped(View(row));

    private void ShowStopped(Row row)
    {
        var open = View(row).Unfinished;
        if (open is { Step: "look" })
        {
            // The question belongs to the disk that moves. The new one leads to it too.
            if (All().FirstOrDefault(one => one.Path == open.Path) is not { } from) return;
            var ready = new MovePanel(this, from, Folder(from));
            if (Open(ready)) _ = ready.ShowReady(open);
            return;
        }
        if (Stopped(row) is null)
        {
            if (open is { Kind: Kind.CopyFiles })
            {
                var copy = TransferPanel.Of(this, open, Called(open.Path, open.Title), Called(open.To, open.ToTitle));
                if (Open(copy)) copy.ShowStopped(open);
            }
            else if (open is not null) Open(new StoppedPanel(this, row, open));
            return;
        }
        var panel = moves[row.Path] = new MovePanel(this, row, Folder(row));
        if (Open(panel)) panel.ShowStopped(Stopped(row)!);
    }

    /// <summary>What the list calls the disk with this file.</summary>
    private string Called(string? path, string? title) => Disks.FirstOrDefault(row => row.Path == path)?.Title ?? title ?? System.IO.Path.GetFileNameWithoutExtension(path) ?? "";

    internal async Task Names()
    {
        // Settings lead here too, and then back.
        var panel = new NamesPanel(this) { Previous = settings is { IsLoaded: true } ? settings : null };
        if (Open(panel)) await panel.Begin();
    }

    /// <summary>The Linux of a disk. The app never puts another one in its place.</summary>
    internal string Linux(Row row) => Rows.Linux(View(row));
    /// <summary>What a list of Linux systems begins with. It is only proposed, and the person sees it before anything happens.</summary>
    internal Guid? Usual => (Systems.FirstOrDefault(linux => linux.IsDefault) ?? Systems.FirstOrDefault())?.Id;
    /// <summary>The work that waits for an answer on this disk, as it is now.</summary>
    internal Work? Open(Row row) => seen!.Overview.Disks.FirstOrDefault(view => view.Disk.Path == row.Path)?.Unfinished is { IsDone: false } work ? work : null;

    internal async Task FreeName(Row row, Work work)
    {
        var result = await Work.Continue(work.Id);
        ClosePanel();
        await Refresh();
        if (!result.Ok || View(row).Unfinished?.Id == work.Id) Tell(Outcome.Warning, Lang.Say("facts.nameStays", work.DistributionName ?? "Linux"), null, result.Detail);
    }
    internal Distribution[] Systems => [.. seen?.Overview.Distributions.Select(view => view.Distribution).Where(linux => linux.Version == 2) ?? []];

    /// <summary>What a new size, a backup or a move left behind. It waits for an answer and takes room until then.</summary>
    internal (Guid Work, string Path, long Bytes)? OldFile(Row row) =>
        View(row.Path)?.Unfinished is { Step: "old" } work && (work.Kind != Kind.MoveAll || work.Path == row.Path) ? (work.Id, work.To is null ? work.Kept : work.Path, work.Length) : null;

    /// <summary>What was there before, with its place and size. After a backup was put back it is the disk of that moment, and not the backup.</summary>
    internal PanelLine OldLine(Row row, (Guid Work, string Path, long Bytes) old, UIElement? end = null) =>
        new("disk", View(row).Unfinished?.Kind == Kind.Replace ? Lang.Say("kept.titlePut", row.Title) : Lang.Say("kept.title"), Lang.Say("find.where", old.Path, Lang.Size(old.Bytes)), end) { IsBoxed = true };

    /// <summary>The way back to what was there before, or null when there is none. After everything went into a folder of another disk, that disk was somebody's before.</summary>
    internal Command? WayBack(Row row) => View(row.Path)?.Unfinished is { } work && Engine.CanGoBack(work) && (work.Kind != Kind.MoveAll || work.Path == row.Path) ? new Command(Lang.Say("goback.go"), () => { Open(new GoBackPanel(this, row, work)); }, "rollback") : null;

    /// <summary>To keep it is the first one, to delete it the last.</summary>
    internal Command[] AskOld(Row row, (Guid Work, string Path, long Bytes) old)
    {
        // After everything moved to another disk, that one stays and not the one of this row.
        var stays = View(row).Unfinished is { Kind: Kind.MoveAll, To: { } to } ? All().FirstOrDefault(other => other.Path == to) ?? row : row;
        return
        [
            new(Lang.Say("kept.keep"), () => End(Work.Old(old.Work, false))),
            new(Lang.Say("kept.delete"), async () =>
            {
                if (await Ask(new ConfirmPanel(Lang.Say("kept.question"), Lang.Say("kept.verb"), Lang.Say("delete.message")).Goes(Lang.Say("delete.goes", old.Path, Lang.Size(old.Bytes))).Stays(Lang.Say("kept.stays", stays.Title, stays.Path)))) await End(Work.Old(old.Work, true));
            })
        ];
    }

    /// <summary>A folder with the way to choose another one. The first value stands beside it, so the person knows where the way back leads.</summary>
    private static SettingLine FolderLine(string glyph, string title, string purpose, string first, Func<string> get, Action<string> set)
    {
        SettingLine? line = null;
        string Now() => get().Equals(first, StringComparison.OrdinalIgnoreCase) ? get() : Lang.Say("settings.firstIs", get(), first);
        void Take(string folder)
        {
            set(folder);
            line!.Detail = Now();
        }
        line = new SettingLine(glyph, title, Now(), new Command(Lang.Say("settings.choose"), () =>
        {
            if (FileChoice.OpenFolder(purpose, title, get()) is { } folder) Take(folder);
        }).Button());
        // "Reset" of the page and "Back to the first folders" use the same way, and both can be undone.
        line.Reset = () =>
        {
            string before = get();
            if (before.Equals(first, StringComparison.OrdinalIgnoreCase)) return null;
            Take(first);
            return () => Take(before);
        };
        return line;
    }

    /// <summary>At the start only good news is told. Who pressed hears every answer.</summary>
    private async Task LookForVersion(bool isAsked)
    {
        string? newer;
        try { newer = await Work.NewerVersion(App.Options.Version, CancellationToken.None); }
        catch (Exception error) when (error is System.Net.Http.HttpRequestException or OperationCanceledException or System.Text.Json.JsonException)
        {
            if (isAsked) Tell(Outcome.Warning, Lang.Say("version.silent"), new Command(Lang.Say("settings.releasesVerb"), () => Outside.Web(Releases)), error.Message);
            return;
        }
        if (newer is not null) Tell(Outcome.Information, Lang.Say("version.newer", newer), new Command(Lang.Say("version.see"), () => Outside.Web($"{Releases}/tag/v{newer}")));
        else if (isAsked) Tell(Outcome.Verified, Lang.Say("version.newest", App.Options.Version), new Command(Lang.Say("settings.releasesVerb"), () => Outside.Web(Releases)));
    }

    private SidePanel Settings()
    {
        var first = Work.First;
        SettingLine disks = FolderLine("folder", Lang.Say("settings.newDisks"), "disks", first.Disks, () => Work.Preferences.Disks, folder => Work.Preferences = Work.Preferences with { Disks = folder }),
            backups = FolderLine("backup", Lang.Say("settings.backups"), "backups", first.Backups, () => Work.Preferences.Backups, folder => Work.Preferences = Work.Preferences with { Backups = folder });
        var back = new SettingLine("reset", Lang.Say("settings.back"), Lang.Say("settings.backIs"), new Command(Lang.Say("settings.backVerb"), () =>
        {
            Action[] undo = [.. new[] { disks.Reset!(), backups.Reset!() }.OfType<Action>()];
            if (undo.Length == 0) Tell(Outcome.Information, Lang.Say("settings.backAlready"));
            else Tell(Outcome.Verified, Lang.Say("settings.backDone"), new Command(Lang.Say("half.undo"), () => { foreach (var one in undo) one(); }));
        }).Button());
        return new()
        {
            Title = Lang.Say("settings"),
            Body = new SettingsPage(App)
                .Add(Lang.Say("settings.view"), SettingsPage.Look(App), SettingsPage.Accent(App), SettingsPage.TextSize(App), SettingsPage.LanguageChoice(App), SettingsPage.Place(App))
                .Add(Lang.Say("settings.disks"), disks, backups, back)
                .Add(Lang.Say("settings.new"), SettingLine.Switch("restart", Lang.Say("new.returns"), Lang.Say("settings.returns"), () => Work.Preferences.Returns, on => Work.Preferences = Work.Preferences with { Returns = on }))
                .Add(Lang.Say("settings.linux"), new SettingLine("adjustments", Lang.Say("limits.title"), Lang.Say("limits.settings"), new Command(Lang.Say("limits.verb"), () => Open(new LimitsPanel(this))).Button()), new SettingLine("folder", Lang.Say("old.title"), Lang.Say("settings.names"), new Command(Lang.Say("answer.showNames"), Names).Button()))
                .Add(App.Options.Name, SettingsPage.Kept(App), new SettingLine("revision", Lang.Say("settings.releases"), Lang.Say("settings.releasesIs"), new Command(Lang.Say("version.now"), () => LookForVersion(true)).Button()),
                    SettingLine.Switch("globe", Lang.Say("version.starts"), Lang.Say("version.startsIs"), () => Work.Preferences.LooksForVersions, on => Work.Preferences = Work.Preferences with { LooksForVersions = on }), SettingsPage.About(App))
        };
    }
}
