using static WslDisks.Tests.World;

namespace WslDisks.Tests;

/// <summary>Every operation is stopped at every single action, as a killed app and as a power cut. Then it is continued, undone or left alone.</summary>
internal sealed class StopTests
{
    private static async Task Continue(World world)
    {
        foreach (var work in world.Engine.Unfinished)
            if (Engine.CanContinue(work)) Ok(await world.Engine.Continue(work.Id));
    }

    private static async Task Undo(World world)
    {
        foreach (var work in world.Engine.Unfinished)
            if (!work.IsQuestion) Ok(Engine.CanUndo(work) ? await world.Engine.Undo(work.Id) : await world.Engine.Continue(work.Id));
        await Answer(world);
    }

    /// <summary>The person decides that everything stays.</summary>
    private static async Task Answer(World world)
    {
        foreach (var work in world.Engine.Unfinished) Ok(work.Step == "look" ? await world.Engine.EndLook(work.Id, false) : await world.Engine.Old(work.Id, false));
    }

    private static void Tried(int points, int least) => True(points >= least, $"Only {points} points were tried.");

    public async Task Create_goes_on_from_every_point() => Tried(await AtEachPoint(() => new(), world => world.Engine.Create(world.Choice(auto: true)), async world =>
    {
        bool begun = world.Engine.Unfinished.Length > 0 || world.Data.Disk(New) is not null;
        await Continue(world);
        if (!begun) Ok(await world.Engine.Create(world.Choice(auto: true)));
        Same("/new", world.Ubuntu.Mounts[world.Data.Disk(New)!.Image]);
        world.Clean();
    }), 40);

    public async Task Create_can_be_undone_at_every_point() => Tried(await AtEachPoint(() => new(), world => world.Engine.Create(world.Choice()), async world =>
    {
        await Undo(world);
        if (world.Data.Disk(New) is null)
        {
            Same(2, world.Pc.Files.Count);
            Same(1, world.Ubuntu.Rules.Count);
        }
        world.Clean();
    }), 40);

    public async Task Connect_goes_on_from_every_point() => Tried(await AtEachPoint(() => new(), world => world.Engine.Connect(Other, world.Ubuntu.Info.Id, "/other"), async world =>
    {
        await Continue(world);
        world.Clean();
        if (!world.Data.Disk(Other)!.Connected) Ok(await world.Engine.Connect(Other, world.Ubuntu.Info.Id, "/other"));
        world.Clean();
    }), 20);

    public async Task Connect_can_be_undone_at_every_point() => Tried(await AtEachPoint(() => new(), world => world.Engine.Connect(Other, world.Ubuntu.Info.Id, "/other"), async world =>
    {
        await Undo(world);
        if (!world.Data.Disk(Other)!.Connected) Same(false, world.Pc.Attached.Contains(Other));
        world.Clean();
    }), 20);

    public async Task Disconnect_goes_on_from_every_point()
    {
        foreach (bool auto in new[] { false, true })
            Tried(await AtEachPoint(() => new(auto), world => world.Engine.Disconnect(Main), async world =>
            {
                await Continue(world);
                world.Clean();
                Ok(await world.Engine.Disconnect(Main));
                Same(false, world.Pc.Attached.Contains(Main));
                Same(0, world.Ubuntu.Mounts.Count);
                world.Clean();
            }), 20);
    }

    /// <summary>Taking a disk away for good leaves nothing in Linux that brings it back, and at no point the wish of the person gets lost.</summary>
    public async Task Taking_a_disk_away_keeps_its_wish_at_every_point()
    {
        foreach (bool wish in new[] { true, false })
            Tried(await AtEachPoint(() => new(wish), world => world.Engine.Disconnect(Main, stay: true), async world =>
            {
                await Continue(world);
                Ok(await world.Engine.Disconnect(Main, stay: true));
                Same(0, world.Ubuntu.Auto.Count);
                Same(wish, (await world.Engine.Look()).Disks[0].Returns);
                world.Clean();
                Ok(await world.Engine.Connect(Main, world.Ubuntu.Info.Id, "/data"));
                Same(wish ? 1 : 0, world.Ubuntu.Auto.Count);
            }), 20);
    }

    /// <summary>However a restart ends, no disk is lost, and asking for it again brings every disk back.</summary>
    public async Task A_restart_can_be_repeated_after_a_stop_at_every_point()
    {
        foreach (bool wasAway in new[] { false, true }) Tried(await AtEachPoint(() => { var world = new World(true); if (wasAway) world.Pc.Replug('C'); return world; }, async world => (await world.Engine.Restart()).Result, async world =>
        {
            await Continue(world);
            var back = await world.Engine.Restart();
            True(back.Ok, $"{back.Result.Code} {string.Join(", ", back.Disks.Select(item => item.Result.Code))}");
            Same("/data", world.Ubuntu.Mounts.Values.Single());
            Same(1, world.Ubuntu.Auto.Count);
            world.Healthy();
        }), 6);
    }

    public async Task Move_goes_on_from_every_point()
    {
        foreach (var to in new[] { Moved, Renamed })
            Tried(await AtEachPoint(() => new(true), world => world.Engine.Move(Main, to), async world =>
            {
                bool begun = world.Engine.Unfinished.Length > 0 || world.Data.Disk(to) is not null;
                await Continue(world);
                if (!begun) Ok(await world.Engine.Move(Main, to));
                Same("1 2 3 4 5 6 7", string.Join(' ', world.Pc.Files[to].Blocks));
                Same("/data", world.Pc.Systems[0].Mounts[world.Pc.Files[to].Image]);
                Same(to, world.Ubuntu.Auto.Values.Single());
                foreach (var work in world.Engine.Unfinished) Ok(await world.Engine.Old(work.Id, true));
                True(!world.Pc.Files.ContainsKey(Main), "The old file is still there.");
                world.Clean();
            }), 40);
    }

    /// <summary>The app stopped, and then a script used the original and wrote to it. What was written must not get lost, wherever the move was.</summary>
    public async Task Move_never_goes_on_with_an_outdated_copy() => Tried(await AtEachPoint(() => new(true), world => world.Engine.Move(Main, Moved), async world =>
    {
        if (world.Engine.Unfinished.SingleOrDefault(work => !work.IsDone) is not { } open || !world.Pc.Files.TryGetValue(Main, out var original) || world.Pc.Attached.Contains(Main)) return;
        bool isUsed = world.Pc.Files.TryGetValue(Moved, out var made) && made.Modified != open.NewModified;  // The new one was connected already.
        (original.Blocks, original.Modified) = ([.. original.Blocks, 8], original.Modified.AddMinutes(1));
        Ok(await world.Engine.Continue(open.Id));
        if (isUsed) Refused(Codes.Changed, await world.Engine.Old(open.Id, true));
        else Same("1 2 3 4 5 6 7 8", string.Join(' ', world.Pc.Files[Moved].Blocks));
        Same("1 2 3 4 5 6 7 8", string.Join(' ', world.Pc.Files[Main].Blocks));
        Ok(await world.Engine.Old(open.Id, isUsed ? false : true));
        world.Clean();
    }), 40);

