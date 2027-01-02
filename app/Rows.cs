using System.IO;
using Jsy.Desktop;

namespace WslDisks.App;

/// <summary>What the button of a row does. Show opens the panel of running work again, GoOn the one of stopped work.</summary>
/// <remarks>Place asks where a disk without a choice belongs, Choose takes another Linux for one whose Linux is gone, Free goes on until Windows has the file back, Keep makes one stay that something else connected, and Restart ends WSL, which alone lets go of a disk whose drive was away.</remarks>
public enum Do { None, Connect, Disconnect, Show, GoOn, PutBack, Repair, Find, Place, Choose, Free, Keep, Backups }

/// <summary>Whether what the list says is still sure: the newest look answered, one runs now, or none answers.</summary>
public enum Sight { Sure, Looking, Silent }

/// <summary>One disk in the words of the list. A list redraws only the rows whose record changed.</summary>
public sealed record Row(string Path, string Title, string Place, Tone Tone, string Linux, string LinuxDetail, string Away, string AwayDetail, bool IsAway, string Free, Do Next, JobState? Now = null)
{
    public string Drive => Path[..2];
    /// <summary>What a search finds in the list: everything that the row says, and the words of its filters.</summary>
    public string[] Texts => [Title, Path, Linux, LinuxDetail, Group];
    public bool IsConnected { get; init; }
    /// <summary>The name that it shares with disks that belong together. Empty for one without a group.</summary>
    public string Group { get; init; } = "";
    /// <summary>The disk was free at the last look, and nobody knows whether it still is.</summary>
    public bool IsDoubted { get; init; }
    /// <summary>One line for each disk. What the second line says comes with the pointer and the keyboard.</summary>
    public bool IsCompact { get; init; }
    public string? Hint => IsCompact ? string.Join("\n", new[] { Place, LinuxDetail }.Where(words => words.Length > 0)) : null;
    /// <summary>Something is not as it should be, or the disk waits for an answer.</summary>
    public bool NeedsYou => Tone is Tone.Caution or Tone.Error;
}

/// <summary>Turns what the engine sees into what the person reads. It knows no control.</summary>
public static class Rows
{
    public static string Title(SavedDisk disk) => disk.Title is { Length: > 0 } title ? title : System.IO.Path.GetFileNameWithoutExtension(disk.Path);

    /// <param name="to">For each disk that moves now, where its files go.</param>
    public static Row[] Of(Seen seen, IReadOnlyDictionary<string, string> to, Sight sight = Sight.Sure) => [.. seen.Overview.Disks.Select(view => Doubted(Moving(Of(view, seen), seen, to), sight))];

    /// <summary>A terminal can connect a disk at any moment. So "yes" stands only while the app knows it, because somebody pulls the drive out after it.</summary>
    private static Row Doubted(Row row, Sight sight) => sight == Sight.Sure || row.Away != Lang.Say("away.yes") && row.Away != Lang.Say("away.file") ? row
        : row with { IsDoubted = true, Away = Lang.Say(sight == Sight.Looking ? "away.looking" : "away.unknown"), AwayDetail = sight == Sight.Looking ? "" : Lang.Say("away.silent") };

    /// <summary>Another disk on the same drive that keeps the drive here: one that is connected, or else one of which nobody knows it. A file that is missing holds nothing.</summary>
    public static DiskView? Beside(Seen seen, string path)
    {
        var others = seen.Overview.Disks.Where(view => view.Disk.Path != path && view.Disk.Path[..2].Equals(path[..2], StringComparison.OrdinalIgnoreCase)).ToArray();
        return others.FirstOrDefault(view => view.File.InUse == true) ?? others.FirstOrDefault(IsSilent);
    }

    /// <summary>Nobody can say whether something holds its file.</summary>
    public static bool IsSilent(DiskView view) => view.File.InUse is null && view.State is not (State.FileMissing or State.DriveMissing);

