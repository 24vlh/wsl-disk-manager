using System.Windows.Controls;
using Jsy.Desktop;

namespace WslDisks.App;

/// <summary>
/// Which Linux and which folder: the same two fields wherever somebody chooses where a disk goes. They say by themselves whether the folder can be used,
/// and a Linux that sleeps is not started for that.
/// </summary>
internal sealed class PlaceFields
{
    /// <summary>Nobody waits for the answer to half a name.</summary>
    private static readonly TimeSpan Pause = TimeSpan.FromMilliseconds(400);
    private readonly MainWindow window;
    private readonly string? path;
    private readonly TextBox text = new();
    private readonly Picker<Guid> picker = new(Lang.Say("how.pick"));
    private (Guid Linux, string Folder, FolderAnswer Answer)? known;
    private CancellationTokenSource? asking;

    /// <param name="path">The disk that goes there. Its own folder is not taken. Null for a new disk.</param>
    /// <param name="linux">Null leaves the choice open, for example because the Linux of this disk is gone.</param>
    public PlaceFields(MainWindow window, string? path, Guid? linux, string folder)
    {
        (this.window, this.path, text.Text) = (window, path, folder);
        picker.Options = [.. window.Systems.Select(system => new Option<Guid>(system.Id, system.Name) { Glyph = "terminal", Detail = About(system) })];
        if (linux is { } id) picker.Choose(id);
        Linux = new Field(Lang.Say("new.linux"), picker);
        Folder = new Field(Lang.Say("new.folder"), text);
        picker.Changed += _ => Ask();
        text.TextChanged += (_, _) => Ask();
        Ask();
    }

    public Field Linux { get; }
    public Field Folder { get; }
    /// <summary>What the chosen Linux lacks, with the button that installs it. It takes no room while nothing is missing.</summary>
    public Notice Lacks { get; } = InstallPanel.Place();
    public event Action? Changed;
    /// <summary>A place that is taken now can still be saved for later. Only connecting needs a free one, see <see cref="Stops"/>.</summary>
    public bool IsConnecting { get; set; } = true;

    public Guid? Chosen => picker.Chosen?.Value;
    /// <summary>One choice for several disks is passed on to the fields of each.</summary>
    public void Choose(Guid linux) => picker.Choose(linux);
    public string LinuxName => picker.Chosen?.Title ?? "Linux";
    public string Path { get => text.Text.Trim(); set => text.Text = value; }

    /// <summary>What a person has to know to choose one: which one WSL takes by itself, and which ones run.</summary>
    public static string About(Distribution system) => Lang.Say(system.IsDefault ? "how.usual" : system.Running == true ? "how.runs" : "how.sleeps");

    /// <summary>The main button waits for both answers.</summary>
    public PlaceFields In(Form form)
    {
        form.Check(Linux, () => Chosen is null ? Lang.Say("how.pick") : null);
        form.CheckLater(Folder, async cancel => Wrong(await Answer(cancel)), () => Good);
        return this;
    }

    private string Good => known is { Answer.State: FolderState.Free or FolderState.Own } answer ? Lang.Say(answer.Answer.State == FolderState.Own ? "how.own" : "how.free", LinuxName) : "";

    private async void Ask()
    {
        Changed?.Invoke();
        asking?.Cancel();
        var mine = asking = new();
        Folder.Help = "";
        InstallPanel.Show(Lacks, window, null, Again);
        try
        {
            await Task.Delay(Pause, mine.Token);
            if (Chosen is null) return;
            var answer = await Answer(mine.Token);
            if (mine.IsCancellationRequested) return;
            InstallPanel.Show(Lacks, window, answer.Why, Again);
            string wrong = Words(answer);
            Folder.Error = wrong;
            if (wrong.Length > 0) return;
            Folder.Good = Good;
            Folder.Help = answer.State switch
            {
                FolderState.Saved => Lang.Say("how.saved", answer.By ?? "", LinuxName), FolderState.Sleeping => Lang.Say("how.asleep", LinuxName), FolderState.Unknown when Lack.Of(answer.Why) is null => Lang.Say("how.silent", LinuxName), _ => ""
            };
        }
        catch (OperationCanceledException) { }
    }

    private async Task<FolderAnswer> Answer(CancellationToken cancel)
    {
        var (linux, folder) = (Chosen ?? Guid.Empty, Path);
        if (known is { } now && now.Linux == linux && now.Folder == folder) return now.Answer;
        var answer = await window.Work.CheckFolder(path, linux, folder, cancel);
        cancel.ThrowIfCancellationRequested();
        // No answer is asked for again.
        if (answer.State != FolderState.Unknown) known = (linux, folder, answer);
        return answer;
    }

    private Task Again()
    {
        Ask();
        return Task.CompletedTask;
    }

    private string? Wrong(FolderAnswer answer) => Stops(answer, IsConnecting) ? Words(answer) : null;

    /// <summary>The words for the end of the form. A long reason that stands above with its button already is not said a second time.</summary>
    public string AtTheEnd(Problem problem) => Lacks.Visibility == System.Windows.Visibility.Visible && Lacks.Message == problem.Message ? Lang.Say("need.still", LinuxName) : problem.Message;

    /// <summary>A disk or files can be gone by the day the disk is connected. What belongs to Linux itself, or is no folder, never fits.</summary>
    public static bool Stops(FolderAnswer answer, bool isConnecting) => isConnecting || answer.State is FolderState.Wrong or FolderState.Refused;

    /// <summary>What stands in the way at this folder. Empty when nothing does.</summary>
    public static string Words(FolderAnswer answer) => answer.State switch
    {
        FolderState.Disk => answer.By is { } disk ? Lang.Say("how.byDisk", disk) : Lang.Say("how.byOther"),
        FolderState.Files => Lang.Count("how.files", answer.Files), FolderState.Refused => Lang.Say("how.refused"), FolderState.Wrong => Lang.Say("problem.path"), _ => ""
    };
}
