namespace WslDisks;

public enum State
{
    /// <summary>Mounted in Linux and writable for the default account.</summary>
    Connected,
    ReadOnly,
    /// <summary>Linux found an error on it. A connected disk takes no more changes then. It needs a repair, whether it is connected or not.</summary>
    HasErrors,
    /// <summary>It is mounted, but the default account may not open it.</summary>
    Closed,
    /// <summary>It is mounted, but nobody could find out whether the default account may use it.</summary>
    Unsure,
    /// <summary>The file is free, but the Linux that was chosen for the disk is not on this PC any more. The person chooses another one.</summary>
    LinuxGone,
    /// <summary>Its Linux is stopped. The disk belongs to it and comes back with Auto-mount, or after idle.</summary>
    Asleep,
    /// <summary>The file is free. It can be moved, copied and connected.</summary>
    Off,
    /// <summary>WSL has the file, but no folder shows it.</summary>
    Held,
    /// <summary>The drive of the file went away and came back while WSL ran. Linux still shows the disk and can read nothing on it. The next connection replaces the old one.</summary>
    CutOff,
    OpenInWindows, Twin, Unfinished, Working, FileMissing, DriveMissing, NotAllowed,
    /// <summary>The file is there but not the disk that was saved, or no disk that Linux can use. The code says which.</summary>
    Unusable,
    /// <summary>Windows or Linux did not answer.</summary>
    Unknown
}

/// <summary>A disk of the list with everything that is known about it now.</summary>
public sealed record DiskView(SavedDisk Disk, DiskFile File, State State, string Code = "", LinuxDisk? Linux = null, Distribution? Distribution = null, Work? Unfinished = null, Room? Room = null)
{
    /// <summary>It comes back after a restart, or would if it were connected. Null when nobody has said anything yet.</summary>
    public bool? Returns { get; init; }
    /// <summary>What Connect uses. For a disk that is connected only once it is another place than now.</summary>
    public Home Home { get; init; } = new(Disk.DistributionId, Disk.Mount);
    /// <summary>The name of the Linux of that choice, also when it is gone. Null when nobody knows it any more.</summary>
    public string? LinuxName { get; init; }
    /// <summary>It is connected only until it is disconnected or WSL restarts.</summary>
    public bool IsOnce { get; init; }
    /// <summary>Something else mounted it. No line of this app brings it back, so it is gone after the next pause of WSL.</summary>
    public bool IsForeign => Linux is { IsConnected: true, Rule: null };
    /// <summary>What Linux noted when it should have brought this disk back at its start and could not. Null when nothing like that happened.</summary>
    public string? NotBack => State == State.Off && Linux is { Auto: true, Problem: { Length: > 0 } why } ? why : null;
    /// <summary>Its automatic backups, or null without any.</summary>
    public BackupPlan? Plan { get; init; }
    /// <summary>The programs that have something open on a connected disk.</summary>
    public Holder[] Holders { get; init; } = [];
    /// <summary>The Windows drive is nearly full. A disk that cannot grow any more loses what Linux writes.</summary>
    public bool IsDriveNearlyFull => Room is { Fault: null } room && room.Free < Rules.Reserve && !File.IsFixedSize;
}

/// <param name="Answered">False when it did not answer in time. The disks of all others are still right.</param>
/// <param name="Facts">What belongs to the code, for example how this Linux installs a program that it lacks.</param>
public sealed record DistributionView(Distribution Distribution, bool Answered, string Code = "", string Login = "", IReadOnlyDictionary<string, string>? Facts = null);

/// <param name="Others">Disks that Linux shows and that are not in the list.</param>
public sealed record Overview(DiskView[] Disks, DistributionView[] Distributions, (Distribution Distribution, LinuxDisk Disk)[] Others)
{
    public WslState Wsl { get; init; }
    public Pause Pause { get; init; } = new();
    /// <summary>When WSL started. Null while it does not run.</summary>
    public DateTimeOffset? Started { get; init; }
}