    /// <summary>Both disks of a running move stay as they are until it ends, whatever Linux says about them meanwhile.</summary>
    private static Row Moving(Row row, Seen seen, IReadOnlyDictionary<string, string> to)
    {
        if (to.ContainsKey(row.Path)) return row with { Away = Lang.Say("away.notYet"), AwayDetail = Lang.Say("away.move"), IsAway = false, Next = Do.Show };
        return to.Values.Contains(row.Path) ? row with { Tone = Tone.Inactive, Linux = Lang.Say("row.receives"), LinuxDetail = "", Away = Lang.Say("away.notYet"), AwayDetail = Lang.Say("away.move"), IsAway = false, Next = Do.None } : row;
    }

    /// <summary>A move that ended halfway. After a complete one only the question about the old disk is open, and that is no fault.</summary>
    public static Work? Stopped(DiskView view) => view.Unfinished is { Kind: Kind.MoveAll or Kind.Move, Step: not ("old" or "look") } work ? work : null;

    /// <summary>What was going on when the app or the PC was turned off, for example "The backup of projects stopped halfway."</summary>
    public static string Half(Work work, string title) => Lang.Say("half." + work.Kind switch
    {
        Kind.Create => "create", Kind.Connect => "connect", Kind.Disconnect => "disconnect", Kind.Check => "check", Kind.Repair => "repair", Kind.Clone => "clone",
        Kind.CopyFiles => "copyFiles", Kind.TakeOut => "takeOut", Kind.Verify or Kind.Compare => "compare",
        Kind.Enlarge or Kind.Compact => "size", Kind.Backup => "backup", Kind.PutBack or Kind.Replace => "putBack", _ => "other"
    }, title);

    /// <summary>Linux shows the files of this disk in a folder now.</summary>
    public static bool IsShown(DiskView view) => view.State is State.Connected or State.ReadOnly or State.Closed or State.Unsure || view is { State: State.HasErrors, Linux.IsConnected: true };

    /// <summary>Linux let go of this disk, and WSL still has its file. It is tried again, and nothing else can be done with it meanwhile.</summary>
    public static bool IsStuck(DiskView view) => view is { State: State.Unfinished, Unfinished.Kind: Kind.Disconnect, File.InUse: true, Linux: not { IsConnected: true } };

    /// <summary>The Linux that a disk belongs to, also when that one is gone.</summary>
    public static string Linux(DiskView view) => view.Distribution?.Name ?? view.LinuxName ?? "Linux";

    /// <summary>"/photos in Ubuntu-24.04", as it is saved. Null when nobody has chosen anything for this disk.</summary>
    public static string? Saved(DiskView view) => view.Home is { IsMade: true, Folder: { } folder } ? Lang.Say("row.where", folder, view.LinuxName ?? view.Distribution?.Name ?? "Linux") : null;

    /// <summary>It should come back after a restart, and Linux does not show it now.</summary>
    public static bool IsMissed(DiskView view) => view is { Returns: true, Linux: not { IsConnected: true } } && Stopped(view) is null && view.State != State.Working;

    /// <summary>Why a disk that should come back is not there. Empty while it is.</summary>
    public static string Waits(DiskView view) => !IsMissed(view) ? "" : view.State switch
    {
        State.DriveMissing => Lang.Say("after.drive", view.Disk.Path[..2]),
        State.LinuxGone => Lang.Say("after.linux"),
        State.Asleep => Lang.Say("after.sleeps", Linux(view)),
        State.FileMissing => Lang.Say("after.file"),
        State.Off => Lang.Say(view.NotBack is null ? "after.off" : "after.failed"),
        _ => Lang.Say("after.other")
    };

