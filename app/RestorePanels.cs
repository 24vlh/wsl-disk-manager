using System.Windows;
using System.Windows.Controls;
using Jsy.Desktop;

namespace WslDisks.App;

/// <summary>
/// Any file that can hold a disk, and every way that leads from it: a backup, a portable file, or a disk file that nobody described. The app looks into it first and never writes to it.
/// </summary>
internal sealed class RestorePanel : SidePanel
{
    private readonly MainWindow window;
    private readonly Form first;
    private readonly Command go;
    private readonly PathField file = new(Lang.Say("restore.file"), PathMode.File, "backup", Kind) { IsWritten = true, PickTitle = Lang.Say("open.restoreTitle") };

    public static FileKind Kind => new(Lang.Say("find.backups"), "vhdx", "zip");

    public RestorePanel(MainWindow window)
    {
        this.window = window;
        HelpSubject = "backups";
        first = new Form(file, new Cluster(new Command(Lang.Say("all.title"), window.AllBackups).Button(Jsy.Desktop.Look.Link), new Command(Lang.Say("all.more"), window.MoreBackups).Button(Jsy.Desktop.Look.Link)));
        go = first.Submit(Lang.Say("restore.go"), () => Look(file.Value));
        Ask();
    }

    private void Ask()
    {
        (Title, Detail, Body) = (Lang.Say("restore.title"), "", first);
        SetCommands(go);
    }

    public async Task Look(string path)
    {
        file.Value = path;
        (Title, Detail, Body) = (Lang.Say("restore.open"), path, new Notice { IsRunning = true, Message = Lang.Count("files.look", 1) });
        SetCommands();
        Show((await window.Work.Inspect([path])).Single());
    }

    private void Show(FileFacts facts)
    {
        var (path, volume, note) = (facts.File.Path, facts.File.Volume, facts.Note);
        var other = new Command(Lang.Say("restore.other"), Ask);
        if (facts.File.Fault is not null || volume is not null and not { Type: "ext4" })
        {
            Body = new Stack(new Notice { Outcome = Outcome.Warning, Title = Lang.Say("restore.cannot"), Message = Files.What(facts, isLong: true) }, new Fact(Lang.Say("facts.file"), path));
            SetCommands([.. new[] { facts.File.Fault == Codes.Access ? new Command(Lang.Say("find.allow"), () => window.LookInto([path])) : null, other }.OfType<Command>()]);
            return;
        }
        string name = note?.Title ?? facts.Listed?.Title ?? (volume?.Label is { Length: > 0 } label ? label : System.IO.Path.GetFileNameWithoutExtension(Rules.File(path)));
        var row = facts.Listed is { } listed ? window.Disks.FirstOrDefault(row => row.Path == listed.Path) : null;
        if (row is not null) name = row.Title;
        var source = new Source(path, name, row?.Path, note?.Created.LocalDateTime);
        var backup = new Backup(path, note?.Created ?? facts.Written, facts.File.Length, false, true);

        var parts = new List<UIElement>();
        if (note is null && !facts.IsListed) parts.Add(new Notice { Outcome = Outcome.Information, Title = Lang.Say("restore.bare"), Message = Lang.Say("restore.bareIs") });
        parts.Add(new Fact(Lang.Say("files.what"), note is not null ? Lang.Say("restore.isBackup", name, Lang.When(note.Created.LocalDateTime)) : Files.What(facts, isLong: true)));
        if (note is null && volume?.Label is { Length: > 0 } own) parts.Add(new Fact(Lang.Say("restore.label"), own));
        if (facts.File.Allocated > 0) parts.Add(new Fact(Lang.Say("facts.windows"), Lang.Size(facts.File.Length)));
        if (Files.Last(facts) is { Length: > 0 } last) parts.Add(new Fact(Lang.Say("files.last"), last));
        if (note is null && !facts.IsListed) parts.Add(new Fact(Lang.Say("restore.unknown"), Lang.Say("restore.unknownIs")));

        var ways = new List<(RadioButton Pick, Func<Task> Go)>();
        RadioButton Way(string words, string detail, Func<Task> way, string? off = null)
        {
            var pick = Choice.Pick("restore", words, off ?? detail);
            pick.IsEnabled = off is null;
            ways.Add((pick, way));
            return pick;
        }
        Task Opens(SidePanel panel)
        {
            panel.Previous = this;
            window.Open(panel);
            return Task.CompletedTask;
        }
        void Over()
        {
            if (row is null || facts.IsListed) return;
            var pick = Way(Lang.Say("backup.over", name), Lang.Say("backup.overIs"), () => window.PutBack(row, backup), window.Holds(row));
            window.Follow(this, () =>
            {
                if (window.View(row.Path) is null) return;
                string? off = window.Holds(row);
                pick.IsEnabled = off is null;
                Choice.Explain(pick, off ?? Lang.Say("backup.overIs"));
            });
        }
        if (note is not null) Over();
        Way(row is null ? Lang.Say("restore.make") : Lang.Say("backup.second"), row is null ? Lang.Say("restore.makeIs") : Lang.Say("backup.secondIs", name), () => Opens(new MakeDiskPanel(window, source)));
        Way(Lang.Say("restore.files"), Lang.Say("restore.filesIs"), () => Opens(new InsidePanel(window, source)));
        if (note is null) Over();
        // A backup that is used itself changes from then on, so it is offered only for a file that nobody called one.
        if (note is null && row is null && !Rules.IsZip(path)) Way(Lang.Say("restore.itself"), Lang.Say("restore.itselfIs"), () => window.AddFiles([path]));
        ways.First(way => way.Pick.IsEnabled).Pick.IsChecked = true;
        parts.Add(Choice.Group(Lang.Say("restore.what"), [.. ways.Select(way => way.Pick)]));
        if (note is not null) parts.Add(new Command(Lang.Say("restore.check"), () => Check(row, name, backup)).Button(Jsy.Desktop.Look.Link));
        Body = new Stack([.. parts]);
        SetCommands(other, new Command(Lang.Say("restore.go"), () => ways.First(way => way.Pick.IsChecked == true).Go()));
    }

