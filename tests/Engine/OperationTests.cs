using static WslDisks.Tests.World;

namespace WslDisks.Tests;

/// <summary>What each operation does when nothing stops it, and what it refuses.</summary>
internal sealed class OperationTests
{
    public async Task Create_makes_formats_and_connects_a_new_disk()
    {
        using var world = new World();
        var result = await world.Engine.Create(world.Choice(auto: true));
        Ok(result);
        Same("/new", result.Folder);
        Same(true, result.Returns);
        var saved = world.Data.Disk(New)!;
        Same(true, saved.Connected);
        Same(saved.Uuid, world.Pc.Files[New].Uuid);
        Same("/new", world.Ubuntu.Mounts[saved.Image]);
        world.Clean();
        world.Healthy();
    }

    public async Task Create_can_leave_the_disk_disconnected()
    {
        using var world = new World();
        Ok(await world.Engine.Create(world.Choice(connect: false)));
        Same(false, world.Data.Disk(New)!.Connected);
        Same(false, world.Pc.Attached.Contains(New));
        world.Clean();
    }

    public async Task Create_refuses_before_it_makes_anything()
    {
        using var world = new World();
        world.Ubuntu.Folders["/full"] = ["notes.txt"];
        foreach (var (code, choice) in new[]
        {
            (Codes.Exists, world.Choice(path: Other)), (Codes.Occupied, world.Choice("/data")), (Codes.Occupied, world.Choice("/data/inner")), (Codes.Path, world.Choice("/etc/disk")),
            (Codes.Path, world.Choice("data")), (Codes.Name, world.Choice(path: On('C', @"Disks\a b.vhdx"))), (Codes.Name, world.Choice(path: On('C', @"Disks\con.vhdx"))),
            (Codes.Folder, world.Choice(path: On('C', @"new.vhdx"))), (Codes.NotLocal, world.Choice(path: Shared("server", @"share\new.vhdx"))), (Codes.DriveMissing, world.Choice(path: On('X', @"Disks\new.vhdx"))),
            (Codes.Size, world.Choice() with { Capacity = 5 }), (Codes.NoLinux, world.Choice() with { Distribution = Guid.NewGuid() }), (Codes.FolderFiles, world.Choice("/full"))
        })
        {
            Refused(code, await world.Engine.Create(choice));
            Same(2, world.Pc.Files.Count);
            world.Clean();
        }
        world.Ubuntu.MissingTools = ["mkfs.ext4"];
        Refused(Codes.Tools, await world.Engine.Create(world.Choice()));
        world.Pc.Free['C'] = 1000;
        Refused(Codes.NoRoom, await world.Engine.Create(world.Choice()));
        world.Clean();
    }

    public async Task Connect_asks_once_for_the_right_to_the_file()
    {
        using var world = new World();
        world.Pc.Files[Other].Denied = true;
        Ok(await world.Engine.Connect(Other, world.Ubuntu.Info.Id, "/other"));
        Same(1, world.Pc.Did.Count(line => line.StartsWith("permit")));
        world.Clean();
    }

    public async Task Connect_changes_nothing_when_the_person_refuses_the_right()
    {
        using var world = new World();
        (world.Pc.Files[Other].Denied, world.Pc.AnswerNo) = (true, true);
        Refused(Codes.Refused, await world.Engine.Connect(Other, world.Ubuntu.Info.Id, "/other"));
        Same(false, world.Pc.Attached.Contains(Other));
        world.Clean();
    }

    public async Task A_file_that_this_account_may_not_read_can_be_allowed()
    {
        foreach (bool isListed in new[] { true, false })
        {
            using var world = new World();
            string old = On('D', @"Old\old.vhdx");
            string path = isListed ? Other : old;
            var disk = isListed ? world.Pc.Files[Other] : world.Add(old, [5]);
            disk.Denied = disk.Unreadable = true;
            if (isListed) Same(State.NotAllowed, (await world.Engine.Look()).Disks.Single(view => view.Disk.Path == path).State);
            else try { world.Engine.Add(path); True(false, "It was added unseen."); } catch (Refusal refusal) { Same(Codes.Access, refusal.Code); }
            Refused(Codes.Access, await world.Engine.Connect(path, world.Ubuntu.Info.Id, "/other"));
            world.Pc.AnswerNo = true;
            Refused(Codes.Refused, await world.Engine.Allow(path));
            world.Pc.AnswerNo = false;
            Ok(await world.Engine.Allow(path));
            if (!isListed) world.Engine.Add(path);
            Ok(await world.Engine.Connect(path, world.Ubuntu.Info.Id, "/other"));
            Same(2, world.Pc.Did.Count(line => line.StartsWith("permit")));
            world.Clean();
            // There is nothing to ask when it is allowed already.
            Ok(await world.Engine.Allow(path));
            Same(2, world.Pc.Did.Count(line => line.StartsWith("permit")));
        }
    }

    public async Task Allowing_changes_nothing_else()
    {
        using var world = new World();
        Refused(Codes.FileMissing, await world.Engine.Allow(On('D', @"Old\none.vhdx")));
        world.Ubuntu.Info = world.Ubuntu.Info with { File = On('C', @"Linux\ext4.vhdx") };
        world.Add(On('C', @"Linux\ext4.vhdx"), [1]).Unreadable = true;
        Refused(Codes.SystemDisk, await world.Engine.Allow(On('C', @"Linux\ext4.vhdx")));
        // Another disk lies at the place of the listed one. That is said and not taken over.
        world.Pc.Files[Other] = world.Add(On('D', @"Old\old.vhdx"), [5]).Copy(world.Pc.NewId());
        world.Pc.Files[Other].Unreadable = true;
        Ok(await world.Engine.Allow(Other));
        Refused(Codes.Changed, await world.Engine.Connect(Other, world.Ubuntu.Info.Id, "/other"));
        Same(0, world.Engine.Unfinished.Length);
        Same(1, world.Pc.Did.Count(line => line.StartsWith("permit")));
    }

    public async Task Connect_gives_the_file_back_when_Linux_refuses()
    {
        using var world = new World();
        world.Ubuntu.Folders["/other"] = ["notes.txt"];
        Refused(Codes.FolderFiles, await world.Engine.Connect(Other, world.Ubuntu.Info.Id, "/other"));
        Same(false, world.Pc.Attached.Contains(Other));
        world.Clean();
    }

    public async Task Connect_refuses_a_copy_of_a_connected_disk()
    {
        using var world = new World();
        string twin = On('C', @"Disks\twin.vhdx");
        world.Pc.Files[twin] = world.Pc.Files[Main].Copy(world.Pc.NewId());
        Refused(Codes.Twin, await world.Engine.Connect(twin, world.Ubuntu.Info.Id, "/twin"));
        Same("/data", world.Ubuntu.Mounts[world.Pc.Files[Main].Image]);
        world.Clean();
    }

    public async Task Connect_refuses_a_copy_also_when_the_connected_disk_is_not_in_the_list()
    {
        using var world = new World();
        string twin = On('C', @"Disks\twin.vhdx");
        world.Pc.Files[twin] = world.Pc.Files[Main].Copy(world.Pc.NewId());
        world.Data.Forget(Main);
        Refused(Codes.Twin, await world.Engine.Connect(twin, world.Ubuntu.Info.Id, "/data"));
        Same(null, world.Data.Disk(twin));
        True(world.Pc.Attached.Contains(Main), "The connected disk was taken away.");
        Same(0, world.Engine.Unfinished.Length);
    }

    /// <summary>
    /// WSL gives back no disk whose drive went away, also when Linux has let go of it. Whatever somebody tries with such a disk, nothing changes and the answer is the same. After a restart of WSL everything works again.
    /// </summary>
    public async Task Nothing_begins_with_a_disk_whose_drive_was_away_until_WSL_restarts()
    {
        var works = new (string Name, Func<World, Task<Result>> Act)[]
        {
            ("connect", world => world.Engine.Connect(Main, world.Ubuntu.Info.Id, "/data")), ("connect elsewhere", world => world.Engine.Connect(Main, world.Debian.Info.Id, "/here", isMoved: true)),
            ("disconnect", world => world.Engine.Disconnect(Main)), ("move", world => world.Engine.Move(Main, Moved)), ("move everything", world => world.Engine.MoveAll(Main, Other, "new")),
            ("enlarge", world => world.Engine.Enlarge(Main, 96L << 30, true, true)), ("enlarge in place", world => world.Engine.Enlarge(Main, 96L << 30, false, true)), ("compact", world => world.Engine.Compact(Main, true, true)),
            ("check", world => world.Engine.Check(Main)), ("repair", world => world.Engine.Repair(Main, accepted: true)), ("back up", world => world.Engine.Backup(Main, On('D', @"Backups"))),
            ("clone", world => world.Engine.Clone(Main, On('D', @"Store\clone.vhdx"))), ("copy files", world => world.Engine.CopyFiles(Main, Other, new("new")))
        };
        foreach (var (name, act) in works)
        {
            using var world = new World(true);
            world.Pc.Replug('C');
            int did = world.Pc.Did.Count;
            var refused = await act(world);
            True(refused is { End: End.Refused, Code: Codes.CutOff }, $"{name}: {refused.End} {refused.Code} {refused.Detail}");
            True(world.Pc.Did.Skip(did).All(what => what.Contains("open", StringComparison.OrdinalIgnoreCase)), $"{name}: {string.Join(", ", world.Pc.Did.Skip(did))}");
            Same((name, "/data", 1, 0, 0, true), (name, string.Join(' ', world.Ubuntu.Mounts.Values), world.Pc.CutOff.Count, world.Pc.Attached.Count, world.Engine.Unfinished.Length, world.Data.Disk(Main)!.Connected));
            var back = await world.Engine.Restart();
            Same((name, true, Main, Main, "/data", 1), (name, back.Ok, back.Disks.Single().Disk.Path, back.Unconfirmed.Single().Path, world.Ubuntu.Mounts.Values.Single(), world.Ubuntu.Auto.Count));
            Ok(await act(world));
            world.Healthy();
        }
    }

    /// <summary>Whatever does not agree stops before anything is changed, and no answer speaks of a copy that nobody has seen.</summary>
    public async Task A_disk_whose_drive_was_away_is_left_alone_without_a_clear_answer()
    {
        using var world = new World();
        world.Pc.Replug('C');
        foreach (var (says, code) in new (Func<string>, string)[] { (() => LinuxDisk.Unclear, Codes.CutOff), (() => throw new Refusal("timeout"), "timeout") })
        {
            world.Ubuntu.Reaches = says;
            Refused(code, await world.Engine.Connect(Main, world.Ubuntu.Info.Id, "/data"));
            Refused(code, await world.Engine.Disconnect(Main));
            Same(("/data", 1, 0, 0), (world.Ubuntu.Mounts.Values.Single(), world.Pc.CutOff.Count, world.Pc.Attached.Count, world.Engine.Unfinished.Length));
        }
    }

    /// <summary>Another file with the same ID gets the same answer while the dead disk is there. A copy that Linux can read is something else, and it stays a copy.</summary>
    public async Task A_copy_is_told_apart_from_a_disk_whose_drive_was_away()
    {
        using var world = new World();
        string twin = On('D', @"Store\twin.vhdx");
        world.Pc.Files[twin] = world.Pc.Files[Main].Copy(world.Pc.NewId());
        Refused(Codes.Twin, await world.Engine.Connect(twin, world.Ubuntu.Info.Id, "/twin"));
        world.Pc.Replug('C');
        Refused(Codes.CutOff, await world.Engine.Connect(twin, world.Ubuntu.Info.Id, "/twin"));
        Same((0, 1), (world.Pc.Attached.Count, world.Pc.CutOff.Count));
        world.Pc.StopWsl();
        world.Pc.Attached.Add(twin);  // Somebody else connects the copy.
        Refused(Codes.Twin, await world.Engine.Connect(Main, world.Ubuntu.Info.Id, "/data"));
        Same(twin, world.Pc.Attached.Single());
    }