    /// <summary>What came back since WSL started. A disk that the person connected later came by their hand, so it is not counted.</summary>
    /// <returns>When that was, what happened, and whether something waits.</returns>
    public static (string When, string Words, Tone Tone) Back(Overview all)
    {
        if (all.Started is not { } started) return (Lang.Say("after.last"), Lang.Say("after.notYet"), Tone.Inactive);
        int came = all.Disks.Count(view => IsShown(view) && !view.IsForeign && view.Disk.LastConnected is { } last && last < started);
        var missed = all.Disks.Where(IsMissed).ToArray();
        string words = came > 0 ? Lang.Count("after.came", came) : missed.Length == 0 ? Lang.Say("after.cameNone") : "";
        if (missed.Length > 0) words = $"{words} {(missed.Length == 1 ? Lang.Say("after.waits", Title(missed[0].Disk), Waits(missed[0])) : Lang.Count("after.missed", missed.Length))}".Trim();
        return (Lang.When(started.LocalDateTime, alone: true), words, missed.Length > 0 ? Tone.Caution : Tone.Active);
    }

    /// <summary>Why nothing can be changed on this disk now, or null when it can.</summary>
    public static string? Blocked(DiskView view) => view.State switch
    {
        State.FileMissing or State.DriveMissing => Lang.Say("menu.noFile"),
        State.Working => Lang.Say("menu.working"),
        // Whatever begins with it would stop at once.
        State.CutOff => Lang.Say("menu.again"),
        _ => view.Unfinished is { IsDone: false } ? Lang.Say("menu.unfinished") : null
    };

    /// <summary>Work that takes this disk away for a while connects it again at its end. That is so for one whose Linux is off too, because the work starts Linux.</summary>
    public static bool ComesBack(DiskView view) => IsShown(view) || view.State == State.Asleep;

    /// <summary>Linux or WSL still has this disk, so it is disconnected before anybody forgets it.</summary>
    public static bool IsHeld(DiskView view) => IsShown(view) || view.State is State.Asleep or State.Held || view is { State: State.HasErrors, File.InUse: true };

    private static Row Of(DiskView view, Seen seen)
    {
        var row = Said(view, seen) with { IsConnected = IsShown(view), Group = view.Disk.Group ?? "" };
        // The copy is complete, and the old disk works as before. Only the answer is open.
        return view.Unfinished is { Step: "look" } work && !row.NeedsYou ? row with { Tone = Tone.Caution, Linux = Lang.Say(work.Path == row.Path ? "row.copyReady" : "row.isCopy"), Next = Do.GoOn } : row;
    }

