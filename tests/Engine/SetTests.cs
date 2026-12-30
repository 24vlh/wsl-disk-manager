using System.Text.Json;
using static WslDisks.Tests.Places;
using static WslDisks.Tests.World;

namespace WslDisks.Tests;

/// <summary>Several disks at once, what follows a backup, and moves that the person looks at first.</summary>
internal sealed class SetTests
{
    private static readonly string Backups = On('D', @"Backups"), Set = On('D', @"Backups\before"), List = On('D', @"Backups\My disks.json");
    private static readonly string[] Both = [Main, Other];

    // Sets

    public async Task A_set_holds_every_disk_as_it_was_at_one_moment()
    {
        foreach (bool isPortable in new[] { false, true })
        {
            using var world = new World(true);
            var ends = new List<string>();
            var made = await world.Engine.BackUpSet(Both, Set, "Before the rebuild", isPortable, progress: (path, step) => { if (step.Step is "copy" or "detach") ends.Add($"{step.Step} {Rules.File(path)}"); });
            True(made.Ok, string.Join(", ", made.Disks.Select(item => item.Result.Code)));
            // Every disk has left Linux before the first copy begins.
            True(ends.LastIndexOf("detach work.vhdx") < ends.FindIndex(line => line.StartsWith("copy")), string.Join(", ", ends));
            var view = world.Engine.Sets().Single();
            Same(("Before the rebuild", 2, true), (view.Set.Name, view.Parts.Count, view.IsComplete));
            True(view.Parts.All(part => !part.IsLater && part.Backup!.Record.Set!.Moment == made.Set.Moment), "They are not of one moment.");
            Same("/data", world.Ubuntu.Mounts.Values.Single());
            Same(true, world.Pc.Files.Keys.Where(path => path.StartsWith(Set)).All(path => path.EndsWith(isPortable ? ".zip" : ".vhdx")));
            world.Clean();
            world.Healthy();

            // The list is lost, and the files say that they belong together.
            foreach (var row in world.Data.Backups) world.Data.Remove(row);
            Same(2, world.Engine.FindBackups(Set).Length);
            Same((2, "Before the rebuild"), (world.Engine.Sets().Single().Parts.Count(part => part.Backup is not null), world.Engine.Sets().Single().Set.Name));
        }
    }

    public async Task Two_files_with_one_name_make_two_backups()
    {
        using var world = new World();
        world.Pc.Files[Moved] = world.Add(On('C', @"x.vhdx"), [4]);
        world.Pc.Files.Remove(On('C', @"x.vhdx"));
        world.Data.Save(world.Saved(Moved));
        var made = await world.Engine.BackUpSet([Main, Moved], Set, "Two");
        True(made.Ok, string.Join(", ", made.Disks.Select(item => item.Result.Code)));
        Same(2, world.Engine.Sets().Single().Parts.Select(part => part.Backup!.Record.Output).Distinct().Count());
    }

    public async Task A_disk_that_cannot_leave_ends_the_set_before_it_begins()
    {
        using var world = new World(true);
        Ok(await world.Engine.Connect(Other, world.Ubuntu.Info.Id, "/other"));
        world.Pc.Did.Clear();
        world.Pc.OpenInWindows.Add(Other);
        world.Pc.Attached.Remove(Other);
        world.Ubuntu.Mounts.Remove(world.Pc.Files[Other].Image);
        var made = await world.Engine.BackUpSet(Both, Set, "Before");
        Same((false, 2), (made.Ok, made.Disks.Count));
        Same("Stopped, Refused", string.Join(", ", made.Disks.Select(item => item.Result.End)).Replace("Refused, Refused", "Stopped, Refused"));
        True(!world.Pc.Did.Any(line => line.StartsWith("copy")), "It copied one of them.");
        Same("/data", world.Ubuntu.Mounts[world.Pc.Files[Main].Image]);
        Same("", string.Join(' ', world.Engine.Unfinished.Where(work => work.Path == Main).Select(work => work.Step)));
    }

