using System.Windows.Controls;
using Jsy.Desktop;

namespace WslDisks.App;

/// <summary>A new disk. Everything has a value already, also its name. Whether it is connected afterwards is a choice of its own, and the app remembers the last one.</summary>
internal sealed class NewDiskPanel : SidePanel
{
    private readonly MainWindow window;
    private readonly TextBox name = new();
    private readonly NumberField size = new(Lang.Say("new.size"), 1, 65536, "GB", Lang.Say("new.sizeIs"));
    private readonly PathField place = new(Lang.Say("new.place"), PathMode.Folder, "disks") { IsWritten = true, MayBeNew = true };
    private readonly CheckBox connects = Choice.Switch(Lang.Say("new.connects"));
    private readonly CheckBox returns = Choice.Switch(Lang.Say("new.again"), Lang.Say("new.returnsIs"));
    private readonly Field nameField;
    private PlaceFields? linux;
    private Form? form;
    private Command? create;
    private Plan? plan;

    public NewDiskPanel(MainWindow window)
    {
        this.window = window;
        (Title, HelpSubject) = (Lang.Say("new.disk"), "new-disk");
        nameField = new Field(Lang.Say("new.name"), name, Lang.Say("new.nameIs"));
    }

    public async Task Begin()
    {
        Body = new Notice { IsRunning = true, Message = Lang.Say("new.look") };
        SetCommands();
        plan = await window.Work.Plan();
        (name.Text, size.Value, place.Value, returns.IsChecked, connects.IsChecked) = (plan.Name, plan.Capacity >> 30, plan.Place, plan.Returns, plan.Connects);
        linux = new PlaceFields(window, null, plan.Linux.Id, plan.Folder);
        form = new Form(nameField, size, place, Choice.With(connects, new Stack(linux.Linux, linux.Lacks, linux.Folder, returns)));
        form.Check(nameField, () => name.Text.Trim() is not { Length: > 0 } wanted ? Lang.Say("new.needsName") : window.Called(wanted) is { } other ? Lang.Say("new.taken", other.Title, other.Drive) : null, () => Lang.Say("new.free"));
        linux.In(form);
        create = form.Submit(Lang.Say("new.create"), Create);
        Body = form;
        SetCommands(create);
        name.TextChanged += async (_, _) => await Named();
        connects.Checked += (_, _) => Draw();
        connects.Unchecked += (_, _) => Draw();
        linux.Changed += Draw;
        Draw();
        name.SelectAll();
    }

    private bool Connects => connects.IsChecked == true;

    private void Draw()
    {
        create!.Words = Lang.Say(Connects ? "new.createConnect" : "new.create");
        // A Linux prepares every new disk, also one that is not connected. The person reads which one.
        Choice.Explain(connects, Connects ? "" : Lang.Say("new.only", linux!.LinuxName));
    }

    /// <summary>The folder in Linux follows the name until the person writes another one.</summary>
    private async Task Named()
    {
        string wanted = name.Text.Trim();
        if (wanted.Length == 0) return;
        bool isOwn = linux!.Path != plan!.Folder;
        var next = await window.Work.Plan(wanted);
        if (name.Text.Trim() != wanted) return;
        plan = next;
        if (!isOwn) linux.Path = next.Folder;
    }

    private Plan Now => plan! with
    {
        Name = name.Text.Trim(), Capacity = (long)(size.Value ?? 1) << 30, Folder = linux!.Path, Place = place.Value, Linux = window.Systems.FirstOrDefault(system => system.Id == linux.Chosen) ?? plan.Linux,
        Returns = Connects && returns.IsChecked == true, Connects = Connects
    };

    private async Task Create()
    {
        var wanted = Now;
        Result? result = null;
        var job = new Job(Lang.Say("new.title", wanted.Name), async (job, stop) =>
        {
            JobStep[] steps = [job.AddStep(Lang.Say("new.file")), job.AddStep(Lang.Say("new.format")), .. wanted.Connects ? [job.AddStep(Lang.Say("new.connect", wanted.Folder))] : Array.Empty<JobStep>()];
            result = await DiskPanel.Follow(this, window, job, steps, new Dictionary<string, int> { ["format"] = 1, ["connect"] = steps.Length - 1 }, tell => window.Work.Create(wanted, tell, stop));
            job.DoneWords = wanted.Connects ? Lang.Say("new.done", wanted.Name, wanted.Folder, wanted.Linux.Name) : Lang.Say("new.doneOnly", wanted.Name);
        }) { StopWords = Lang.Say("new.stop"), StoppedWords = Lang.Say("new.stopped"), Records = [wanted.Name] };
        var view = new JobView(job);
        if (wanted.Connects) view.DoneAction = new Command(Lang.Say("move.open", wanted.Folder), () => window.Work.ShowFolder(wanted.Linux.Name, wanted.Folder)).Button();
        Body = new Stack(view);
        SetButtons(view.StopButton());
        window.Jobs.Start(job);
        await job.Ended;
        SetButtons();
        if (job.Error is not Problem problem)
        {
            await window.Refresh();
            if (job.State == JobState.Done && !wanted.Connects && result?.Disk is { } disk) SetCommands(new Command(Lang.Say("care.connect", wanted.Name) + "…", () => window.How([disk.Path])));
            return;
        }
        // The person goes on in the field that was wrong, with everything that they wrote.
        Body = form;
        SetCommands(create!);
        switch (problem.Result.Code)
        {
            case Codes.Occupied or Codes.FolderFiles or Codes.FolderLine or Codes.Path when Connects: linux!.Folder.Error = problem.Message; break;
            case Codes.NoRoom or Codes.NotLocal or Codes.Protected or Codes.DriveMissing: place.Error = problem.Message; break;
            case Codes.Exists or Codes.Name or Codes.Title: nameField.Error = problem.Message; break;
            default: form!.Error = Connects ? linux!.AtTheEnd(problem) : problem.Message; break;
        }
        // The button works again at once. While it waited for the list, a second press did nothing.
        _ = window.Refresh();
    }
}