    private static Row Said(DiskView view, Seen seen)
    {
        string path = view.Disk.Path, place = Lang.Say("row.inside", path[..2]), file = System.IO.Path.GetFileNameWithoutExtension(path);
        if (view.Room is { IsRemovable: true }) place = Lang.Say("row.external", place);
        // After a move into another disk, and after a new name, only the file says which one it is in the Explorer.
        if (!Title(view.Disk).Equals(file, StringComparison.OrdinalIgnoreCase)) place = Lang.Say("row.fileName", place, file + ".vhdx");
        var row = new Row(path, Title(view.Disk), place, Tone.Inactive, "", "", "", "", false, Room(view), Do.None);
        if (Stopped(view) is { } work)
        {
            var open = row with { Away = Lang.Say("away.notYet"), AwayDetail = Lang.Say("away.move") };
            return work.Path == path ? open with { Tone = Tone.Caution, Linux = Lang.Say("row.moveStopped"), LinuxDetail = Lang.Say("row.complete"), Next = Do.GoOn }
                : open with { Linux = Lang.Say("row.part", seen.Overview.Disks.FirstOrDefault(one => one.Disk.Path == work.Path) is { } from ? Title(from.Disk) : "") };
        }
        string where = view.Linux?.Folder ?? view.Disk.Mount ?? "", linux = view.Distribution?.Name ?? "Linux";
        bool isFree = view.File.InUse == false;
        switch (view.State)
        {
            case State.Unfinished when IsStuck(view):
                return row with { Tone = Tone.Caution, Linux = Lang.Say("row.stuck"), LinuxDetail = Lang.Say("row.stuckBy"), Away = Lang.Say("away.notYet"), AwayDetail = Lang.Say("away.stuck"), Next = Do.Free };
            case State.Unfinished or State.Working:
                bool isHalf = view.State == State.Unfinished;
                return row with
                {
                    Tone = isHalf ? Tone.Caution : Tone.Inactive, Linux = Lang.Say(isHalf ? "row.half" : "row.working"), LinuxDetail = Lang.Say(isHalf ? "row.complete" : "row.wait"),
                    Away = Lang.Say("away.notYet"), AwayDetail = Lang.Say("away.work"), Next = isHalf ? Do.GoOn : Do.None
                };
            case State.Asleep:
                // Without its Linux nothing holds the file. But the disk belongs to it, so whoever takes it for good disconnects it.
                return row with
                {
                    Linux = Lang.Say("row.asleep", linux), LinuxDetail = Lang.Say(view.Returns == true ? "row.wakes" : "row.last", where), Next = Do.Disconnect,
                    Away = Lang.Say(isFree ? "away.yes" : "away.first"), AwayDetail = isFree ? Lang.Say("away.asleep", linux) : ""
                };
            case State.Held:
                return row with { Tone = Tone.Caution, Linux = Lang.Say("row.held"), LinuxDetail = Lang.Say("row.heldBy"), Away = Lang.Say("away.first"), AwayDetail = Lang.Say("away.unused"), Next = Do.Disconnect };
            case State.OpenInWindows:
                return row with { Tone = Tone.Caution, Linux = Lang.Say("row.inWindows"), LinuxDetail = Lang.Say("row.eject"), Away = Lang.Say("away.no"), AwayDetail = Lang.Say("away.windows") };
            case State.Twin:
                return row with { Tone = Tone.Caution, Linux = Lang.Say("row.twin"), LinuxDetail = Lang.Say("row.twinWhy"), Away = Lang.Say("away.yes"), AwayDetail = Lang.Say("away.nothing"), IsAway = true };
            case State.NotAllowed:
                return row with { Tone = Tone.Caution, Linux = Lang.Say("row.notAllowed"), LinuxDetail = Lang.Say("row.owner"), Away = Lang.Say("away.unknown"), Next = Do.Connect };
            case State.Unusable:
                return row with
                {
                    Tone = Tone.Error, Linux = Lang.Say("row.unusable"), LinuxDetail = Lang.Say(view.Code switch { Codes.Changed => "row.changed", Codes.NotExt4 => "row.noLinux", Codes.HasParent => "row.parent", Codes.Linked => "row.linked", Codes.NotLocal => "row.notLocal", _ => "row.damaged" }),
                    Away = Lang.Say(isFree ? "away.yes" : "away.unknown"), AwayDetail = isFree ? Lang.Say("away.nothing") : "",
                    Next = view.Code is Codes.HasParent or Codes.Linked or Codes.NotLocal ? Do.None : seen.Backed.ContainsKey(path) ? Do.PutBack : view.Code == Codes.Changed ? Do.Find : Do.None
                };
            case State.HasErrors:
                return row with
                {
                    Tone = Tone.Caution, Linux = Lang.Say("row.errors"), LinuxDetail = Lang.Say(StillWrites(view) ? "row.stillWrites" : view.File.InUse == true ? "row.readOnly" : "row.off"),
                    Away = Lang.Say(view.File.InUse == true ? "away.first" : "away.yes"), AwayDetail = "", Next = Do.Repair, IsAway = view.File.InUse != true
                };
            case State.Connected or State.ReadOnly or State.Closed or State.Unsure:
                var holders = view.Holders;
                string at = Lang.Say("row.where", where, linux);
                // Only a disk that the person can really use is green, and one that something else brought says that it will not stay.
                var (tone, label, detail) = view.State switch
                {
                    State.ReadOnly => (Tone.Caution, "row.onlyRead", at),
                    State.Closed => (Tone.Caution, "row.closed", Lang.Say("row.closedWhy", at)),
                    State.Unsure => (Tone.Caution, "row.unsure", Lang.Say("row.unsureWhy", at, linux)),
                    _ when view.IsForeign => (Tone.Caution, "row.once", Lang.Say("row.foreign", at)),
                    _ => (Tone.Active, view.IsOnce ? "row.once" : "row.connected", at)
                };
                return row with
                {
                    Tone = tone, Linux = Lang.Say(label), LinuxDetail = detail,
                    Away = Lang.Say(holders.Length > 0 ? "away.no" : "away.first"), Next = Do.Disconnect,
                    AwayDetail = holders.Length > 0 ? Lang.Count("away.used", holders.Select(holder => holder.Name).Distinct().Count(), Names(holders)) : Lang.Say("away.unused")
                };
            case State.LinuxGone:
                return row with
                {
                    Tone = Tone.Caution, Linux = Lang.Say("row.waits"), LinuxDetail = view.LinuxName is { } gone ? Lang.Say("row.gone", gone) : Lang.Say("row.goneToo"),
                    IsAway = true, Next = Do.Choose, Away = Lang.Say("away.yes"), AwayDetail = Lang.Say("away.nothing")
                };
            case State.Off or State.CutOff:
                bool isCut = view.State == State.CutOff;
                // Two disks can be on one drive. Then the file is free, but the drive is not.
                var other = view.Room is { IsRemovable: true } ? Beside(seen, path) : null;
                return row with
                {
                    Tone = view.NotBack is null && !isCut ? row.Tone : Tone.Caution, Linux = Lang.Say(isCut ? "row.cutOff" : "row.off"), LinuxDetail = isCut ? Lang.Say("row.cutOffWhy") : view.NotBack is not null ? Lang.Say("row.notBack") : Saved(view) is { } saved ? Lang.Say("row.saved", saved) : Lang.Say("row.noPlace"), IsAway = true, Next = view.Home.IsMade ? Do.Connect : Do.Place, Away = Lang.Say(other is null ? "away.yes" : "away.file"),
                    AwayDetail = other is not null ? Lang.Say(IsSilent(other) ? "away.driveSilent" : "away.drive", path[..2], Title(other.Disk)) : view.Room is { IsRemovable: true } ? Lang.Say("away.eject", path[..2]) : Lang.Say("away.nothing")
                };
            case State.DriveMissing:
                return row with { Tone = Tone.Caution, Linux = Lang.Say("row.missing"), LinuxDetail = Lang.Say("row.drive", path[..2]), Away = Lang.Say("away.gone"), AwayDetail = Lang.Say("away.back", path[..2]) };  // It is there again with its drive. A backup is for a drive that is lost, and stands in the menu.
            case State.FileMissing:
                return row with { Tone = Tone.Error, Linux = Lang.Say("row.missing"), LinuxDetail = Lang.Say("row.file"), Next = seen.Backed.ContainsKey(path) ? Do.PutBack : Do.Find };
            default:
                return row with { Tone = Tone.Caution, Linux = Lang.Say("row.unknown"), LinuxDetail = view.Code switch { Codes.InUse => Lang.Say("row.taken"), Codes.Other => Lang.Say("row.unread"), Codes.CutOff => Lang.Say("row.unclear"), _ => Lang.Say("row.silent", view.Distribution?.Name ?? "WSL") }, Away = Lang.Say("away.unknown"), Next = view.Code == Codes.CutOff ? Do.Connect : Do.None };
        }
    }