    public async Task One_bad_copy_leaves_the_others_and_can_be_tried_again()
    {
        using var world = new World(true);
        world.Pc.BadCopy = true;
        var made = await world.Engine.BackUpSet(Both, Set, "Before");
        Same((false, Codes.Different, true), (made.Ok, made.Disks[0].Result.Code, made.Disks[1].Result.Ok));
        Same("/data", world.Ubuntu.Mounts.Values.Single());
        world.Clean();
        var view = world.Engine.Sets().Single();
        Same((false, Main, true), (view.IsComplete, world.Data.Disks.Single(disk => disk.Image == view.Parts.Single(part => part.Backup is null).Disk.Image).Path, view.Parts.Any(part => part.Backup is not null)));
        Ok(await world.Engine.BackUpMissing(view.Set.Id, Main));
        view = world.Engine.Sets().Single();
        Same((true, 1), (view.IsComplete, view.Parts.Count(part => part.IsLater)));  // It is there, and nobody claims that it is of the same moment.
        Refused(Codes.NotAsked, await world.Engine.BackUpMissing(Guid.NewGuid(), Main));
        world.Clean();
    }

    public async Task A_set_can_end_after_the_disk_that_is_being_copied_or_at_once()
    {
        foreach (bool atOnce in new[] { false, true })
        {
            using var world = new World(true);
            using var stop = new CancellationTokenSource();
            bool isEnough = false;
            var made = await world.Engine.BackUpSet(Both, Set, "Before", progress: (path, step) =>
            {
                if (path != Main || step is not { Step: "copy", Done: > 0 }) return;
                isEnough = true;
                if (atOnce) stop.Cancel();
            }, isLeft: _ => isEnough, cancel: stop.Token);
            Same((atOnce ? End.Stopped : End.Done, End.Stopped), (made.Disks[0].Result.End, made.Disks[1].Result.End));
            Same(atOnce ? 0 : 1, world.Engine.Backups().Length);
            Same("/data", world.Ubuntu.Mounts.Values.Single());
            world.Clean();
            world.Healthy();
        }
    }

    public async Task A_set_refuses_before_a_disk_leaves()
    {
        using var world = new World(true);
        world.Pc.Free['D'] = 1L << 30;
        var made = await world.Engine.BackUpSet(Both, Set, "Before");
        Same(("no-room no-room", "/data"), (string.Join(' ', made.Disks.Select(item => item.Result.Code)), world.Ubuntu.Mounts.Values.Single()));
        world.Pc.Free['D'] = 900L << 30;
        Same(Codes.Title, (await world.Engine.BackUpSet(Both, Set, " ")).Disks[0].Result.Code);
        Same(false, world.Pc.Did.Any(line => line.StartsWith("unmount")));
    }

    // What follows a backup

    public async Task A_backup_goes_before_every_repair()
    {
        foreach (bool isPortable in new[] { false, true })
        {
            using var world = new World(true);
            world.Pc.Files[Main].Errors = true;
            Refused(Codes.NeedsBackup, await world.Engine.Repair(Main));
            var result = await world.Engine.Repair(Main, Backups, isPortable);
            Ok(result);
            Same(("repaired", true), (result.Health!.Outcome, world.Pc.Files[result.Backup!.Output].Errors));  // The backup is the disk as it was.
            Same("/data", world.Ubuntu.Mounts.Values.Single());
            world.Clean();
            world.Healthy();
        }
    }

    public async Task A_bad_backup_ends_the_repair_before_it_begins()
    {
        foreach (bool isPortable in new[] { false, true })
        {
            using var world = new World(true);
            world.Pc.Files[Main].Errors = true;
            world.Pc.BadCopy = true;
            Refused(Codes.Different, await world.Engine.Repair(Main, Backups, isPortable));
            Same(true, world.Pc.Files[Main].Errors);
            foreach (var work in world.Engine.Unfinished) Ok(await world.Engine.Undo(work.Id));
            world.Pc.Free['D'] = 1;
            Refused(Codes.NoRoom, await world.Engine.Repair(Main, Backups, isPortable));
            world.Clean();
        }
    }

