using System.IO;
using System.Windows;
using System.Windows.Controls;
using Jsy.Desktop;

namespace WslDisks.App;

/// <summary>
/// What disk files are, before anything is done with them. One file shows its facts at once, several come as a list with ticks.
/// Looking changes nothing, and adding and connecting are two buttons.
/// </summary>
internal sealed class FilesPanel : SidePanel
{
    private readonly MainWindow window;
    private readonly string[] paths;
    private readonly CancellationTokenSource gone = new();
    private readonly Dictionary<CheckBox, FileFacts> choices = [];
    private readonly Command add, connect;

    public FilesPanel(MainWindow window, IReadOnlyCollection<string> paths)
    {
        this.window = window;
        this.paths = [.. paths.Distinct(StringComparer.OrdinalIgnoreCase)];
        HelpSubject = "find-disks";
        Title = this.paths.Length == 1 ? Path.GetFileName(this.paths[0]) : Lang.Count("files.title", this.paths.Length);
        add = new Command(Lang.Say("files.add"), () => Add(false));
        connect = new Command(Lang.Say("files.addConnect"), () => Add(true));
        Closed += (_, _) => gone.Cancel();
    }

    public async Task Begin()
    {
        SetCommands();
        Body = new Notice { IsRunning = true, Message = Lang.Count("files.look", paths.Length) };
        FileFacts[] all;
        try { all = await window.Work.Inspect(paths); }
        catch (Refusal refusal)
        {
            Body = Bad(Result.Of(refusal, false));
            SetCommands(new Command(Lang.Say("find.again"), Begin));
            return;
        }
        if (gone.IsCancellationRequested) return;
        if (all.Length == 1) One(this, window, all[0], add, connect);
        else Show(all);
        if (all.Length == 1) choices[new CheckBox { IsChecked = true }] = all[0];
    }

    private static Notice Bad(Result result) => new() { Outcome = Outcome.Warning, Message = new Problem(result).Message, Details = result.Detail };

    private void Show(FileFacts[] all)
    {
        choices.Clear();
        var links = new Cluster(new Command(Lang.Say("files.one"), () => window.Open(Pick(all))).Button(Look.Link), new Command(Lang.Say("files.compare"), () => window.Open(new ComparePanel(window, all) { Previous = this })).Button(Look.Link));
        Body = new Stack([Words.Body(Lang.Say("files.looked")), .. all.Select(Line), links]);
        SetCommands(add, connect);
        Count();
    }

    private PanelLine Line(FileFacts facts)
    {
        string name = Path.GetFileName(facts.File.Path);
        if (!facts.IsDisk) return new PanelLine(facts.IsListed ? "disk" : facts.Role == Role.Backup ? "backup" : "file", name, Files.What(facts), Way(facts)) { State = facts.IsListed || Files.IsList(facts.File.Path) || facts.Role == Role.Backup ? Tone.Normal : Tone.Caution };
        var tick = Choice.Tick(name, Files.What(facts) + (Files.Last(facts) is { Length: > 0 } last ? "\n" + (Files.IsNew(facts) ? last : Lang.Say("files.lastLine", last)) : ""));
        tick.IsChecked = true;
        choices[tick] = facts;
        tick.Checked += (_, _) => Count();
        tick.Unchecked += (_, _) => Count();
        return new PanelLine(tick);
    }

    /// <summary>What helps with a file that is no disk to add: Windows can allow it, and a backup can be put back.</summary>
    private Button? Way(FileFacts facts) => Files.IsList(facts.File.Path) ? new Command(Lang.Say("rebuild.back"), () => window.OpenList(facts.File.Path)).Button(Look.Link)
        : facts.File.Fault == Codes.Access ? new Command(Lang.Say("find.allow"), () => window.Open(new AllowPanel(window, facts.File.Path) { Previous = this })).Button(Look.Link)
        : facts.Role == Role.Backup ? new Command(Lang.Say("backup.put"), () => window.Restore(facts.File.Path)).Button(Look.Link) : null;

