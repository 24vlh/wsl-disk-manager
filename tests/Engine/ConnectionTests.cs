using static WslDisks.Tests.World;

namespace WslDisks.Tests;

/// <summary>Disks that something else connected, the choices that the person saves about a connection, and what happens to it after a restart.</summary>
internal sealed class ConnectionTests
{
    /// <summary>A script mounted the disk Other in Ubuntu. No line of the app says so, and the list says that it is not connected.</summary>
    private static World Foreign(string folder = "/scans")
    {
        var world = new World();
        world.Pc.Attached.Add(Other);
        world.Ubuntu.Mounts[world.Pc.Files[Other].Image] = folder;
        return world;
    }

    private static async Task<DiskView> View(World world, string path) => (await world.Engine.Look()).Disks.Single(row => row.Disk.Path == path);

    public async Task The_switch_for_a_restart_keeps_a_disk_that_something_else_mounted()
    {
        using var world = Foreign();
        Same(State.Connected, (await View(world, Other)).State);
        Ok(await world.Engine.SetAuto(Other, true));
        Same(true, (await View(world, Other)).Returns);
        world.Pc.Idle();
        world.Pc.Open(world.Ubuntu);
        Same("/scans", (await View(world, Other)).Linux?.Folder);
        world.Pc.StopWsl();
        world.Pc.Open(world.Ubuntu);
        Same("/scans", (await View(world, Other)).Linux?.Folder);
        Same(true, world.Data.Disk(Other)!.Connected);
    }

    public async Task A_disk_that_something_else_mounted_is_named_so_until_the_app_keeps_it()
    {
        using var world = Foreign();
        True((await View(world, Other)).IsForeign, "Nobody hears that it goes away at the next pause.");
        True(!(await View(world, Main)).IsForeign, "The own disk is called foreign.");
        // A No is only a wish. Linux has nothing to forget, and the disk stays as it is.
        Ok(await world.Engine.SetAuto(Other, false));
        True((await View(world, Other)).IsForeign, "A No took it over.");
        world.Pc.Idle();
        world.Pc.Open(world.Ubuntu);
        Same(State.Held, (await View(world, Other)).State);
    }

    public async Task A_disk_in_a_folder_of_WSL_is_not_promised_to_come_back()
    {
        using var world = Foreign(Under("mnt", "wsl", "scans"));
        Refused(Codes.Path, await world.Engine.SetAuto(Other, true));
        Same(null, world.Data.Returns(world.Pc.Files[Other].Image));
        Same(0, world.Engine.Unfinished.Length);
        True((await View(world, Other)).IsForeign, "It was changed all the same.");
    }

    public async Task Taking_a_disk_over_survives_every_stop()
    {
        int points = await AtEachPoint(() => Foreign(), world => world.Engine.SetAuto(Other, true), async world =>
        {
            if (world.Engine.Unfinished is [{ } work]) Ok(await world.Engine.Continue(work.Id));
            else Ok((await View(world, Other)).Linux?.IsConnected == true ? await world.Engine.SetAuto(Other, true) : await world.Engine.Connect(Other, world.Ubuntu.Info.Id, "/scans", true));
            Same((State.Connected, true, "/scans"), await View(world, Other) is var view ? (view.State, view.Returns == true, view.Disk.Mount) : default);
            world.Clean();
        });
        True(points > 10, $"Only {points} points.");
    }

    // A disk that is not in the list

    private const string Scans = "/scans";
    private static readonly string Found = On('D', @"Found\scans.vhdx");

    private static World Unknown(string folder = Scans)
    {
        var world = new World();
        world.Add(Found, [6, 6]);
        world.Pc.Files[Found].Entries = ["page"];
        world.Pc.Attached.Add(Found);
        world.Ubuntu.Mounts[world.Pc.Files[Found].Image] = folder;
        return world;
    }

    public async Task A_foreign_disk_can_be_kept_where_it_is()
    {
        using var world = Unknown();
        var (linux, disk) = (await world.Engine.Look()).Others.Single();
        Same((world.Ubuntu.Info.Id, Scans, null), (linux.Id, disk.Folder, disk.Rule));
        Ok(await world.Engine.Keep(Found, disk.Image, linux.Id, Scans, true));
        True(!world.Pc.Did.Any(what => what.StartsWith("unmount")), "It left its folder for nothing.");
        world.Pc.StopWsl();
        world.Pc.Open(world.Ubuntu);
        Same((State.Connected, true), await View(world, Found) is var view ? (view.State, view.Returns == true) : default);
        world.Clean();
    }