    public async Task Move_can_be_undone_at_every_point_before_the_new_file_counts() => Tried(await AtEachPoint(() => new(true), world => world.Engine.Move(Main, Moved), async world =>
    {
        await Undo(world);
        var now = world.Data.Disks.Single(disk => disk.Title == "Work");
        Same("1 2 3 4 5 6 7", string.Join(' ', world.Pc.Files[now.Path].Blocks));
        True(now.Connected, "It was connected before.");
        Same(now.Path, world.Ubuntu.Auto.Values.Single());
        world.Clean();
    }), 40);

    /// <summary>A disconnected disk with Auto-mount. After any stop and either answer, the next real start of WSL brings back the file of the list, or none.</summary>
    public async Task Moving_a_disconnected_disk_never_brings_back_the_old_file()
    {
        foreach (var to in new[] { Moved, Renamed })
            foreach (bool undo in new[] { false, true })
                Tried(await AtEachPoint(() =>
                {
                    var world = new World(true);
                    Ok(world.Engine.Disconnect(Main).GetAwaiter().GetResult());
                    return world;
                }, world => world.Engine.Move(Main, to), async world =>
                {
                    if (undo) await Undo(world); else await Continue(world);
                    foreach (var work in world.Engine.Unfinished) Ok(await world.Engine.Old(work.Id, false));
                    world.Pc.StopWsl();
                    world.Pc.Open(world.Ubuntu);
                    var entry = world.Data.Disks.Single(disk => disk.Title == "Work");
                    Same(entry.Path, string.Join(' ', world.Pc.Attached));
                    Same("1 2 3 4 5 6 7", string.Join(' ', world.Pc.Files[entry.Path].Blocks));
                }), 10);
    }

    private static Pc.Disk[] BackupsOf(World world) => [.. world.Pc.Files.Where(file => file.Key.StartsWith(On('D', @"Backups"))).Select(file => file.Value)];

    public async Task Back_up_goes_on_or_is_undone_at_every_point()
    {
        foreach (bool undo in new[] { false, true })
            Tried(await AtEachPoint(() => new(true), world => world.Engine.Backup(Main, On('D', @"Backups")), async world =>
            {
                bool begun = world.Engine.Unfinished.Length > 0;
                foreach (var path in world.Pc.Files.Keys.Where(path => path.StartsWith(On('D', @"Backups")) && !path.Contains('~')))
                    True(world.Pc.Texts.ContainsKey(path), "A finished backup has no description, so it could be connected as a disk.");
                if (undo) await Undo(world); else await Continue(world);
                Same("1 2 3 4 5 6 7", string.Join(' ', world.Pc.Files[Main].Blocks));
                Same("/data", world.Ubuntu.Mounts.GetValueOrDefault(world.Pc.Files[Main].Image) ?? (begun ? "" : "/data"));
                // A backup is either complete, described and in the list, or it is not there at all.
                var rows = world.Engine.Backups();
                Same((rows.Length, rows.Length), (BackupsOf(world).Length, world.Pc.Texts.Count));
                if (begun && !undo) Same(1, rows.Length);
                foreach (var view in rows) Same(("", "1 2 3 4 5 6 7"), (view.Code, string.Join(' ', world.Pc.Files[view.Record.Output].Blocks)));
                world.Clean();
            }), 40);
    }

    public async Task Clone_goes_on_or_is_undone_at_every_point()
    {
        foreach (bool undo in new[] { false, true })
            Tried(await AtEachPoint(() => new(true), world => world.Engine.Clone(Main, Clone), async world =>
            {
                bool begun = world.Engine.Unfinished.Length > 0;
                if (undo) await Undo(world); else await Continue(world);
                var source = world.Pc.Files[Main];
                Same("1 2 3 4 5 6 7", string.Join(' ', source.Blocks));
                if (begun) Same("/data", world.Ubuntu.Mounts.GetValueOrDefault(source.Image));
                // The clone is either complete, in the list and with IDs of its own, or it is not there at all.
                var entry = world.Data.Disk(Clone);
                Same(entry is not null, world.Pc.Files.TryGetValue(Clone, out var made));
                if (begun && !undo) True(entry is not null, "The clone is missing.");
                if (made is not null)
                {
                    Same("1 2 3 4 5 6 7", string.Join(' ', made.Blocks));
                    Same((made.Image, made.Uuid), (entry!.Image, entry.Uuid));
                    True(made.Image != source.Image && made.Uuid != source.Uuid, "The clone has an ID of the disk.");
                }
                world.Clean();
            }), 50);
    }

    public async Task Copying_files_goes_on_or_is_undone_at_every_point()
    {
        foreach (string source in new[] { Main, Other })  // One of the two is connected, and once it is the destination.
            foreach (string folder in new[] { "new", "" })
                foreach (bool undo in new[] { false, true })
                    Tried(await AtEachPoint(() => new(true), world => world.Engine.CopyFiles(source, source == Main ? Other : Main, new(folder)), async world =>
                    {
                        var (from, to) = (world.Pc.Files[source], world.Pc.Files[source == Main ? Other : Main]);
                        bool begun = world.Engine.Unfinished.Length > 0, isComplete = to.Noted.Count > 0 || to.Entries.Contains(Picked.Join(folder, from.Entries.First()));
                        if (undo) await Undo(world); else await Continue(world);
                        string[] wanted = [.. from.Entries.Select(name => Picked.Join(folder, name))];
                        // Complete or not at all. What has its place already, stays there also after Undo.
                        Same((begun && !undo) || isComplete, wanted.All(to.Entries.Contains));
                        Same((begun && !undo) || isComplete, wanted.Any(to.Entries.Contains));
                        Same((0, 0), (to.Open.Count, to.Noted.Count));
                        True(world.Pc.Did.Count(line => line == "begin to copy files") <= 2 && world.Pc.Did.Count(line => line == "copied all files") <= 1, "Files were copied twice.");
                        True(!world.Pc.Attached.Contains(Other), "WSL kept a disk that it had only for the copy.");
                        world.Clean();
                    }), 20);
    }

