using static WslDisks.Tests.World;

namespace WslDisks.Tests;

/// <summary>What the list shows, and the files in the Data folder.</summary>
internal sealed class StateTests
{
    private static async Task<State> Now(World world, string path) => (await world.Engine.Look()).Disks.Single(row => row.Disk.Path == path).State;

    public async Task Each_state_comes_from_what_is_real()
    {
        using var world = new World();
        Same(State.Connected, await Now(world, Main));
        Same(State.Off, await Now(world, Other));
        world.Pc.OpenInWindows.Add(Other);
        Same(State.OpenInWindows, await Now(world, Other));
        world.Pc.OpenInWindows.Clear();
        world.Ubuntu.Mounts.Clear();
        Same(State.Held, await Now(world, Main));
        world.Pc.StopWsl();
        Same(State.Asleep, await Now(world, Main));
        Same(false, world.Ubuntu.Running);
        world.Pc.Files.Remove(Other);
        Same(State.FileMissing, await Now(world, Other));
        world.Pc.Free.Remove('C');
        Same(State.DriveMissing, await Now(world, Main));
    }

    /// <summary>Linux ends one distribution after a while without work, and another one goes on. WSL keeps the disks of both, and every Linux sees them.</summary>
    private static World Two()
    {
        var world = new World();
        var other = world.Pc.Files[Other];
        world.Pc.Attached.Add(Other);
        world.Debian.Running = true;
        world.Debian.Rules[other.Image] = world.Debian.Mounts[other.Image] = "/other";
        world.Data.Save(world.Data.Disk(Other)! with { DistributionId = world.Debian.Info.Id, Connected = true });
        return world;
    }

    private static void Rest(Pc.Linux linux)
    {
        linux.Running = false;
        linux.Mounts.Clear();
    }

    public async Task A_disk_waits_for_its_own_Linux_whatever_another_one_says()
    {
        using var world = Two();
        async Task<string> Rows() => string.Join(", ", (await world.Engine.Look()).Disks.Select(row => $"{row.State} {row.Distribution?.Name}"));
        Same("Connected Ubuntu, Connected Debian", await Rows());
        Rest(world.Ubuntu);
        Same("Asleep Ubuntu, Connected Debian", await Rows());
        world.Pc.Open(world.Ubuntu);
        Rest(world.Debian);
        Same("Connected Ubuntu, Asleep Debian", await Rows());
        // A third Linux that has neither of them changes nothing about them.
        var third = new Pc.Linux(Guid.NewGuid(), "Fedora") { Running = true };
        world.Pc.Systems.Add(third);
        Rest(world.Ubuntu);
        Same("Asleep Ubuntu, Asleep Debian", await Rows());
        world.Pc.Open(world.Ubuntu);
        world.Pc.Open(world.Debian);
        Same("Connected Ubuntu, Connected Debian", await Rows());
        // Its own Linux runs and shows it nowhere. That needs a person, as before.
        world.Debian.Mounts.Clear();
        Same("Connected Ubuntu, Held Debian", await Rows());
        // Its own Linux runs and says nothing. Nobody knows then where the disk is.
        world.Debian.Dead = true;
        Same("Connected Ubuntu, Unknown Debian", await Rows());
    }

    public async Task A_disk_that_nobody_connected_and_WSL_still_has_is_told()
    {
        using var world = Two();
        world.Data.Save(world.Data.Disk(Other)! with { Connected = false });
        Rest(world.Debian);
        Same(State.Held, await Now(world, Other));
        // Another Linux that keeps a rule for the disk should have had it in its folder.
        world.Data.Save(world.Data.Disk(Other)! with { Connected = true });
        world.Ubuntu.Rules[world.Pc.Files[Other].Image] = "/other";
        Same(State.Held, await Now(world, Other));
    }

    public async Task A_disk_that_no_Linux_has_any_more_is_free_and_keeps_its_Linux()
    {
        using var world = Two();
        world.Pc.StopWsl();
        world.Ubuntu.Running = true;
        var row = (await world.Engine.Look()).Disks.Single(view => view.Disk.Path == Other);
        Same((State.Off, "Debian"), (row.State, row.Distribution?.Name));
        world.Pc.OpenInWindows.Add(Other);
        Same(State.OpenInWindows, await Now(world, Other));
    }

    public async Task A_restart_brings_a_waiting_disk_back_into_its_own_Linux()
    {
        using var world = Two();
        Rest(world.Debian);
        var back = await world.Engine.Restart();
        True(back.Ok, string.Join(", ", back.Disks.Select(item => $"{item.Disk.Path} {item.Result.End} {item.Result.Code}")));
        Same("/data, /other", $"{string.Join(' ', world.Ubuntu.Mounts.Values)}, {string.Join(' ', world.Debian.Mounts.Values)}");
        Same(world.Debian.Info.Id, world.Data.Disk(Other)!.DistributionId);
        // A Linux that says nothing keeps its disk too, and nobody claims that everything was written.
        world.Debian.Dead = true;
        var looked = (await world.Engine.Look()).Disks.Single(view => view.Disk.Path == Other);
        Same("Debian", looked.Distribution?.Name);
    }