    /// <summary>One restart brings back every disk of the drive. What the living disks still have is written first, whatever the dead ones say, and only the disks that lost something are named.</summary>
    public async Task A_restart_brings_back_every_disk_whose_drive_was_away()
    {
        foreach (bool known in new[] { true, false })
        {
            using var world = new World(true);
            string living = On('D', @"Store\living.vhdx");
            var third = world.Add(living, [4]);
            world.Data.Save(world.Saved(living) with { Mount = "/living", DistributionId = world.Ubuntu.Info.Id });
            Ok(await world.Engine.Connect(Other, world.Ubuntu.Info.Id, "/other"));
            Ok(await world.Engine.Connect(living, world.Ubuntu.Info.Id, "/living"));
            if (!known) world.Data.Save(world.Data.Disk(Main)! with { Connected = false });  // The list does not know that Linux has it.
            world.Pc.Replug('C');
            var steps = new List<string>();
            var back = await world.Engine.Restart(step => steps.Add(step.Step));
            Same((true, 3), (back.Ok, back.Disks.Length));
            Same("look write unsure stop back back back", string.Join(' ', steps));
            Same($"{Other} {Main}", string.Join(' ', back.Unconfirmed.Select(disk => disk.Path).Order()));
            Same(third.Image, world.Ubuntu.Flushed.Single());  // Nobody asks for a write that cannot end.
            Same("/data /living /other", string.Join(' ', world.Ubuntu.Mounts.Values.Order()));
            world.Healthy();
        }
    }

    /// <summary>A disk that Linux cannot write out says nothing about the ones after it.</summary>
    public async Task Before_a_restart_every_disk_is_written_although_one_gives_no_answer()
    {
        using var world = new World();
        Ok(await world.Engine.Connect(Other, world.Ubuntu.Info.Id, "/other"));
        world.Ubuntu.Mute = world.Pc.Files[Main].Image;
        world.Ubuntu.Flushed.Clear();
        var back = await world.Engine.Restart();
        Same((true, 2, Main), (back.Ok, world.Ubuntu.Flushed.Count, back.Unconfirmed.Single().Path));
    }

    /// <summary>The drive is not back yet. The restart does not wait for it, brings back the others and names the disk that is missing.</summary>
    public async Task A_restart_does_not_wait_for_a_drive_that_is_still_away()
    {
        using var world = new World();
        string far = On('D', @"Store\far.vhdx");
        world.Add(far, [4]);
        world.Data.Save(world.Saved(far) with { Mount = "/far", DistributionId = world.Ubuntu.Info.Id });
        Ok(await world.Engine.Connect(far, world.Ubuntu.Info.Id, "/far"));
        world.Pc.Unplug('D', out long free);
        var back = await world.Engine.Restart();
        Same((true, false, far), (back.Result.Ok, back.Ok, back.Unconfirmed.Single().Path));
        Same(world.Pc.Files[Main].Image, world.Ubuntu.Flushed.Single());  // Nobody asks for a write that cannot end.
        Same($"{Main} , {far} {Codes.DriveMissing}", string.Join(", ", back.Disks.Select(item => $"{item.Disk.Path} {item.Result.Code}")));
        Same("/data", world.Ubuntu.Mounts.Values.Single());
        world.Pc.Free['D'] = free;
        Ok(await world.Engine.Connect(far, world.Ubuntu.Info.Id, "/far"));
        world.Healthy();
    }

    /// <summary>The person wanted this disk out, and its drive went away before WSL let go. The restart finishes that, and nothing connects it again.</summary>
    public async Task A_disconnection_that_waits_ends_with_the_restart_after_its_drive_was_away()
    {
        using var world = new World();
        world.Pc.Stuck.Add(Main);
        Refused(Codes.Held, await world.Engine.Disconnect(Main));
        world.Pc.Stuck.Clear();
        world.Pc.Replug('C');
        var open = world.Engine.Unfinished.Single();
        Refused(Codes.CutOff, await world.Engine.Continue(open.Id));
        Same(open.Id, world.Engine.Unfinished.Single().Id);
        var back = await world.Engine.Restart();
        Same((true, 0, Main), (back.Freed.Single().Result.Ok, back.Disks.Length, back.Freed.Single().Disk.Path));
        Same((0, 0, false), (world.Engine.Unfinished.Length, world.Pc.Attached.Count, world.Data.Disk(Main)!.Connected));
        world.Clean();
    }

    public async Task Connect_refuses_another_file_at_the_same_place()
    {
        using var world = new World();
        world.Pc.Files[Other] = world.Pc.Files[Other].Copy(world.Pc.NewId());
        Refused(Codes.Changed, await world.Engine.Connect(Other, world.Ubuntu.Info.Id, "/other"));
    }

    public async Task Connect_refuses_a_disk_that_belongs_to_another_Linux_or_to_a_Windows_program()
    {
        using var world = new World();
        Refused(Codes.Elsewhere, await world.Engine.Connect(Main, world.Debian.Info.Id, "/data"));
        world.Pc.OpenInWindows.Add(Other);
        Refused(Codes.OpenInWindows, await world.Engine.Connect(Other, world.Ubuntu.Info.Id, "/other"));
        world.Clean();
    }

    public async Task Connect_never_takes_the_disk_of_a_Linux_itself()
    {
        using var world = new World();
        world.Debian.Info = world.Debian.Info with { File = Other };
        Refused(Codes.SystemDisk, await world.Engine.Connect(Other, world.Ubuntu.Info.Id, "/other"));
    }

    public async Task Disconnect_frees_the_file_and_proves_the_name()
    {
        using var world = new World();
        var result = await world.Engine.Disconnect(Main);
        Ok(result);
        Same("/data free", $"{result.Names[0].Folder} {result.Names[0].State}");
        Same(false, result.Returns);
        Same(false, world.Data.Disk(Main)!.Connected);
        Same(false, world.Pc.Attached.Contains(Main));
        world.Clean();
    }

    public async Task Disconnect_says_that_Auto_mount_brings_the_disk_back()
    {
        using var world = new World(auto: true);
        Same(true, (await world.Engine.Disconnect(Main)).Returns);
        using var other = new World(auto: true);
        Same(false, (await other.Engine.Disconnect(Main, stay: true)).Returns);
        Same(0, other.Ubuntu.Auto.Count);
    }

    public async Task Disconnect_changes_nothing_while_a_program_uses_the_disk()
    {
        using var world = new World();
        world.Ubuntu.Busy = "bash (321)";
        var result = await world.Engine.Disconnect(Main);
        Refused(Codes.Busy, result);
        Same("bash (321)", result.Facts!["programs"]);
        Same("/data", world.Ubuntu.Mounts[world.Pc.Files[Main].Image]);
        Same(true, world.Data.Disk(Main)!.Connected);
    }

    public async Task Programs_that_hold_a_disk_are_named_and_end_only_when_they_are_asked()
    {
        using var world = new World();
        Same(0, (await world.Engine.Holders(Main)).Length);
        world.Ubuntu.Busy = "node";
        var seen = (await world.Engine.Look()).Disks.Single(view => view.Disk.Path == Main).Holders;
        var now = await world.Engine.Holders(Main);
        Same("node Windows", string.Join(' ', now.Select(program => program.Name)));
        Same("node Windows", string.Join(' ', seen.Select(program => program.Name)));
        Same(("/data", world.Ubuntu.Info.Id), (now[0].Place, now[0].Distribution));
        Same(0, (await world.Engine.Holders(Other)).Length);

        // Containers may run in the helper of Podman.
        Same(0, (await world.Engine.EndHolders(Main, [now[0] with { Kind = HolderKind.Podman }], byForce: true)).Length);
        Same("node", world.Ubuntu.Busy);
        world.Ubuntu.Stubborn = true;
        // The one of Windows is left out, because nothing in Linux can end it.
        Same("node", string.Join(' ', (await world.Engine.EndHolders(Main, now)).Select(program => program.Name)));
        Same("node", world.Ubuntu.Busy);
        Same(0, (await world.Engine.EndHolders(Main, now, byForce: true)).Length);
        Same<string?>(null, world.Ubuntu.Busy);
        Same("/data", world.Ubuntu.Mounts[world.Pc.Files[Main].Image]);
        Same(End.Done, (await world.Engine.Disconnect(Main)).End);
    }

    public async Task A_program_of_a_Linux_that_stopped_is_gone_and_nothing_is_started()
    {
        using var world = new World();
        world.Ubuntu.Busy = "node";
        var now = await world.Engine.Holders(Main);
        world.Ubuntu.Running = false;
        Same(0, (await world.Engine.EndHolders(Main, now)).Length);
        Same(0, (await world.Engine.Holders(Main)).Length);
        Same(false, world.Ubuntu.Running);
    }

    public async Task What_Linux_refuses_at_once_leaves_nothing_open()
    {
        foreach (var operation in Leaving)
        {
            using var world = new World(auto: true);
            world.Ubuntu.Busy = "bash (321)";
            var result = await operation(world.Engine, default);
            Refused(Codes.Busy, result);
            Same(null, result.Unfinished);
            world.Clean();
            Same(State.Connected, (await world.Engine.Look()).Disks.Single(view => view.Disk.Path == Main).State);
        }
    }

    public async Task Stop_before_the_first_change_leaves_nothing_open()
    {
        foreach (var operation in Leaving)
        {
            using var world = new World();
            using var stop = new CancellationTokenSource();
            var result = await operation(new Engine(world.Pc, world.Pc, world.Data), new(stop, "flush"));
            Same(End.Stopped, result.End);
            Same(null, result.Unfinished);
            world.Clean();
            Same("/data", world.Ubuntu.Mounts[world.Pc.Files[Main].Image]);
        }
    }

    public async Task A_refusal_after_a_change_stays_open()
    {
        using var world = new World();
        world.Ubuntu.RefusesHalfway = true;
        var result = await world.Engine.Disconnect(Main);
        Refused("other", result);
        Same(result.Unfinished, world.Engine.Unfinished.Single().Id);
        world.Ubuntu.RefusesHalfway = false;
        Ok(await world.Engine.Continue(result.Unfinished!.Value));
        world.Clean();
    }

    public async Task A_disk_that_WSL_cannot_let_go_is_released_after_its_restart()
    {
        using var world = new World();
        world.Pc.Stuck.Add(Main);
        Refused(Codes.Held, await world.Engine.Disconnect(Main));
        Same(false, world.Ubuntu.Mounts.ContainsKey(world.Pc.Files[Main].Image));
        var open = world.Engine.Unfinished.Single();
        Refused(Codes.Held, await world.Engine.Continue(open.Id));

        world.Pc.StopWsl();
        Ok(await world.Engine.Continue(open.Id));
        Same(0, world.Engine.Unfinished.Count());
        Same(false, world.Data.Disk(Main)!.Connected);
        Same(false, world.Ubuntu.Names.ContainsKey(world.Pc.Files[Main].Image));
    }

    /// <summary>WSL refuses, but the disk is out and the file is free. Whoever wants to take it away needs no restart. Only connecting it again needs one.</summary>
    public async Task A_disk_is_free_when_its_file_is_free_whatever_WSL_answers()
    {
        using var world = new World();
        world.Pc.KeepsItsRight.Add(Main);
        Ok(await world.Engine.Disconnect(Main));
        Same(0, world.Engine.Unfinished.Count());
        Same(State.Off, (await world.Engine.Look()).Disks.Single(view => view.Disk.Path == Main).State);
        Refused(Codes.Held, await world.Engine.Connect(Main, world.Ubuntu.Info.Id, "/data"));

        world.Pc.StopWsl();
        world.Pc.KeepsItsRight.Clear();
        foreach (var open in world.Engine.Unfinished.ToArray()) Ok(await world.Engine.Undo(open.Id));
        Ok(await world.Engine.Connect(Main, world.Ubuntu.Info.Id, "/data"));
    }

    public async Task A_continued_disconnect_that_is_refused_is_an_ordinary_connected_disk()
    {
        using var world = new World();
        world.Data.Write(new Work(Guid.NewGuid(), Kind.Disconnect, "disconnect", DateTimeOffset.UtcNow, world.Pc.Files[Main].Image, Main, world.Pc.Files[Main].Capacity)
        {
            FileId = world.Pc.Files[Main].Id, Distribution = world.Ubuntu.Info.Id, Folder = "/data"
        });
        world.Ubuntu.Busy = "bash (321)";
        Refused(Codes.Busy, await world.Engine.Continue(world.Engine.Unfinished.Single().Id));
        world.Clean();
    }

    /// <summary>A place to stop: the token is cancelled when the operation reaches this step.</summary>
    private readonly record struct Halt(CancellationTokenSource? Source, string At)
    {
        public CancellationToken Token => Source?.Token ?? default;
        public Action<Progress> Tell { get { var (source, at) = this; return step => { if (step.Step == at) source?.Cancel(); }; } }
    }

    private static readonly Func<Engine, Halt, Task<Result>>[] Leaving =
    [
        (engine, halt) => engine.Disconnect(Main, progress: halt.Tell, cancel: halt.Token),
        (engine, halt) => engine.Move(Main, Moved, halt.Tell, halt.Token),
        (engine, halt) => engine.Check(Main, progress: halt.Tell, cancel: halt.Token),
        (engine, halt) => engine.Enlarge(Main, 96L << 30, progress: halt.Tell, cancel: halt.Token),
        (engine, halt) => engine.Compact(Main, onCopy: false, accepted: true, progress: halt.Tell, cancel: halt.Token),
        (engine, halt) => engine.Repair(Main, accepted: true, progress: halt.Tell, cancel: halt.Token)
    ];