    /// <summary>Whatever stops the move, both disks are whole, only one of them is in Linux under the folder, and only that one comes back by itself.</summary>
    public async Task Moving_everything_goes_on_or_is_undone_at_every_point()
    {
        // The other disk is empty and free, empty and connected, or has files. The old one is connected, or only comes back by itself.
        foreach (var (isEmpty, isThere, isConnected) in new[] { (true, false, true), (true, true, true), (false, false, true), (false, true, true), (true, false, false) })
            foreach (bool undo in new[] { false, true })
                Tried(await AtEachPoint(() =>
                {
                    var world = new World(true);
                    if (isEmpty) world.Pc.Files[Other].Entries.Clear();
                    if (isThere) Ok(world.Engine.Connect(Other, world.Ubuntu.Info.Id, "/other").GetAwaiter().GetResult());
                    if (!isConnected) Ok(world.Engine.Disconnect(Main).GetAwaiter().GetResult());
                    return world;
                }, world => world.Engine.MoveAll(Main, Other, isEmpty ? "" : "work", "Work, old"), async world =>
                {
                    var (from, to) = (world.Pc.Files[Main], world.Pc.Files[Other]);
                    bool begun = world.Engine.Unfinished.Length > 0;
                    // From these steps on the other disk has given up its own folder.
                    bool gaveUp = isEmpty && isThere && world.Engine.Unfinished.Any(work => work.Step is "clear" or "files");
                    if (undo) await Undo(world); else await Continue(world);
                    if (undo && gaveUp) Same(("/other", true), (world.Ubuntu.Mounts.GetValueOrDefault(to.Image), world.Data.Disk(Other)!.Connected));
                    foreach (var work in world.Engine.Unfinished) Ok(await world.Engine.Old(work.Id, false));
                    Same("one three two", string.Join(' ', from.Entries.Order()));
                    bool isMoved = world.Data.Disk(Main)!.Title == "Work, old";
                    if (begun && !undo) True(isMoved, "The move did not end.");
                    if (isMoved) True(from.Entries.Select(name => isEmpty ? name : "work/" + name).All(to.Entries.Contains), "The files are missing on the other disk.");
                    Same((0, 0), (to.Open.Count, to.Noted.Count));
                    True(world.Pc.Did.Count(line => line == "copied all files") <= 1, "Files were copied twice.");
                    world.Clean();

                    // A start of WSL brings back exactly one of the two, at the old place.
                    world.Pc.StopWsl();
                    world.Pc.Open(world.Ubuntu);
                    Same(!isMoved ? Main : isEmpty ? Other : "", string.Join(' ', world.Pc.Attached));
                    foreach (var folder in world.Ubuntu.Mounts.Values) Same("/data", folder);
                }), 30);
    }

    public async Task Taking_out_a_file_leaves_nothing_half_at_every_point()
    {
        foreach (string path in new[] { Main, Other })
            Tried(await AtEachPoint(() => new(true), world => world.Engine.TakeOut(path, null, On('D', @"Mine\out")), async world =>
            {
                await Continue(world);
                // Everything under its name or nothing at all.
                Same(world.Pc.Folders.Count == 0 ? 0 : path == Main ? 3 : 1, world.Pc.Plain.Count);
                True(world.Pc.Folders.All(folder => folder == On('D', @"Mine\out")), "A working folder stayed.");
                True(world.Pc.Plain.Values.All(text => text.StartsWith("text of ")), "Half a file stayed.");
                True(!world.Pc.Attached.Contains(Other), "WSL kept a disk that it had only for a look.");
                world.Clean();
            }), 10);
    }

    public async Task Put_back_goes_on_or_is_undone_at_every_point()
    {
        foreach (var to in new[] { Main, Moved })
            foreach (bool undo in new[] { false, true })
                Tried(await AtEachPoint(() =>
                {
                    var world = new World(true);
                    Ok(world.Engine.Backup(Main, On('D', @"Backups")).GetAwaiter().GetResult());
                    world.Pc.StopWsl();
                    world.Pc.Files.Remove(world.Lost = Main);
                    return world;
                }, world => world.Engine.PutBack(world.Engine.Backups().Single().Record.Output, to), async world =>
                {
                    bool begun = world.Engine.Unfinished.Length > 0;
                    if (undo) await Undo(world); else await Continue(world);
                    var entry = world.Data.Disks.Single(disk => disk.Title == "Work");
                    if (begun && !undo) Same(to, entry.Path);
                    if (world.Pc.Files.TryGetValue(entry.Path, out var file)) Same((entry.FileId, "1 2 3 4 5 6 7"), (file.Id, string.Join(' ', file.Blocks)));
                    else Same(Main, entry.Path);
                    Same("1 2 3 4 5 6 7", string.Join(' ', BackupsOf(world).Single().Blocks));
                    Same("", string.Join(", ", world.Pc.Files.Keys.Where(path => path.Contains('~'))));
                    Same(0, world.Engine.Unfinished.Length);
                }), 20);
    }

    /// <summary>The disk is still there, connected or damaged. At every point its file of today is there whole, and the disk is one of the two and never a mixture.</summary>
    public async Task Putting_back_over_the_disk_goes_on_or_is_undone_at_every_point()
    {
        foreach (string was in new[] { "connected", "disconnected", "damaged" })
            foreach (bool undo in new[] { false, true })
                Tried(await AtEachPoint(() =>
                {
                    var world = new World(true);
                    Ok(world.Engine.Backup(Main, On('D', @"Backups")).GetAwaiter().GetResult());
                    if (was == "disconnected") Ok(world.Engine.Disconnect(Main).GetAwaiter().GetResult());
                    if (was == "damaged") world.Pc.StopWsl();
                    var today = world.Pc.Files[Main];
                    (today.Blocks, today.Modified) = ([.. today.Blocks, 8], today.Modified.AddDays(1));
                    if (was == "damaged") (today.Broken, world.Lost) = (true, Main);
                    return world;
                }, world => world.Engine.PutBack(BackupPlace(world), Main), async world =>
                {
                    string Whole(Func<string, bool> at) => string.Join(", ", world.Pc.Files.Where(file => at(file.Key)).Select(file => string.Join(' ', file.Value.Blocks)));
                    const string before = "1 2 3 4 5 6 7 8", backup = "1 2 3 4 5 6 7";
                    True(world.Pc.Files.Values.Any(disk => string.Join(' ', disk.Blocks) == before), "The file of today is gone.");
                    bool begun = world.Engine.Unfinished.Length > 0, isIn = world.Pc.Files.Keys.Any(path => path.Contains(".before-"));
                    if (undo) await Undo(world); else await Continue(world);
                    if (!begun && !undo) Ok(await world.Engine.PutBack(BackupPlace(world), Main));
                    bool isNew = !undo || Whole(path => path == Main) == backup;
                    True(isNew || !isIn, "The new file was there already.");
                    Same(isNew ? backup : before, Whole(path => path == Main));
                    Same(isNew ? before : "", Whole(path => path.Contains(".before-")));
                    foreach (var work in world.Engine.Unfinished) Ok(await world.Engine.Old(work.Id, true));
                    Same(undo && isNew ? before : "", Whole(path => path.Contains(".before-")));
                    Same(backup, string.Join(' ', BackupsOf(world).Single().Blocks));
                    Same(world.Pc.Files[Main].Id, world.Data.Disk(Main)!.FileId);
                    if (was != "damaged" || isNew) Same(was != "disconnected", world.Data.Disk(Main)!.Connected);
                    if (isNew) Same(was != "disconnected", world.Pc.Attached.Contains(Main));  // A disk that nothing was done to waits for the next start of Linux after a power cut.
                    Same(Main, world.Ubuntu.Auto.Values.Single());
                    if (was != "damaged" || isNew) world.Clean();
                    // Whatever it was before, the disk works now, and the next start of WSL brings back this file and no other.
                    if (!isNew && was == "damaged") return;
                    world.Pc.StopWsl();
                    world.Pc.Open(world.Ubuntu);
                    Same(Main, string.Join(' ', world.Pc.Attached));
                }), was == "connected" ? 40 : 20);
    }

