namespace WslDisks.Tests;

/// <summary>Made-up places on the model PC, by drive and folder. No test names a place of a real PC.</summary>
internal static class Places
{
    public static string On(char drive, string path) => drive + @":\" + path;
    public static string Shared(string server, string path) => @"\\" + server + @"\" + path;
    /// <summary>A folder in Linux.</summary>
    public static string Under(params string[] parts) => "/" + string.Join('/', parts);
}

/// <summary>A PC with one connected disk, one free disk and two distributions, and the engine with its own Data folder.</summary>
internal sealed class World : IDisposable
{
    public static readonly string Main = On('C', @"Disks\work.vhdx"), Other = On('C', @"Disks\other.vhdx"), New = On('C', @"Disks\new.vhdx"), Moved = On('D', @"Store\work.vhdx"), Renamed = On('C', @"Store\work.vhdx");
    public readonly string Folder = Directory.CreateTempSubdirectory("engine-").FullName;
    public readonly Pc Pc = new();
    public readonly Pc.Linux Ubuntu = new(Guid.NewGuid(), "Ubuntu"), Debian = new(Guid.NewGuid(), "Debian");
    public Engine Engine;
    public Data Data;
    /// <summary>A disk whose file was lost or damaged before the test begins.</summary>
    public string? Lost;

    public World(bool auto = false)
    {
        Pc.Systems.AddRange([Ubuntu, Debian]);
        Ubuntu.Running = true;
        Add(Main, [1, 2, 3, 4, 5, 6, 7]);
        Add(Other, [9, 9]);
        Pc.Files[Main].Entries = ["one", "two", "three"];
        Pc.Files[Other].Entries = ["mine"];
        Restart();
        var work = Pc.Files[Main];
        Pc.Attached.Add(Main);
        Ubuntu.Rules[work.Image] = Ubuntu.Mounts[work.Image] = "/data";
        if (auto) (Ubuntu.Auto[work.Image], Ubuntu.AutoFolders[work.Image]) = (Main, "/data");
        Data!.Save(Saved(Main) with { Mount = "/data", DistributionId = Ubuntu.Info.Id, Connected = true, Title = "Work", BackupFolder = On('D', @"Backups") });
        Data.Save(Saved(Other) with { Mount = "/other", DistributionId = Ubuntu.Info.Id });
        Engine = new(Pc, Pc, Data);
    }

    public Pc.Disk Add(string path, int[] blocks) => Pc.Files[path] = new()
    {
        Id = Pc.NewId(), Image = Guid.NewGuid(), Capacity = 64L << 30, Blocks = blocks, Uuid = Guid.NewGuid(), Blank = false, Modified = new(2026, 12, 1)
    };

    public SavedDisk Saved(string path)
    {
        var disk = Pc.Files[path];
        return new(path, disk.Id, disk.Image, disk.Capacity, null, disk.Uuid);
    }

    [System.Diagnostics.CodeAnalysis.MemberNotNull(nameof(Engine), nameof(Data))]
    public void Restart(bool? power = null)
    {
        if (power is { } off) Pc.Start(off);
        Data = new(Folder, () => Pc.Tick(""));
        Engine = new(Pc, Pc, Data);
    }

    /// <summary>Somebody opens Linux again after a power cut. It brings the disks that it knows.</summary>
    public string Used()
    {
        Pc.Open(Ubuntu);
        return string.Join(' ', Ubuntu.Mounts.Values);
    }

    public NewDisk Choice(string folder = "/new", bool auto = false, bool connect = true, string? path = null) => new(path ?? New, 32L << 30, Ubuntu.Info.Id, folder, auto, connect);