    /// <summary>One of several, in a panel of its own with the way back.</summary>
    private SidePanel Pick(FileFacts[] all)
    {
        var panel = new SidePanel { Title = Lang.Say("files.which"), HelpSubject = HelpSubject, Previous = this };
        panel.Body = new Stack([.. all.Select(facts => new LineButton(new Command(Path.GetFileName(facts.File.Path), () =>
        {
            var one = new SidePanel { Title = Path.GetFileName(facts.File.Path), HelpSubject = HelpSubject, Previous = panel };
            One(one, window, facts, new Command(Lang.Say("files.addOne"), () => Add(false, facts)), new Command(Lang.Say("files.addConnect"), () => Add(true, facts)));
            window.Open(one);
        }), Files.What(facts)))]);
        return panel;
    }

    /// <summary>Everything that Windows can tell about one file without connecting it.</summary>
    private void One(SidePanel panel, MainWindow window, FileFacts facts, Command add, Command connect)
    {
        var file = facts.File;
        var what = new Fact(Lang.Say("files.what"), Files.What(facts, isLong: true)) { State = facts.IsDisk && file.Volume?.HasErrors != true ? Tone.Active : facts.IsListed ? Tone.Normal : Tone.Caution };
        var where = new Fact(Lang.Say("facts.file"), file.Path);
        where.SetButtons(new CopyButton(Lang.Say("facts.file"), () => file.Path, Lang.Say("facts.copy")));
        var lines = new List<UIElement> { what, where };
        if (file.Volume is { Available: { } free, Total: { } total }) lines.Add(new Fact(Lang.Say("files.used"), Lang.Say("row.room", Lang.Size(total - free), Lang.Size(total))));
        if (file.Allocated > 0) lines.Add(new Fact(Lang.Say("facts.windows"), Lang.Size(file.Allocated)));
        if (Files.Last(facts) is { Length: > 0 } last) lines.Add(new Fact(Lang.Say("files.last"), last));
        if (facts.IsDisk || facts.IsListed) lines.Add(new Fact(Lang.Say("files.backups"), facts.Backups == 0 ? Lang.Say("files.noBackup") : Lang.Count("files.backup", facts.Backups)));
        if (Way(facts) is { } way) lines.Add(way);
        // Both only read this file, so they need no place in the list.
        if (file.Fault is null && file.Volume?.Type == "ext4")
        {
            var source = new Source(file.Path, Path.GetFileName(file.Path), facts.Listed?.Path);
            lines.Add(new Command(Lang.Say("menu.inside"), () => window.Open(new InsidePanel(window, source) { Previous = panel })).Button(Look.Link));
            if (!facts.IsListed) lines.Add(new Command(Lang.Say("restore.make") + "…", () => window.Open(new MakeDiskPanel(window, source) { Previous = panel })).Button(Look.Link));
        }
        if (file.Fault is null) lines.Add(new Command(Lang.Say("files.compareWith"), async () =>
        {
            if (FileChoice.OpenFile("disk", Files.Kind, Lang.Say("files.compareTitle")) is not { } other) return;
            window.Open(new ComparePanel(window, [facts, .. await window.Work.Inspect([other])]) { Previous = panel });
        }).Button(Look.Link));
        if (facts.IsDisk) lines.Add(Words.Small(facts.IsMoved ? Lang.Say("find.moved", facts.Listed!.Path) : Lang.Say("files.only")));
        panel.Body = new Stack([.. lines]);
        if (facts.IsDisk)
        {
            add.Words = Lang.Say("files.addOne");
            panel.SetCommands(add, connect);
        }
        else if (facts.IsListed) panel.SetCommands(new Command(Lang.Say("files.show"), () => window.ShowDisk(facts.Listed!.Path)));
        else panel.SetCommands();
    }

    private FileFacts[] Ticked => [.. choices.Where(choice => choice.Key.IsChecked == true).Select(choice => choice.Value)];

    private void Count()
    {
        int count = Ticked.Length;
        add.Off = connect.Off = count > 0 ? null : Lang.Say(choices.Count > 0 ? "find.tick" : "files.noDisk");
        add.Words = count == 0 ? Lang.Say("files.add") : Lang.Count("files.addCount", count);
    }