    public async Task Back_up_and_remove_takes_a_disk_out_only_with_a_good_backup()
    {
        using var world = new World(true);
        world.Pc.BadCopy = true;
        Refused(Codes.Different, await world.Engine.Backup(Main, Backups, next: Next.Forget));
        True(world.Data.Disk(Main) is not null, "The disk left the list without a backup.");
        foreach (var work in world.Engine.Unfinished) Ok(await world.Engine.Undo(work.Id));
        Same("/data", world.Ubuntu.Mounts.Values.Single());

        var result = await world.Engine.Backup(Main, Backups, next: Next.Forget);
        Ok(result);
        True(result.Backup is not null && world.Data.Disk(Main) is null, "The disk is still in the list.");
        Same((true, 0, 0), (world.Pc.Files.ContainsKey(Main), world.Ubuntu.Mounts.Count, world.Ubuntu.Auto.Count));  // Its file stays, and nothing brings it back.
        world.Clean();
    }

    // Before and after a new WSL

    public async Task All_disks_leave_before_a_rebuild_and_come_back_from_the_list()
    {
        using var world = new World(true);
        var ready = await world.Engine.PrepareRebuild(Both, List);
        True(ready.Ok, string.Join(", ", ready.Disks.Select(item => item.Result.Code)));
        Same((0, 0, 0), (world.Pc.Attached.Count, world.Ubuntu.Auto.Count, world.Ubuntu.Rules.Count));
        Same((2, "/data", "Ubuntu", true, false), world.Engine.Waiting is { } waiting ? (waiting.Disks.Length, waiting.Disks[0].Folder, waiting.Disks[0].Linux, waiting.Disks[0].Returns, waiting.Disks[1].Returns) : default);
        True(!world.Pc.Plain[List].Contains(Directory.GetCurrentDirectory()), "The list names more than it needs.");

        // A new Windows: the list of the app is empty, and WSL has other distributions.
        foreach (var disk in world.Data.Disks) world.Engine.Forget(disk.Path);
        world.Engine.EndWaiting();
        Same(null, world.Engine.Waiting);
        var again = world.Engine.OpenList(List);
        Same(("Work", "/data", true), (world.Data.Disk(Main)!.Title, world.Data.Disk(Main)!.Mount, again.Disks.All(row => row.IsThere)));
        Same(2, world.Engine.Waiting!.Disks.Length);
        Ok(await world.Engine.Connect(Main, world.Debian.Info.Id, "/data"));
        Same((1, 1), (world.Engine.Waiting!.Disks.Length, world.Debian.Auto.Count));  // It comes back by itself, as before.
        world.Clean();
        world.Healthy();
    }

    public async Task A_disk_in_use_stops_the_preparation_and_the_next_try_goes_on()
    {
        using var world = new World(true);
        Ok(await world.Engine.Connect(Other, world.Ubuntu.Info.Id, "/other"));
        world.Ubuntu.Busy = "code";
        var ready = await world.Engine.PrepareRebuild([Other, Main], List);
        Same((false, 1, Codes.Busy), (ready.Ok, ready.Disks.Count, ready.Disks[0].Result.Code));
        world.Ubuntu.Busy = null;
        foreach (var work in world.Engine.Unfinished) Ok(await world.Engine.Continue(work.Id));
        True((await world.Engine.PrepareRebuild([Other, Main], List)).Ok, "The second try failed.");
        Same(0, world.Pc.Attached.Count);
        Same(true, world.Engine.Waiting!.Disks.Single(row => row.Path == Main).Returns);
    }

    public async Task A_list_never_replaces_another_file_and_a_wrong_one_is_refused()
    {
        using var world = new World(true);
        world.Pc.Plain[List] = "{ \"notes\": 1 }";
        Same(Codes.Exists, (await world.Engine.PrepareRebuild(Both, List)).Disks[0].Result.Code);
        Same("/data", world.Ubuntu.Mounts.Values.Single());
        foreach (string text in new[] { "", "{", "{ \"notes\": 1 }", "{\"version\":2,\"disks\":[]}", "{\"version\":1,\"disks\":[{\"path\":" + JsonSerializer.Serialize(Shared("server", "a.vhdx")) + ",\"image\":\"" + Guid.NewGuid() + "\",\"title\":\"a\"}]}" })
        {
            world.Pc.Plain[List] = text;
            try { world.Engine.OpenList(List); True(false, "It took " + text); } catch (Refusal refusal) { Same(Codes.NoList, refusal.Code); }
        }
        Same(2, world.Data.Disks.Length);
    }