    /// <summary>Linux stops writing when it finds an error. When the disk is connected again it writes to it as before, although the errors are still there.</summary>
    public static bool StillWrites(DiskView view) => view is { State: State.HasErrors, Linux: { IsConnected: true, Access: not "read" } };

    /// <summary>What still fits. A disk file that grows can never hold more than its drive has left.</summary>
    private static string Room(DiskView view) => (view.Linux is { Available: { } now, Total: { } size } ? (now, size) : view.File.Volume is { Available: { } last, Total: { } all } ? (last, all) : default((long, long)?)) is not var (free, total) ? ""
        : Lang.Say("row.room", Lang.Size(view is { Room: { Fault: null } room, File.IsFixedSize: false } ? Math.Min(free, room.Free) : free), Lang.Size(total));

    /// <summary>"node", "node and bash" or "node, bash and 3 more".</summary>
    public static string Names(IReadOnlyList<Holder> holders) => Names([.. holders.Select(holder => holder.Name).Distinct()]);

    public static string Names(string[] names) => names.Length switch
    {
        0 => "",
        1 => names[0],
        2 => Lang.Say("names.two", names[0], names[1]),
        _ => Lang.Say("names.more", names[0], names[1], names.Length - 2)
    };

    /// <summary>"node, bash and python". For disks that may have lost something: the person has to know each of them.</summary>
    public static string All(string[] names) => names.Length < 3 ? Names(names) : Lang.Say("names.two", string.Join(", ", names[..^1]), names[^1]);