    public async Task A_disk_that_a_script_connected_is_found_and_comes_back_after_a_move()
    {
        foreach (bool move in new[] { false, true })
        {
            using var world = new World();
            var image = world.Pc.Files[Other].Image;
            world.Pc.Attached.Add(Other);
            world.Debian.Running = true;
            world.Debian.Rules[image] = world.Debian.Mounts[image] = "/script";
            world.Data.Save(world.Saved(Other));
            if (!move)
            {
                Ok(await world.Engine.Disconnect(Other));
                Same(false, world.Pc.Attached.Contains(Other));
                Same(0, world.Debian.Rules.Count);
                continue;
            }
            Ok(await world.Engine.Move(Other, On('C', @"Store\other.vhdx")));
            Same("/script", world.Debian.Mounts[image]);
            Same(world.Debian.Info.Id, world.Data.Disks.Single(disk => disk.Image == image).DistributionId);
        }
    }

    public async Task Lost_writes_are_told_also_when_the_rest_fails()
    {
        using var world = new World();
        world.Ubuntu.LostWrites.Enqueue(["Linux could not write everything."]);
        world.Ubuntu.Busy = "bash (321)";
        var result = await world.Engine.Disconnect(Main);
        Same(true, result.Lost);
        Same(1, result.Notes.Count);
        Refused(Codes.Busy, result);
    }

    public async Task Disconnect_frees_the_name_when_the_file_is_gone()
    {
        using var world = new World();
        world.Pc.StopWsl();
        world.Pc.Files.Remove(Main);
        var result = await world.Engine.Disconnect(Main);
        Ok(result);
        Same("free", result.Names[0].State);
        Same(0, world.Ubuntu.Rules.Count);
    }

    public async Task Disconnect_without_an_answer_of_Linux_keeps_the_name_as_open_work()
    {
        using var world = new World();
        world.Pc.StopWsl();
        world.Ubuntu.Dead = true;
        var result = await world.Engine.Disconnect(Main);
        Ok(result);
        Same("unknown", result.Names[0].State);
        Same("names", world.Engine.Unfinished.Single().Step);
        world.Ubuntu.Dead = false;
        Ok(await world.Engine.Continue(result.Unfinished!.Value));
        world.Clean();
    }

    public async Task Move_copies_compares_connects_and_asks_about_the_old_file()
    {
        using var world = new World();
        var result = await world.Engine.Move(Main, Moved);
        Ok(result);
        Same("1 2 3 4 5 6 7", string.Join(' ', world.Pc.Files[Moved].Blocks));
        var saved = world.Data.Disk(Moved)!;
        Same("Work", saved.Title);
        Same(On('D', @"Backups"), saved.BackupFolder);
        Same(true, saved.Connected);
        Same(null, world.Data.Disk(Main));
        True(world.Pc.Files.ContainsKey(Main), "The old file was deleted without a yes.");
        Ok(await world.Engine.Old(result.Unfinished!.Value, true));
        True(!world.Pc.Files.ContainsKey(Main), "The old file is still there.");
        world.Clean();
        world.Healthy();
    }

    public async Task Move_on_the_same_drive_only_changes_the_name()
    {
        using var world = new World();
        string id = world.Pc.Files[Main].Id;
        Ok(await world.Engine.Move(Main, Renamed));
        Same(id, world.Pc.Files[Renamed].Id);
        True(!world.Pc.Did.Any(line => line.StartsWith("copy")), "It copied.");
        Same(true, world.Data.Disk(Renamed)!.Connected);
        world.Clean();
    }

    public async Task The_old_file_stays_when_somebody_used_it_since()
    {
        using var world = new World();
        var result = await world.Engine.Move(Main, Moved);
        world.Pc.Files[Main].Modified = DateTime.UtcNow;
        Refused(Codes.Changed, await world.Engine.Old(result.Unfinished!.Value, true));
        True(world.Pc.Files.ContainsKey(Main), "A changed file was deleted.");
        Ok(await world.Engine.Old(result.Unfinished!.Value, false));
        world.Clean();
    }

    public async Task Move_refuses_before_it_disconnects()
    {
        using var world = new World();
        world.Pc.Free['D'] = 8L << 30;
        Refused(Codes.NoRoom, await world.Engine.Move(Main, Moved));
        Refused(Codes.Exists, await world.Engine.Move(Main, Other));
        Refused(Codes.SamePlace, await world.Engine.Move(Main, Main.ToUpperInvariant().Replace(".VHDX", ".vhdx")));
        Same("/data", world.Ubuntu.Mounts[world.Pc.Files[Main].Image]);
        world.Clean();
    }

    public async Task Stop_during_a_copy_goes_on_where_it_was()
    {
        using var world = new World();
        using var stop = new CancellationTokenSource();
        var result = await world.Engine.Move(Main, Moved, step => { if (step is { Step: "copy", Done: 4L << 30 }) stop.Cancel(); }, stop.Token);
        Same(End.Stopped, result.End);
        world.Healthy();
        Ok(await world.Engine.Continue(result.Unfinished!.Value));
        True(world.Pc.Did.Contains("copy from 4"), "It began again: " + string.Join(", ", world.Pc.Did));
        Same("1 2 3 4 5 6 7", string.Join(' ', world.Pc.Files[Moved].Blocks));
    }

    public async Task A_copy_starts_again_when_the_disk_was_used_in_between()
    {
        using var world = new World();
        using var stop = new CancellationTokenSource();
        var result = await world.Engine.Move(Main, Moved, step => { if (step is { Step: "copy", Done: 4L << 30 }) stop.Cancel(); }, stop.Token);
        world.Pc.Files[Main].Blocks[0] = 100;
        world.Pc.Files[Main].Modified = DateTime.UtcNow;
        Ok(await world.Engine.Continue(result.Unfinished!.Value));
        Same("100 2 3 4 5 6 7", string.Join(' ', world.Pc.Files[Moved].Blocks));
    }

    public async Task A_wrong_copy_never_gets_the_name()
    {
        using var world = new World();
        world.Pc.BadCopy = true;
        var result = await world.Engine.Move(Main, Moved);
        Refused(Codes.Different, result);
        True(!world.Pc.Files.ContainsKey(Moved), "The wrong copy has the final name.");
        world.Healthy();
        Ok(await world.Engine.Continue(result.Unfinished!.Value));
        Same("1 2 3 4 5 6 7", string.Join(' ', world.Pc.Files[Moved].Blocks));
    }

    public async Task Check_brings_a_connected_disk_back()
    {
        using var world = new World(auto: true);
        var result = await world.Engine.Check(Main);
        Ok(result);
        Same("healthy", result.Health!.Outcome);
        Same("/data", world.Ubuntu.Mounts[world.Pc.Files[Main].Image]);
        Same(true, result.Returns);
        world.Clean();
    }

    public async Task A_disk_with_errors_stays_disconnected_until_it_is_repaired()
    {
        using var world = new World();
        world.Pc.Files[Main].Errors = true;
        var looked = await world.Engine.Check(Main);
        Same((End.Done, true, 2), (looked.End, looked.Health!.IsDamaged, looked.Health.Faults));  // Damage is an answer. The disk stays away from Linux until somebody decides.
        Same(0, world.Ubuntu.Mounts.Count);
        world.Clean();
        Refused(Codes.NeedsBackup, await world.Engine.Repair(Main));
        var result = await world.Engine.Repair(Main, accepted: true);
        Ok(result);
        Same("repaired", result.Health!.Outcome);
        world.Clean();
    }

    /// <summary>Linux notes an error while the disk is used. A check that only reads finds nothing wrong then, but the mark stays until the repair.</summary>
    public async Task An_error_that_Linux_noted_is_shown_until_the_repair()
    {
        using var world = new World();
        async Task<State> Shown() => (await world.Engine.Look()).Disks.Single(view => view.Disk.Path == Main).State;
        world.Pc.Files[Main].Marked = true;
        Same(State.HasErrors, await Shown());
        Ok(await world.Engine.Disconnect(Main));
        Same(State.HasErrors, await Shown());  // Also Windows can see it on a free disk.
        Refused(Codes.Unhealthy, await world.Engine.Enlarge(Main, 80L << 30));
        Same((true, 3L), ((await world.Engine.Check(Main)).Health!.IsDamaged, 3L));
        Ok(await world.Engine.Connect(Main, world.Ubuntu.Info.Id, "/data"));  // The files can still be read and copied.
        Same(State.HasErrors, await Shown());
        Same("repaired", (await world.Engine.Repair(Main, accepted: true)).Health!.Outcome);
        Same(State.Connected, await Shown());
        world.Clean();
    }

    public async Task Stop_does_not_reach_a_repair_that_writes()
    {
        using var world = new World();
        using var stop = new CancellationTokenSource();
        bool offered = false;
        var result = await world.Engine.Repair(Main, accepted: true, progress: step =>
        {
            if (step.Step != "repair") return;
            offered |= step.CanStop;
            stop.Cancel();
        }, cancel: stop.Token);
        Ok(result);
        Same(false, offered);
    }

    private const long Larger = 96L << 30;

    private static World WithDeletedFiles(bool auto = false)
    {
        var world = new World(auto);
        world.Pc.Files[Main].Blocks = [1, 0, 2, 3, 0, 0, 4];
        return world;
    }

    public async Task Enlarge_works_on_a_copy_and_asks_about_the_old_file()
    {
        using var world = new World(auto: true);
        string first = world.Pc.Files[Main].Id;
        var result = await world.Engine.Enlarge(Main, Larger);
        Ok(result);
        Same(Larger, result.Health!.Total);
        Same(Larger, world.Pc.Files[Main].Capacity);
        Same(Larger, world.Data.Disk(Main)!.Capacity);
        Same("/data", world.Ubuntu.Mounts[world.Pc.Files[Main].Image]);
        Same(Main, world.Ubuntu.Auto.Values.Single());
        Same(true, result.Returns);
        var asked = world.Engine.Unfinished.Single();
        Same("old", asked.Step);
        Same(first, world.Pc.Files[asked.Kept].Id);
        Same(64L << 30, world.Pc.Files[asked.Kept].Capacity);
        Same(State.Connected, (await world.Engine.Look()).Disks.Single(view => view.Disk.Path == Main).State);
        Ok(await world.Engine.Old(asked.Id, true));
        Same(2, world.Pc.Files.Count);
        world.Clean();
    }

    public async Task Compact_gives_back_what_Linux_does_not_use()
    {
        foreach (bool copy in new[] { true, false })
        {
            using var world = WithDeletedFiles();
            var result = await world.Engine.Compact(Main, copy, accepted: true);
            Ok(result);
            Same("trimmed", result.Health!.Outcome);
            Same("1 2 3 4", string.Join(' ', world.Pc.Files[Main].Blocks));
            Same("/data", world.Ubuntu.Mounts[world.Pc.Files[Main].Image]);
            Same(copy ? 1 : 0, world.Engine.Unfinished.Length);
            if (copy) Same("1 0 2 3 0 0 4", string.Join(' ', world.Pc.Files[world.Engine.Unfinished[0].Kept].Blocks));
        }
    }

    public async Task Without_room_for_a_copy_a_backup_or_a_yes_is_needed()
    {
        using var world = new World();
        world.Pc.Free['C'] = 8L << 30;
        var refused = await world.Engine.Enlarge(Main, Larger);
        Refused(Codes.NeedsBackup, refused);
        Same(((7L + 5) << 30).ToString(), refused.Facts!["needed"]);
        Refused(Codes.NoRoom, await world.Engine.Enlarge(Main, Larger, onCopy: true));
        Same("/data", world.Ubuntu.Mounts[world.Pc.Files[Main].Image]);
        string file = world.Pc.Files[Main].Id;
        Ok(await world.Engine.Enlarge(Main, Larger, accepted: true));
        Same(file, world.Pc.Files[Main].Id);
        Same(Larger, world.Pc.Files[Main].Capacity);
        world.Clean();
    }

    public async Task Enlarge_refuses_what_is_no_larger_size()
    {
        using var world = new World();
        foreach (long size in new[] { 0, 32L << 30, Larger + 1, 65L << 40 }) Refused(Codes.Size, await world.Engine.Enlarge(Main, size));
        Refused(Codes.Size, await world.Engine.Enlarge(Other, 64L << 30));
        Same(0, world.Pc.Did.Count);
        // Only Linux could say it for a connected disk. So it is looked at, and the disk comes back unchanged.
        Refused(Codes.Size, await world.Engine.Enlarge(Main, 64L << 30));
        Same("/data", world.Ubuntu.Mounts[world.Pc.Files[Main].Image]);
        Same(false, world.Pc.Did.Any(what => what.StartsWith("copy")));
        world.Clean();
    }