    // Moves that the person looks at first

    private static async Task<(World World, Guid Work)> Looked(bool isNew = false)
    {
        var world = new World(true);
        world.Pc.Files[Other].Entries.Clear();
        var result = await world.Engine.MoveAll(Main, Other, "", "Work, old", look: true, isNew: isNew);
        Ok(result);
        Same("/data", world.Ubuntu.Mounts.Values.Single());
        Same(Main, world.Ubuntu.Auto.Values.Single());
        return (world, world.Engine.Unfinished.Single().Id);
    }

    public async Task The_new_disk_takes_over_only_when_the_person_says_so()
    {
        var (world, id) = await Looked();
        using var _ = world;
        Same("one three two", string.Join(' ', world.Pc.Files[Other].Entries.Order()));
        Same(0L, (await world.Engine.Since(id)).Changes!.Files);
        world.Pc.Files[Main].Use("two", "changed", Tree.Now + 100);
        world.Pc.Files[Main].Use("four", "new", Tree.Now + 100);
        Same("four two", string.Join(' ', (await world.Engine.Since(id)).Changes!.Names));
        var result = await world.Engine.Switch(id);
        Ok(result);
        Same(("changed", true), (world.Pc.Files[Other].Text("two"), world.Pc.Files[Other].Entries.Contains("four")));  // What came later is there too.
        Same((Other, "/data"), (world.Ubuntu.Auto.Values.Single(), world.Ubuntu.Mounts[world.Pc.Files[Other].Image]));
        Same("Work, old", world.Data.Disk(Main)!.Title);
        Ok(await world.Engine.Old(id, true));
        world.Clean();
    }

    public async Task A_copy_that_was_used_does_not_take_over()
    {
        var (world, id) = await Looked();
        using var _ = world;
        world.Pc.Files[Other].Use("mine", "written on the new one", Tree.Now + 100);
        for (int time = 0; time < 2; time++)  // Asking again does not wear the refusal out.
        {
            var refused = await world.Engine.Switch(id);
            Refused(Codes.Used, refused);
            Same("mine", refused.Facts!["names"]);
            Same(("/data", "look"), (world.Ubuntu.Mounts.Values.Single(), world.Engine.Unfinished.Single().Step));  // The old one is back, and the question stands.
            Same("written on the new one", world.Pc.Files[Other].Text("mine"));
        }
        Ok(await world.Engine.EndLook(id, false));
        world.Clean();
    }

    public async Task The_answer_no_keeps_both_disks_or_deletes_only_the_new_one()
    {
        foreach (bool isNew in new[] { true, false })
        {
            var (world, id) = await Looked(isNew);
            using var _ = world;
            if (!isNew) Same(End.Refused, (await world.Engine.EndLook(id, true)).End);  // This disk was there before.
            Ok(await world.Engine.EndLook(id, isNew));
            Same(!isNew, world.Pc.Files.ContainsKey(Other));
            Same((!isNew, "/data"), (world.Data.Disk(Other) is not null, world.Ubuntu.Mounts.Values.Single()));
            world.Clean();
        }
    }

    /// <summary>The copy is stopped, and the person takes it back. A disk that was made only for it goes too, and one that was there before stays.</summary>
    public async Task A_look_that_is_stopped_takes_only_its_own_disk_away()
    {
        foreach (bool isNew in new[] { true, false })
        {
            using var world = new World(true);
            using var stop = new CancellationTokenSource();
            world.Pc.Files[Other].Entries.Clear();
            var result = await world.Engine.MoveAll(Main, Other, look: true, isNew: isNew, progress: step => { if (step.Step == "files") stop.Cancel(); }, cancel: stop.Token);
            Same(End.Stopped, result.End);
            Ok(await world.Engine.Undo(result.Unfinished!.Value));
            Same((!isNew, !isNew), (world.Pc.Files.ContainsKey(Other), world.Data.Disk(Other) is not null));
            Same((Main, "/data"), (world.Ubuntu.Auto.Values.Single(), world.Ubuntu.Mounts.Values.Single()));
            world.Clean();
        }
    }

