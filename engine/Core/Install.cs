namespace WslDisks;

public sealed partial class Engine
{
    /// <summary>
    /// Installs in one Linux what the app lacks there, because the person asked for it. Nothing else in the engine calls this.
    /// It is done only when the helper of the app runs there afterwards and finds everything. The word of a package manager alone does not count.
    /// </summary>
    public Task<Result> Install(Guid distribution, Kit kit, Action<Progress>? progress = null, CancellationToken cancel = default) => Away(async () =>
    {
        void Tell(string step, bool canStop = true) => progress?.Invoke(new(step, CanStop: canStop));
        try
        {
            var target = await Target(distribution, cancel);
            Tell("linux");
            // Somebody may have installed it in a terminal meanwhile.
            if (await Lacks(target, kit, cancel) is null) return new Result(End.Done) { Distribution = distribution };
            // The disk of this Linux grows on its Windows drive. When that is full, Linux loses what it writes, and not only this.
            if (target.File is { } file && files.Room(Rules.Folder(file)) is { Fault: null } room)
                Refusal.Unless(room.Free >= Rules.NewDisk, Codes.LinuxFull, facts: [("name", target.Name), ("free", room.Free), ("needed", Rules.NewDisk)]);
            Tell("fetch");
            await wsl.Fetch(target, kit, cancel);
            // WSL can only be ended by whoever has this, so an installation is not cut in the middle by this app or by a disk script.
            using (await wsl.Gate(step => progress?.Invoke(step), cancel))
            {
                Tell("install", false);
                cancel.ThrowIfCancellationRequested();
                await wsl.Install(target, kit);
            }
            Tell("check", false);
            return await Lacks(target, kit, default) is { } still ? throw new Refusal(Codes.NotInstalled, still.Detail, ("name", target.Name)) : new(End.Done) { Distribution = distribution };
        }
        catch (Exception error) { return Result.Of(error, cancel.IsCancellationRequested); }
    });

    /// <summary>Why the helper of the app cannot work in this Linux, or null when it can.</summary>
    private async Task<Refusal?> Lacks(Distribution target, Kit kit, CancellationToken cancel)
    {
        try
        {
            await using var linux = await wsl.Open(target, _ => { }, cancel);
            return kit == Kit.Tools && await linux.MissingTools(true) is { Length: > 0 } missing ? new(Codes.Tools, string.Join(", ", missing)) : null;
        }
        catch (Refusal refusal) when (kit == Kit.Python && refusal.Code == Codes.Python) { return refusal; }
    }
}