    public async Task A_disk_that_Linux_does_not_use_whole_can_be_finished()
    {
        foreach (var path in new[] { Main, Other })
        {
            using var world = new World();
            world.Pc.Files[path].Filesystem = 32L << 30;
            Ok(await world.Engine.Enlarge(path, 64L << 30, onCopy: false, accepted: true));
            Same(null, world.Pc.Files[path].Filesystem);
            world.Clean();
        }
    }

    public async Task Damage_that_needs_a_decision_leaves_the_disk_disconnected()
    {
        using var world = new World();
        world.Pc.Files[Main].NeedsDecision = true;
        world.Data.Write(new Work(Guid.NewGuid(), Kind.Enlarge, "change", DateTimeOffset.UtcNow, world.Pc.Files[Main].Image, Main, 64L << 30)
        {
            FileId = world.Pc.Files[Main].Id, Distribution = world.Ubuntu.Info.Id, Folder = "/data", Connect = true, Wanted = Larger
        });
        world.Pc.StopWsl();
        world.Ubuntu.Rules.Clear();
        world.Pc.Files[Main].Errors = true;
        Refused(Codes.Unhealthy, await world.Engine.Continue(world.Engine.Unfinished.Single().Id));
        Same(false, world.Data.Disk(Main)!.Connected);
        Same(0, world.Ubuntu.Mounts.Count);
        world.Clean();
    }

    public async Task A_disk_that_was_not_connected_stays_so()
    {
        using var world = new World();
        Ok(await world.Engine.Enlarge(Other, Larger));
        Same(false, world.Data.Disk(Other)!.Connected);
        Same(false, world.Pc.Attached.Contains(Other));
        Same(Larger, world.Data.Disk(Other)!.Capacity);
        Ok(await world.Engine.Old(world.Engine.Unfinished.Single().Id, false));
        world.Clean();
    }

    public async Task A_disk_with_errors_is_found_before_a_copy_or_a_change()
    {
        foreach (bool copy in new[] { true, false })
        {
            using var world = new World();
            world.Pc.Files[Main].Errors = true;
            Refused(Codes.Unhealthy, await world.Engine.Enlarge(Main, Larger, copy, accepted: true));
            Same(64L << 30, world.Pc.Files[Main].Capacity);
            Same(false, world.Pc.Did.Any(what => what.StartsWith("copy") || what.StartsWith("enlarge")));
            world.Clean();
        }
    }

    public async Task When_Windows_refuses_the_disk_comes_back_by_itself()
    {
        foreach (bool copy in new[] { true, false })
            foreach (bool larger in new[] { true, false })
            {
                using var world = new World(auto: true);
                world.Pc.RefusesSize = true;
                Refused(Codes.Other, larger ? await world.Engine.Enlarge(Main, Larger, copy, true) : await world.Engine.Compact(Main, copy, true));
                Same("/data", world.Ubuntu.Mounts[world.Pc.Files[Main].Image]);
                Same(Main, world.Ubuntu.Auto.Values.Single());
                Same(64L << 30, world.Data.Disk(Main)!.Capacity);
                world.Clean();
            }
    }

    public async Task A_change_starts_again_when_the_disk_was_used_in_between()
    {
        // Stopped in the middle of the copy, and with a complete copy that is about to be changed.
        foreach (bool complete in new[] { false, true })
        {
            using var world = new World();
            using var stop = new CancellationTokenSource();
            int attached = 0;
            var result = await world.Engine.Compact(Main, progress: step =>
            {
                if (complete ? step.Step == "attach" && ++attached == 2 : step.Step == "copy" && step.Done == 6L << 30) stop.Cancel();
            }, cancel: stop.Token);
            Same(End.Stopped, result.End);
            Same(complete ? "change" : "copy", world.Engine.Unfinished.Single().Step);
            world.Pc.Files[Main].Blocks[2] = 33;
            world.Pc.Files[Main].Modified = world.Pc.Files[Main].Modified.AddMinutes(1);
            Ok(await world.Engine.Continue(result.Unfinished!.Value));
            Same("1 2 33 4 5 6 7", string.Join(' ', world.Pc.Files[Main].Blocks));
        }
    }

    public async Task Two_operations_never_share_a_disk()
    {
        using var world = new World();
        Task<Result>? second = null, third = null;
        Ok(await world.Engine.Move(Main, Moved, step =>
        {
            if (step.Step != "copy" || second is not null) return;
            second = world.Engine.Connect(Main, world.Ubuntu.Info.Id, "/data");
            third = world.Engine.Connect(Other, world.Ubuntu.Info.Id, "/other");
            second.Wait();  // It gets its answer while the first one still works.
        }));
        var refused = await second!;
        Refused(Codes.Working, refused);
        Same("move", refused.Facts!["kind"]);
        Ok(await third!);
    }

    /// <summary>Somebody starts the app twice, or an earlier one still works. Both have the same Data folder.</summary>
    public async Task Two_programs_never_share_a_disk()
    {
        using var world = new World();
        var other = new Engine(world.Pc, world.Pc, world.Folder);
        Task<Result>? connect = null, free = null;
        Task<Overview>? look = null;
        Work[]? unfinished = null;
        string? forget = null;
        Ok(await world.Engine.Move(Main, Moved, step =>
        {
            if (step.Step != "copy" || connect is not null) return;
            unfinished = other.Unfinished;
            connect = other.Connect(Main, world.Ubuntu.Info.Id, "/data");
            free = other.Connect(Other, world.Ubuntu.Info.Id, "/other");
            look = other.Look();
            try { other.Forget(Main); } catch (Refusal refusal) { forget = refusal.Code; }
            Task.WaitAll(connect, look);
        }));
        Same(0, unfinished!.Length);
        Refused(Codes.Working, await connect!);
        Same("move", (await connect!).Facts!["kind"]);
        Same(Codes.Working, forget);
        Ok(await free!);
        Same(State.Working, (await look!).Disks.Single(view => view.Disk.Title == "Work").State);
        // Now it is finished, and the other program may ask the question.
        Ok(await other.Old(other.Unfinished.Single().Id, true));
        Same(0, world.Engine.Unfinished.Length);
        world.Clean();
    }

    /// <summary>Both programs show the same unfinished work. One goes on with it, and then the other one is told to do it too.</summary>
    public async Task Work_that_another_program_finished_is_not_done_again()
    {
        using var world = new World();
        world.Pc.CutAt = world.Pc.Actions + 9;
        await world.Engine.Move(Main, Moved);
        world.Restart(false);
        var left = world.Engine.Unfinished.Single();
        var other = new Engine(world.Pc, world.Pc, world.Folder);
        Task<Result>? second = null, undo = null;
        Ok(await world.Engine.Continue(left.Id, step =>
        {
            if (step.Step != "copy" || second is not null) return;
            second = other.Continue(left.Id);
            undo = other.Undo(left.Id);
            Task.WaitAll(second, undo);
        }));
        Refused(Codes.Working, await second!);
        Refused(Codes.Working, await undo!);
        Refused(Codes.NotAsked, await other.Undo(left.Id));
        Ok(await world.Engine.Old(left.Id, true));
        Refused(Codes.NotAsked, await other.Continue(left.Id));
        Refused(Codes.NotAsked, await other.Old(left.Id, true));
        world.Healthy();
        world.Clean();
    }

    /// <summary>The other program finishes the work in the moment between the click and the lock.</summary>
    public async Task Work_that_ends_right_before_the_lock_is_not_done_again()
    {
        using var world = new World();
        world.Pc.CutAt = world.Pc.Actions + 9;
        await world.Engine.Move(Main, Moved);
        world.Restart(false);
        var left = world.Engine.Unfinished.Single();
        var other = new Engine(world.Pc, world.Pc, world.Folder);
        world.Data.OnHold = () =>
        {
            world.Data.OnHold = null;
            Ok(other.Undo(left.Id).GetAwaiter().GetResult());
        };
        Refused(Codes.NotAsked, await world.Engine.Continue(left.Id));
        Same(true, world.Data.Disk(Main)!.Connected);
        world.Healthy();
        world.Clean();
    }

    public async Task A_name_that_was_left_over_is_freed_without_taking_the_disk_from_its_new_place()
    {
        using var world = new World();
        var image = world.Pc.Files[Main].Image;
        world.Pc.StopWsl();
        world.Ubuntu.Dead = true;
        Ok(await world.Engine.Disconnect(Main));
        Ok(await world.Engine.Connect(Main, world.Debian.Info.Id, "/there"));
        var left = world.Engine.Unfinished.Single();
        Same("names", left.Step);
        Refused(Codes.Start, await world.Engine.Continue(left.Id));
        world.Ubuntu.Dead = false;
        Ok(await world.Engine.Continue(left.Id));
        Same("/there", world.Debian.Mounts[image]);
        Same(true, world.Data.Disk(Main)!.Connected);
        Same(0, world.Ubuntu.Rules.Count);
        world.Clean();
    }

    public async Task A_name_that_was_left_over_is_settled_when_the_disk_is_connected_there_again()
    {
        using var world = new World();
        world.Pc.StopWsl();
        world.Ubuntu.Dead = true;
        Ok(await world.Engine.Disconnect(Main));
        world.Ubuntu.Dead = false;
        Ok(await world.Engine.Connect(Main, world.Ubuntu.Info.Id, "/data"));
        world.Clean();
    }

    /// <summary>Disconnected, but Auto-mount brings it back at the next real start of WSL. Whatever is done with the file in between, only the file in the list may come back.</summary>
    public async Task Auto_mount_never_brings_back_an_old_file()
    {
        var changes = new (string Name, Func<World, Task<Result>> Act)[]
        {
            ("move", world => world.Engine.Move(Main, Moved)), ("rename", world => world.Engine.Move(Main, Renamed)),
            ("enlarge", world => world.Engine.Enlarge(Main, 96L << 30, true)), ("compact", world => world.Engine.Compact(Main, true))
        };
        foreach (var (name, act) in changes)
        {
            using var world = new World(true);
            Same(true, (await world.Engine.Disconnect(Main)).Returns);
            Ok(await act(world));
            world.Pc.StopWsl();
            world.Pc.Open(world.Ubuntu);
            var entry = world.Data.Disks.Single(disk => disk.Title == "Work");
            Same($"{name}: {entry.Path} {entry.FileId}", $"{name}: {string.Join(' ', world.Pc.Attached.Select(path => $"{path} {world.Pc.Files[path].Id}"))}");
        }
    }

    private static readonly string Backups = On('D', @"Backups");

    public async Task A_backup_is_an_exact_copy_that_describes_itself()
    {
        using var world = new World(true);
        var result = await world.Engine.Backup(Main, Backups);
        Ok(result);
        var row = result.Backup!;
        Same("1 2 3 4 5 6 7", string.Join(' ', world.Pc.Files[row.Output].Blocks));
        Same((Main, "Verified", Pc.Sum(world.Pc.Files[Main]), "/data", "Work"), (row.Source, row.Status, row.Hash, row.Mount, row.Title));
        Same(true, world.Pc.Texts[row.Output].Contains(row.Hash!));
        True(!world.Pc.Texts[row.Output].Contains("Disks"), "The description names a place on Windows.");
        // The disk is connected again as before.
        Same("/data", world.Ubuntu.Mounts[world.Pc.Files[Main].Image]);
        Same(Main, world.Ubuntu.Auto.Values.Single());
        Same(("", null), world.Engine.Backups().Select(view => (view.Code, view.Covers)).Single());
        Ok(await world.Engine.Disconnect(Main));
        Same(false, world.Engine.Backups().Single().Covers);
        world.Clean();
        // It is never used as a disk.
        Refused(Codes.Protected, await world.Engine.Connect(row.Output, world.Ubuntu.Info.Id, "/copy"));
        try { world.Engine.Add(row.Output); True(false, "A backup is in the list of disks."); } catch (Refusal refusal) { Same(Codes.Protected, refusal.Code); }
    }

    public async Task A_backup_that_still_covers_the_disk_is_enough_for_a_repair()
    {
        using var world = new World();
        Refused(Codes.NeedsBackup, await world.Engine.Repair(Main));
        Ok(await world.Engine.Backup(Main, Backups, next: Next.Leave));
        Same(true, world.Engine.IsCovered(Main));
        Ok(await world.Engine.Repair(Main, distribution: world.Ubuntu.Info.Id));
        // The repair used the disk, so the backup is older now.
        Same(false, world.Engine.IsCovered(Main));
        Refused(Codes.NeedsBackup, await world.Engine.Compact(Main, onCopy: false));
    }