    private async Task Add(bool isConnecting, params FileFacts[] some)
    {
        var answers = await window.Work.AddFiles([.. (some.Length > 0 ? some : Ticked).Select(facts => facts.File.Path)]);
        await window.Refresh();
        var bad = answers.Where(answer => !answer.Result.Ok).ToArray();
        string[] good = [.. answers.Where(answer => answer.Result.Ok).Select(answer => answer.Result.Disk?.Path ?? answer.Path)];
        if (bad.Length > 0)
        {
            Body = new Stack([.. good.Length > 0 ? [Words.Body(Lang.Count("files.added", good.Length))] : Array.Empty<UIElement>(), new Notice { Outcome = good.Length > 0 ? Outcome.Partial : Outcome.Warning, Title = Lang.Say("find.partly") },
                .. bad.Select(answer => new PanelLine("file", Path.GetFileName(answer.Path), new Problem(answer.Result).Message) { IsBoxed = true })]);
            SetCommands(isConnecting && good.Length > 0 ? [new Command(Lang.Count("files.connectRest", good.Length), () => window.How(good))] : []);
            window.Open(this);
        }
        else if (isConnecting) window.How(good);
        else if (good.Length == 1) window.ShowDisk(good[0]);
        else window.ClosePanel();
    }
}

/// <summary>What the app says about a disk file. It knows no control.</summary>
internal static class Files
{
    /// <summary>A disk, a portable backup and a list of disks. Each opens in the panel that fits it.</summary>
    public static readonly string[] Endings = ["vhdx", "zip", "json"];

    /// <summary>The list that was written before WSL was set up again.</summary>
    public static bool IsList(string path) => path.EndsWith(".json", StringComparison.OrdinalIgnoreCase);
    public static FileKind Kind => new(Lang.Say("find.kind"), "vhdx");
    public static FileKind All => new(Lang.Say("open.kind"), Endings);

    public static string What(FileFacts facts, bool isLong = false)
    {
        var file = facts.File;
        if (IsList(file.Path)) return Lang.Say("rebuild.kind");
        if (facts.IsListed) return Lang.Say("files.listed");
        if (facts.Role == Role.Backup) return Lang.Say(facts.Note is null ? "files.copy" : "files.isBackup");
        if (facts.Role == Role.Rest) return Lang.Say("find.restIs");
        if (file.Fault is { } fault) return new Problem(new(End.Refused, fault)).Message;
        if (file.Volume is null) return Lang.Say("files.closed");
        if (file.Volume.Type != "ext4") return Lang.Say(file.Volume.Type switch { "partitioned" => "files.windows", "empty" => "files.empty", _ => "files.other" });
        if (isLong) return Lang.Say(file.Volume.HasErrors ? "files.sick" : "files.healthy");
        return file.Volume is { Available: { } free, Total: { } total } ? Lang.Say("files.disk", Lang.Size(total - free), Lang.Size(total)) : Lang.Say("files.diskOnly", Lang.Size(file.Capacity));
    }

    /// <summary>No Linux ever connected it, as far as the file and the list know.</summary>
    public static bool IsNew(FileFacts facts) => (facts.Folder ?? facts.File.Volume?.LastFolder) is not { Length: > 0 };

    /// <summary>Where it was used last. The folder comes from the disk itself. The Linux is known only when this app connected it.</summary>
    public static string Last(FileFacts facts) => facts.File.Volume is not { Type: "ext4" } volume ? ""
        : (facts.Folder ?? volume.LastFolder) is not { Length: > 0 } folder ? Lang.Say("files.never")
        : facts.Linux is { } linux ? Lang.Say("files.lastAt", Lang.When(facts.Written.LocalDateTime), Lang.Say("row.where", folder, linux))
        : Lang.Say("files.lastElsewhere", Lang.When(facts.Written.LocalDateTime), folder);
}

/// <summary>Whether two files are the same disk, and which one was written later. Nothing is changed for it.</summary>
internal sealed class ComparePanel : SidePanel
{
    private readonly Stack answer = new();