    public async Task A_disk_that_did_not_come_back_keeps_the_reason_until_it_is_connected()
    {
        using var world = new World();
        async Task<string?> Why() => (await world.Engine.Look()).Disks.Single(row => row.Disk.Path == Main).NotBack;
        Ok(await world.Engine.SetAuto(Main, true));
        world.Ubuntu.Problems[world.Data.Disk(Main)!.Image] = "WSL could not attach it.";
        Same(null, await Why());  // It is connected, so an old note says nothing.
        world.Pc.Attached.Remove(Main);
        world.Ubuntu.Mounts.Clear();
        Same("WSL could not attach it.", await Why());
        Ok(await world.Engine.Connect(Main, world.Ubuntu.Info.Id, "/data"));
        Same(null, await Why());
        // Somebody who took it away on purpose is not told that something went wrong.
        Ok(await world.Engine.Disconnect(Main, stay: true));
        Same(null, await Why());
    }

    public async Task A_file_that_another_program_has_open_is_never_called_damaged()
    {
        using var world = new World();
        world.Pc.Taken.UnionWith([Main, Other]);
        var rows = (await world.Engine.Look()).Disks;
        Same((State.Unknown, Codes.InUse), rows.Where(row => row.Disk.Path == Other).Select(row => (row.State, row.Code)).Single());
        Same(State.Connected, rows.Single(row => row.Disk.Path == Main).State);  // Linux shows it, so WSL is the program.
        world.Pc.Taken.Clear();
        Same(State.Off, await Now(world, Other));
        world.Pc.Files[Other].Broken = true;
        Same(State.Unusable, await Now(world, Other));
    }

    public async Task A_copy_is_told_apart_from_the_connected_disk()
    {
        using var world = new World();
        string twin = On('C', @"Disks\twin.vhdx");
        world.Pc.Files[twin] = world.Pc.Files[Main].Copy(world.Pc.NewId());
        world.Data.Save(world.Saved(twin));
        Same(State.Twin, await Now(world, twin));
        Same(State.Connected, await Now(world, Main));
    }

    /// <summary>The drive went away and came back while a program kept WSL awake. Nothing is left of the connection, and there is no copy.</summary>
    public async Task A_disk_whose_drive_was_away_is_no_copy()
    {
        using var world = new World();
        world.Pc.Unplug('C', out long free);
        Same(State.DriveMissing, await Now(world, Main));
        world.Pc.Free['C'] = free;
        var did = world.Pc.Did.Count;
        var view = (await world.Engine.Look()).Disks.Single(row => row.Disk.Path == Main);
        Same((State.CutOff, Codes.CutOff, false), (view.State, view.Code, view.Linux!.IsConnected));
        Same((did, 1), (world.Pc.Did.Count, world.Pc.CutOff.Count));
        foreach (var says in new Func<string>[] { () => LinuxDisk.Unclear, () => throw new Refusal("timeout") })  // Then nobody speaks of a copy either.
        {
            world.Ubuntu.Reaches = says;
            view = (await world.Engine.Look()).Disks.Single(row => row.Disk.Path == Main);
            Same((State.Unknown, Codes.CutOff), (view.State, view.Code));
        }
        world.Ubuntu.Reaches = null;
        world.Ubuntu.Mounts.Clear();  // Somebody took it out of its folder by hand.
        Same(State.CutOff, await Now(world, Main));
        world.Pc.CutOff.Clear();
        Same(State.Off, await Now(world, Main));
    }

    /// <summary>The list does not know the other file. Linux can read what it shows, and that is the proof.</summary>
    public async Task A_copy_that_nobody_saved_is_still_told_apart()
    {
        using var world = new World();
        string twin = On('D', "twin.vhdx");
        world.Pc.Files[twin] = world.Pc.Files[Main].Copy(world.Pc.NewId());
        world.Data.Save(world.Saved(twin));
        world.Data.Forget(Main);
        Same(State.Twin, await Now(world, twin));
        world.Pc.Replug('C');
        Same(State.CutOff, await Now(world, twin));
    }

    public async Task Looking_changes_nothing()
    {
        using var world = new World(auto: true);
        int before = world.Pc.Did.Count;
        var disks = File.ReadAllBytes(Path.Combine(world.Folder, "disks.json"));
        await world.Engine.Look();
        await world.Engine.Names(world.Ubuntu.Info.Id);
        Same(before, world.Pc.Did.Count);
        True(disks.SequenceEqual(File.ReadAllBytes(Path.Combine(world.Folder, "disks.json"))), "The list was written again.");
        Same(false, world.Debian.Running);
    }