    public async Task A_backup_that_another_program_has_open_stays_what_it_was()
    {
        using var world = new World();
        var row = (await world.Engine.Backup(Main, Backups)).Backup!;
        world.Pc.Taken.Add(row.Output);
        Same(Codes.InUse, world.Engine.Backups().Single().Code);
        Refused(Codes.InUse, await world.Engine.Verify(row.Output));
        world.Pc.Taken.Clear();
        var view = world.Engine.Backups().Single();
        Same(("", "Verified"), (view.Code, view.Record.Status));
        world.Clean();
    }

    public async Task Verify_notices_a_damaged_backup()
    {
        using var world = new World();
        var row = (await world.Engine.Backup(Main, Backups)).Backup!;
        Ok(await world.Engine.Verify(row.Output));
        world.Pc.Files[row.Output].Blocks[2] = 77;  // Date and size stay the same.
        Same("", world.Engine.Backups().Single().Code);
        Refused(Codes.Different, await world.Engine.Verify(row.Output));
        var view = world.Engine.Backups().Single();
        Same((Codes.Unverified, "Verification failed", true), (view.Code, view.Record.Status, view.Record.LastVerified is not null));
        world.Pc.Files.Remove(Main);
        world.Pc.StopWsl();
        Refused(Codes.Damaged, await world.Engine.PutBack(row.Output, Main));
        True(!world.Pc.Files.ContainsKey(Main), "A damaged backup was put back.");
        world.Clean();
    }

    public async Task The_wish_to_come_back_survives_while_the_disk_is_away()
    {
        foreach (bool wish in new[] { true, false })
        {
            using var world = new World(wish);
            async Task<bool?> Said() => (await world.Engine.Look()).Disks[0].Returns;
            Same(wish, await Said());
            Ok(await world.Engine.Disconnect(Main, stay: true));
            Same(0, world.Ubuntu.Auto.Count);  // Nothing in Linux brings it back.
            Same(wish, await Said());
            Ok(await world.Engine.Disconnect(Main, stay: true));  // Once more, and Linux knows nothing about it by now.
            Same(wish, await Said());
            Ok(await world.Engine.Connect(Main, world.Ubuntu.Info.Id, "/data"));
            Same((wish, wish ? 1 : 0), (await Said(), world.Ubuntu.Auto.Count));
            // The person changes the mind while it is away. No Linux has to run for a yes.
            Ok(await world.Engine.Disconnect(Main, stay: true));
            world.Pc.StopWsl();
            Ok(await world.Engine.SetAuto(Main, true));
            Same(false, world.Ubuntu.Running);
            Same(true, await Said());
            Ok(await world.Engine.SetAuto(Main, false));
            Same(false, await Said());
            Ok(await world.Engine.SetAuto(Main, true));
            Ok(await world.Engine.Connect(Main, world.Ubuntu.Info.Id, "/data"));
            Same(1, world.Ubuntu.Auto.Count);
            // What somebody says at the connection counts more, and a script that changes it in Linux is right too.
            Ok(await world.Engine.Disconnect(Main, stay: true));
            Ok(await world.Engine.Connect(Main, world.Ubuntu.Info.Id, "/data", auto: false));
            Same(false, await Said());
            Ok(await world.Engine.Disconnect(Main, stay: true));
            world.Engine.Forget(Main);
            Same(null, world.Data.Returns(world.Pc.Files[Main].Image));
        }
    }

    /// <summary>The person said no while the disk was connected, and then a script took it away. What was said before that is no longer true.</summary>
    public async Task An_old_wish_does_not_come_back_after_a_script()
    {
        using var world = new World(true);
        Ok(await world.Engine.Disconnect(Main, stay: true));
        Ok(await world.Engine.Connect(Main, world.Ubuntu.Info.Id, "/data"));
        Ok(await world.Engine.SetAuto(Main, false));
        var image = world.Pc.Files[Main].Image;
        world.Pc.Attached.Remove(Main);
        world.Ubuntu.Mounts.Remove(image);
        world.Ubuntu.Rules.Remove(image);
        True((await world.Engine.Look()).Disks[0].Returns != true, "It would come back although the person said no.");
    }

    /// <summary>What the list of places offers, the move accepts. What it calls too small, the move refuses.</summary>
    public async Task Places_follow_the_same_rule_as_the_moves()
    {
        const long GiB = 1L << 30;
        long file; using (var world = new World()) file = world.Pc.Read(Main).Length;
        foreach (long more in new[] { 0, -1 })
        {
            using var world = new World();
            world.Pc.Free['E'] = file + 5 * GiB + more;
            var places = await world.Engine.Places(Main);
            Same((3L, 7 * GiB, file), (places.Files, places.Bytes, places.FileBytes));
            Same($"{Main[..1] switch { "C" => "D", _ => "C" }} 0, E {-more}", string.Join(", ", places.All.Where(place => place.Disk is null).Select(place => $"{place.Path[..1]} {place.Missing}")));
            var moved = await world.Engine.Move(Main, On('E', @"Disks\moved.vhdx"));
            Same(more == 0 ? "Done " : "Refused no-room", $"{moved.End} {moved.Code}");
        }
        using (var world = new World())
        {
            Same(0, (await world.Engine.Places(Main)).All.Count(place => place.Disk is not null));  // The other disk is not connected, so nobody knows its room.
            Ok(await world.Engine.Connect(Other, world.Ubuntu.Info.Id, "/other"));
            Place Seen(WslDisks.Places places) => places.All.Single(place => place.Disk?.Disk.Path == Other);
            var other = Seen(await world.Engine.Places(Main));
            Same((false, 0L), (other.IsEmpty, other.Missing));
            world.Pc.Files[Other].Entries = [];
            Same(true, Seen(await world.Engine.Places(Main)).IsEmpty);
            // The disk has room, but the drive under its file has not.
            world.Pc.Free[Other[0]] = 5 * GiB + (64L << 20) + 7 * GiB;
            Same(0L, Seen(await world.Engine.Places(Main)).Missing);
            world.Pc.Free[Other[0]]--;
            Same(1L, Seen(await world.Engine.Places(Main)).Missing);
            world.Pc.Files[Other].Marked = true;  // Nobody moves files to a disk with errors.
            Same(0, (await world.Engine.Places(Main)).All.Count(place => place.Disk is not null));
        }
    }

    public async Task After_a_restart_every_disk_is_back_where_it_was()
    {
        using var world = new World(true);
        Ok(await world.Engine.Connect(Other, world.Debian.Info.Id, "/other", auto: false));  // Linux itself brings back only the first one.
        world.Ubuntu.LostWrites.Enqueue(["Input/output error"]);
        world.Pc.Did.Clear();
        var steps = new List<string>();
        var back = await world.Engine.Restart(step => steps.Add(step.Step));
        True(back.Ok, string.Join(", ", back.Disks.Select(item => $"{item.Disk.Path} {item.Result.End} {item.Result.Code}")));
        Same("look write unsure stop back back", string.Join(' ', steps));
        Same(Main, string.Join(", ", back.Unconfirmed.Select(disk => disk.Path)));  // Linux could not write everything there, and the person hears it.
        Same("/data True, /other False", $"{world.Ubuntu.Mounts.Values.Single()} {world.Ubuntu.Auto.Count == 1}, {world.Debian.Mounts.Values.Single()} {world.Debian.Auto.Count == 1}");
        Same(1, world.Pc.Did.Count(what => what == "stop WSL"));
        world.Healthy();
        world.Clean();
    }

    public async Task A_restart_ends_nothing_while_work_runs_and_says_what_did_not_come_back()
    {
        using var world = new World();
        using (world.Data.Hold(Other))
        {
            var refused = await world.Engine.Restart();
            Same((End.Refused, Codes.Working, true), (refused.Result.End, refused.Result.Code, world.Ubuntu.Running));
        }
        using (var stop = new CancellationTokenSource())
        {
            var stopped = await world.Engine.Restart(step => { if (step.Step == "write") stop.Cancel(); }, stop.Token);
            Same((End.Stopped, true), (stopped.Result.End, world.Ubuntu.Running));
        }
        world.Pc.RefusesStop = true;
        Same(Codes.NotStopped, (await world.Engine.Restart()).Result.Code);
        world.Pc.RefusesStop = false;
        Ok(await world.Engine.Connect(Other, world.Ubuntu.Info.Id, "/other"));
        world.Pc.OpenInWindows.Add(Other);
        world.Pc.Attached.Remove(Other);
        var back = await world.Engine.Restart();
        Same((true, false), (back.Result.Ok, back.Ok));
        Same("Done, Refused open-in-windows", string.Join(", ", back.Disks.Select(item => $"{item.Result.End} {item.Result.Code}".Trim())));
        Same("/data", world.Ubuntu.Mounts.Values.Single());
    }

    public async Task It_says_when_WSL_is_missing()
    {
        using var world = new World();
        Same(WslState.Ready, (await world.Engine.Look()).Wsl);
        world.Pc.State = WslState.Missing;
        Same(WslState.Missing, (await world.Engine.Look()).Wsl);
        world.Pc.Gets = null;
        Refused(Codes.NoWslCame, await world.Engine.GetWsl());
        world.Pc.Gets = WslState.NeedsRestart;
        Ended(await world.Engine.GetWsl());
        Same(WslState.NeedsRestart, (await world.Engine.Look()).Wsl);
    }

    public async Task An_empty_disk_takes_over_the_wish_of_a_disk_that_is_away()
    {
        using var world = new World(true);
        world.Pc.Files[Other].Entries = [];
        Ok(await world.Engine.Disconnect(Main, stay: true));
        Ok(await world.Engine.MoveAll(Main, Other, ""));
        Same(true, (await world.Engine.Look()).Disks.Single(view => view.Disk.Path == Other).Returns);
    }

    public async Task A_disk_that_is_still_there_steps_aside_for_its_backup()
    {
        foreach (bool wasConnected in new[] { true, false })
        {
            using var world = new World(true);
            var row = (await world.Engine.Backup(Main, Backups)).Backup!;
            if (!wasConnected) Ok(await world.Engine.Disconnect(Main));
            world.Pc.Files[Main].Blocks = [1, 2];
            world.Pc.Files[Main].Capacity = 96L << 30;  // It was enlarged since, and the backup has the size of that day.
            string today = world.Pc.Files[Main].Id;
            int from = world.Pc.Did.Count;
            var result = await world.Engine.PutBack(row.Output, Main);
            Ok(result);
            Same((Main, "Work", "/data", wasConnected, 64L << 30), (result.Disk!.Path, result.Disk.Title, result.Disk.Mount, result.Disk.Connected, result.Disk.Capacity));
            Same("1 2 3 4 5 6 7", string.Join(' ', world.Pc.Files[Main].Blocks));
            var did = world.Pc.Did.Skip(from).ToList();
            if (wasConnected) True(did.FindLastIndex(what => what.StartsWith("copy")) < did.FindIndex(what => what.StartsWith("detach")), "It was disconnected before the copy was complete: " + string.Join(", ", did));
            var work = world.Engine.Unfinished.Single();
            Same(today, world.Pc.Files[work.Kept].Id);
            Same("1 2", string.Join(' ', world.Pc.Files[work.Kept].Blocks));
            Ok(await world.Engine.Old(work.Id, true));
            Same(false, world.Pc.Files.ContainsKey(work.Kept));
            world.Clean();
        }
    }

    public async Task Nothing_changes_when_a_backup_cannot_take_the_place_of_its_disk()
    {
        using var world = new World(true);
        var row = (await world.Engine.Backup(Main, Backups)).Backup!;
        var disk = world.Pc.Files[Main];
        async Task Stays(string code, string backup, string path)
        {
            Refused(code, await world.Engine.PutBack(backup, path));
            Same((true, disk.Id), (world.Pc.Attached.Contains(Main), world.Pc.Files[Main].Id));
            world.Clean();
        }
        await Stays(Codes.Twin, row.Output, Moved);
        await Stays(Codes.Exists, row.Output, Other);  // That is another disk.
        world.Pc.Free['C'] = 5L << 30;
        await Stays(Codes.NoRoom, row.Output, Main);
        world.Pc.Free['C'] = 500L << 30;
        world.Pc.Files[row.Output].Blocks[3] = 99;  // The drive with the backup lost something.
        await Stays(Codes.Damaged, row.Output, Main);
        world.Pc.Files[row.Output].Blocks[3] = 4;
        // Another file at this place is not the disk that the person knows.
        Ok(await world.Engine.Disconnect(Main));
        world.Pc.Files.Remove(Main);
        world.Add(Main, [5]);
        Refused(Codes.Changed, await world.Engine.PutBack(row.Output, Main));
        Same("5", string.Join(' ', world.Pc.Files[Main].Blocks));
    }

