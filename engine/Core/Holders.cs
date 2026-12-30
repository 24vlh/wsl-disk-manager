namespace WslDisks;

public sealed partial class Engine
{
    /// <summary>Every program that has something open on a disk, in every Linux that runs. This starts none and changes nothing.</summary>
    public Task<Holder[]> Holders(string path, CancellationToken cancel = default) => Away(async () =>
    {
        var image = Saved(path).Image;
        List<Holder> found = [];
        foreach (var target in (await wsl.Distributions(cancel)).Where(item => item is { Version: 2, Running: true }))
        {
            await using var linux = await wsl.Open(target, _ => { }, cancel);
            found.AddRange(await linux.Holders(image));
        }
        return found.ToArray();
    });

    /// <summary>
    /// Asks programs to end and answers with those that still run. The disk stays connected.
    /// A Windows program is never asked, because Linux cannot reach it, and neither is the helper of Podman, because containers may run in it.
    /// </summary>
    /// <param name="byForce">Ends them without asking. What they have not saved is lost, so the person has to say yes a second time.</param>
    public Task<Holder[]> EndHolders(string path, IReadOnlyCollection<Holder> programs, bool byForce = false, CancellationToken cancel = default) => Away(async () =>
    {
        var image = Saved(path).Image;
        var all = await wsl.Distributions(cancel);
        List<Holder> left = [];
        foreach (var some in programs.Where(program => program.CanEnd).GroupBy(program => program.Distribution))
        {
            // A Linux that has stopped took its programs with it.
            if (all.FirstOrDefault(item => item.Id == some.Key) is not { Running: true } target) continue;
            await using var linux = await wsl.Open(target, _ => { }, cancel);
            left.AddRange(await linux.End(image, [.. some], byForce));
        }
        return left.ToArray();
    });

    /// <summary>Lets Podman stop its containers and its helper, which keeps the disk also without a container. Only after a yes of the person to exactly these containers.</summary>
    /// <returns>Podman as it is now, or null when it has ended, and its own words.</returns>
    public Task<(Holder? Left, string Said)> EndPodman(string path, Holder podman, CancellationToken cancel = default) => Away(async () =>
    {
        Refusal.Unless(podman.Kind == HolderKind.Podman, Codes.Other);
        var image = Saved(path).Image;
        // A Linux that has stopped took Podman with it.
        if ((await wsl.Distributions(cancel)).FirstOrDefault(item => item.Id == podman.Distribution) is not { Running: true } target) return (null, "");
        await using var linux = await wsl.Open(target, _ => { }, cancel);
        return await linux.EndPodman(image, podman);
    });

    private SavedDisk Saved(string path) => data.Disk(path) ?? throw new Refusal(Codes.FileMissing, facts: ("path", path));
}
