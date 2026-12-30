using WslDisks.App;
using static WslDisks.Tests.World;

namespace WslDisks.Tests;

// Files, copies, backups, sets, checks and repairs, as the window asks for them.
internal sealed partial class WindowTests
{
    private static readonly string Out = On('D', @"Mine\out"), Fresh = On('C', @"Disks\fresh.vhdx"), List = On('D', @"Backups\My disks.json");
    // The window has words for these steps. Any other one would leave its line without a sign of life.
    private static readonly string[] Said = ["linux", "permit", "attach", "detach", "flush", "disconnect", "connect", "names", "file", "copy", "compare", "read", "files", "identity", "look", "write", "stop", "back"];

    private static World Filled()
    {
        var world = new World();
        world.Pc.Files[Main].Entries = ["one", "docs/two", "docs/old/three"];
        return world;
    }

    private static string Files(World world, string path) => string.Join(' ', world.Pc.Files[path].Entries.Order(StringComparer.Ordinal));

    // Two disks

    public async Task Chosen_files_go_to_another_disk_and_a_name_that_exists_is_asked_for()
    {
        using var world = Filled();
        var work = Work(world);
        await work.Look();
        world.Pc.Files[Other].Entries = ["one"];
        world.Pc.Files[Other].Texts["one"] = "newer";
        var steps = new List<string>();
        var asked = await work.CopyFiles(Main, Other, new(Names: Clash.Ask), progress: step => steps.Add(step.Step));
        Refused(Codes.Names, asked);
        Same(("one", null), (asked.Clashes!.Names.Single().Path, asked.Unfinished));
        Same("one", Files(world, Other));
        var done = await work.CopyFiles(Main, Other, new(Names: Clash.Both, Answers: new Dictionary<string, Clash> { ["one"] = Clash.Skip }), progress: step => steps.Add(step.Step));
        Ok(done);
        Same((2L, 1L, "docs/old/three docs/two one", "newer"), (done.Copied!.Files, done.Copied.Skipped, Files(world, Other), world.Pc.Files[Other].Text("one")));
        True(steps.All(Said.Contains), "The window has no words for a step: " + string.Join(' ', steps.Except(Said)));
        world.Clean();
    }

    public async Task A_copy_that_was_stopped_waits_for_go_on_or_remove()
    {
        foreach (bool goesOn in new[] { true, false })
        {
            using var world = Filled();
            var work = Work(world);
            await work.Look();
            using var stop = new CancellationTokenSource();
            var result = await work.CopyFiles(Main, Other, new("from work"), progress: step => { if (step is { Step: "copy" or "files", Done: > 0 }) stop.Cancel(); }, cancel: stop.Token);
            Same(End.Stopped, result.End);
            var open = (await Row(work, Main)).Unfinished!;
            Same((Kind.CopyFiles, Main, Other, result.Unfinished), (open.Kind, open.Path, open.To, open.Id));
            Same("mine", Files(world, Other));  // Nothing half shows up in the folders.
            Ok(goesOn ? await work.Continue(open.Id) : await work.Undo(open.Id));
            Same(goesOn ? "from work/docs/old/three from work/docs/two from work/one mine" : "mine", Files(world, Other));
            Same((0, null), (world.Pc.Files[Other].Open.Count, (await Row(work, Main)).Unfinished));
            world.Clean();
            world.Healthy();
        }
    }

    // Files on Windows

    public async Task Files_come_out_of_a_disk_and_a_stop_leaves_no_folder()
    {
        using var world = Filled();
        var work = Work(world);
        await work.Look();
        var listing = (await work.LookInside(Main, "docs")).Listing!;
        Same("docs/old docs/two", string.Join(' ', listing.Entries.Select(entry => entry.Path).Order()));
        Same(2L, (await work.CountInside(Main, ["docs"])).Amount!.Files);
        using var stop = new CancellationTokenSource();
        var stopped = await work.TakeOut(Main, ["docs"], Out, step => { if (step.Step == "files") stop.Cancel(); }, stop.Token);
        Same((End.Stopped, null, 0), (stopped.End, stopped.Unfinished, world.Pc.Plain.Count));
        Ok(await work.TakeOut(Main, ["docs"], Out));
        Same(2, world.Pc.Plain.Count);
        Same(State.Connected, (await Row(work, Main)).State);
        world.Clean();
    }

    // A second disk