    /// <summary>The beginning of a disk file is written first, so half a copy can look like a whole disk. Only the comparison tells them apart.</summary>
    public async Task Half_a_copy_that_looks_whole_never_becomes_the_disk()
    {
        int tried = 0;
        await AtEachPoint(() => Begun("put back over it"), world => world.Engine.PutBack(BackupPlace(world), Main), async world =>
        {
            if (world.Engine.Unfinished.SingleOrDefault() is not { NewId: null } open || !world.Pc.Files.TryGetValue(open.Part, out var part)) return;
            (part.Blocks, part.Broken) = ([1, 2, 3], false);
            Ok(await world.Engine.Continue(open.Id));
            Same("1 2 3 4 5 6 7", string.Join(' ', world.Pc.Files[Main].Blocks));
            tried++;
        });
        Tried(tried, 4);
    }

    private static string BackupPlace(World world) => world.Data.Backups.Single().Output;

    public async Task The_old_file_is_deleted_or_kept_at_every_point() => Tried(await AtEachPoint(() =>
    {
        var world = new World();
        Ok(world.Engine.Move(Main, Moved).GetAwaiter().GetResult());
        return world;
    }, world => world.Engine.Old(world.Engine.Unfinished.Single().Id, true), async world =>
    {
        foreach (var work in world.Engine.Unfinished) Ok(await world.Engine.Old(work.Id, true));
        Same("1 2 3 4 5 6 7", string.Join(' ', world.Pc.Files[Moved].Blocks));
        True(!world.Pc.Files.ContainsKey(Main), "The old file is still there.");
        world.Clean();
    }), 4);

    private static Task<Result> Resize(World world, bool larger, bool copy) =>
        larger ? world.Engine.Enlarge(Main, 96L << 30, copy, true) : world.Engine.Compact(Main, copy, true);

    public async Task Enlarge_and_compact_go_on_from_every_point()
    {
        foreach (bool larger in new[] { true, false })
            foreach (bool copy in new[] { true, false })
                Tried(await AtEachPoint(() => new(true), world => Resize(world, larger, copy), async world =>
                {
                    bool begun = world.Engine.Unfinished.Length > 0 || larger && world.Data.Disk(Main)!.Capacity == 96L << 30;
                    await Continue(world);
                    if (!begun) Ok(await Resize(world, larger, copy));
                    foreach (var work in world.Engine.Unfinished) Ok(await world.Engine.Old(work.Id, true));
                    var file = world.Pc.Files[Main];
                    Same("1 2 3 4 5 6 7", string.Join(' ', file.Blocks));
                    if (larger) Same((96L << 30, null), (file.Capacity, file.Filesystem));
                    Same("/data", world.Ubuntu.Mounts[file.Image]);
                    Same(Main, world.Ubuntu.Auto.Values.Single());
                    Same(2, world.Pc.Files.Keys.Count(path => !path.Contains("session")));
                    world.Clean();
                }), 40);
    }

    public async Task Enlarge_and_compact_can_be_undone_at_every_point_before_the_new_file_counts()
    {
        foreach (bool larger in new[] { true, false })
            foreach (bool copy in new[] { true, false })
                Tried(await AtEachPoint(() => new(true), world => Resize(world, larger, copy), async world =>
                {
                    await Undo(world);
                    Same("1 2 3 4 5 6 7", string.Join(' ', world.Pc.Files[Main].Blocks));
                    Same(false, world.Pc.Files[Main].Errors);
                    True(world.Data.Disk(Main)!.Connected, "It was connected before.");
                    Same(Main, world.Ubuntu.Auto.Values.Single());
                    world.Clean();
                }), 40);
    }

    public async Task Check_and_repair_go_on_from_every_point()
    {
        foreach (var (repair, auto) in new[] { (false, false), (true, false), (false, true), (true, true) })
            Tried(await AtEachPoint(() => new(auto), world => repair ? world.Engine.Repair(Main, accepted: true) : world.Engine.Check(Main), async world =>
            {
                await Continue(world);
                world.Clean();
            }), 20);
    }

    private static readonly string Clone = On('D', @"Backups\clone.vhdx");
    private static readonly (string Name, Func<World, Task<Result>> Act)[] Firsts =
    [
        ("create", world => world.Engine.Create(world.Choice(auto: true))), ("connect", world => world.Engine.Connect(Other, world.Ubuntu.Info.Id, "/other")),
        ("move", world => world.Engine.Move(Main, Moved)), ("rename", world => world.Engine.Move(Main, Renamed)), ("disconnect", world => world.Engine.Disconnect(Main)),
        ("check", world => world.Engine.Check(Main)), ("repair", world => world.Engine.Repair(Main, accepted: true)),
        ("enlarge", world => Resize(world, true, true)), ("enlarge in place", world => Resize(world, true, false)), ("compact", world => Resize(world, false, true)), ("compact in place", world => Resize(world, false, false)),
        ("back up", world => world.Engine.Backup(Main, On('D', @"Backups"))), ("clone", world => world.Engine.Clone(Main, Clone)),
        ("copy files", world => world.Engine.CopyFiles(Main, Other, new("new"))), ("move everything", world => world.Engine.MoveAll(Main, Other, "new")), ("put back over it", world => world.Engine.PutBack(BackupPlace(world), Main)), ("take out", world => world.Engine.TakeOut(Main, ["one"], On('D', @"Mine\out")))
    ];