    public async Task A_backup_stays_while_it_is_put_back()
    {
        using var world = new World();
        var row = (await world.Engine.Backup(Main, Backups)).Backup!;
        world.Pc.CutAt = world.Pc.Actions + 6;
        await world.Engine.PutBack(row.Output, Main);
        world.Restart(false);
        var open = world.Engine.Unfinished.Single();
        Same(open.Id, (await world.Engine.DeleteBackup(row.Output)).Unfinished);
        True(world.Pc.Files.ContainsKey(row.Output), "The backup was deleted.");
        Ok(await world.Engine.Continue(open.Id));
        Ok(await world.Engine.DeleteBackup(row.Output));
    }

    public async Task A_missing_disk_is_put_back_with_its_row()
    {
        foreach (var to in new[] { Main, Moved })
            foreach (bool wasConnected in new[] { false, true })
            {
                using var world = new World(true);
                var row = (await world.Engine.Backup(Main, Backups)).Backup!;
                Refused(Codes.Twin, await world.Engine.PutBack(row.Output, Moved));
                if (!wasConnected) Ok(await world.Engine.Disconnect(Main));
                world.Pc.StopWsl();
                world.Pc.Files.Remove(Main);
                var result = await world.Engine.PutBack(row.Output, to);
                Ok(result);
                Same((to, "Work", "/data", world.Ubuntu.Info.Id), (result.Disk!.Path, result.Disk.Title, result.Disk.Mount, result.Disk.DistributionId));
                Same("1 2 3 4 5 6 7", string.Join(' ', world.Pc.Files[to].Blocks));
                Same("1 2 3 4 5 6 7", string.Join(' ', world.Pc.Files[row.Output].Blocks));
                world.Clean();
                // With Auto-mount it comes back from its new place.
                world.Pc.StopWsl();
                world.Pc.Open(world.Ubuntu);
                Same(to, string.Join(' ', world.Pc.Attached));
            }
    }

    public async Task Backups_are_found_without_any_list()
    {
        using var world = new World();
        var row = (await world.Engine.Backup(Main, Backups)).Backup!;
        world.Pc.StopWsl();
        world.Pc.Files.Remove(Main);
        string fresh = Directory.CreateTempSubdirectory("engine-").FullName;
        try
        {
            var engine = new Engine(world.Pc, world.Pc, fresh);
            var found = engine.FindBackups(Backups).Single();
            Same((Codes.Unverified, "Work", "/data", row.Hash), (found.Code, found.Record.Title, found.Record.Mount, found.Record.Hash));
            Same(0, engine.FindBackups(Backups).Length);
            Ok(await engine.Verify(row.Output));
            Same("", engine.Backups().Single().Code);
            var disk = (await engine.PutBack(row.Output, Main)).Disk!;
            Same(("Work", "/data"), (disk.Title, disk.Mount));
            Ok(await engine.Connect(Main, world.Ubuntu.Info.Id, disk.Mount!));
            Ok(await engine.DeleteBackup(row.Output));
            Same((false, 0, 0), (world.Pc.Files.ContainsKey(row.Output), world.Pc.Texts.Count, engine.Backups().Length));
        }
        finally { Directory.Delete(fresh, true); }
    }

    private static readonly string Twin = On('D', @"Store\second.vhdx"), Zip = On('D', @"Old\work.zip");

    public async Task A_clone_can_be_connected_beside_its_disk()
    {
        foreach (bool isConnected in new[] { true, false })
        {
            using var world = new World(true);
            if (!isConnected) Ok(await world.Engine.Disconnect(Main));
            var source = world.Pc.Files[Main];
            var before = (source.Image, source.Uuid, source.Id, source.Modified);
            var result = await world.Engine.Clone(Main, Twin, "Second");
            Ok(result);
            Same((Twin, "Second", null, false), (result.Disk!.Path, result.Disk.Title, result.Disk.Mount, result.Disk.Connected));
            var made = world.Pc.Files[Twin];
            Same("1 2 3 4 5 6 7", string.Join(' ', made.Blocks));
            True(made.Image != source.Image && made.Uuid != source.Uuid, "The clone has an ID of the disk.");
            Same((made.Image, made.Uuid), (result.Disk.Image, result.Disk.Uuid));
            if (!isConnected) Same(before, (source.Image, source.Uuid, source.Id, source.Modified));
            Same(isConnected, world.Pc.Attached.Contains(Main));
            world.Clean();
            Ok(await world.Engine.Connect(Main, world.Ubuntu.Info.Id, "/data"));
            Ok(await world.Engine.Connect(Twin, world.Ubuntu.Info.Id, "/second"));
            Same(("/data", "/second"), (world.Ubuntu.Mounts[source.Image], world.Ubuntu.Mounts[made.Image]));
            world.Healthy();
        }
    }

    public async Task A_backup_can_become_a_disk_beside_the_original()
    {
        using var world = new World();
        var row = (await world.Engine.Backup(Main, Backups)).Backup!;
        Ok(await world.Engine.Clone(row.Output, Twin, distribution: world.Ubuntu.Info.Id));
        Same(true, world.Pc.Attached.Contains(Main));
        Same("", world.Engine.Backups().Single().Code);
        Ok(await world.Engine.Connect(Twin, world.Ubuntu.Info.Id, "/second"));
        world.Healthy();
        world.Clean();
        // A damaged backup makes no disk.
        world.Pc.Files[row.Output].Blocks[3] = 77;
        Refused(Codes.Damaged, await world.Engine.Clone(row.Output, On('D', @"Store\third.vhdx"), distribution: world.Ubuntu.Info.Id));
        True(!world.Pc.Files.ContainsKey(On('D', @"Store\third.vhdx")), "A damaged backup became a disk.");
        world.Clean();
    }

    public async Task A_clone_that_Linux_refuses_leaves_everything_as_it_was()
    {
        using var world = new World(true);
        world.Pc.Files[Main].Errors = true;
        Refused(Codes.Unhealthy, await world.Engine.Clone(Main, Twin));
        Same((false, 2), (world.Pc.Files.ContainsKey(Twin), world.Pc.Files.Keys.Count(path => !path.Contains("session"))));
        Same("/data", world.Ubuntu.Mounts[world.Pc.Files[Main].Image]);
        world.Healthy();
        world.Clean();
    }

    public async Task A_ZIP_backup_of_an_earlier_version_is_found_and_put_back()
    {
        foreach (bool isDamaged in new[] { false, true })
        {
            using var world = new World();
            Ok(await world.Engine.Disconnect(Main));
            var disk = world.Pc.Files[Main];
            world.Pc.Files[Zip] = disk.Copy(world.Pc.NewId());
            world.Pc.Texts[Zip] = new BackupNote(BackupNote.Format, Guid.NewGuid(), DateTimeOffset.UtcNow, disk.Image, disk.Uuid, disk.Capacity, world.Pc.Read(Main).Length, Pc.Sum(disk), "Work", "/data", default).Text();
            if (isDamaged) world.Pc.Files[Zip].Blocks[1] = 77;
            var found = world.Engine.FindBackups(On('D', @"Old")).Single();
            Same((Codes.Unverified, false), (found.Code, found.Covers));
            if (isDamaged) Refused(Codes.Different, await world.Engine.Verify(Zip)); else Ok(await world.Engine.Verify(Zip));
            world.Pc.StopWsl();
            world.Pc.Files.Remove(Main);
            var result = await world.Engine.PutBack(Zip, Main);
            if (isDamaged)
            {
                Refused(Codes.Damaged, result);
                True(!world.Pc.Files.ContainsKey(Main), "A damaged backup was put back.");
                continue;
            }
            Ok(result);
            Same(("Work", "/data"), (result.Disk!.Title, result.Disk.Mount));
            Ok(await world.Engine.Connect(Main, world.Ubuntu.Info.Id, "/data"));
            Same(End.Refused, (await world.Engine.Connect(Zip, world.Ubuntu.Info.Id, "/zip")).End);
            Ok(await world.Engine.Clone(Zip, Twin, distribution: world.Ubuntu.Info.Id));
            world.Healthy();
            world.Clean();
        }
    }

    private static string Files(World world, string path) => string.Join(' ', world.Pc.Files[path].Entries.Order());

    public async Task Files_are_copied_between_disks_that_are_connected_or_not()
    {
        foreach (bool isConnected in new[] { true, false })
            foreach (string folder in new[] { "new", "" })
            {
                using var world = new World();
                if (!isConnected) Ok(await world.Engine.Disconnect(Main));
                var result = await world.Engine.CopyFiles(Main, Other, new(folder));
                Ok(result);
                Same((3L, folder), (result.Copied!.Files, result.Copied.Folder));
                Same(folder == "" ? "mine one three two" : "mine new/one new/three new/two", Files(world, Other));
                Same("one three two", Files(world, Main));
                // WSL had the other one only for this work.
                Same(isConnected ? Main : "", string.Join(' ', world.Pc.Attached));
                Same((0, 0), (world.Pc.Files[Other].Open.Count, world.Pc.Files[Other].Noted.Count));
                world.Clean();
                world.Healthy();
            }
    }

    public async Task Copying_files_refuses_before_anything_is_begun()
    {
        using var world = new World();
        Refused(Codes.Twin, await world.Engine.CopyFiles(Main, Main, new("new")));
        world.Pc.Files[Other].Entries.Add("two");
        Refused("conflict", await world.Engine.CopyFiles(Main, Other, new(Picks: ["two"])));
        Refused("conflict", await world.Engine.CopyFiles(Main, Other));
        world.Pc.Free['C'] = 1;
        Refused("hostspace", await world.Engine.CopyFiles(Main, Other, new("new")));
        Same(("mine two", Main), (Files(world, Other), string.Join(' ', world.Pc.Attached)));
        world.Clean();
        world.Pc.Free['C'] = 900L << 30;
        world.Pc.Texts[Other] = "a backup";
        Refused(Codes.Protected, await world.Engine.CopyFiles(Main, Other, new("new")));
    }

    public async Task Stopped_copying_of_files_goes_on_where_it_was_or_leaves_nothing()
    {
        foreach (bool undo in new[] { false, true })
        {
            using var world = new World();
            using var stop = new CancellationTokenSource();
            var result = await world.Engine.CopyFiles(Main, Other, new("new"), null, step => { if (step is { Step: "files", Done: 2 }) stop.Cancel(); }, stop.Token);
            Same(End.Stopped, result.End);
            Same((Main, 1), (string.Join(' ', world.Pc.Attached), world.Pc.Files[Other].Open.Count));
            // Both files belong to the open work.
            Refused(Codes.Unfinished, await world.Engine.Connect(Other, world.Ubuntu.Info.Id, "/other"));
            Ok(await (undo ? world.Engine.Undo(result.Unfinished!.Value) : world.Engine.Continue(result.Unfinished!.Value)));
            Same(undo ? "mine" : "mine new/one new/three new/two", Files(world, Other));
            Same(undo ? 2 : 3, world.Pc.Did.Count(line => line.StartsWith("copy file ")));
            Same((0, 0, Main), (world.Pc.Files[Other].Open.Count, world.Pc.Files[Other].Noted.Count, string.Join(' ', world.Pc.Attached)));
            world.Clean();
        }
    }

    public async Task Everything_moves_to_an_empty_disk_which_takes_the_place_and_the_name()
    {
        foreach (bool auto in new[] { false, true })
            foreach (bool hasOwnFolder in new[] { false, true })
            {
                using var world = new World(auto);
                world.Pc.Files[Other].Entries.Clear();
                if (hasOwnFolder) Ok(await world.Engine.Connect(Other, world.Ubuntu.Info.Id, "/other"));
                var (from, to) = (world.Pc.Files[Main], world.Pc.Files[Other]);
                var result = await world.Engine.MoveAll(Main, Other, oldTitle: "Work, old");
                Ok(result);
                Same((3L, "/data", auto), (result.Copied!.Files, result.Folder, result.Returns));
                Same(("one three two", "one three two"), (Files(world, Other), Files(world, Main)));
                // Only the new one is in Linux, where the old one was, and only the new one comes back by itself.
                Same("/data", string.Join(' ', world.Ubuntu.Mounts.Values));
                Same(("/data", Other), (world.Ubuntu.Mounts[to.Image], string.Join(' ', world.Pc.Attached)));
                Same(auto ? Other : "", string.Join(' ', world.Ubuntu.Auto.Values));
                var (entry, old) = (world.Data.Disk(Other)!, world.Data.Disk(Main)!);
                Same(("Work", "/data", true), (entry.Title, entry.Mount, entry.Connected));
                Same(("Work, old", false), (old.Title, old.Connected));

                Ok(await world.Engine.Old(result.Unfinished!.Value, true));
                Same((false, true), (world.Pc.Files.ContainsKey(Main), world.Data.Disk(Main) is null));
                Same("one three two", Files(world, Other));
                world.Clean();
                world.Healthy();
            }
    }