    public async Task A_foreign_disk_can_be_kept_in_another_folder_of_another_Linux()
    {
        using var world = Unknown(Under("mnt", "wsl", "scans"));
        Ok(await world.Engine.Keep(Found, world.Pc.Files[Found].Image, world.Debian.Info.Id, Scans, false));
        Same(0, world.Ubuntu.Mounts.Count(item => item.Key == world.Pc.Files[Found].Image));
        Same((world.Debian.Info.Id, Scans, true), world.Data.Disk(Found) is { } saved ? (saved.DistributionId!.Value, saved.Mount, saved.Connected) : default);
        Same(false, (await View(world, Found)).Returns);
        world.Clean();
    }

    public async Task A_foreign_disk_in_use_or_with_the_wrong_file_stays_as_it_is()
    {
        using var world = Unknown();
        var image = world.Pc.Files[Found].Image;
        world.Ubuntu.Busy = "nano";
        Refused(Codes.Busy, await world.Engine.Keep(Found, image, world.Ubuntu.Info.Id, "/pages", true));
        Refused(Codes.Changed, await world.Engine.Keep(Other, image, world.Ubuntu.Info.Id, "/pages", true));
        Refused(Codes.Occupied, await world.Engine.Keep(Found, image, world.Ubuntu.Info.Id, "/data", true));
        Same(null, world.Data.Disk(Found));
        Same((Scans, 0), (world.Ubuntu.Mounts[image], world.Engine.Unfinished.Length));
    }

    public async Task Keeping_a_foreign_disk_survives_every_stop()
    {
        await AtEachPoint(() => Unknown(), world => world.Engine.Keep(Found, world.Pc.Files[Found].Image, world.Ubuntu.Info.Id, "/pages", true), async world =>
        {
            if (world.Engine.Unfinished is [{ } work]) Ok(await world.Engine.Continue(work.Id));
            else if (world.Data.Disk(Found) is not { Connected: true }) Ok(await world.Engine.Keep(Found, world.Pc.Files[Found].Image, world.Ubuntu.Info.Id, "/pages", true));
            Same((State.Connected, "/pages", true), await View(world, Found) is var view ? (view.State, view.Linux?.Folder, view.Returns == true) : default);
            world.Clean();
        });
    }

    // Saved, and only once

    public async Task A_choice_can_be_saved_without_a_connection()
    {
        using var world = new World();
        int before = world.Pc.Did.Count;
        Ok(await world.Engine.Choose(Other, world.Debian.Info.Id, "/pictures", true));
        Same(before, world.Pc.Did.Count);
        Same(false, world.Debian.Running);
        var view = await View(world, Other);
        Same((State.Off, "/pictures", "Debian", true), (view.State, view.Home.Folder, view.LinuxName, view.Returns == true));
        Refused(Codes.Path, await world.Engine.Choose(Other, world.Debian.Info.Id, Under("mnt", "c"), true));
        Refused(Codes.NoLinux, await world.Engine.Choose(Other, Guid.NewGuid(), "/pictures", true));
        Same("/pictures", (await View(world, Other)).Home.Folder);
    }

    public async Task Once_leaves_the_saved_choice_and_its_wish_alone()
    {
        using var world = new World();
        Ok(await world.Engine.Choose(Other, world.Ubuntu.Info.Id, "/pictures", true));
        Ok(await world.Engine.Connect(Other, world.Debian.Info.Id, "/today", isOnce: true, isMoved: true));
        var view = await View(world, Other);
        Same((State.Connected, true, "/today", "/pictures", true), (view.State, view.IsOnce, view.Linux?.Folder, view.Home.Folder, view.Returns == true));
        True(!world.Debian.Auto.ContainsKey(view.Disk.Image), "Linux would bring it back.");
        // A pause of WSL is no restart. A restart ends it.
        world.Pc.Idle();
        world.Pc.Open(world.Debian);
        Same("/today", (await View(world, Other)).Linux?.Folder);
        world.Pc.StopWsl();
        world.Pc.Open(world.Debian);
        Same(State.Off, (await View(world, Other)).State);
        // The next connection is the saved one, and nothing stays behind in the other Linux.
        var choice = (await View(world, Other)).Home;
        Ok(await world.Engine.Connect(Other, choice.Distribution!.Value, choice.Folder!, isMoved: true));
        view = await View(world, Other);
        Same((State.Connected, false, "/pictures", true), (view.State, view.IsOnce, view.Linux?.Folder, view.Returns == true));
        Same(0, world.Debian.Rules.Count);
        world.Clean();
    }