    /// <summary>What came with the second half of the functions. A list of its own, so that both can be tried side by side.</summary>
    private static readonly (string Name, Func<World, Task<Result>> Act)[] Later =
    [
        ("compare", world => world.Engine.Compare(Main, BackupPlace(world))), ("back up and repair", world => world.Engine.Repair(Main, On('D', @"Backups"))),
        ("back up in one file", world => world.Engine.Backup(Main, On('D', @"Backups"), true)), ("copy beside a name", world => world.Engine.CopyFiles(Main, Other, new(Names: Clash.Both))),
        ("go back after a move", world => world.Engine.GoBack(world.Engine.Unfinished.Single().Id)), ("go back after an enlargement", world => world.Engine.GoBack(world.Engine.Unfinished.Single().Id))
    ];

    private static World Begun(string name)
    {
        var world = new World(true);
        if (name == "compare") Ok(world.Engine.Backup(Main, On('D', @"Backups")).GetAwaiter().GetResult());
        if (name == "copy beside a name") world.Pc.Files[Other].Write("one", "another one");
        if (name == "go back after a move") Ok(world.Engine.Move(Main, Moved).GetAwaiter().GetResult());
        if (name == "go back after an enlargement") Ok(Resize(world, true, true).GetAwaiter().GetResult());
        if (name == "put back over it") Ok(world.Engine.Backup(Main, On('D', @"Backups")).GetAwaiter().GetResult());
        return world;
    }

    /// <summary>Every pair, continued first and undone first. Each has a PC of its own, so they run side by side.</summary>
    private static async Task Each<T, U>(IEnumerable<T> firsts, IEnumerable<U> seconds, Func<T, U, bool, System.Collections.Concurrent.ConcurrentBag<string>, Task> attempt)
    {
        var wrong = new System.Collections.Concurrent.ConcurrentBag<string>();
        await Parallel.ForEachAsync(from first in firsts from second in seconds from undo in new[] { false, true } select (first, second, undo), new ParallelOptions { MaxDegreeOfParallelism = 6 },
            async (item, _) => await attempt(item.first, item.second, item.undo, wrong));
        True(wrong.IsEmpty, $"{wrong.Count} wrong\n        {string.Join("\n        ", wrong.Order())}");
    }

    /// <summary>
    /// The app stopped in the middle of one operation, and the person wants to do something else with the disk first. The open work has to be answered before that, and only its question about the old file can wait.
    /// </summary>
    [OnlyInLinux] public Task Open_work_is_answered_before_anything_else() => Answered(Firsts.Skip(2));
    [OnlyInLinux] public Task Open_work_of_the_second_half_is_answered_before_anything_else() => Answered(Later);

    private static async Task Answered(IEnumerable<(string Name, Func<World, Task<Result>> Act)> firsts)
    {
        var seconds = new (string Name, Func<World, string, Task<Result>> Act)[]
        {
            ("connect", (world, path) => world.Engine.Connect(path, world.Ubuntu.Info.Id, "/data")), ("connect elsewhere", (world, path) => world.Engine.Connect(path, world.Debian.Info.Id, "/there")),
            ("disconnect", (world, path) => world.Engine.Disconnect(path)), ("move", (world, path) => world.Engine.Move(path, On('D', @"Else\work.vhdx"))), ("check", (world, path) => world.Engine.Check(path)),
            ("enlarge", (world, path) => world.Engine.Enlarge(path, 128L << 30, true)), ("compact", (world, path) => world.Engine.Compact(path, false, true)), ("Auto-mount", (world, path) => world.Engine.SetAuto(path, false))
        };
        await Each(firsts, seconds, async (first, second, undo, wrong) =>
        {
            string at = "";
            try
            {
                await AtEachPoint(() => Begun(first.Name), first.Act, async world =>
                {
                    var open = world.Data.Works.SingleOrDefault(work => !work.IsDone);
                    string path = world.Data.Disks.Single(disk => disk.Title == "Work").Path;
                    var between = await second.Act(world, path);
                    at = $"{second.Name} ended {between.End} {between.Code}";
                    if (open is not null) Same((Result.Of(new Refusal(Codes.Unfinished), false).End, open.Id), (between.End, between.Unfinished));
                    world.Healthy();
                    await (undo ? Undo(world) : Continue(world));
                    // After a move of everything the first disk is the old one, and this looks at that one.
                    foreach (var work in world.Engine.Unfinished) Ok(await world.Engine.Old(work.Id, !undo && work.Kind != Kind.MoveAll));
                    var now = world.Data.Disks.Single(disk => disk.Title == "Work");
                    Same("1 2 3 4 5 6 7", string.Join(' ', world.Pc.Files[now.Path].Blocks));
                    if (!undo) Same(2, world.Pc.Files.Keys.Count(file => !file.Contains("session") && !file.Contains("Backups")));
                    world.Clean();
                });
            }
            catch (InvalidOperationException error) { wrong.Add($"{first.Name}, {at}, then {(undo ? "undo" : "continue")}: {error.Message.Split('\n')[0]}"); }
        });
    }

    /// <summary>
    /// The app stopped, and then something happened outside that it cannot change: a file or a drive is gone, a Linux was removed or does not start, a script took the disk.
    /// Whatever it was, Continue, Undo or Settle ends the work, and the data are still there unless somebody deleted them.
    /// </summary>
    [OnlyInLinux] public Task Every_work_has_a_way_out_whatever_happened_outside() => Ends(Firsts);
    [OnlyInLinux] public Task Every_work_of_the_second_half_has_a_way_out_whatever_happened_outside() => Ends(Later);