    public async Task Everything_moves_into_a_new_folder_of_a_disk_with_files()
    {
        using var world = new World(true);
        var result = await world.Engine.MoveAll(Main, Other, "work", "Work, old");
        Ok(result);
        Same(("mine work/one work/three work/two", "/other"), (Files(world, Other), result.Folder));
        Same("/other", string.Join(' ', world.Ubuntu.Mounts.Values));
        Same("", string.Join(' ', world.Ubuntu.Auto.Values));
        Same((null, "Work, old"), (world.Data.Disk(Other)!.Title, world.Data.Disk(Main)!.Title));
        Ok(await world.Engine.Old(result.Unfinished!.Value, false));
        Same("one three two", Files(world, Main));
        world.Clean();
    }

    public async Task A_move_refuses_before_the_old_disk_leaves_Linux()
    {
        using var world = new World(true);
        // The other one is not empty, so it can't take the place.
        Refused(Codes.NotEmpty, await world.Engine.MoveAll(Main, Other));
        Refused(Codes.Twin, await world.Engine.MoveAll(Main, Main));
        world.Pc.Files[Other].Entries.Clear();
        world.Ubuntu.Busy = "node";
        Refused(Codes.Busy, await world.Engine.MoveAll(Main, Other));
        Same(("/data", Main), (string.Join(' ', world.Ubuntu.Mounts.Values), string.Join(' ', world.Pc.Attached)));
        Same(Main, string.Join(' ', world.Ubuntu.Auto.Values));
        world.Ubuntu.Busy = null;
        // Found out only when the copy begins. The old disk is connected again.
        world.Pc.Free['C'] = 1;
        Refused("hostspace", await world.Engine.MoveAll(Main, Other));
        Same(("/data", Main, Main), (string.Join(' ', world.Ubuntu.Mounts.Values), string.Join(' ', world.Pc.Attached), string.Join(' ', world.Ubuntu.Auto.Values)));
        Same(("Work", true), (world.Data.Disk(Main)!.Title, world.Data.Disk(Main)!.Connected));
        world.Clean();
    }

    public async Task A_stopped_move_keeps_what_is_copied_until_the_person_decides()
    {
        foreach (bool undo in new[] { false, true })
        {
            using var world = new World(true);
            world.Pc.Files[Other].Entries.Clear();
            using var stop = new CancellationTokenSource();
            var result = await world.Engine.MoveAll(Main, Other, "", "old", progress: step => { if (step is { Step: "files", Done: 2 }) stop.Cancel(); }, cancel: stop.Token);
            Same((End.Stopped, "", 1), (result.End, string.Join(' ', world.Pc.Attached), world.Pc.Files[Other].Open.Count));
            Ok(await (undo ? world.Engine.Undo(result.Unfinished!.Value) : world.Engine.Continue(result.Unfinished!.Value)));
            Same(undo ? ("", Main) : ("one three two", Other), (Files(world, Other), string.Join(' ', world.Pc.Attached)));
            Same(undo ? Main : Other, string.Join(' ', world.Ubuntu.Auto.Values));
            Same("/data", string.Join(' ', world.Ubuntu.Mounts.Values));
            foreach (var work in world.Engine.Unfinished) Ok(await world.Engine.Old(work.Id, false));
            world.Clean();
        }
    }

    public async Task An_old_disk_that_was_used_after_the_move_is_not_deleted()
    {
        using var world = new World();
        world.Pc.Files[Other].Entries.Clear();
        var result = await world.Engine.MoveAll(Main, Other);
        Ok(await world.Engine.Connect(Main, world.Ubuntu.Info.Id, "/again"));
        Same(End.Refused, (await world.Engine.Old(result.Unfinished!.Value, true)).End);
        Ok(await world.Engine.Disconnect(Main));
        Refused(Codes.Changed, await world.Engine.Old(result.Unfinished!.Value, true));
        True(world.Pc.Files.ContainsKey(Main), "A disk with newer files was deleted.");
    }

    private static string Seen(FoundDisk disk) => $"{disk.Title} {disk.Folder} {disk.Why} {(disk.Best is { } best ? Path.GetFileName(best.Replace('\\', '/')) : "")}: " + string.Join(", ", disk.Files.Select(found => $"{found.Role} {Rules.File(found.File.Path)}"));

    public async Task A_search_puts_together_what_belongs_to_one_disk()
    {
        using var world = new World();
        var pc = world.Pc;
        string backup = (await world.Engine.Backup(Main, Backups)).Backup!.Output;
        string rest = On('C', $@"Disks\~{Guid.NewGuid():N}.vhdx"), half = On('D', $@"Store\~{Guid.NewGuid():N}.vhdx");
        var work = pc.Files[Main];
        void Copy(string from, string to, int days = 0, bool newId = false)
        {
            var copy = pc.Files[to] = pc.Files[from].Copy(pc.NewId());
            copy.Modified = copy.Modified.AddDays(days);
            if (newId) copy.Image = Guid.NewGuid();
        }
        Copy(Main, On('D', @"Copies\work.vhdx"), 9);
        Copy(Main, On('C', @"Disks\work.before-20261201-101112.vhdx"), -9);
        Copy(Main, rest);
        Copy(Main, half);
        pc.Files[half].Broken = true;
        // Copied by hand with new files on it, and one with another disk ID but the same filesystem.
        Copy(Other, On('D', @"Copies\other.vhdx"), 3);
        Copy(Other, On('D', @"Copies\third.vhdx"), 1, true);
        world.Add(On('D', @"Old\photos.vhdx"), [4]);
        pc.Files[On('D', @"Old\photos 2.vhdx")] = pc.Files[On('D', @"Old\photos.vhdx")].Copy(pc.NewId());
        world.Add(On('D', @"Old\windows.vhdx"), [4]).Type = "partitioned";
        world.Add(On('D', @"Old\used.vhdx"), [4]);
        world.Add(On('D', @"Old\swap.vhdx"), [4]);
        world.Add(On('D', @"Old\locked.vhdx"), [4]).Unreadable = true;
        // What WSL leaves after a power cut is no disk of the person, but a disk that they called so is.
        world.Add(On('C', @"Temp\swap.vhdx"), [4]).Type = "";
        world.Add(On('D', @"Own\swap.vhdx"), [4]);
        pc.OpenInWindows.UnionWith([On('D', @"Old\used.vhdx"), On('D', @"Old\swap.vhdx")]);
        world.Add(On('C', @"Linux\ext4.vhdx"), [4]);
        world.Ubuntu.Info = world.Ubuntu.Info with { File = On('C', @"Linux\ext4.vhdx") };
        pc.Closed = 3;
        var (disks, looked, done) = (world.Engine.Disks, new List<string>(), pc.Did.Count);
        var result = await world.Engine.Search(looking: step => looked.Add(step.Folder));
        Ok(result);
        var found = result.Findings!;
        Same(string.Join('\n',
        [
            // The connected one is the best, although a copy has a later date.
            $"Work /data used work.vhdx: Disk work.vhdx, Disk work.vhdx, Backup {Rules.File(backup)}, Old work.before-20261201-101112.vhdx, Rest {Rules.File(rest)}",
            " /other last-used other.vhdx: Disk other.vhdx, Disk third.vhdx, Disk other.vhdx",
            "   : Rest " + Rules.File(half)
        ]), string.Join('\n', found.Disks.Where(disk => disk.Listed is not null || disk.Files[0].Role == Role.Rest).OrderBy(disk => disk.Files[0].Role).ThenBy(disk => disk.Title is null).Select(Seen)));
        Same(On('D', @"Copies\other.vhdx"), found.Disks.Single(disk => disk.Folder == "/other").Best);
        Same("   : Disk photos.vhdx, Disk photos 2.vhdx", Seen(found.Disks.Single(disk => disk.Files[0].File.Path.Contains("photos"))));  // Exact copies of one day. Only a look inside can help.
        Same(($"{On('D', @"Old\used.vhdx")} {On('D', @"Old\locked.vhdx")}", 3, 1, 3), (string.Join(' ', found.Unclear.Select(file => file.Path).OrderByDescending(path => path)), found.Systems, found.Others, found.Closed));
        Same(On('D', @"Own\swap.vhdx"), string.Join(' ', found.Disks.SelectMany(disk => disk.Files).Select(file => file.File.Path).Where(path => path.EndsWith("swap.vhdx"))));
        True(looked.Contains(On('D', @"Old")), "Nobody was told where it is.");
        Same(string.Join(' ', disks.Select(disk => disk.Path)), string.Join(' ', world.Engine.Disks.Select(disk => disk.Path)));
        Same((done, 0), (pc.Did.Count, world.Engine.Unfinished.Length));  // It only reads.

        using var stop = new CancellationTokenSource();
        var some = await world.Engine.Search(looking: step => { if (step.Disks == 3) stop.Cancel(); }, cancel: stop.Token);
        Same((End.Stopped, true, true), (some.End, some.Findings!.Disks.Length > 0, some.Findings.Left.Length > 0));
        // It goes on with the rest, and the end is the same as without the stop.
        var rest2 = await world.Engine.Search(some.Findings.Left, some.Findings);
        Same(string.Join('\n', found.Disks.Select(Seen)), string.Join('\n', rest2.Findings!.Disks.Select(Seen)));
        Same((found.Folders, 0), (rest2.Findings.Folders, rest2.Findings.Left.Length));

        // Only where the person says. A place that is no drive of this PC is refused.
        looked.Clear();
        var one = (await world.Engine.Search([On('D', "Copies")], looking: step => looked.Add(step.Folder))).Findings!;
        Same((On('D', "Copies"), 1, 2, " /other last-used other.vhdx: Disk other.vhdx, Disk third.vhdx"), (looked.Distinct().Single(), one.Folders, one.Disks.Length, Seen(one.Disks.Single(disk => disk.Folder == "/other"))));
        Refused(Codes.NotLocal, await world.Engine.Search([Shared("server", "disks")]));
        Same(done, pc.Did.Count);
    }

    public async Task After_a_new_start_the_disks_and_backups_of_a_PC_are_found_and_come_back()
    {
        using var world = new World();
        var row = (await world.Engine.Backup(Main, Backups)).Backup!;
        world.Pc.StopWsl();
        world.Pc.Files.Remove(Main);
        string fresh = Directory.CreateTempSubdirectory("engine-").FullName;
        try
        {
            var engine = new Engine(world.Pc, world.Pc, fresh);
            var found = (await engine.Search()).Findings!.Disks;
            Same("Work /data backup " + Rules.File(row.Output) + ": Backup " + Rules.File(row.Output), Seen(found.Single(disk => disk.Title == "Work")));
            Same(1, engine.AddBackups(found.SelectMany(disk => disk.Files).Where(file => file.Role == Role.Backup).Select(file => file.File.Path)).Length);
            Ok(await engine.Verify(row.Output));
            Ok(await engine.PutBack(row.Output, Main));
            var other = found.Single(disk => disk.Title is null);
            Same((Other, "only"), (other.Best, other.Why));
            Ok(await engine.Connect(other.Best!, world.Ubuntu.Info.Id, "/other"));
        }
        finally { Directory.Delete(fresh, true); }
    }

    public async Task A_lost_list_is_made_again_also_with_a_connected_disk()
    {
        using var world = new World(true);
        string fresh = Directory.CreateTempSubdirectory("engine-").FullName;
        try
        {
            var engine = new Engine(world.Pc, world.Pc, fresh);
            var found = (await engine.Search()).Findings!;
            Same((2, 0), (found.Disks.Length, found.Unclear.Length));
            foreach (var disk in found.Disks) engine.Add(disk.Best!, disk);
            var view = (await engine.Look()).Disks.Single(row => row.Disk.Path == Main);
            Same((State.Connected, "/data", world.Ubuntu.Info.Id, true), (view.State, view.Disk.Mount!, view.Disk.DistributionId!.Value, view.Disk.Connected));
            Same(Moved, (await engine.Move(Main, Moved)).Disk!.Path);
            Ok(await engine.Old(engine.Unfinished.Single().Id, true));
            Ok(await engine.Disconnect(Moved, stay: true));
            Same(0, world.Pc.Attached.Count(path => path != Main && path == Moved));
        }
        finally { Directory.Delete(fresh, true); }
    }