    public async Task Once_keeps_a_wish_that_only_Linux_knows()
    {
        foreach (bool isPaused in new[] { false, true })
            foreach (bool isMoved in new[] { false, true })
            {
                using var world = new World(auto: true);
                // It is disconnected only for now, so the rule that brings it back stays in Linux.
                Ok(await world.Engine.Disconnect(Main));
                if (isPaused) world.Data.SetPause(new(DateTimeOffset.UtcNow, ["Ubuntu"]));  // This Linux did not answer then, so it still has its rule.
                Ok(await world.Engine.Connect(Main, world.Ubuntu.Info.Id, "/today", isOnce: !isPaused, isMoved: isMoved));
                Same(0, world.Ubuntu.Auto.Count);
                world.Pc.StopWsl();
                world.Pc.Open(world.Ubuntu);
                Same((State.Off, true), await View(world, Main) is var now ? (now.State, now.Returns == true) : default);
                var back = await world.Engine.BringBack();
                Same((1, true), (back.Disks.Length, back.Disks.All(item => item.Result.Ok)));
                Same((State.Connected, isPaused ? "/today" : "/data"), await View(world, Main) is var then ? (then.State, then.Linux?.Folder) : default);
            }
    }

    public async Task A_disk_that_is_here_only_once_can_be_told_to_stay()
    {
        using var world = new World();
        Ok(await world.Engine.Choose(Other, world.Ubuntu.Info.Id, "/pictures", true));
        Ok(await world.Engine.Connect(Other, world.Debian.Info.Id, "/today", isOnce: true, isMoved: true));
        // The person says that this place is the right one. The disk leaves nothing for that, and the place is saved from now on.
        Ok(await world.Engine.Connect(Other, world.Debian.Info.Id, "/today", auto: false, isMoved: true));
        var view = await View(world, Other);
        Same((State.Connected, false, "/today", "/today", false), (view.State, view.IsOnce, view.Linux?.Folder, view.Home.Folder, view.Returns == true));
        world.Clean();
    }

    public async Task After_once_a_disconnect_brings_the_saved_choice_back()
    {
        using var world = new World();
        Ok(await world.Engine.Choose(Other, world.Ubuntu.Info.Id, "/pictures", true));
        Ok(await world.Engine.Connect(Other, world.Debian.Info.Id, "/today", isOnce: true));
        Ok(await world.Engine.Disconnect(Other, true));
        Same((world.Ubuntu.Info.Id, "/pictures", false, true), world.Data.Disk(Other) is { } saved ? (saved.DistributionId!.Value, saved.Mount, saved.Connected, world.Data.Returns(saved.Image) == true) : default);
        // A disk that nobody has chosen anything for has no choice afterwards either.
        world.Data.Save(world.Saved(Other));
        world.Data.SetReturns(world.Pc.Files[Other].Image, null);
        Ok(await world.Engine.Connect(Other, world.Debian.Info.Id, "/today", isOnce: true));
        True((await View(world, Other)) is { IsOnce: true, Home.IsMade: false, Returns: null }, "A choice appeared.");
        Ok(await world.Engine.Disconnect(Other, true));
        True(!(await View(world, Other)).Home.IsMade, "Once became the saved choice.");
        world.Clean();
    }

    public async Task Once_survives_every_stop()
    {
        await AtEachPoint(() => new(), async world =>
        {
            var first = await world.Engine.Connect(Other, world.Debian.Info.Id, "/today", isOnce: true, isMoved: true);
            return first.Ok ? await world.Engine.Disconnect(Other, true) : first;
        }, async world =>
        {
            if (world.Engine.Unfinished is [{ } work]) Ok(await world.Engine.Continue(work.Id));
            Same("/other", (await View(world, Other)).Home.Folder);
            if (world.Data.Disk(Other)!.Connected) Ok(await world.Engine.Disconnect(Other, true));
            Same((world.Ubuntu.Info.Id, "/other"), world.Data.Disk(Other) is { } saved ? (saved.DistributionId!.Value, saved.Mount) : default);
            world.Clean();
        });
    }

    public async Task Saving_the_place_of_today_makes_once_a_choice()
    {
        using var world = new World();
        Ok(await world.Engine.Connect(Other, world.Debian.Info.Id, "/today", isOnce: true));
        Ok(await world.Engine.Choose(Other, world.Debian.Info.Id, "/today", true));
        world.Pc.StopWsl();
        world.Pc.Open(world.Debian);
        var view = await View(world, Other);
        Same((State.Connected, false, true, "/today"), (view.State, view.IsOnce, view.Returns == true, view.Home.Folder));
    }

    public async Task Another_choice_for_a_connected_disk_counts_from_the_next_time()
    {
        using var world = new World(auto: true);
        Ok(await world.Engine.Choose(Main, world.Debian.Info.Id, "/work", true));
        var view = await View(world, Main);
        Same((State.Connected, "/data", "/work", true), (view.State, view.Linux?.Folder, view.Home.Folder, view.Returns == true));
        True(!world.Ubuntu.Auto.ContainsKey(view.Disk.Image), "It would come back in the old place.");
        Ok(await world.Engine.Connect(Main, world.Debian.Info.Id, "/work", isMoved: true));
        view = await View(world, Main);
        Same((State.Connected, "/work", true, false), (view.State, view.Linux?.Folder, view.Returns == true, view.IsOnce));
        world.Clean();
    }