    private static async Task Ends(IEnumerable<(string Name, Func<World, Task<Result>> Act)> firsts)
    {
        static string? Place(World world, Guid image, string? id) => world.Pc.Files.FirstOrDefault(file => file.Value.Image == image && (id is null || file.Value.Id == id)).Key;
        static void Free(World world, string path)
        {
            if (!world.Pc.Files.TryGetValue(path, out var disk) || !world.Pc.Attached.Remove(path)) return;
            foreach (var system in world.Pc.Systems) system.Mounts.Remove(disk.Image);
        }
        var events = new (string Name, bool Deletes, Action<World, Work, string?> Do)[]
        {
            ("nothing", false, (_, _, _) => { }),
            ("the original is deleted", true, (world, _, original) => { if (original is null) return; Free(world, original); world.Pc.Files.Remove(original); }),
            ("the original is moved in Windows", false, (world, _, original) => { if (original is null) return; Free(world, original); world.Pc.Files.Remove(original, out var disk); world.Pc.Files[On('C', @"Mine\disk.vhdx")] = disk!; }),
            ("another file took the place", true, (world, work, original) => { if (original is null) return; Free(world, original); world.Pc.Files.Remove(original); world.Add(original, [8]); }),
            ("the copy is deleted", false, (world, work, _) => { Free(world, work.Part); world.Pc.Files.Remove(work.Part); }),
            ("the other drive is gone", true, (world, _, _) => { foreach (var path in world.Pc.Files.Keys.Where(path => path[0] == 'D').ToArray()) Free(world, path); world.Pc.Free.Remove('D'); }),
            ("the Linux was removed", false, (world, _, _) => world.Pc.Systems.Remove(world.Ubuntu)),
            ("the Linux does not start", false, (world, _, _) => { (world.Ubuntu.Dead, world.Ubuntu.Running) = (true, false); world.Ubuntu.Mounts.Clear(); }),
            ("the Linux was removed and WSL stopped", false, (world, _, _) => { world.Pc.StopWsl(); world.Pc.Systems.Remove(world.Ubuntu); }),
            ("WSL stopped and the Linux does not start", false, (world, _, _) => { world.Pc.StopWsl(); world.Ubuntu.Dead = true; }),
            ("a script connected it elsewhere", false, (world, _, original) =>
            {
                if (original is null || world.Pc.Files[original] is not { Broken: false, Uuid: not null } disk || world.Pc.Seen(disk.Image) is not null) return;
                world.Pc.Attached.Add(original);
                world.Debian.Running = true;
                world.Debian.Rules[disk.Image] = world.Debian.Mounts[disk.Image] = "/script";
                disk.Modified = disk.Modified.AddMinutes(1);
            }),
            ("every drive was away while WSL went on", false, (world, _, _) => { foreach (var drive in world.Pc.Free.Keys.ToArray()) world.Pc.Replug(drive); }),
            ("both are unhealthy", false, (world, work, _) => { foreach (var disk in world.Pc.Files.Values.Where(disk => disk.Image == work.Image)) (disk.Errors, disk.NeedsDecision) = (true, true); })
        };
        await Each(firsts, events, async (first, outside, undo, wrong) =>
        {
            string at = "";
            try
            {
                await AtEachPoint(() => Begun(first.Name), first.Act, async world =>
                {
                    at = "";
                    if (world.Data.Works.SingleOrDefault() is not { } work) return;
                    // The file with the only data: the one that the work began with, or else the finished new one.
                    string? original = Place(world, work.Image, work.FileId) ?? Place(world, work.Image, null);
                    outside.Do(world, work, original);
                    // A copy whose original is gone may be all that is left of the data.
                    string? copy = world.Pc.Files.Values.Any(disk => disk.Id == work.FileId || disk.Id == work.SourceId) || work.Kind is Kind.Create or Kind.TakeOut ? null : world.Pc.Files.GetValueOrDefault(work.Part)?.Id;
                    var said = new List<string>();
                    // The app names this way out itself, and nothing else helps a disk whose drive was away.
                    async Task<Result> Do(Func<Task<Result>> act)
                    {
                        var result = await act();
                        if (result.Code != Codes.CutOff) return result;
                        Ok((await world.Engine.Restart()).Result);
                        said.Add("restart");
                        return await act();
                    }
                    async Task<bool> Try(string name, bool can, Func<Task<Result>> act)
                    {
                        if (!can) return false;
                        var result = await Do(act);
                        said.Add($"{name} {result.End} {result.Code}".Trim());
                        at = string.Join(", ", said);
                        return result.Ok;
                    }
                    Work Now() => world.Data.Work(work.Id)!;
                    bool Gone() => world.Data.Work(work.Id) is null or { IsDone: true };
                    if (!Gone())
                    {
                        bool done = undo && await Try("undo", Engine.CanUndo(Now()), () => world.Engine.Undo(work.Id));
                        if (!done && !Gone()) done = await Try("continue", true, () => world.Engine.Continue(work.Id));
                        if (!done && !Gone()) done = await Try("undo", Engine.CanUndo(Now()), () => world.Engine.Undo(work.Id));
                        if (!done && !Gone()) await Try("settle", Engine.CanSettle(Now()), () => world.Engine.Settle(work.Id));
                    }
                    if (world.Data.Work(work.Id) is { IsDone: true } last) Ok(await Do(() => last.Step == "old" ? world.Engine.Old(work.Id, false) : world.Engine.Settle(work.Id)));
                    // A way back that could not connect the disk again leaves that as a question of its own.
                    foreach (var other in world.Engine.Unfinished)
                        if (!(await Do(() => world.Engine.Undo(other.Id))).Ok) Ok(await world.Engine.Settle(other.Id));
                    Same("", string.Join(", ", world.Data.Works.Select(left => $"{left.Kind} {left.Step} {left.Code}")));
                    if (work.Kind == Kind.Create) return;
                    True(copy is null || world.Pc.Files.Values.Any(disk => disk.Id == copy), $"The only copy was deleted at {work.Step}.");
                    string wanted = work.Image == world.Data.Disk(Other)?.Image ? "9 9" : "1 2 3 4 5 6 7";
                    if (!outside.Deletes) True(world.Pc.Files.Values.Any(disk => disk.Image == work.Image && string.Join(' ', disk.Blocks) == wanted), "The data are gone.");
                    // The disk can be used again as any other, when its file is where the list says.
                    var entry = world.Data.Disks.Single(disk => disk.Image == work.Image);
                    if (world.Pc.Files.TryGetValue(entry.Path, out var file) && file.Image == work.Image && !file.Errors && world.Pc.Free.ContainsKey(entry.Path[0]))
                    {
                        Same(file.Id, entry.FileId);
                        Ok(await Do(() => world.Engine.Disconnect(entry.Path)));
                        // The script may still have the old file. Linux cannot tell the two apart, so that one is disconnected first.
                        var again = await world.Engine.Connect(entry.Path, world.Debian.Info.Id, "/again");
                        if (world.Pc.Attached.Any(path => path != entry.Path && world.Pc.Files[path].Image == work.Image)) Refused(Codes.Twin, again);
                        else Ok(again);
                    }
                }, true);
            }
            catch (InvalidOperationException error) { wrong.Add($"{first.Name}, {outside.Name}, {(undo ? "undo" : "continue")} first [{at}]: {error.Message.Split('\n')[0]}"); }
        });
    }