    public async Task The_list_follows_a_file_that_was_moved_by_hand()
    {
        foreach (bool isConnected in new[] { true, false })
        {
            using var world = new World(true);
            if (isConnected) Ok(await world.Engine.Disconnect(Main));
            var file = world.Pc.Files[Main].Copy(world.Pc.NewId());
            world.Pc.Files.Remove(Main);
            world.Pc.Attached.Remove(Main);
            world.Ubuntu.Mounts.Clear();
            world.Pc.Files[Moved] = file;
            Same((Main, "Work", Moved), (await world.Engine.Search()).Findings!.Disks.Where(disk => disk.Listed is not null && disk.Title == "Work").Select(disk => (disk.Listed!.Path, disk.Title!, disk.Best!)).Single());
            if (isConnected) Ok(await world.Engine.Connect(Moved, world.Ubuntu.Info.Id, "/data")); else Same("Work", world.Engine.Add(Moved).Title);
            Same($"{Moved} {Other}", string.Join(' ', world.Engine.Disks.Select(disk => disk.Path)));
            Same(("Work", On('D', @"Backups")), (world.Engine.Disks[0].Title, world.Engine.Disks[0].BackupFolder));
        }
        // A copy beside a file that is still there is a second file, and nothing follows it.
        using var two = new World();
        two.Pc.Files[Moved] = two.Pc.Files[Main].Copy(two.Pc.NewId());
        Refused(Codes.Twin, await two.Engine.Connect(Moved, two.Ubuntu.Info.Id, "/second"));
        Same(Main, two.Engine.Disks[0].Path);
        // A drive that is not there may come back with the file.
        using var away = new World();
        away.Pc.Files[Moved] = away.Pc.Files[Main].Copy(away.Pc.NewId());
        away.Pc.Attached.Clear();
        away.Pc.Free.Remove('C');
        away.Engine.Add(Moved);
        Same(3, away.Engine.Disks.Length);
    }

    public async Task A_rest_goes_only_when_the_disk_is_there_or_after_a_yes()
    {
        using var world = new World();
        string rest = On('C', $@"Disks\~{Guid.NewGuid():N}.vhdx");
        async Task<Result> Delete(string? stays = null, bool accepted = false, string? id = null) => await world.Engine.DeleteRest(rest, id ?? world.Pc.Files[rest].Id, stays, accepted);
        world.Pc.Files[rest] = world.Pc.Files[Main].Copy(world.Pc.NewId());
        Refused(Codes.NeedsBackup, await Delete());
        Refused(Codes.NeedsBackup, await Delete(Other));  // Another disk.
        Refused(Codes.NeedsBackup, await Delete(rest));
        Refused(Codes.Changed, await Delete(Main, id: "seen before"));
        world.Pc.OpenInWindows.Add(rest);
        Refused(Codes.InUse, await Delete(Main));
        world.Pc.OpenInWindows.Clear();
        world.Pc.Taken.Add(rest);
        Refused(Codes.InUse, await Delete(accepted: true));  // Nobody knows what is in it, so a yes is not enough.
        world.Pc.Taken.Clear();
        Refused(Codes.Protected, await world.Engine.DeleteRest(Main, world.Pc.Files[Main].Id, accepted: true));
        world.Healthy();
        Ok(await Delete(Main));
        True(!world.Pc.Files.ContainsKey(rest), "It is still there.");
        world.Pc.Files[rest] = world.Pc.Files[Other].Copy(world.Pc.NewId());
        Ok(await Delete(accepted: true));
        world.Pc.Files[rest] = new() { Id = world.Pc.NewId(), Broken = true };  // Half a file is no disk of anybody.
        Ok(await Delete());
        world.Clean();

        // The part of open work is not a rest.
        using var stop = new CancellationTokenSource();
        var open = await world.Engine.Move(Main, Moved, step => { if (step is { Step: "copy", Done: 4L << 30 }) stop.Cancel(); }, stop.Token);
        string part = world.Pc.Files.Keys.Single(Rules.IsPart);
        True((await world.Engine.Search()).Findings!.Disks.SelectMany(disk => disk.Files).All(found => found.File.Path != part), "The part of open work was shown as a rest.");
        Refused(Codes.Unfinished, await world.Engine.DeleteRest(part, world.Pc.Files[part].Id, Main, true));
        Ok(await world.Engine.Continue(open.Unfinished!.Value));
    }

    /// <summary>The thread of a window. Whatever comes back to it is counted.</summary>
    private sealed class Window : SynchronizationContext
    {
        public int Posts;
        public override void Post(SendOrPostCallback back, object? state) { Interlocked.Increment(ref Posts); ThreadPool.QueueUserWorkItem(_ => back(state)); }
    }

    public void No_operation_works_on_the_thread_that_started_it()
    {
        // A window would stand still while a drive wakes up or Windows shows its question.
        foreach (var (name, work) in new (string, Func<World, Task>)[]
        {
            ("create", world => world.Engine.Create(world.Choice())), ("disconnect", world => world.Engine.Disconnect(Main)), ("move", world => world.Engine.Move(Main, Moved)),
            ("backup", world => world.Engine.Backup(Main, Backups)), ("look inside", world => world.Engine.LookInside(Other)), ("allow", world => world.Engine.Allow(Other)),
            ("continue", world => world.Engine.Continue(Guid.NewGuid())), ("search", world => world.Engine.Search()), ("look", world => world.Engine.Look()),
            ("names", world => world.Engine.Names(world.Ubuntu.Info.Id)), ("free names", world => world.Engine.FreeNames(world.Ubuntu.Info.Id, ["/old"]))
        })
        {
            using var world = new World();
            world.Pc.Threads.Clear();
            var (window, own, error) = (new Window(), 0, (Exception?)null);
            var thread = new Thread(() =>
            {
                own = Environment.CurrentManagedThreadId;
                SynchronizationContext.SetSynchronizationContext(window);
                try { work(world).Wait(); } catch (Exception wrong) { error = wrong; }
            });
            thread.Start();
            thread.Join();
            Same(null, error);
            True(!world.Pc.Threads.ContainsKey(own) && window.Posts == 0, $"{name} worked on the thread of the window or came back to it {window.Posts} times.");
        }
    }

    public async Task Names_are_freed_one_by_one_and_kept_ones_say_so()
    {
        using var world = new World();
        world.Ubuntu.Others.UnionWith(["/old1", "/old2"]);
        world.Ubuntu.Folders["/full"] = ["notes.txt"];
        Same("/data used, /old1 left, /old2 left", string.Join(", ", (await world.Engine.Names(world.Ubuntu.Info.Id)).Select(name => $"{name.Folder} {name.State}")));
        world.Engine.KeepName(world.Ubuntu.Info.Id, "/old2");
        world.Engine.KeepName(world.Ubuntu.Info.Id, "/data");  // A disk uses it, so nobody can leave it behind.
        Same("/data, /old1, /old2 kept", string.Join(", ", (await world.Engine.Names(world.Ubuntu.Info.Id)).Select(name => name.Folder + (name.IsKept ? " kept" : ""))));
        world.Engine.KeepName(world.Ubuntu.Info.Id, "/old2", keep: false);
        Same(false, (await world.Engine.Names(world.Ubuntu.Info.Id)).Any(name => name.IsKept));
        var answers = await world.Engine.FreeNames(world.Ubuntu.Info.Id, ["/data", "/old1", "/full"]);
        Same("/data unknown busy, /old1 free , /full files ", string.Join(", ", answers.Select(name => $"{name.Folder} {name.State} {name.Why}")));
    }

    public async Task Automatic_backups_are_made_when_due_and_the_oldest_of_their_own_go()
    {
        using var world = new World();
        var day = new DateTimeOffset(2027, 1, 4, 9, 0, 0, TimeSpan.Zero).ToLocalTime();
        string own = (await world.Engine.Backup(Main, Backups)).Backup!.Output;
        world.Engine.SetPlan(Main, Backups, 1, 2, day);
        BackupPlan Now() => world.Engine.PlanOf(Main)!;
        // A program uses the disk, so nothing is taken away from it.
        world.Ubuntu.Busy = "node";
        await world.Engine.RunPlans(day);
        Same((true, 0, ""), (Now().IsWaiting, Now().Made.Length, Now().Code));
        True(world.Ubuntu.Mounts.Count > 0, "The disk was taken from a program.");
        True(!Now().IsLate(day) && Now().IsLate(day.AddDays(4)), "A long wait is not told.");
        world.Ubuntu.Busy = null;
        await world.Engine.RunPlans(day.AddHours(1));
        Same((1, false), (Now().Made.Length, Now().IsWaiting));
        True(world.Ubuntu.Mounts.Count > 0, "The disk did not come back.");
        await world.Engine.RunPlans(day.AddHours(5));
        Same(1, Now().Made.Length);
        for (int more = 1; more <= 3; more++) await world.Engine.RunPlans(day.AddDays(more));
        Same(2, Now().Made.Length);
        // The newest two stay, and the one of the person too.
        Same(3, world.Engine.Backups(world.Pc.Files[Main].Image).Length);
        True(world.Pc.Files.ContainsKey(own), "The backup of the person was deleted.");
        world.Engine.EndPlan(Main);
        await world.Engine.RunPlans(day.AddDays(9));
        Same((false, 3), (world.Engine.HasPlans, world.Engine.Backups(world.Pc.Files[Main].Image).Length));
        world.Clean();
    }

    public async Task An_automatic_backup_that_cannot_be_made_is_told_and_leaves_nothing_behind()
    {
        using var world = new World();
        var day = new DateTimeOffset(2027, 1, 4, 9, 0, 0, TimeSpan.Zero).ToLocalTime();
        world.Engine.SetPlan(Main, Backups, 7, 1, day);
        world.Pc.Free['D'] = 1;
        await world.Engine.RunPlans(day);
        Same((Codes.NoRoom, true), (world.Engine.PlanOf(Main)!.Code, world.Engine.PlanOf(Main)!.IsLate(day)));
        Same(0, world.Engine.Unfinished.Length);
        True(world.Ubuntu.Mounts.Count > 0, "The disk did not come back.");
        world.Pc.Free['D'] = 4L << 40;
        await world.Engine.RunPlans(day.AddHours(1));
        Same(("", 1), (world.Engine.PlanOf(Main)!.Code, world.Engine.PlanOf(Main)!.Made.Length));
        world.Clean();
    }

    public async Task A_disk_whose_drive_was_away_is_connected_again_while_WSL_goes_on()
    {
        using var world = new World(true);
        world.Pc.Replug('C');
        Ended(await world.Engine.Connect(Main, world.Ubuntu.Info.Id, "/data", isAgain: true));
        Same(("/data", 0, 1, 0), (world.Ubuntu.Mounts.Values.Single(), world.Pc.CutOff.Count, world.Pc.Attached.Count, world.Engine.Unfinished.Length));
        True(world.Ubuntu.Running && !world.Pc.Did.Contains("stop WSL"), "WSL was stopped.");
        // One that works stays as it is.
        int did = world.Pc.Did.Count(what => what == "let go");
        Ended(await world.Engine.Connect(Main, world.Ubuntu.Info.Id, "/data", isAgain: true));
        Same((did, 1), (world.Pc.Did.Count(what => what == "let go"), world.Pc.Attached.Count));
        Ended(await world.Engine.Disconnect(Main));
    }

    public async Task Linux_lets_go_of_no_disk_that_it_may_still_read()
    {
        foreach (var (says, code) in new (Func<string>, string)[] { (() => LinuxDisk.Unclear, Codes.CutOff), (() => throw new Refusal("timeout"), "timeout") })
        {
            using var world = new World(true);
            world.Pc.Replug('C');
            world.Ubuntu.Reaches = says;
            Refused(code, await world.Engine.Connect(Main, world.Ubuntu.Info.Id, "/data", isAgain: true));
            Same(("/data", 1, 0, 0), (world.Ubuntu.Mounts.Values.Single(), world.Pc.CutOff.Count, world.Pc.Attached.Count, world.Engine.Unfinished.Length));
        }
    }

    public async Task Connecting_it_again_can_be_cut_off_at_every_moment()
    {
        World Away() { var world = new World(true); world.Pc.Replug('C'); return world; }
        Task<Result> Again(World world) => world.Engine.Connect(Main, world.Ubuntu.Info.Id, "/data", isAgain: true);
        int points = await AtEachPoint(Away, Again, async world =>
        {
            foreach (var open in world.Engine.Unfinished) await world.Engine.Continue(open.Id);
            Ended(await Again(world));
            Same(("/data", 1, 0), (world.Ubuntu.Mounts.Values.Single(), world.Pc.Attached.Count, world.Engine.Unfinished.Length));
        });
        True(points > 8, $"Only {points} moments were tried.");
    }

    private static void Ended(Result result) => True(result.Ok, $"It ended as {result.End} with {result.Code}: {result.Detail}");
}