    // Somewhere else

    public async Task A_connected_disk_goes_to_another_Linux_and_takes_its_wish_along()
    {
        using var world = new World(auto: true);
        Refused(Codes.Elsewhere, await world.Engine.Connect(Main, world.Debian.Info.Id, "/work"));
        Ok(await world.Engine.Connect(Main, world.Debian.Info.Id, "/work", isMoved: true));
        Same(0, world.Ubuntu.Auto.Count + world.Ubuntu.Rules.Count);
        world.Pc.StopWsl();
        world.Pc.Open(world.Debian);
        Same((State.Connected, "/work"), await View(world, Main) is var view ? (view.State, view.Linux?.Folder) : default);
        world.Clean();
    }

    public async Task A_disk_in_use_or_a_taken_folder_leaves_the_connection_as_it_was()
    {
        using var world = new World(auto: true);
        world.Ubuntu.Busy = "nano";
        Refused(Codes.Busy, await world.Engine.Connect(Main, world.Debian.Info.Id, "/work", isMoved: true));
        world.Ubuntu.Busy = null;
        world.Debian.Folders["/work"] = ["old"];
        Refused(Codes.FolderFiles, await world.Engine.Connect(Main, world.Debian.Info.Id, "/work", isMoved: true));
        Same((State.Connected, "/data", true), await View(world, Main) is var view ? (view.State, view.Linux?.Folder, view.Returns == true) : default);
        Same(0, world.Engine.Unfinished.Length);
    }

    public async Task Going_to_another_Linux_survives_every_stop_and_can_be_taken_back()
    {
        foreach (bool back in new[] { false, true })
            await AtEachPoint(() => new(auto: true), world => world.Engine.Connect(Main, world.Debian.Info.Id, "/work", isMoved: true), async world =>
            {
                if (world.Engine.Unfinished is [{ } work])
                {
                    Ok(back ? await world.Engine.Undo(work.Id) : await world.Engine.Continue(work.Id));
                    if (back && work.From is not null) Same((State.Connected, "/data", true), await View(world, Main) is var old ? (old.State, old.Linux?.Folder, old.Returns == true) : default);
                    if (back) return;
                }
                if (back) return;
                Ok(await world.Engine.Connect(Main, world.Debian.Info.Id, "/work", isMoved: true));
                Same((State.Connected, "/work"), await View(world, Main) is var view ? (view.State, view.Linux?.Folder) : default);
                world.Clean();
            });
    }

    // A Linux that is gone

    public async Task A_disk_whose_Linux_is_gone_waits_for_the_person()
    {
        using var world = new World();
        Ok(await world.Engine.Choose(Other, world.Debian.Info.Id, "/pictures", true));
        world.Pc.Systems.Remove(world.Debian);
        var view = await View(world, Other);
        Same((State.LinuxGone, Codes.NoLinux, "Debian", "/pictures"), (view.State, view.Code, view.LinuxName, view.Home.Folder));
        Refused(Codes.NoLinux, await world.Engine.Connect(Other, world.Debian.Info.Id, "/pictures"));
        Ok(await world.Engine.Choose(Other, world.Ubuntu.Info.Id, "/pictures", true));
        Same((State.Off, "Ubuntu"), await View(world, Other) is var now ? (now.State, now.LinuxName) : default);
    }

    public async Task A_disk_that_was_connected_in_a_Linux_that_is_gone_can_go_to_another_one()
    {
        using var world = new World(auto: true);
        world.Pc.StopWsl();
        world.Pc.Systems.Remove(world.Ubuntu);
        Same(State.LinuxGone, (await View(world, Main)).State);
        Ok(await world.Engine.Connect(Main, world.Debian.Info.Id, "/data", isMoved: true));
        Same((State.Connected, "/data"), await View(world, Main) is var view ? (view.State, view.Linux?.Folder) : default);
    }

    public async Task Without_an_answer_of_WSL_no_Linux_is_called_gone()
    {
        using var world = new World();
        world.Pc.Systems.Clear();
        Same(State.Off, (await View(world, Other)).State);
    }

    // After a restart

    private static void Boot(World world)
    {
        world.Pc.StopWsl();
        world.Pc.Open(world.Ubuntu);
        world.Pc.Open(world.Debian);
    }

