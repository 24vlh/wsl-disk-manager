using System.Windows.Controls;
using Jsy.Desktop;

namespace WslDisks.App;

/// <summary>What is on a disk, in a backup or in any disk file. It only reads, and what is ticked can be taken out.</summary>
internal sealed class InsidePanel : SidePanel
{
    private readonly MainWindow window;
    private readonly Source source;
    private readonly ContentPicker picker;
    private bool isBehind, isLimited;

    /// <param name="choose">What another panel does with the choice, instead of asking where it goes.</param>
    public InsidePanel(MainWindow window, Source source, Action<string[]>? choose = null)
    {
        (this.window, this.source) = (window, source);
        (Title, Detail, HelpSubject, FillsHeight) = (source.Title, source.Path, "inside", true);
        Status = new StateLabel(Lang.Say(source.IsDisk ? "inside.disk" : "inside.readOnly"));
        // The title above says which backup it is. The way through the folders begins with the short name, so it stays on one line.
        picker = new ContentPicker(source.Name, "", Read) { CanTick = true };
        var take = new Command(Lang.Say(choose is null ? "inside.take" : "inside.choose"), () =>
        {
            string[] picks = [.. picker.Ticked.Select(entry => entry.Path)];
            if (choose is null) window.Open(new TakePanel(window, source, picks) { Previous = this });
            else choose(picks);
        }) { Off = Lang.Say("inside.tick") };
        picker.TickedChanged += () => take.Off = picker.Ticked.Count > 0 ? null : Lang.Say("inside.tick");
        Body = picker;
        SetCommands(take);
    }

    private async Task<IReadOnlyList<ContentEntry>> Read(string folder, CancellationToken cancel)
    {
        var result = await window.Work.LookInside(source.Path, folder, cancel);
        cancel.ThrowIfCancellationRequested();
        if (result.Listing is not { } found) throw new Problem(result);
        if (found.IsBehind && !isBehind) Notices.Tell(Outcome.Warning, Lang.Say("inside.behind"));
        if (found.IsLimited && !isLimited) Notices.Tell(Outcome.Information, Lang.Say("inside.limited", found.Entries.Length.ToString("N0", Lang.Culture)));
        (isBehind, isLimited) = (isBehind || found.IsBehind, isLimited || found.IsLimited);
        // In a backup the person looks for what is lost or was different, so the same folder of today stands beside it.
        var today = source is { IsDisk: false, Disk: { } disk } ? await window.Work.LookInside(disk, folder, cancel) : null;
        cancel.ThrowIfCancellationRequested();
        var there = today is { Listing: { IsLimited: false } now } ? now.Entries.ToDictionary(entry => entry.Name) : today?.Code == Codes.Gone ? [] : null;
        return [.. found.Entries.Select(entry => new ContentEntry(entry.Path, Names.Plain(entry.Name), entry.Kind == EntryKind.Folder, entry.Kind == EntryKind.File ? entry.Size : null, entry.Kind == EntryKind.Unread ? null : entry.Time.LocalDateTime,
            Note: Note(entry, there), Glyph: entry.Kind switch { EntryKind.Link => "link", EntryKind.Unread => "warning", _ => "" }))];
    }

    private static string Note(DiskEntry entry, Dictionary<string, DiskEntry>? today)
    {
        string own = entry.Kind switch { EntryKind.Link => Lang.Say("inside.link", Names.Plain(entry.Target ?? "")), EntryKind.Unread => Lang.Say("inside.unread"), EntryKind.Other => Lang.Say("inside.other"), _ => "" };
        string since = today is null ? "" : !today.TryGetValue(entry.Name, out var now) ? Lang.Say("inside.gone")
            : entry.Kind != EntryKind.Folder && (now.Kind != entry.Kind || now.Size != entry.Size || now.Target != entry.Target || now.Kind == EntryKind.File && now.Time.ToUnixTimeSeconds() != entry.Time.ToUnixTimeSeconds()) ? Lang.Say("inside.changed") : "";
        return string.Join(". ", new[] { own, since }.Where(words => words.Length > 0));
    }
}

/// <summary>Where the chosen files go. Nothing of today is replaced by itself.</summary>
internal sealed class TakePanel : SidePanel
{
    public TakePanel(MainWindow window, Source source, string[]? picks)
    {
        (Title, Detail, HelpSubject) = (Lang.Say("take.title"), source.Title, "inside");
        // Only a disk of the list whose file is there can take something back.
        var back = source is { IsDisk: false, Disk: { } disk } && window.View(disk) is { State: not (State.FileMissing or State.DriveMissing or State.Unusable) } view ? view : null;
        string name = source.Name, fresh = Lang.Say("take.folder", DateTime.Now.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture));
        RadioButton into = Choice.Pick("take", Lang.Say("take.back", name), Lang.Say("take.backIs", fresh)), old = Choice.Pick("take", Lang.Say("take.old"), Lang.Say("take.oldIs")),
            other = Choice.Pick("take", Lang.Say("take.other"), Lang.Say("take.otherIs")), outside = Choice.Pick("take", Lang.Say("take.windows"), Lang.Say("take.windowsIs"));
        var folder = new PathField(Lang.Say("take.place"), PathMode.Folder, "files") { IsWritten = true, MayBeNew = true, PickTitle = Lang.Say("take.place") };
        other.IsEnabled = window.Disks.Any(row => row.Path != source.Path);
        (back is null ? outside : into).IsChecked = true;
        // Only the way back into the disk needs a Linux here. The panel for another disk asks for itself.
        var linux = new LinuxChoice(window, back?.Disk.Path);
        foreach (var way in new[] { into, old }) way.Checked += (_, _) => linux.For(back?.Disk.Path);
        foreach (var way in new[] { other, outside }) way.Checked += (_, _) => linux.For(null);
        var form = new Form(Choice.Group(Lang.Say("take.where"), [.. back is null ? Array.Empty<System.Windows.UIElement>() : [into, old], other, Choice.With(outside, folder)]), linux.Field,
            new Notice { Title = Lang.Say("take.stay"), Message = Lang.Say("take.stayIs") });
        Body = form;
        SetCommands(form.Submit(Lang.Say("take.go"), () =>
        {
            if (other.IsChecked == true) window.Open(new CopyPanel(window, source, picks) { Previous = this });
            else
            {
                var goal = outside.IsChecked == true ? new Goal(null, "", folder.Value) : new Goal(back!.Disk.Path, name, old.IsChecked == true ? "" : fresh);
                var run = new TransferPanel(window, source, goal, new(goal.Disk is null ? "" : goal.Folder, picks, Clash.Ask), linux.Chosen) { Previous = this };
                if (window.Open(run)) _ = run.Begin();
            }
        }));
        _ = Count();

        async Task Count()
        {
            if ((await window.Work.CountInside(source.Path, picks)).Amount is not { } amount) return;
            Title = Lang.Count("take.count", amount.Files, Lang.Size(amount.Bytes));
            folder.Needs = amount.Bytes;
        }
    }
}