    public async Task A_second_disk_gets_identifiers_of_its_own_and_a_lost_one_comes_back_as_itself()
    {
        foreach (string from in new[] { "disk", "backup", "lost" })
        {
            using var world = Filled();
            var work = Work(world);
            await work.Look();
            var before = (world.Pc.Files[Main].Image, world.Pc.Files[Main].Uuid);
            string source = Main;
            if (from != "disk")
            {
                Ok(await work.BackUp(Main));
                source = (await work.Backups(Main)).Single().Path;
            }
            if (from == "lost")
            {
                Ok(await work.Disconnect(Main));
                Ok(await work.Forget(Main));
                world.Pc.Files.Remove(Main);
            }
            Ok(await work.MakeDisk(source, Disks, "fresh"));
            var made = await Row(work, Fresh);
            Same((State.Off, "fresh"), (made.State, made.Disk.Title));
            Same(from == "lost", (world.Pc.Files[Fresh].Image, world.Pc.Files[Fresh].Uuid) == before);
            Same("docs/old/three docs/two one", Files(world, Fresh));
            Refused(Codes.Exists, await work.MakeDisk(source, Disks, "fresh"));
            Ok(await work.Connect(Fresh, new(world.Ubuntu.Info.Id, "/fresh", false, false)));
            if (from != "lost") Same(State.Connected, (await Row(work, Main)).State);  // Both at the same time.
            world.Clean();
            world.Healthy();
        }
    }

    public async Task A_second_disk_that_was_stopped_leaves_nothing_and_the_first_one_connected()
    {
        foreach (bool isBackup in new[] { false, true })
        {
            using var world = Filled();
            var work = Work(world);
            await work.Look();
            string source = Main;
            if (isBackup)
            {
                Ok(await work.BackUp(Main));
                source = (await work.Backups(Main)).Single().Path;
            }
            using var stop = new CancellationTokenSource();
            var result = await work.MakeDisk(source, Disks, "fresh", null, step => { if (step.Step == "copy") stop.Cancel(); }, stop.Token);
            Same((End.Stopped, null, false), (result.End, result.Unfinished, world.Pc.Files.ContainsKey(Fresh)));
            Same((State.Connected, 2), ((await Row(work, Main)).State, (await work.Look()).Overview.Disks.Length));
            world.Clean();
        }
    }

    public async Task A_disk_gets_another_name_in_the_list_only()
    {
        using var world = Filled();
        var work = Work(world);
        await work.Look();
        Ok(await work.Rename(Main, "Photos"));
        Same(("Photos", Main, "/data"), (await Row(work, Main)) is { } row ? (row.Disk.Title, row.Disk.Path, row.Linux!.Folder) : default);
        Refused(Codes.Title, await work.Rename(Main, " "));
        Same("Photos", (await Row(work, Main)).Disk.Title);
    }

    // Look first

    public async Task A_new_disk_in_a_chosen_place_takes_over_only_on_a_yes_and_the_old_one_can_come_back()
    {
        using var world = Filled();
        var work = Work(world);
        await work.Look();
        string place = On('D', "Large"), path = Rules.Join(place, "roomy.vhdx");
        var to = await Ready(work, Way.NewDisk);
        Ok(await work.MoveAll(Main, to with { Name = "roomy", Place = place, Capacity = 128L << 30, OldName = "Work, old" }, true));
        var open = (await Row(work, Main)).Unfinished!;
        Same(("look", path, true, State.Connected), (open.Step, open.To, open.IsNewDisk, (await Row(work, Main)).State));
        Same(0L, (await work.Since(open.Id)).Changes!.Files);
        Ok(await work.Switch(open.Id));
        var row = await Row(work, path);
        Same((State.Connected, "/data"), (row.State, row.Linux!.Folder));
        var old = row.Unfinished ?? (await Row(work, Main)).Unfinished!;
        Same(("old", true), (old.Step, Engine.CanGoBack(old)));
        Ok(await work.GoBack(old.Id));
        Same((State.Connected, true), ((await Row(work, Main)).State, world.Pc.Files.ContainsKey(path)));
        Ok(await work.Old(world.Engine.Unfinished.Single().Id, false));  // The newer one stays, because the person says so.
        world.Clean();
        world.Healthy();
    }

    public async Task The_answer_no_deletes_only_a_disk_that_the_move_had_made()
    {
        foreach (bool deletes in new[] { true, false })
        {
            using var world = Filled();
            var work = Work(world);
            await work.Look();
            var to = await Ready(work, Way.NewDisk);
            Ok(await work.MoveAll(Main, to with { Name = "fresh", OldName = "Work, old" }, true));
            Ok(await work.EndLook((await Row(work, Main)).Unfinished!.Id, deletes));
            Same((!deletes, State.Connected, null), (world.Pc.Files.ContainsKey(Fresh), (await Row(work, Main)).State, (await Row(work, Main)).Unfinished));
            world.Clean();
        }
    }

    // Backups