    public async Task The_old_disk_gets_its_place_back_and_the_newer_one_steps_aside()
    {
        var acts = new (string Name, string Now, Func<World, Task<Result>> Act)[]
        {
            ("move", Moved, world => world.Engine.Move(Main, Moved)), ("everything", Other, world => { world.Pc.Files[Other].Entries.Clear(); return world.Engine.MoveAll(Main, Other, "", "Work, old"); }),
            ("enlarge", Main, world => world.Engine.Enlarge(Main, 96L << 30, true)), ("compact", Main, world => world.Engine.Compact(Main, true)),
            ("replace", Main, world => world.Engine.PutBack(world.Engine.Backup(Main, Backups).GetAwaiter().GetResult().Backup!.Output, Main))
        };
        foreach (var (name, now, act) in acts)
        {
            using var world = new World(true);
            string id = world.Pc.Files[Main].Id;
            Ok(await act(world));
            var work = world.Engine.Unfinished.Single();
            True(Engine.CanGoBack(work), name + " has no way back.");
            world.Pc.Files[now].Use("later", "later", Tree.Now + 100);
            Same("later", string.Join(' ', (await world.Engine.Since(work.Id)).Changes!.Names));
            if (name == "everything")
            {
                // The same without Linux, when the disk is not connected.
                Ok(await world.Engine.Disconnect(now));
                Same("later", string.Join(' ', (await world.Engine.Since(work.Id)).Changes!.Names));
                Ok(await world.Engine.Connect(now, world.Ubuntu.Info.Id, "/data", true));
            }
            var back = await world.Engine.GoBack(work.Id);
            True(back.Ok, $"{name}: {back.Code} {string.Join(' ', world.Pc.Files.Keys)} {back.Facts?.GetValueOrDefault("path")}");
            Same((id, "/data", Main), (world.Pc.Files[Main].Id, world.Ubuntu.Mounts[world.Pc.Files[Main].Image], world.Ubuntu.Auto.Values.Single()));
            True(world.Pc.Files.Values.Any(disk => disk.Entries.Contains("later")), name + ": What was written later is gone.");
            var asked = world.Engine.Unfinished.Single();
            Same((true, "old"), (asked.IsBack, asked.Step));
            Ok(await world.Engine.GoBack(asked.Id));  // And forward again.
            True(world.Pc.Files.Values.Single(disk => world.Ubuntu.Mounts.ContainsKey(disk.Image) && world.Pc.Attached.Contains(world.Pc.Files.Single(file => file.Value == disk).Key)).Entries.Contains("later"), name + ": The newer disk is not in use.");
            Ok(await world.Engine.Old(world.Engine.Unfinished.Single().Id, false));
            world.Clean();
        }
    }

    public async Task Nothing_goes_back_to_an_old_disk_that_was_used()
    {
        using var world = new World(true);
        Ok(await world.Engine.Move(Main, Moved));
        world.Pc.Files[Main].Use("one", "changed");
        Refused(Codes.Changed, await world.Engine.GoBack(world.Engine.Unfinished.Single().Id));
        Same("/data", world.Ubuntu.Mounts[world.Pc.Files[Moved].Image]);
    }

    // Before the first change

    public async Task An_enlargement_can_be_stopped_until_the_first_change()
    {
        foreach (bool onCopy in new[] { true, false })
            foreach (string at in new[] { "health", "copy", "compare", "attach" })
            {
                using var world = new World(true);
                using var stop = new CancellationTokenSource();
                var result = await world.Engine.Enlarge(Main, 96L << 30, onCopy, true, progress: step => { if (step.Step == at) stop.Cancel(); }, cancel: stop.Token);
                if (result.Ok) { Same((false, true), (onCopy, at is "copy" or "compare")); continue; }  // There is no such step without a copy.
                Same((End.Stopped, 64L << 30), (result.End, world.Pc.Files[Main].Capacity));
                Ok(await world.Engine.Undo(result.Unfinished!.Value));
                Same(("/data", 64L << 30, false), (world.Ubuntu.Mounts.Values.Single(), world.Pc.Files[Main].Capacity, world.Pc.Files[Main].Errors));
                world.Clean();
            }
    }
}