    /// <summary>What must be true at any moment, whatever stopped before it.</summary>
    public void Healthy()
    {
        foreach (var disk in Data.Disks.Where(disk => disk.Path != Lost || Pc.Files.GetValueOrDefault(Lost) is { Broken: false }))
        {
            // Between the new name and the list the record knows where the file is.
            if (Data.Works.Any(work => work.Kind == Kind.Move && work.Path == disk.Path && Pc.Files.GetValueOrDefault(work.To!)?.Id == disk.FileId)) continue;
            if (Data.Works.Any(work => work.Kind == Kind.PutBack && work.To == disk.Path && Pc.Files.GetValueOrDefault(disk.Path)?.Id == work.NewId)) continue;
            if (Data.Works.Any(work => work.OnCopy && work.Path == disk.Path && Pc.Files.GetValueOrDefault(work.Kept)?.Id == disk.FileId)) continue;
            True(Pc.Files.TryGetValue(disk.Path, out var file), $"The list names a file that is not there: {disk.Path}");
            Same(disk.Image, file!.Image);
            Same(disk.FileId, file.Id);
            True(!file.Blocks.Contains(-1) && !file.Broken, $"The list names an incomplete file: {disk.Path}");
        }
        if (Pc.Files.TryGetValue(Other, out var other)) Same("9 9", string.Join(' ', other.Blocks)); else Same(Lost, Other);
        foreach (var system in Pc.Systems)
            foreach (var image in system.Mounts.Keys) True(Pc.Seen(image) is not null, "Something is mounted that WSL does not have.");
        foreach (var twins in Pc.Attached.GroupBy(path => Pc.Files[path].Image)) Same(1, twins.Count());
        foreach (var twins in Pc.Attached.GroupBy(path => Pc.Files[path].Uuid).Where(group => group.Key is not null)) Same(1, twins.Count());
    }

    /// <summary>No part of an operation is left: no file with a working name, no record, no name in Linux without its disk.</summary>
    public void Clean()
    {
        Same("", string.Join(", ", Pc.Files.Keys.Where(path => path.Contains('~'))));
        Same("", string.Join(", ", Engine.Unfinished.Select(work => $"{work.Kind} at {work.Step}")));
        foreach (var system in Pc.Systems)
        {
            Same(0, system.Names.Count);
            foreach (var (image, folder) in system.Rules) True(Data.Disks.Any(disk => disk.Image == image && disk.Connected && disk.Mount == folder), $"{folder} is still reserved in Linux.");
        }
    }

    public void Dispose() => Directory.Delete(Folder, true);

    public static void True(bool condition, string message) { if (!condition) throw new InvalidOperationException(message); }
    public static void Same<T>(T expected, T actual) => True(EqualityComparer<T>.Default.Equals(expected, actual), $"Expected {expected}, but it is {actual}.");
    public static void Ok(Result result) => True(result.Ok, $"It ended as {result.End} with {result.Code}: {result.Detail}");
    public static void Refused(string code, Result result) => True(result.End == End.Refused && result.Code == code, $"Expected {code}, but it ended as {result.End} with {result.Code}: {result.Detail}");

    /// <summary>
    /// Stops an operation at every single action, once as a killed app and once as a power cut, and hands over what is left.
    /// Returns how many points it tried.
    /// </summary>
    /// <param name="isOutside">Something happens afterwards that the engine cannot prevent, so its list may name a file that is gone.</param>
    public static async Task<int> AtEachPoint(Func<World> make, Func<World, Task<Result>> act, Func<World, Task> after, bool isOutside = false)
    {
        int points = 0;
        foreach (bool power in new[] { false, true })
            for (int cut = 0; ; cut++, points++)
            {
                using var world = make();
                world.Pc.CutAt = world.Pc.Actions + cut;
                await act(world);
                if (!world.Pc.Stopped) break;
                world.Restart(power);
                var left = world.Data.Works.FirstOrDefault();
                try
                {
                    world.Healthy();
                    await after(world);
                    if (!isOutside) world.Healthy();
                }
                catch (InvalidOperationException error)
                {
                    throw new InvalidOperationException($"{(power ? "Power cut" : "App killed")} at action {cut}, record {left?.Kind.ToString() ?? "none"} {left?.Step} {left?.Code}: {error.Message}\n        Did: {string.Join(", ", world.Pc.Did)}");
                }
            }
        return points;
    }
}