    public async Task Every_backup_is_shown_also_of_a_disk_that_left_the_list()
    {
        using var world = Filled();
        var work = Work(world);
        await work.Look();
        Ok(await work.BackUp(Main, new BackupTo(null, true)));
        Ok(await work.BackUp(Main, leaves: true));
        var all = await work.AllBackups();
        var left = all.Single(disk => disk.Path is null);
        Same(("Work", 2, 1), (left.Name, left.Backups.Length, left.Backups.Count(backup => backup.IsPortable)));
        Same(0, all.Single(disk => disk.Path == Other).Backups.Length);
        Same((true, null), (world.Pc.Files.ContainsKey(Main), (await work.Look()).Overview.Disks.FirstOrDefault(view => view.Disk.Path == Main)));
        // The list of backups is lost, and the folder still has everything.
        foreach (var record in world.Data.Backups) world.Data.Remove(record);
        Same((2, 0), (await work.FindBackups(Safe), await work.FindBackups(On('D', "Empty"))));
        Same(2, (await work.AllBackups()).Single(disk => disk.Path is null).Backups.Length);
        world.Clean();
    }

    public async Task A_disk_stays_in_the_list_when_its_backup_is_bad_or_was_stopped()
    {
        foreach (bool isStopped in new[] { true, false })
        {
            using var world = Filled();
            var work = Work(world);
            await work.Look();
            using var stop = new CancellationTokenSource();
            world.Pc.BadCopy = !isStopped;
            var result = await work.BackUp(Main, null, true, step => { if (isStopped && step.Step == "copy") stop.Cancel(); }, stop.Token);
            True(!result.Ok && result.Unfinished is null, "It is not undone.");
            Same((State.Connected, 0), ((await Row(work, Main)).State, (await work.Backups(Main)).Length));
            world.Clean();
        }
    }

    public async Task A_disk_is_compared_with_its_backup_and_a_stop_changes_nothing()
    {
        using var world = Filled();
        var work = Work(world);
        await work.Look();
        Ok(await work.BackUp(Main));
        string backup = (await work.Backups(Main)).Single().Path;
        Same(true, (await work.Compare(Main, backup)).Compared!.IsSame);
        world.Pc.Files[Main].Use("one", "changed");
        Same("one", string.Join(' ', (await work.Compare(Main, backup)).Compared!.Changed));
        using var stop = new CancellationTokenSource();
        var stopped = await work.Compare(Main, backup, step => { if (step.Step == "compare") stop.Cancel(); }, stop.Token);
        Same((End.Stopped, null, State.Connected), (stopped.End, stopped.Unfinished, (await Row(work, Main)).State));
        world.Clean();
    }

    // Sets and a new WSL

    public async Task A_set_is_backed_up_completed_and_shown()
    {
        using var world = Filled();
        var work = Work(world);
        await work.Look();
        bool isEnough = false;
        var made = await work.BackUpSet([Main, Other], "Before", new(Safe), (path, step) => isEnough |= step.Step == "copy", _ => isEnough);
        Same((false, 1), (made.Ok, made.Disks.Count(disk => disk.Result.Ok)));
        var set = (await work.Sets()).Single();
        string left = set.Parts.Single(part => part.Backup is null).Disk.Image == world.Pc.Files[Main].Image ? Main : Other;
        Ok(await work.BackUpMissing(set.Set.Id, left));
        set = (await work.Sets()).Single();
        Same((true, 1, "Before"), (set.IsComplete, set.Parts.Count(part => part.IsLater), (await work.Backups(left)).Single().Set!.Name));
        Same(State.Connected, (await Row(work, Main)).State);
        world.Clean();
    }

    public async Task Disks_leave_for_a_new_WSL_with_a_backup_and_come_back_from_the_list()
    {
        using var world = Filled();
        var work = Work(world);
        await work.Look();
        var ready = await work.Prepare([Main, Other], List, "Before", new BackupTo(Safe));
        True(ready.Ok, string.Join(", ", ready.Disks.Select(disk => disk.Result.Code)));
        Same((2, 0, 1), (work.Waiting!.Disks.Length, world.Pc.Attached.Count, (await work.Sets()).Length));
        // Its backup was made while nobody wrote to it any more, so it is of the state that comes back.
        Same("/data", work.Waiting.Disks.Single(disk => disk.Path == Main).Folder);
        Same(true, await work.IsCovered(Main));
        work.EndWaiting();
        Same(null, work.Waiting);
        Same(2, (await work.OpenList(List)).Disks.Count(disk => disk.IsThere));
        Ok(await work.Connect(Main, new(world.Debian.Info.Id, "/data", false, false)));
        Same(1, work.Waiting!.Disks.Length);
        world.Clean();
        world.Healthy();
    }