    public async Task A_second_stop_while_going_on_does_no_harm()
    {
        // Each point of the first stop, and then each point of the way back.
        for (int first = 0; ; first++)
        {
            bool stopped = false;
            for (int second = 0; ; second++)
            {
                using var world = new World();
                world.Pc.CutAt = world.Pc.Actions + first;
                await world.Engine.Move(Main, Moved);
                stopped = world.Pc.Stopped;
                if (!stopped) break;
                world.Restart(true);
                world.Pc.CutAt = world.Pc.Actions + second;
                foreach (var work in world.Data.Works) await world.Engine.Continue(work.Id);
                bool again = world.Pc.Stopped;
                world.Restart(again);
                world.Healthy();
                await Continue(world);
                world.Healthy();
                var now = world.Data.Disks.Single(disk => disk.Title == "Work");
                Same("1 2 3 4 5 6 7", string.Join(' ', world.Pc.Files[now.Path].Blocks));
                if (!again) break;
            }
            if (!stopped) return;
        }
    }

    private static string Files(World world, string path) => string.Join(' ', world.Pc.Files[path].Entries.Order(StringComparer.Ordinal));

    /// <summary>A copy that had finished stays on the other disk when its work is undone. Whoever undoes it must hear that, and must not hear it when nothing stayed.</summary>
    public async Task Undone_work_says_whether_a_finished_copy_stays()
    {
        foreach (bool isMove in new[] { false, true })
        {
            int stayed = 0, gone = 0;
            Tried(await AtEachPoint(() =>
            {
                var world = new World(true);
                if (isMove) world.Pc.Files[Other].Entries.Clear();
                return world;
            }, world => isMove ? world.Engine.MoveAll(Main, Other, "", "Work, old") : world.Engine.CopyFiles(Main, Other, new("new")), async world =>
            {
                string before = isMove ? "" : "mine";
                foreach (var work in world.Engine.Unfinished.Where(Engine.CanUndo).ToArray())
                {
                    var result = await world.Engine.Undo(work.Id);
                    if (result.Code == Codes.NotAsked) continue;
                    Ok(result);
                    bool stays = Files(world, Other) != before;
                    Same(stays ? Other : null, result.CopyOn?.Path);
                    if (stays) stayed++;
                    else gone++;
                }
            }), 20);
            True(stayed > 0 && gone > 0, $"No point with a finished copy, or none without: {stayed} and {gone}.");
        }
    }

    // The second half of the functions

    private static readonly string Backups = On('D', @"Backups"), Mine = On('D', @"Mine\out");

    public async Task Files_of_a_backup_arrive_whole_or_not_at_all_at_every_point()
    {
        foreach (bool undo in new[] { false, true })
            foreach (bool isOut in new[] { false, true })
                Tried(await AtEachPoint(() =>
                {
                    var world = new World(true);
                    Ok(world.Engine.Backup(Main, Backups, true).GetAwaiter().GetResult());
                    world.Pc.Files[Other].Write("one", "another one");
                    return world;
                }, world => isOut ? world.Engine.TakeOut(BackupPlace(world), null, Mine) : world.Engine.CopyFiles(BackupPlace(world), Other, new(Names: Clash.Both)), async world =>
                {
                    bool begun = world.Engine.Unfinished.Length > 0, isComplete = isOut ? world.Pc.Folders.Contains(Mine) : world.Pc.Files[Other].Entries.Contains("two");
                    if (undo) await Undo(world); else await Continue(world);
                    if (isOut) Same((begun && !undo) || isComplete ? 3 : 0, world.Pc.Plain.Count);
                    else
                    {
                        var names = world.Pc.Files[Other].Entries;
                        Same((begun && !undo) || isComplete ? 5 : 2, names.Count);
                        Same("another one", world.Pc.Files[Other].Text("one"));
                    }
                    True(!world.Pc.Folders.Any(Rules.IsBag), "A working folder stayed.");
                    Same(world.Data.Backups.Single().FileId, world.Pc.Files[BackupPlace(world)].Id);
                    world.Clean();
                }), isOut ? 6 : 10);
    }

    public async Task The_rest_of_an_unknown_copy_goes_at_every_point_and_the_files_beside_it_stay()
    {
        // The question comes from a look at the disk, so after a stop before the first step it can be asked again.
        var rest = new OpenCopy(Guid.NewGuid(), "work");
        Tried(await AtEachPoint(() =>
        {
            var world = new World(true);
            world.Pc.Files[Other].Entries = ["mine"];
            world.Pc.Files[Other].Open[(rest.Source, rest.Folder)] = 1;
            return world;
        }, world => world.Engine.DropRest(Other, rest), async world =>
        {
            await Continue(world);
            if (world.Pc.Files[Other].Open.Count > 0) Ok(await world.Engine.DropRest(Other, rest));
            Same((0, "mine"), (world.Pc.Files[Other].Open.Count, string.Join(' ', world.Pc.Files[Other].Entries)));
            True(!world.Pc.Attached.Contains(Other), "WSL kept a disk that it had only for this work.");
            world.Clean();
        }), 5);
    }

    public async Task A_comparison_leaves_the_disk_where_it_was_at_every_point()
    {
        foreach (bool undo in new[] { false, true })
            Tried(await AtEachPoint(() => Begun("compare"), world => world.Engine.Compare(Main, BackupPlace(world)), async world =>
            {
                // Undoing a connection that was not finished leaves the disk disconnected, as everywhere. It still comes back by itself.
                bool isLeft = undo && world.Engine.Unfinished.Any(work => work.Kind == Kind.Connect);
                if (undo) await Undo(world); else await Continue(world);
                Same((isLeft ? "" : "/data", Main), (world.Used(), world.Ubuntu.Auto.Values.Single()));
                world.Clean();
            }), 10);
    }

    public async Task What_follows_a_backup_needs_a_good_one_at_every_point()
    {
        foreach (bool isPortable in new[] { false, true })
            foreach (var next in new[] { Next.Return, Next.Repair, Next.Forget, Next.Leave })
                foreach (bool undo in new[] { false, true })
                    Tried(await AtEachPoint(() =>
                    {
                        var world = new World(true);
                        world.Pc.Files[Main].Errors = next == Next.Repair;
                        return world;
                    }, world => next == Next.Repair ? world.Engine.Repair(Main, Backups, isPortable) : world.Engine.Backup(Main, Backups, isPortable, next), async world =>
                    {
                        bool begun = world.Engine.Unfinished.Length > 0;
                        if (undo) await Undo(world); else await Continue(world);
                        bool isGood = world.Engine.Backups().Any(view => view.Code == "");
                        var disk = world.Pc.Files[Main];
                        if (begun && !undo) True(isGood, "There is no backup.");
                        if (next == Next.Repair && !disk.Errors) True(isGood && world.Pc.Files[world.Data.Backups.Single().Output].Errors, "It was repaired without a backup of what it was.");
                        if (world.Data.Disk(Main) is null) True(isGood && next == Next.Forget, "The disk left the list without a backup.");
                        if (next is Next.Return or Next.Repair) Same("/data", world.Used());
                        Same("1 2 3 4 5 6 7", string.Join(' ', disk.Blocks));
                        world.Clean();
                    }), 20);
    }