    /// <summary>Every byte of the backup is read. The list knows it from then on, because that is where the answer is kept.</summary>
    private async Task Check(Row? row, string name, Backup backup)
    {
        if (await window.Work.Add([], [new FoundBackup(backup.Path, name, backup.When, backup.Bytes, row is not null)]) is { Ok: false } refused)
        {
            window.Failed(refused);
            return;
        }
        var panel = new BackupPanel(window, row, name, backup) { Previous = this };
        if (window.Open(panel)) await panel.Check();
    }
}

/// <summary>A new disk with the files of another one, of a backup or of any disk file. What it is made of stays as it is.</summary>
internal sealed class MakeDiskPanel : CarePanel
{
    private readonly Source source;
    private readonly TextBox name = new();
    private readonly Field nameField;
    private readonly PathField place = new(Lang.Say("new.place"), PathMode.Folder, "disks") { IsWritten = true, MayBeNew = true };
    private readonly CheckBox connects = Choice.Switch(Lang.Say("make.connects"), Lang.Say("make.connectsIs"));
    private readonly LinuxChoice linux;
    private Form? form;
    private Command? make;

    public MakeDiskPanel(MainWindow window, Source source) : base(window, source.Row(window))
    {
        this.source = source;
        linux = new(window, source.Disk);
        nameField = new Field(Lang.Say("new.name"), name);
        (Title, Detail, HelpSubject) = (Lang.Say("make.title", source.Title), source.Path, "backups");
        Body = new Notice { IsRunning = true, Message = Lang.Say("new.look") };
        Begin();
    }

    /// <summary>Linux lets go of the original for a moment, because until the copy has identifiers of its own the two could be mixed up. A file on Windows has nobody to wait for.</summary>
    protected override bool NeedsDisk => source.IsDisk;

    private async void Begin()
    {
        bool isFirst = source.Disk is null && Window.Called(source.Name) is null;
        var plan = await Work.Plan(isFirst ? source.Name : Lang.Say("make.name", source.Name));
        (name.Text, place.Value, connects.IsChecked) = (plan.Name, plan.Place, Work.Preferences.Connects);
        var facts = (await Work.Inspect([source.Path])).Single().File;
        place.Needs = facts.Length;
        form = new Form([.. source.IsDisk ? Users : [], Words.Body(source.When is not null ? Lang.Say("make.fromBackup") : Lang.Say(source.Disk is null ? "make.stays" : "make.own", source.Title)), nameField, place, linux.Field, connects]);
        form.Check(nameField, () => name.Text.Trim() is not { Length: > 0 } wanted ? Lang.Say("new.needsName") : Window.Called(wanted) is { } other ? Lang.Say("new.taken", other.Title, other.Drive) : null, () => Lang.Say("new.free"));
        make = form.Submit(Lang.Say("make.now"), Make);
        Body = form;
        SetCommands(make);
        name.SelectAll();
    }

    private async Task Make()
    {
        string wanted = name.Text.Trim(), folder = place.Value;
        bool isShown = connects.IsChecked == true;
        var worker = linux.Chosen;
        string made = "";
        var how = new Command(Lang.Say("care.connect", wanted) + "…", () => Window.How([made]));
        var result = await Do(Lang.Say("new.title", wanted), () => Lang.Say("make.done", wanted), Lang.Say("new.stop"),
            [("check", Lang.Say("make.look", source.Title)), ("copy", Lang.Say("backup.copy")), ("compare", Lang.Say("make.compare")), .. source.Disk is null ? Array.Empty<(string, string)>() : [("identity", Lang.Say("make.identity"))],
                .. source.IsDisk && Rows.ComesBack(Window.View(Row.Path)!) ? [("connect", Lang.Say("care.back", Row.Title))] : Array.Empty<(string, string)>()],
            async (tell, stop) =>
            {
                var ended = await Work.MakeDisk(source.Path, folder, wanted, worker, tell, stop);
                made = ended.Disk?.Path ?? "";
                return ended;
            }, how);
        // The person goes on in the field that was wrong, with everything that they wrote.
        if (Failure is { Result.Unfinished: null } problem)
        {
            Body = form;
            SetCommands(make!);
            if (problem.Result.Code is Codes.NoRoom or Codes.NotLocal or Codes.Protected or Codes.DriveMissing) place.Error = problem.Message;
            else if (problem.Result.Code is Codes.Exists or Codes.Name or Codes.Title) nameField.Error = problem.Message;
            else form!.Error = problem.Message;
        }
        else if (result is { Ok: true } && isShown && IsLoaded) Window.How([made]);
    }
}
