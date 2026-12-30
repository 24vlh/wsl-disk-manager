namespace WslDisks;

/// <param name="Disks">Every disk that was connected before, and how its connection ended.</param>
/// <param name="Unconfirmed">Disks whose Linux did not answer any more, or whose drive went away. Nobody can say whether everything was written.</param>
public sealed record Restarted(Result Result, (SavedDisk Disk, Result Result)[] Disks, SavedDisk[] Unconfirmed)
{
    public bool Ok => Result.Ok && Disks.All(item => item.Result.Ok);
    /// <summary>Disks that somebody wanted to disconnect and that WSL still held. Without it they are free, and nothing connects them again.</summary>
    public (SavedDisk Disk, Result Result)[] Freed { get; init; } = [];
}

public sealed partial class Engine
{
    /// <summary>
    /// Ends WSL with everything that runs in it, and connects every disk again that was connected. It is the last way out when Linux does not answer any more, and only after a second yes of the person.
    /// It has all disks for itself before WSL ends, so it cuts off no other work of this app. The list keeps saying which disks were connected, so it can be repeated after a power cut.
    /// </summary>
    public Task<Restarted> Restart(Action<Progress>? progress = null, CancellationToken cancel = default) => Away<Restarted>(async () =>
    {
        void Tell(string step) => progress?.Invoke(new(step));
        List<(SavedDisk Disk, Guid Distribution, string Folder, bool IsOnce)> before = [];
        List<SavedDisk> unconfirmed = [];
        List<(SavedDisk Disk, Guid Work)> leaving = [];
        try
        {
            var paths = data.Disks.Select(disk => disk.Path).ToArray();
            using var held = data.Hold(paths) ?? throw new Refusal(Codes.Working, facts: ("path", paths.FirstOrDefault(data.IsHeld)));
            Tell("look");
            var seen = await Look(cancel);
            foreach (var view in seen.Disks)
            {
                if (view.Unfinished is { Kind: Kind.Disconnect, IsDone: false } open)
                {
                    leaving.Add((view.Disk, open.Id));
                    continue;
                }
                if (!view.Disk.Connected && view.Linux?.Folder is null) continue;
                if ((view.Linux?.Folder ?? view.Disk.Mount) is not { } folder || (view.Distribution?.Id ?? view.Disk.DistributionId) is not { } home) continue;
                before.Add((view.Disk, home, folder, view.IsOnce || view.Linux is { Folder: not null, Rule: null }));
                // Its drive went away. Linux can write nothing there, and asking for it may never end.
                if (view.Linux is { State: LinuxDisk.CutOff or LinuxDisk.Unclear } || view is { Linux.IsAttached: true, File.Fault: Codes.DriveMissing or Codes.FileMissing }) unconfirmed.Add(view.Disk);
            }
            Tell("write");
            foreach (var home in seen.Distributions.Where(view => view.Distribution is { Version: 2, Running: true }))
            {
                var disks = before.Where(item => item.Distribution == home.Distribution.Id).Select(item => item.Disk).Except(unconfirmed).ToArray();
                if (disks.Length > 0) unconfirmed.AddRange(await Unwritten(home, disks, cancel));
            }
            if (unconfirmed.Count > 0) Tell("unsure");
            using var gate = await wsl.Gate(step => progress?.Invoke(step), cancel);
            cancel.ThrowIfCancellationRequested();  // It may have waited here.
            Tell("stop");  // From here on nothing can be taken back.
            await wsl.Stop();
        }
        catch (Exception error) { return new(Result.Of(error, cancel.IsCancellationRequested), [], [.. unconfirmed]); }

        // Nothing holds these any more. What was left of their disconnection is finished before anything else starts.
        var freed = new List<(SavedDisk, Result)>();
        foreach (var (disk, work) in leaving) freed.Add((disk, await Continue(work)));

        var ends = new List<(SavedDisk, Result)>();
        foreach (var (disk, home, folder, isOnce) in before)
        {
            Tell("back");
            ends.Add((disk, await Connect(disk.Path, home, folder, isOnce: isOnce)));
        }
        return new(new(End.Done), [.. ends], [.. unconfirmed]) { Freed = [.. freed] };
    });

    /// <summary>Linux writes everything to these disks, to each one by itself. These are the ones for which it does not answer or could not do it.</summary>
    private async Task<SavedDisk[]> Unwritten(DistributionView home, SavedDisk[] disks, CancellationToken cancel)
    {
        if (!home.Answered) return disks;
        try
        {
            await using var linux = await wsl.Open(home.Distribution, _ => { }, cancel);
            var left = new List<SavedDisk>();
            foreach (var disk in disks)
                try { if ((await linux.Flush(disk.Image, _ => { }, cancel)).Notes is { Length: > 0 }) left.Add(disk); }
                catch (Refusal) { left.Add(disk); }
            return [.. left];
        }
        catch (Refusal) { return disks; }
    }
}