public static class States
{
    /// <summary>What a row says. seen is what a Linux said about this disk ID, home is the Linux of the disk, and asked is whether that one answered. Every Linux sees which disks WSL has, but only its own knows the folder.</summary>
    public static (State State, string Code) Of(SavedDisk saved, DiskFile file, LinuxDisk? seen, Distribution? home, bool asked, bool working, bool unfinished)
    {
        if (working) return (State.Working, "");
        if (unfinished) return (State.Unfinished, "");
        // Somebody has the file, so Windows cannot tell what is in it. When Linux shows the disk, that somebody is WSL.
        bool isHeld = file.Fault == Codes.InUse && seen is { IsAttached: true };
        if (!isHeld && file.Fault is { } fault)
            return fault switch
            {
                Codes.FileMissing => (State.FileMissing, fault), Codes.DriveMissing => (State.DriveMissing, fault), Codes.Access => (State.NotAllowed, fault),
                Codes.InUse or Codes.Other => (State.Unknown, fault), _ => (State.Unusable, fault)
            };
        if (!isHeld && (file.Image != saved.Image || file.FileId != saved.FileId || file.Capacity < saved.Capacity)) return (State.Unusable, Codes.Changed);
        if (file.Volume is { } volume && volume.Type != "ext4") return (State.Unusable, Codes.NotExt4);
        if (file.Volume?.Uuid is { } uuid && saved.Uuid is { } known && uuid != known) return (State.Unusable, Codes.Changed);
        if (seen is { State: LinuxDisk.CutOff }) return (State.CutOff, Codes.CutOff);
        if (seen is { State: LinuxDisk.Unclear }) return (State.Unknown, Codes.CutOff);
        if (seen is { State: "unknown" }) return (State.Unknown, Codes.Twin);
        if (seen is { IsAttached: true })
        {
            // Linux shows this disk ID and reads from it, but Windows says that nobody uses this file. So Linux has a copy of it.
            if (file.InUse == false) return (State.Twin, Codes.Twin);
            // Another Linux sees the disk too, and it is in no folder there. While its own one is off or says nothing, that is no fault of the disk.
            if (!seen.IsConnected && !asked && saved.Connected && home is not null) return home.Running == false ? (State.Asleep, "") : (State.Unknown, Codes.Timeout);
            if (!seen.IsConnected) return (State.Held, "");
            if (seen.Errors > 0) return (State.HasErrors, "");
            return (seen.Access switch { "write" => State.Connected, "read" => State.ReadOnly, "none" => State.Closed, _ => State.Unsure }, "");
        }
        if (seen is null && home is { Running: false } && saved.Connected) return (State.Asleep, "");
        return file.InUse switch
        {
            false => (file.Volume is { HasErrors: true } ? State.HasErrors : State.Off, ""),
            true when asked || seen is not null => (State.OpenInWindows, Codes.OpenInWindows),
            _ => (State.Unknown, home is null ? Codes.NoLinux : Codes.Timeout)
        };
    }
}

public sealed partial class Engine
{
    /// <summary>A Linux that says nothing for this long holds up only its own rows.</summary>
    internal static TimeSpan Patience = TimeSpan.FromSeconds(8);