    public async Task A_disk_is_connected_at_the_opening_only_when_somebody_wants_it()
    {
        using var world = new World(auto: false);
        Ok(await world.Engine.Connect(Other, world.Debian.Info.Id, "/other", false, isMoved: true));
        Ok(await world.Engine.Disconnect(Other));
        Ok(await world.Engine.Disconnect(Main));
        Same(0, (await world.Engine.ConnectThese(disk => disk.Opens)).Disks.Length);
        world.Engine.SetOpens(Other, true);
        var back = await world.Engine.ConnectThese(disk => disk.Opens);
        Same((1, true, State.Connected, State.Off), (back.Disks.Length, back.Disks[0].Result.Ok, (await View(world, Other)).State, (await View(world, Main)).State));
        // It is there already, and nothing happens to it.
        Same(true, (await world.Engine.ConnectThese(disk => disk.Opens)).Disks.Single().Result.Ok);
        // The two wishes are apart: this one brings nothing back after a restart.
        Same(false, (await View(world, Other)).Returns == true);
        Ok(await world.Engine.Disconnect(Other));
        // What somebody wants for a disk goes along when its file moves.
        world.Engine.SetGroup(Other, "Work");
        Ok(await world.Engine.Move(Other, On('C', @"Store\other.vhdx")));
        var moved = world.Engine.Disks.Single(disk => disk.Path.EndsWith(@"Store\other.vhdx", StringComparison.OrdinalIgnoreCase));
        Same((true, "Work"), (moved.Opens, moved.Group));
    }

    public async Task A_shortcut_names_disks_and_groups_and_never_guesses()
    {
        using var world = new World(auto: false);
        Ok(await world.Engine.Connect(Other, world.Debian.Info.Id, "/other", false, isMoved: true));
        world.Engine.SetGroup(Main, "Shop");
        world.Engine.SetGroup(Other, "shop ");
        var list = world.Engine.Disks;
        string Said(params string[] words) => StartOrder.Read(words)!.Pick(list) is var (disks, unknown) ? string.Join(",", disks.Select(disk => Path.GetFileNameWithoutExtension(disk.Path.Split('\\')[^1]))) + "|" + string.Join(",", unknown) : "";
        Same(null, StartOrder.Read(["--quiet"]));
        Same(2, Said("--connect", "SHOP").Split('|')[0].Split(',').Length);
        Same("other|nothing", Said("--connect", "OTHER", "nothing", "--no-window"));
        Same("other|", Said("--connect", Other, Other));
        Same("|", Said("--connect"));
        // What a shortcut says finds the same disks again.
        Same("--connect \"Shop\"", StartOrder.Behind(list, list, "Shop"));
        Same("--connect \"other\"", StartOrder.Behind([.. list.Where(disk => disk.Path == Other)], list));
        // A name that two things have would find neither, so the whole path stands there.
        SavedDisk[] twins = [.. list.Select(disk => disk with { Group = "other", Title = "one" })];
        Same($"--connect \"{Other}\"", StartOrder.Behind([.. twins.Where(disk => disk.Path == Other)], twins));
        // A disk and a group with one name: neither.
        list = [.. list.Select(disk => disk with { Group = "other" })];
        Same("|other", Said("--connect", "other"));
        // Two disks with one name: neither, because the wrong one could be connected.
        list = [.. list.Select(disk => disk with { Title = "same", Group = null })];
        Same("|same", Said("--connect", "same"));
        Same((true, false), (StartOrder.Read(["--connect", "a", "--no-window"])!.IsSilent, StartOrder.Read(["--connect"])!.IsSilent));
        await Task.CompletedTask;
    }

    public async Task While_paused_nothing_comes_back_and_no_wish_is_lost()
    {
        using var world = new World(auto: true);
        Ok(await world.Engine.Connect(Other, world.Debian.Info.Id, "/other", false, isMoved: true));
        Ok(await world.Engine.PauseAll());
        True(world.Engine.Paused.Since is not null, "Nothing is paused.");
        Same((State.Connected, true), await View(world, Main) is var now ? (now.State, now.Returns == true) : default);
        Same(false, (await View(world, Other)).Returns);
        // A switch and a new connection keep their wish here meanwhile.
        Ok(await world.Engine.SetAuto(Other, true));
        Ok(await world.Engine.Disconnect(Main, true));
        Ok(await world.Engine.Connect(Main, world.Ubuntu.Info.Id, "/data"));
        Same((true, true), ((await View(world, Main)).Returns == true, (await View(world, Other)).Returns == true));
        Same(0, world.Ubuntu.Auto.Count + world.Debian.Auto.Count);
        Boot(world);
        Same((State.Off, State.Off), ((await View(world, Main)).State, (await View(world, Other)).State));
        var back = await world.Engine.BringBack();
        Same("work True, other True", string.Join(", ", back.Disks.Select(item => $"{Path.GetFileNameWithoutExtension(item.Disk.Path.Split('\\')[^1])} {item.Result.Ok}")));
        Ok(await world.Engine.GoOn());
        Same(null, world.Engine.Paused.Since);
        Boot(world);
        Same((State.Connected, State.Connected), ((await View(world, Main)).State, (await View(world, Other)).State));
        world.Clean();
    }