    public async Task A_set_ends_with_every_disk_at_its_place_at_every_point()
    {
        foreach (bool undo in new[] { false, true })
            Tried(await AtEachPoint(() => new(true), async world => (await world.Engine.BackUpSet([Main, Other], Backups, "Before")).Disks.LastOrDefault()?.Result ?? new(End.Done), async world =>
            {
                if (undo) await Undo(world); else await Continue(world);
                Same(("/data", Main), (world.Used(), world.Ubuntu.Auto.Values.Single()));
                True(world.Engine.Backups().All(view => view.Code == ""), "A bad backup is in the list.");
                True(world.Engine.Sets().All(set => set.Set.Disks.Length == 2), "The set forgot a disk.");
                world.Clean();
            }), 60);
    }

    public async Task The_preparation_for_a_new_WSL_can_be_repeated_after_a_stop_at_every_point()
    {
        string list = On('D', @"Backups\list.json");
        Tried(await AtEachPoint(() => new(true), async world => (await world.Engine.PrepareRebuild([Main, Other], list)).Disks.LastOrDefault()?.Result ?? new(End.Done), async world =>
        {
            await Continue(world);
            True((await world.Engine.PrepareRebuild([Main, Other], list)).Ok, "The second try failed.");
            Same((0, 0), (world.Pc.Attached.Count, world.Ubuntu.Auto.Count));
            var rows = world.Engine.OpenList(list).Disks;
            Same((2, true, "/data"), (rows.Length, rows[0].Returns, rows[0].Folder));  // The wish did not get lost on the way.
            world.Clean();
        }), 20);
    }

    /// <summary>Looking first, taking over, and going back. Whatever stops it, one of the two disks is at the place with all files, and only that one comes back by itself.</summary>
    public async Task Moves_that_wait_for_an_answer_end_well_at_every_point()
    {
        static World Prepared(bool isLooked, bool isTaken)
        {
            var world = new World(true);
            world.Pc.Files[Other].Entries.Clear();
            if (isLooked || isTaken) Ok(world.Engine.MoveAll(Main, Other, "", "Work, old", look: isLooked).GetAwaiter().GetResult());
            if (isLooked) world.Pc.Files[Main].Use("later", "later", Tree.Now + 100);
            return world;
        }
        var acts = new (string Name, Func<World> Make, Func<World, Task<Result>> Act)[]
        {
            ("look", () => Prepared(false, false), world => world.Engine.MoveAll(Main, Other, "", "Work, old", look: true)),
            ("switch", () => Prepared(true, false), world => world.Engine.Switch(world.Engine.Unfinished.Single().Id)),
            ("go back", () => Prepared(false, true), world => world.Engine.GoBack(world.Engine.Unfinished.Single().Id))
        };
        foreach (var (name, make, act) in acts)
            foreach (bool undo in new[] { false, true })
                try
                {
                    Tried(await AtEachPoint(make, act, async world =>
                    {
                        foreach (var work in world.Engine.Unfinished.Where(work => !work.IsQuestion)) Ok(undo && Engine.CanUndo(work) ? await world.Engine.Undo(work.Id) : await world.Engine.Continue(work.Id));
                        world.Used();
                        string used = world.Pc.Attached.Single(path => path == Main || path == Other);
                        Same("/data", world.Ubuntu.Mounts[world.Pc.Files[used].Image]);
                        Same(used, world.Ubuntu.Auto.Values.Single());
                        string wanted = name == "switch" ? "later one three two" : "one three two";
                        Same(wanted, string.Join(' ', world.Pc.Files[used].Entries.Order()));
                        // The question that was there before stands again, and another way out stays possible.
                        if (name == "switch" && used == Main) Same("look", world.Engine.Unfinished.Single().Step);
                        if (name == "go back") Same("old", world.Engine.Unfinished.Single().Step);
                        await Answer(world);
                        world.Clean();
                        world.Pc.StopWsl();
                        world.Pc.Open(world.Ubuntu);
                        Same(used, string.Join(' ', world.Pc.Attached));
                    }), name == "look" ? 20 : 30);
                }
                catch (InvalidOperationException error) { throw new InvalidOperationException($"{name}, {(undo ? "undo" : "continue")}: {error.Message}"); }
    }

    public async Task A_disk_that_was_made_for_a_look_goes_completely_or_stays_at_every_point()
    {
        Tried(await AtEachPoint(() =>
        {
            var world = new World(true);
            world.Pc.Files[Other].Entries.Clear();
            Ok(world.Engine.MoveAll(Main, Other, look: true, isNew: true).GetAwaiter().GetResult());
            Ok(world.Engine.Connect(Other, world.Ubuntu.Info.Id, "/other").GetAwaiter().GetResult());
            world.Lost = Other;
            return world;
        }, world => world.Engine.EndLook(world.Engine.Unfinished.Single().Id, true), async world =>
        {
            await Continue(world);
            foreach (var work in world.Engine.Unfinished) Ok(await world.Engine.EndLook(work.Id, true));
            Same((false, true), (world.Pc.Files.ContainsKey(Other), world.Data.Disk(Other) is null));
            Same("/data", world.Used());
            world.Clean();
        }), 6);
    }

    public async Task A_way_back_from_every_kind_of_change_ends_well_at_every_point()
    {
        foreach (string name in new[] { "go back after a move", "go back after an enlargement" })
            foreach (bool undo in new[] { false, true })
                Tried(await AtEachPoint(() => Begun(name), Later.Single(item => item.Name == name).Act, async world =>
                {
                    foreach (var work in world.Engine.Unfinished.Where(work => !work.IsQuestion)) Ok(undo && Engine.CanUndo(work) ? await world.Engine.Undo(work.Id) : await world.Engine.Continue(work.Id));
                    Same("/data", world.Used());
                    Same(world.Data.Disks.Single(disk => disk.Title == "Work").Path, world.Ubuntu.Auto.Values.Single());
                    Same(2, world.Pc.Files.Values.Count(disk => string.Join(' ', disk.Blocks) == "1 2 3 4 5 6 7"));  // Nothing was deleted.
                    await Answer(world);
                    world.Clean();
                }), 20);
    }
}