    /// <summary>Everything for the list, without starting a distribution and without changing anything.</summary>
    public Task<Overview> Look(CancellationToken cancel = default) => Away<Overview>(async () =>
    {
        var saved = data.Disks;
        var works = data.Works;
        var (pause, plans) = (data.Pause, data.Plans);
        var all = await wsl.Distributions(cancel);
        var images = saved.Select(disk => disk.Image).Distinct().ToArray();
        var answers = await Task.WhenAll(all.Where(item => item is { Version: 2, Running: true }).Select(item => Ask(item, images, cancel)));
        var seen = answers.Where(answer => answer.State is not null).SelectMany(answer => answer.State!.Disks.Select(disk => (answer.View.Distribution, Disk: disk))).ToArray();
        var looked = await Task.WhenAll(saved.Select(disk => Task.Run(() => (Disk: disk, File: files.Read(disk.Path), Room: files.Room(Rules.Folder(disk.Path))), cancel)));
        // Linux shows a disk whose file nobody uses. Only Linux can say what is behind it.
        var doubt = looked.Where(row => row.File.InUse == false && seen.Any(item => item.Disk.Image == row.Disk.Image && item.Disk.State != "detached")).Select(row => row.Disk.Image).Distinct().ToArray();
        if (doubt.Length > 0)
        {
            var reached = await Reach(seen.First(item => item.Disk.Image == doubt[0]).Distribution, doubt, cancel);
            seen = [.. seen.Select(item => reached.TryGetValue(item.Disk.Image, out var state) && state != "attached" && item.Disk.State != "detached" ? (item.Distribution, item.Disk with { State = state }) : item)];
        }
        // Work may begin or end while Linux answers. It stopped halfway only when nobody holds the disk and its record is there before that moment and after it.
        var held = saved.Where(disk => data.IsHeld(disk.Path)).Select(disk => disk.Path).ToHashSet(Rules.Paths);
        works = [.. data.Works.Where(item => works.Any(before => before.Id == item.Id))];
        var views = looked.Select(row =>
        {
            // All distributions share the attached disks. The one that mounts it, or keeps its rule, tells the most.
            var (from, linux) = seen.Where(item => item.Disk.Image == row.Disk.Image).OrderByDescending(item => item.Disk.Folder is not null).ThenByDescending(item => item.Disk.Rule is not null)
                .ThenByDescending(item => item.Distribution.Id == row.Disk.DistributionId).FirstOrDefault();
            // One that only sees the disk is not its Linux. Otherwise a disk of a Linux that is off would go into another one at the next restart.
            var home = linux is { Folder: not null } or { Rule: not null } ? from : all.FirstOrDefault(item => item.Id == row.Disk.DistributionId) ?? from;
            bool asked = answers.Any(answer => answer.State is not null && (answer.View.Distribution.Id == home?.Id || home is null));
            var work = works.Where(item => Rules.Paths.Equals(item.Path, row.Disk.Path) || Rules.Paths.Equals(item.To, row.Disk.Path)).OrderBy(item => item.IsDone).FirstOrDefault();
            var (state, code) = States.Of(row.Disk, row.File, linux, home, asked, held.Contains(row.Disk.Path), work is { IsDone: false });
            var choice = data.HomeOf(row.Disk);
            bool isOnce = row.Disk.Connected && data.Once(row.Disk.Image) is not null;
            // Without an answer of WSL nobody knows that it is gone.
            if (state is State.Off or State.Asleep && choice.Distribution is { } chosen && all.Length > 0 && all.All(item => item.Id != chosen)) (state, code) = (State.LinuxGone, Codes.NoLinux);
            // While everything is paused, Linux knows no wish. What was said before counts, and without a word it is the No that Linux had.
            bool? returns = linux is { Auto: true } ? true : isOnce || pause.Since is not null ? data.Returns(row.Disk.Image) ?? (row.Disk.Connected && !isOnce ? false : null) : linux is { Rule: not null } ? false : data.Returns(row.Disk.Image);
            return new DiskView(row.Disk, row.File, state, code, linux, home, work, row.Room)
            {
                Home = choice, LinuxName = all.FirstOrDefault(item => item.Id == choice.Distribution)?.Name ?? data.LinuxName(choice.Distribution), IsOnce = isOnce, Returns = returns, Plan = plans.GetValueOrDefault(row.Disk.Image), Holders = [.. answers.SelectMany(answer => answer.Holders).Where(item => item.Image == row.Disk.Image).SelectMany(item => item.Programs)]
            };
        }).ToArray();
        var others = seen.Where(item => item.Disk.IsAttached && !images.Contains(item.Disk.Image)).OrderByDescending(item => item.Disk.IsConnected).DistinctBy(item => item.Disk.Image).ToArray();
        return new(views, [.. all.Select(item => answers.FirstOrDefault(answer => answer.View.Distribution.Id == item.Id).View ?? new(item, false))], others) { Wsl = wsl.State, Pause = pause, Started = answers.Select(answer => answer.State?.Started).FirstOrDefault(began => began is not null) };
    });

    /// <summary>What Linux still reaches behind these disks. All distributions share them, so one that answers is enough.</summary>
    private async Task<Dictionary<Guid, string>> Reach(Distribution item, Guid[] images, CancellationToken cancel)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        limit.CancelAfter(Patience);
        try
        {
            return await Task.Run(async () =>
            {
                await using var linux = await wsl.Open(item, _ => { }, limit.Token);
                var reached = new Dictionary<Guid, string>();
                foreach (var image in images) reached[image] = await linux.Reach(image);
                return reached;
            }, limit.Token).WaitAsync(limit.Token);
        }
        catch (OperationCanceledException) when (!cancel.IsCancellationRequested) { }
        catch (Refusal) { }
        return images.ToDictionary(image => image, _ => LinuxDisk.Unclear);
    }

    private async Task<(DistributionView View, LinuxState? State, (Guid Image, Holder[] Programs)[] Holders)> Ask(Distribution item, Guid[] images, CancellationToken cancel)
    {
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        limit.CancelAfter(Patience);
        try
        {
            var (state, holders) = await Task.Run(async () =>
            {
                await using var linux = await wsl.Open(item, _ => { }, limit.Token);
                var state = await linux.Look(images);
                List<(Guid, Holder[])> holders = [];
                foreach (var disk in state.Disks.Where(disk => disk.IsConnected && images.Contains(disk.Image))) holders.Add((disk.Image, await linux.Holders(disk.Image)));
                return (state, holders.ToArray());
            }, limit.Token).WaitAsync(limit.Token);
            return (new(item, true, Login: state.Login), state, holders);
        }
        catch (OperationCanceledException) when (!cancel.IsCancellationRequested) { return (new(item, false, Codes.Timeout), null, []); }
        catch (Refusal refusal) { return (new(item, false, refusal.Code, Facts: refusal.Facts), null, []); }
    }
}