    public async Task A_Linux_that_does_not_answer_is_named_by_the_pause()
    {
        using var world = new World(auto: true);
        Ok(await world.Engine.Connect(Other, world.Debian.Info.Id, "/other", true, isMoved: true));
        world.Debian.Dead = true;
        Ok(await world.Engine.PauseAll());
        Same("Debian", string.Join(' ', world.Engine.Paused.Silent!));
        world.Debian.Dead = false;
        Ok(await world.Engine.PauseAll());
        Same(0, world.Engine.Paused.Silent!.Length + world.Debian.Auto.Count);
        // Going on needs every Linux with a wish. Until then the pause stays, with every wish.
        world.Ubuntu.Dead = true;
        Refused(Codes.Start, await world.Engine.GoOn());
        world.Ubuntu.Dead = false;
        Same((true, true), (world.Engine.Paused.Since is not null, (await View(world, Main)).Returns == true));
        Ok(await world.Engine.GoOn());
        Same(2, world.Ubuntu.Auto.Count + world.Debian.Auto.Count);
    }

    public async Task Pausing_and_going_on_survive_every_stop()
    {
        await AtEachPoint(() => new(auto: true), async world =>
        {
            var first = await world.Engine.PauseAll();
            return first.Ok ? await world.Engine.GoOn() : first;
        }, async world =>
        {
            world.Pc.Open(world.Ubuntu);  // While it sleeps, nobody can say what it brings back.
            Same(true, (await View(world, Main)).Returns);
            Ok(await world.Engine.PauseAll());
            Same((true, 0), ((await View(world, Main)).Returns == true, world.Ubuntu.Auto.Count));
            if ((await View(world, Main)).State != State.Connected) Ok(await world.Engine.Connect(Main, world.Ubuntu.Info.Id, "/data"));
            Ok(await world.Engine.GoOn());
            Same((true, 1), ((await View(world, Main)).Returns == true, world.Ubuntu.Auto.Count));
            world.Clean();
        });
    }

    public async Task Connecting_them_now_answers_for_every_disk()
    {
        using var world = new World(auto: true);
        Ok(await world.Engine.Choose(Other, world.Debian.Info.Id, "/other", true));
        world.Pc.StopWsl();
        world.Pc.Free.Remove('C');
        var back = await world.Engine.BringBack();
        Same("drive-missing drive-missing", string.Join(' ', back.Disks.Select(item => item.Result.Code)));
        world.Pc.Free['C'] = 1L << 39;
        world.Pc.Files[Other].Broken = true;
        back = await world.Engine.BringBack();
        Same(" damaged", string.Join(' ', back.Disks.Select(item => item.Result.Code)));
        world.Pc.Files[Other].Broken = false;
        // Whoever said No is left alone.
        Ok(await world.Engine.SetAuto(Other, false));
        Same(0, (await world.Engine.BringBack()).Disks.Length);
    }

    public async Task Another_disk_follows_a_restart_of_WSL_by_the_app_only_for_now()
    {
        using var world = Foreign();
        True((await world.Engine.Restart()).Ok, "Not every disk is back.");
        var view = await View(world, Other);
        Same((State.Connected, true, "/scans", "/other"), (view.State, view.IsOnce, view.Linux?.Folder, view.Home.Folder));
    }

    // Who has it

    public async Task The_look_for_a_reason_finds_who_has_the_disk_and_changes_nothing()
    {
        using var world = new World();
        world.Ubuntu.Busy = "nano";
        int before = world.Pc.Did.Count;
        var why = await world.Engine.Why(Main);
        Same(("nano", "Ubuntu", "/data", "sdd", true), (why.Programs[0].Name, why.Elsewhere[0].Linux, why.Elsewhere[0].Folder, why.Device, why.InUse == true));
        world.Ubuntu.Mounts.Clear();
        world.Debian.Running = world.Debian.Dead = true;
        why = await world.Engine.Why(Main);
        Same((0, 0, "sdd", "Debian"), (why.Programs.Length, why.Elsewhere.Length, why.Device, why.Silent.Single()));
        Same(DateTimeOffset.FromUnixTimeSeconds(world.Pc.Began!.Value), why.Since);
        world.Pc.StopWsl();
        why = await world.Engine.Why(Main);
        Same((null, false, true), (why.Device, world.Ubuntu.Running, why.IsFree));
        Same(before, world.Pc.Did.Count);
    }