    public async Task A_nearly_full_drive_is_told_with_the_disk()
    {
        using var world = new World();
        world.Pc.Free['C'] = 2L << 30;
        True((await world.Engine.Look()).Disks.All(row => row.IsDriveNearlyFull), "Nobody is warned.");
    }

    public void A_disk_enters_and_leaves_the_list_without_a_change_to_its_file()
    {
        using var world = new World();
        string extra = On('C', @"Disks\extra.vhdx");
        world.Add(extra, [5]);
        world.Engine.Add(extra);
        Same(world.Pc.Files[extra].Uuid, world.Data.Disk(extra)!.Uuid);
        world.Engine.Forget(extra);
        Same(null, world.Data.Disk(extra));
        True(world.Pc.Files.ContainsKey(extra), "The file is gone.");
        try { world.Engine.Forget(Main); throw new InvalidOperationException("A connected disk left the list."); }
        catch (Refusal refusal) { Same(Codes.Busy, refusal.Code); }
    }

    public void A_damaged_list_is_kept_and_named()
    {
        using var world = new World();
        File.WriteAllText(Path.Combine(world.Folder, "disks.json"), "[{");
        world.Restart();
        Same(0, world.Engine.Disks.Length);
        True(File.Exists(Path.Combine(world.Folder, world.Engine.KeptFiles.Single())), "The damaged list is gone.");
    }

    /// <summary>Several parts of the app read a list at the same moment. Nobody may fail then, and what one of them writes meanwhile may not be put aside with the damage.</summary>
    public async Task A_damaged_list_is_put_aside_once_and_never_the_new_one()
    {
        for (int round = 0; round < 60; round++)
        {
            using var world = new World();
            string list = Path.Combine(world.Folder, "disks.json");
            File.WriteAllText(list, "[{");
            world.Restart();
            using var start = new Barrier(6);
            await Task.WhenAll([.. Enumerable.Range(0, 5).Select(_ => Read()), Task.Run(() => { start.SignalAndWait(); world.Data.Save(world.Saved(Other)); })]);
            Same(Other, world.Engine.Disks.Single().Path);
            Same("[{", File.ReadAllText(Directory.GetFiles(world.Folder, "disks-unreadable-*").Single()));
            Task Read() => Task.Run(() => { start.SignalAndWait(); for (int time = 0; time < 5; time++) _ = world.Engine.Disks; });
        }
    }

    // Only Windows turns away who replaces an open file, so only there this test can fail.
    public async Task A_look_at_the_list_never_keeps_a_change_from_being_saved()
    {
        using var world = new World();
        var disk = world.Saved(Other);
        world.Data.Save(disk);
        using var stop = new CancellationTokenSource();
        var readers = Enumerable.Range(0, 4).Select(_ => Task.Run(() => { while (!stop.IsCancellationRequested) { Same(Other, world.Data.Disk(Other)?.Path); Thread.Sleep(1); } })).ToArray();
        try { for (int time = 1; time <= 200; time++) world.Data.Save(disk with { Title = $"{time}" }); }
        finally { stop.Cancel(); }
        await Task.WhenAll(readers);
        Same("200", world.Data.Disk(Other)!.Title);
    }

    public void A_lock_file_that_a_power_cut_left_blocks_nobody()
    {
        using var world = new World();
        string left = Lock.Place(world.Folder, "disks.json");
        Directory.CreateDirectory(Path.GetDirectoryName(left)!);
        File.WriteAllText(left, "");
        world.Data.Save(world.Saved(Other) with { Title = "Other" });
        Same("Other", world.Data.Disk(Other)!.Title);
    }

    public void The_list_keeps_the_fields_that_another_program_reads()
    {
        using var world = new World();
        using var json = System.Text.Json.JsonDocument.Parse(File.ReadAllBytes(Path.Combine(world.Folder, "disks.json")));
        Same("Path FileId Image Capacity Companion Uuid DistributionId Mount Title BackupFolder LastConnected Connected",
            string.Join(' ', json.RootElement[0].EnumerateObject().Select(field => field.Name)));
        Same(false, json.RootElement[1].TryGetProperty("Connected", out _));
    }

    public void Folders_in_Linux_follow_the_rule_of_the_helper()
    {
        foreach (var good in new[] { "/data", "/disk1", Under("mnt", "data"), "/srv/files", "/data/a.b-c_d", "/opt/x1" }) Rules.CheckLinuxFolder(good);
        foreach (var bad in new[] { "/", "data", "/mnt", Under("mnt", "c"), Under("mnt", "wsl"), Under("mnt", "wslg"), "/usr/data", Under("home", "me"), "/da ta", "/data/", "/data//x", "/../x", "/.hidden", "/data/..", "/opt" })
            try { Rules.CheckLinuxFolder(bad); throw new InvalidOperationException($"{bad} was accepted."); }
            catch (Refusal refusal) { Same(Codes.Path, refusal.Code); }
    }
}