    public async Task A_preparation_that_was_stopped_or_failed_in_its_backup_can_be_repeated()
    {
        foreach (string way in new[] { "stop", "bad", "room" })
        {
            using var world = Filled();
            var work = Work(world);
            await work.Look();
            using var stop = new CancellationTokenSource();
            world.Pc.BadCopy = way == "bad";
            if (way == "room") world.Pc.Free['D'] = 1;
            var first = await work.Prepare([Main, Other], List, "Before", new BackupTo(Safe), (_, step) => { if (way == "stop" && step.Step == "copy") stop.Cancel(); }, stop.Token);
            True(!first.Ok && work.Waiting is null && !world.Pc.Plain.ContainsKey(List), way + ": It says that the disks are ready.");
            Same(0, world.Engine.Unfinished.Length);
            Same((way, State.Connected), (way, (await Row(work, Main)).State));
            world.Pc.Free['D'] = 900L << 30;
            var second = await work.Prepare([Main, Other], List, "Before", new BackupTo(Safe));
            True(second.Ok, $"{way}: The second try failed. {string.Join(' ', second.Disks.Select(disk => $"{disk.Path} {disk.Result.Code} {disk.Result.Facts?.GetValueOrDefault("path")}"))} {string.Join(' ', first.Disks.Select(disk => disk.Result.Code))}");
            Same(2, work.Waiting!.Disks.Length);
            world.Clean();
        }
    }

    // Check, repair, size

    public async Task A_check_can_be_stopped_and_says_how_the_disk_can_be_used()
    {
        using var world = Filled();
        var work = Work(world);
        await work.Look();
        using var stop = new CancellationTokenSource();
        var stopped = await work.Check(Main, null, step => { if (step.Step is "check" or "examine") stop.Cancel(); }, stop.Token);
        Same((End.Stopped, null, State.Connected), (stopped.End, stopped.Unfinished, (await Row(work, Main)).State));
        var found = await work.Check(Main);
        Same((false, 0), (found.Health!.IsDamaged, found.Health.Faults));
        Same(("", ""), (await work.Try(Main)).Trial is { } trial ? (trial.Read, trial.Write) : default);
        world.Clean();
    }

    public async Task A_repair_needs_a_copy_or_a_yes_and_undoes_a_stop_before_it()
    {
        using var world = Filled();
        var work = Work(world);
        await work.Look();
        world.Pc.Files[Main].Errors = true;
        Refused(Codes.NeedsBackup, await work.Repair(Main, null));
        Same(true, world.Pc.Files[Main].Errors);
        using var stop = new CancellationTokenSource();
        var steps = new List<string>();
        var stopped = await work.Repair(Main, new(), progress: step => { if (step.Step == "copy") stop.Cancel(); }, cancel: stop.Token);
        Same((End.Stopped, null, true, 0), (stopped.End, stopped.Unfinished, world.Pc.Files[Main].Errors, (await work.Backups(Main)).Length));
        var done = await work.Repair(Main, new(), progress: step => { if (steps.LastOrDefault() != step.Step) steps.Add(step.Step); });
        Ok(done);
        Same(("repaired", false, true), (done.Health!.Outcome, world.Pc.Files[Main].Errors, world.Pc.Files[done.Backup!.Output].Errors));
        True(steps.IndexOf("compare") < steps.IndexOf("repair") && steps.IndexOf("compare") >= 0, "The copy was not compared before the repair: " + string.Join(' ', steps));
        Same(State.Connected, (await Row(work, Main)).State);
        world.Pc.Files[Main].Errors = true;
        Ok(await work.Repair(Main, null, true));  // The person said that it may happen without a copy.
        world.Clean();
    }

    public async Task The_size_changes_on_a_copy_or_in_the_file_as_the_person_says()
    {
        foreach (bool onCopy in new[] { true, false })
        {
            using var world = Filled();
            var work = Work(world);
            await work.Look();
            if (!onCopy) Refused(Codes.NeedsBackup, await work.Enlarge(Main, 96L << 30, new(false)));
            string id = world.Pc.Files[Main].Id;
            Ok(await work.Enlarge(Main, 96L << 30, new(onCopy, !onCopy)));
            Same((96L << 30, !onCopy), (world.Pc.Files[Main].Capacity, world.Pc.Files[Main].Id == id));
            if (onCopy) Ok(await work.Old((await Row(work, Main)).Unfinished!.Id, true));
            Ok(await work.GiveBack(Main, new(onCopy, !onCopy)));
            Same(State.Connected, (await Row(work, Main)).State);
            if (onCopy) Ok(await work.Old((await Row(work, Main)).Unfinished!.Id, true));
            world.Clean();
        }
    }
}
