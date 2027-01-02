using System.Text.Json.Serialization;

namespace WslDisks;

/// <summary>Backups of one disk by themselves. The person turned them on, and nothing else does.</summary>
/// <param name="Days">How many days lie between two of them: 1, 7 or 30.</param>
/// <param name="Keep">How many of its own stay. What the person made is never counted or deleted.</param>
/// <param name="Since">When it was turned on.</param>
public sealed record BackupPlan(string Folder, int Days, int Keep, DateTimeOffset Since)
{
    /// <summary>When the newest one was made, or when a good one was there already.</summary>
    public DateTimeOffset? Last { get; init; }
    /// <summary>Since when one is due and could not be made.</summary>
    public DateTimeOffset? WaitsSince { get; init; }
    /// <summary>Why the last try made none. Empty while it only waits because a program uses the disk.</summary>
    public string Code { get; init; } = "";
    /// <summary>The backups that it made and still has, the oldest first.</summary>
    public Guid[] Made { get; init; } = [];

    /// <summary>One is due from midnight of its day until it is made. A moment in the future comes from a clock that was wrong, and does not count.</summary>
    public bool IsDue(DateTimeOffset now) => Last is not { } last || last > now || now.LocalDateTime.Date >= last.LocalDateTime.Date.AddDays(Days);
    /// <summary>The person counts on their backups, so they hear of it: something failed, or programs have kept the disk for three days.</summary>
    public bool IsLate(DateTimeOffset now) => Code.Length > 0 || WaitsSince is { } since && now - since > TimeSpan.FromDays(3);
    [JsonIgnore] public bool IsWaiting => WaitsSince is not null && Code.Length == 0;
}

public sealed partial class Engine
{
    public BackupPlan? PlanOf(string path) => data.Disk(path) is { } disk ? data.Plans.GetValueOrDefault(disk.Image) : null;
    public bool HasPlans => data.Plans.Count > 0;

    /// <summary>Turns backups by themselves on, changes them, or turns them off with null. What was made until now stays. After null those backups are the person's own.</summary>
    public void SetPlan(string path, string folder, int days, int keep, DateTimeOffset now)
    {
        var disk = Saved(path);
        ArgumentOutOfRangeException.ThrowIfLessThan(days, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(keep, 1);
        Rules.CheckFile(Rules.Join(folder, "backup.vhdx"));
        data.SetPlan(disk.Image, was => (was ?? new(folder, days, keep, now)) with { Folder = folder, Days = days, Keep = keep, Code = "", WaitsSince = null });
    }

    public void EndPlan(string path) => data.SetPlan(Saved(path).Image, _ => null);

    /// <summary>
    /// Looks at every plan: goes on with what was cut off, makes what is due, and deletes the oldest of its own when there are more than should stay.
    /// A disk that a program uses is left alone and waits. A plan that fails keeps no other one from its backup.
    /// </summary>
    public async Task RunPlans(DateTimeOffset now)
    {
        foreach (var (image, plan) in data.Plans.OrderBy(item => item.Value.WaitsSince ?? DateTimeOffset.MaxValue).ThenBy(item => item.Value.Last))
        {
            // Somebody took it out of the list. Its plan waits until it is there again.
            if (data.Disks.FirstOrDefault(disk => disk.Image == image) is not { } disk) continue;
            Result? result;
            try { result = await Follow(disk, plan, now); }
            catch (Refusal refusal) { result = Result.Of(refusal, false); }
            if (result is null || result.End == End.Stopped) continue;
            bool waits = result.Code is Codes.Busy or Codes.Working;
            data.SetPlan(image, was => was is null ? null : result.Ok
                ? was with { Last = now, WaitsSince = null, Code = "", Made = result.Backup is { } made ? [.. was.Made.Where(id => id != made.Id), made.Id] : was.Made }
                : was with { WaitsSince = was.WaitsSince ?? now, Code = waits ? "" : result.Code });
            if (result.Ok) await Tidy(image);
        }
    }

    /// <returns>Null when there is nothing to do.</returns>
    private async Task<Result?> Follow(SavedDisk disk, BackupPlan plan, DateTimeOffset now)
    {
        // The PC went off in the middle of an automatic one. That goes on first, also when none is due.
        if (Unfinished.FirstOrDefault(work => work is { Kind: Kind.Backup, IsPlanned: true } && work.Image == disk.Image) is { } open) return await OrBefore(await Continue(open.Id));
        if (!plan.IsDue(now)) return null;
        // Nothing has changed since the last good backup, so another one would only take room.
        if (IsCovered(disk.Path)) return new(End.Done);
        // Its folder was there and is not any more. Then the drive is away, or another one has its letter, and that one gets nothing.
        if (plan.Made.Length > 0 && !files.Room(plan.Folder).Exists) return new(End.Refused, Codes.DriveMissing);
        if ((await Holders(disk.Path)).Length > 0) return new(End.Refused, Codes.Busy);
        return await OrBefore(await Backup(disk.Path, plan.Folder, false, Next.Return, null, null, false, null, default, isPlanned: true));
    }

    /// <summary>Nobody sits in front of it, so an automatic backup that failed leaves nothing half done: the disk goes back to where it was.</summary>
    private async Task<Result> OrBefore(Result result)
    {
        if (result is { End: End.Refused, Code: not Codes.Unfinished, Unfinished: { } id } && data.Work(id) is { IsPlanned: true } work && CanUndo(work)) await Undo(id);
        return result;
    }

    /// <summary>Deletes the oldest of its own. One that somebody changed or moved belongs to the person from then on.</summary>
    private async Task Tidy(Guid image)
    {
        if (data.Plans.GetValueOrDefault(image) is not { } plan) return;
        var all = Backups(image).ToDictionary(view => view.Record.Id);
        // While its drive is away nobody can say what became of a file, so it stays on the list.
        var own = plan.Made.Where(id => all.TryGetValue(id, out var view) && view.Code is "" or Codes.DriveMissing or Codes.InUse).ToList();
        foreach (var id in own.Take(Math.Max(0, own.Count - plan.Keep)).ToArray())
            if (all[id].Code == "" && (await DeleteBackup(all[id].Record.Output)).Ok) own.Remove(id);
        data.SetPlan(image, was => was is null ? null : was with { Made = [.. own] });
    }
}