    /// <summary>The line above the list: is all well, what runs, or what needs the person most, with one button that helps.</summary>
    /// <param name="left">About how long the move still takes, or empty.</param>
    public static (Verdict Answer, string Words, Do Next, string Path) Answer(Seen seen, IReadOnlyDictionary<string, string> to, string left, Func<string, bool>? isHeld = null)
    {
        // Work on a disk is the answer to what was the matter with it. The words of before would ask for something that already happens, or call a disk right whose repair still runs.
        var atWork = seen.Overview.Disks.Where(view => view.State == State.Working || isHeld?.Invoke(view.Disk.Path) == true).ToArray();
        var disks = seen.Overview.Disks.Except(atWork).ToArray();
        if (seen.Overview.Disks.FirstOrDefault(view => to.ContainsKey(view.Disk.Path)) is { } moving) return (Verdict.Running, left.Length > 0 ? Lang.Say("answer.movingLeft", Title(moving.Disk), left) : Lang.Say("answer.moving", Title(moving.Disk)), Do.Show, moving.Disk.Path);
        if (disks.FirstOrDefault(view => Stopped(view)?.Path == view.Disk.Path) is { } stopped)
            return (Verdict.NeedsYou, Lang.Say("answer.stopped", Title(stopped.Disk)), Do.GoOn, stopped.Disk.Path);
        if (disks.FirstOrDefault(view => view.Unfinished is { Step: "look" } work && work.Path == view.Disk.Path) is { } ready)
            return (Verdict.NeedsYou, Lang.Say("answer.ready", Title(ready.Disk)), Do.GoOn, ready.Disk.Path);
        if (disks.FirstOrDefault(view => view.State == State.FileMissing) is { } lost)
            return seen.Backed.TryGetValue(lost.Disk.Path, out var when) ? (Verdict.No, Lang.Say("answer.lost", Title(lost.Disk), Lang.When(when.LocalDateTime)), Do.PutBack, lost.Disk.Path) : (Verdict.No, Lang.Say("answer.lostAll", Title(lost.Disk)), Do.Find, lost.Disk.Path);
        if (disks.FirstOrDefault(view => view.State == State.HasErrors) is { } broken) return (Verdict.NeedsYou, Lang.Say(StillWrites(broken) ? "answer.errorsWrites" : "answer.errors", Title(broken.Disk)), Do.Repair, broken.Disk.Path);
        if (disks.FirstOrDefault(IsStuck) is { } stuck) return (Verdict.NeedsYou, Lang.Say("answer.stuck", Title(stuck.Disk)), Do.Free, stuck.Disk.Path);
        if (disks.FirstOrDefault(view => view.State == State.LinuxGone) is { } alone)
            return (Verdict.NeedsYou, alone.LinuxName is { } was ? Lang.Say("answer.noLinux", Title(alone.Disk), was) : Lang.Say("answer.noLinuxName", Title(alone.Disk)), Do.Choose, alone.Disk.Path);
        if (disks.FirstOrDefault(view => view.NotBack is not null) is { } late) return (Verdict.NeedsYou, Lang.Say("answer.notBack", Title(late.Disk)), Do.Connect, late.Disk.Path);
        var cut = disks.Where(view => view.State == State.CutOff).ToArray();
        if (cut.Length > 0) return (Verdict.NeedsYou, Lang.Count("answer.cutOff", cut.Length, Names([.. cut.Select(view => Title(view.Disk))])), Do.Connect, cut[0].Disk.Path);
        if (disks.FirstOrDefault(view => view is { State: State.Unfinished, Unfinished: not null }) is { } half)
            return (Verdict.NeedsYou, Lang.Say("answer.half", Half(half.Unfinished!, Title(half.Disk))), Do.GoOn, half.Disk.Path);
        if (disks.FirstOrDefault(view => view is { IsDriveNearlyFull: true, State: State.Connected or State.Asleep }) is { } full)
            return (Verdict.NeedsYou, Lang.Say("answer.full", full.Disk.Path[..2], Lang.Size(full.Room!.Free), Title(full.Disk)), Do.Show, full.Disk.Path);
        var gone = disks.Where(view => view.State == State.DriveMissing).ToArray();
        if (gone.Length > 0)
        {
            string names = Names([.. gone.Select(view => Title(view.Disk))]);
            string[] drives = [.. gone.Select(view => view.Disk.Path[..2].ToUpperInvariant()).Distinct()];
            return (Verdict.NeedsYou, drives.Length > 1 ? Lang.Say("answer.goneDrives", Names(drives), names) : Lang.Say(gone.Length == 1 ? "answer.gone" : "answer.goneTwo", drives[0], names), Do.None, "");
        }
        string[] others = [.. disks.Where(view => view.State is State.Held or State.OpenInWindows or State.Twin or State.NotAllowed or State.Unusable or State.Unknown).Select(view => Title(view.Disk))];
        if (others.Length > 0) return (Verdict.NeedsYou, Lang.Count("answer.other", others.Length, Names(others)), Do.None, "");
        if (disks.FirstOrDefault(view => view.State == State.Closed) is { } closed) return (Verdict.NeedsYou, Lang.Say("answer.closed", Title(closed.Disk), Linux(closed)), Do.None, "");
        if (disks.FirstOrDefault(view => view.State == State.Unsure) is { } unsure) return (Verdict.NeedsYou, Lang.Say("answer.unsure", Title(unsure.Disk), Linux(unsure)), Do.None, "");
        if (disks.FirstOrDefault(view => view.State == State.ReadOnly) is { } fixedOne) return (Verdict.NeedsYou, Lang.Say("answer.onlyRead", Title(fixedOne.Disk)), Do.None, "");
        if (disks.FirstOrDefault(view => view is { State: State.Connected, IsForeign: true }) is { } foreign) return (Verdict.NeedsYou, Lang.Say("answer.foreign", Title(foreign.Disk)), Do.Keep, foreign.Disk.Path);
        if (disks.FirstOrDefault(view => view.Plan?.IsLate(Clock.Now) == true) is { } unsaved) return (Verdict.NeedsYou, Lang.Say("answer.plan", Title(unsaved.Disk)), Do.Backups, unsaved.Disk.Path);
        if (atWork.Length > 0) return (Verdict.Running, Lang.Count("answer.working", atWork.Length, Title(atWork[0].Disk)), Do.None, "");
        int connected = disks.Count(view => view.Linux?.IsConnected == true);
        string good = connected == 1 ? Lang.Count("answer.goodOne", disks.Length) : Lang.Count("answer.good", disks.Length, connected);
        return (Verdict.Yes, seen.Overview.Pause.Since is null ? good : good + " " + Lang.Say("answer.paused"), Do.None, "");
    }
}