    public async Task Only_a_disk_that_the_account_may_change_is_called_connected()
    {
        using var world = new World();
        foreach (var (access, state) in new[] { ("write", State.Connected), ("read", State.ReadOnly), ("none", State.Closed), ("unknown", State.Unsure) })
        {
            world.Ubuntu.Access[world.Pc.Files[Main].Image] = access;
            Same(state, (await View(world, Main)).State);
        }
    }

    public async Task Access_to_closed_files_is_given_and_taken_back()
    {
        using var world = new World();
        var image = world.Pc.Files[Main].Image;
        world.Ubuntu.Access[image] = "none";
        Same(State.Closed, (await View(world, Main)).State);
        Ok(await world.Engine.Share(Main, true));
        Same((State.Connected, true), (await View(world, Main)) is var open ? (open.State, open.Linux!.Given) : default);
        Ok(await world.Engine.Share(Main, true));  // Once more changes nothing of the way back.
        Ok(await world.Engine.Share(Main, false));
        Same((State.Closed, false), (await View(world, Main)) is var closed ? (closed.State, closed.Linux!.Given) : default);
        using var stop = new CancellationTokenSource();
        Same(End.Stopped, (await world.Engine.Share(Main, true, step => { if (step.Step == "give") stop.Cancel(); }, stop.Token)).End);
        Same(State.Closed, (await View(world, Main)).State);
        Ok(await world.Engine.Disconnect(Main));
        Same((End.Refused, "missing"), (await world.Engine.Share(Main, true)) is var away ? (away.End, away.Code) : default);
        world.Clean();
    }

    public void Only_a_newer_version_is_told_and_a_finished_one_hears_of_no_try_out()
    {
        const string said = """[{"tag_name":"v1.1.0-rc.10","prerelease":true},{"tag_name":"v1.1.0-rc.9","prerelease":true},{"tag_name":"v1.0.1"},{"tag_name":"v2.0.0","draft":true},{"tag_name":"v1.0.0"},{"tag_name":"test"},{}]""";
        Same("1.0.1", App.Versions.Newest(said, "1.0.0"));
        Same("1.1.0-rc.10", App.Versions.Newest(said, "1.0.0-rc.2"));
        Same("1.1.0-rc.10", App.Versions.Newest(said, "1.1.0-rc.2+abc"));
        Same(null, App.Versions.Newest(said, "1.0.1"));
        Same(null, App.Versions.Newest("[]", "1.0.0"));
        // A finished version comes after its own try-outs.
        True(App.Versions.Compare("1.0.0", "1.0.0-rc.9") > 0 && App.Versions.Compare("1.0.0-rc.2.build.1", "1.0.0-rc.2") > 0, "The order of versions is wrong.");
        try { App.Versions.Newest("""{"message":"limit"}""", "1.0.0"); }
        catch (System.Text.Json.JsonException) { return; }
        True(false, "An answer without a list was taken for no news.");
    }

    // The settings of WSL

    public void The_limits_of_WSL_change_only_what_the_person_changed()
    {
        string folder = Directory.CreateTempSubdirectory("limits-").FullName, file = Path.Combine(folder, "settings");
        try
        {
            var settings = new WslSettings(file);
            Same(new Limits(), settings.Limits);
            // The first value makes the file, and taking it back leaves none.
            settings.SetLimits(new(), new("8GB"));
            Same("[wsl2]\r\nmemory=8GB\r\n", File.ReadAllText(file));
            settings.SetLimits(new("8GB"), new());
            True(!File.Exists(file), "An empty file is left.");
            foreach (string kept in Directory.GetFiles(folder, "*.backup-*")) File.Delete(kept);

            const string own = "# mine\n[wsl2]\nMemory = 6500MB # for the tests\nswapFile=x\nprocessors=4\n[experimental]\nsparseVhd=true\n";
            File.WriteAllText(file, own);
            var seen = settings.Limits!;
            Same(new Limits("6500MB", "4"), seen);
            settings.SetLimits(seen, seen with { Processors = null, Swap = "0", Network = "mirrored" });
            Same("# mine\n[wsl2]\nnetworkingMode=mirrored\nswap=0\nMemory = 6500MB # for the tests\nswapFile=x\n[experimental]\nsparseVhd=true\n", File.ReadAllText(file));
            Same(own, File.ReadAllText(Directory.GetFiles(folder, "*.backup-*").Single()));

            // Another program changes the file while the person still looks at the old values.
            seen = settings.Limits!;
            File.WriteAllText(file, File.ReadAllText(file).Replace("swap=0", "swap=2GB"));
            settings.SetLimits(seen, seen with { Memory = "10GB" });
            Same(new Limits("10GB", null, "2GB", "mirrored"), settings.Limits);
            string before = File.ReadAllText(file);
            try { settings.SetLimits(seen, seen with { Swap = "4GB" }); True(false, "It wrote over the value of another program."); }
            catch (Refusal refusal) { Same(Codes.SettingsChanged, refusal.Code); }
            Same(before, File.ReadAllText(file));

            File.WriteAllBytes(file, [0xff, 0xfe, 0x5b, 0]);
            Same(null, settings.Limits);
        }
        finally { Directory.Delete(folder, true); }
        Same((8, 2, 0, (int?)null, (int?)null), (Limits.Whole("8GB"), Limits.Whole("2048MB"), Limits.Whole("0"), Limits.Whole("6500MB"), Limits.Whole("many")));
    }