    public ComparePanel(MainWindow window, FileFacts[] all)
    {
        (Title, HelpSubject) = (Lang.Say("compare.title"), "find-disks");
        // A person who chose exactly two files means these.
        if (all.Length == 2)
        {
            Body = answer;
            Show(all[0], all[1]);
            return;
        }
        Picker<string> one = Files(all), other = Files(all);
        void Changed()
        {
            answer.Children.Clear();
            if (one.Chosen is { } first && other.Chosen is { } second && first.Value != second.Value) Show(all.First(facts => facts.File.Path == first.Value), all.First(facts => facts.File.Path == second.Value));
        }
        one.Choose(all[0].File.Path);
        one.Changed += _ => Changed();
        other.Changed += _ => Changed();
        Body = new Stack(new Field(Lang.Say("compare.first"), one), new Field(Lang.Say("compare.second"), other, Lang.Say("compare.pick")), answer);
    }

    private static Picker<string> Files(FileFacts[] all) => new(Lang.Say("compare.hint")) { Options = [.. all.Select(facts => new Option<string>(facts.File.Path, File(facts)) { Glyph = "disk", Detail = Path.GetDirectoryName(facts.File.Path) ?? "" })] };
    private static string File(FileFacts facts) => Path.GetFileName(facts.File.Path);

    private void Show(FileFacts one, FileFacts other)
    {
        var kin = Engine.Compare(one, other);
        bool isSame = kin is Kinship.Same or Kinship.FirstIsLater or Kinship.SecondIsLater;
        static PanelLine End(FileFacts facts) => new("disk", File(facts), Lang.Size(facts.File.Length));
        string later = File(kin == Kinship.SecondIsLater ? other : one);
        var (title, words) = kin switch
        {
            Kinship.Same => ("compare.same", Lang.Say("compare.sameIs")), Kinship.Different => ("compare.different", Lang.Say("compare.differentIs")), Kinship.Unknown => ("compare.unknown", Lang.Say("compare.unknownIs")),
            _ => ("compare.moments", Lang.Say("compare.laterIs", later))
        };
        var ends = new Route(End(one), End(other)) { Text = Lang.Say(title + "Short") };
        string When(FileFacts facts) => facts.File.Fault is null ? Lang.When(facts.Written.LocalDateTime) : Lang.Say("compare.unread");
        answer.Children.Add(ends);
        answer.Children.Add(new Notice { Outcome = kin == Kinship.Unknown ? Outcome.Unknown : Outcome.Information, Title = Lang.Say(title), Message = words });
        answer.Children.Add(new Fact(Lang.Say("compare.written"), Lang.Say("names.two", When(one), When(other))));
        if (one.File.Volume?.Files is { } first && other.File.Volume?.Files is { } second)
            answer.Children.Add(new Fact(Lang.Say("compare.files"), Lang.Say("names.two", first.ToString("N0", Lang.Culture), second.ToString("N0", Lang.Culture))));
        if (isSame) answer.Children.Add(Words.Small(Lang.Say("compare.once")));
    }
}

/// <summary>Windows asks the person once whether this account may use a file that an administrator made. After a Yes the app looks into it.</summary>
internal sealed class AllowPanel : SidePanel
{
    public AllowPanel(MainWindow window, string path)
    {
        (Title, HelpSubject) = (Path.GetFileName(path), "find-disks");
        var step = AdministratorStep.Ask(Lang.Say("find.allowLook"), async () =>
        {
            var result = await window.Work.Allow(path);
            return result.Ok || (result.Code == Codes.Refused ? false : throw new Problem(result));
        });
        step.DoneWords = Lang.Say("connect.allowed");
        step.DeclinedWords = Lang.Say("connect.declined");
        step.StateChanged += () => { if (step.State == AdministratorState.Done) _ = window.LookInto([path]); };
        Body = new Stack(new Notice { Outcome = Outcome.Warning, Title = Lang.Say("connect.right"), Message = Lang.Say("connect.rightWhy") }, Words.Body(path), step);
    }
}