    // The setting that keeps WSL running

    public void The_setting_of_WSL_changes_only_its_two_lines()
    {
        string folder = Directory.CreateTempSubdirectory("settings-").FullName, file = Path.Combine(folder, "settings");
        try
        {
            var settings = new WslSettings(file);
            Same(false, settings.KeepsRunning);
            settings.KeepRunning(true);
            Same(true, settings.KeepsRunning);
            settings.KeepRunning(false);
            True(!File.Exists(file), "An empty file is left.");
            foreach (string kept in Directory.GetFiles(folder, "*.backup-*")) File.Delete(kept);
            const string own = "# mine\n[wsl2]\nmemory=8GB\n[other]\nx=1\n";
            File.WriteAllText(file, own);
            settings.KeepRunning(true);
            True(File.ReadAllText(file).Contains("memory=8GB") && settings.KeepsRunning == true, "Something else changed.");
            Same(own, File.ReadAllText(Directory.GetFiles(folder, "*.backup-*").Single()));
            settings.KeepRunning(false);
            Same(own, File.ReadAllText(file));
            // Other times, written by hand, are neither on nor off.
            File.WriteAllText(file, "[wsl2]\nvmIdleTimeout=60000\n");
            Same(null, settings.KeepsRunning);
            // A file that is no text stays as it is.
            File.WriteAllBytes(file, [0xff, 0xfe, 0, 1]);
            Same(null, settings.KeepsRunning);
            try { settings.KeepRunning(true); throw new InvalidOperationException("It was written over."); }
            catch (Refusal refusal) { Same(Codes.Settings, refusal.Code); }
            Same(4L, new FileInfo(file).Length);
        }
        finally { Directory.Delete(folder, true); }
    }

    // Before it is in the list

    public async Task A_new_disk_without_a_connection_asks_for_its_place_later()
    {
        using var world = new World();
        // A folder that is taken does not matter, because nobody chose it.
        Ok(await world.Engine.Create(new(New, 10L << 30, world.Ubuntu.Info.Id, "/data", Auto: true, Connect: false, IsChosen: false)));
        Same((State.Off, false, null), await View(world, New) is var view ? (view.State, view.Home.IsMade, view.Returns) : default);
        Same((false, 0), (world.Pc.Attached.Contains(New), world.Engine.Unfinished.Length));
        Ok(await world.Engine.Connect(New, world.Debian.Info.Id, "/fresh", isMoved: true));
        Same((State.Connected, "/fresh"), await View(world, New) is var now ? (now.State, now.Home.Folder) : default);
        world.Clean();
    }

    public async Task Files_say_what_they_are_and_which_copy_is_the_later_one()
    {
        using var world = new World();
        string copy = On('D', @"Copies\other.vhdx"), windows = On('D', @"Copies\windows.vhdx");
        world.Pc.Files[copy] = world.Pc.Files[Other].Copy(world.Pc.NewId());
        world.Pc.Files[copy].Modified = world.Pc.Files[Other].Modified.AddDays(2);
        world.Add(windows, [4]).Type = "partitioned";
        int before = world.Pc.Did.Count;
        var facts = await world.Engine.Inspect([Other, copy, windows, On('D', "none.vhdx"), Shared("server", "one.vhdx")]);
        Same("True False False False False", string.Join(' ', facts.Select(file => file.IsListed)));
        Same("False True False False False", string.Join(' ', facts.Select(file => file.IsDisk)));
        Same(("/other", Codes.FileMissing, Codes.NotLocal), (facts[1].Folder, facts[3].File.Fault, facts[4].File.Fault));
        Same((Kinship.SecondIsLater, Kinship.FirstIsLater, Kinship.Same), (Engine.Compare(facts[0], facts[1]), Engine.Compare(facts[1], facts[0]), Engine.Compare(facts[0], facts[0])));
        Same((Kinship.Different, Kinship.Unknown), (Engine.Compare(facts[0], (await world.Engine.Inspect([Main]))[0] with { Note = null }), Engine.Compare(facts[0], facts[3])));
        Same(before, world.Pc.Did.Count);
    }
}
