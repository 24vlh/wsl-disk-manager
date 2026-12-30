using WslDisks.App;
using static WslDisks.Tests.World;
using OldName = WslDisks.App.OldName;

namespace WslDisks.Tests;

/// <summary>What the window asks for, with the real engine behind it on the model of a PC.</summary>
internal sealed partial class WindowTests
{
    private static readonly string Disks = On('C', "Disks"), Safe = On('D', "Backups");
    private readonly List<string> log = [];
    private Preferences? kept;

    private static readonly Scope Everywhere = new(null);

    private EngineWork Work(World world) => new(world.Engine, world.Pc, () => new(Disks, Safe), usual => kept ?? usual(), (_, chosen) => kept = chosen, log.Add);
    private static async Task<DiskView> Row(EngineWork work, string path) => (await work.Look()).Overview.Disks.FirstOrDefault(view => view.Disk.Path == path) ?? throw new InvalidOperationException($"No row for {path}");

    public async Task A_new_disk_is_there_after_idle_and_after_a_restart_and_leaves_no_name()
    {
        using var world = new World();
        var work = Work(world);
        await work.Look();
        var plan = await work.Plan("music");
        // It returns after a restart only when the person says so.
        Same((Disks, "/music", "Ubuntu", false, true), (plan.Place, plan.Folder, plan.Linux.Name, plan.Returns, plan.Connects));
        Ok(await work.Create(plan with { Capacity = 32L << 30, Returns = true }));
        string path = Rules.Join(Disks, "music.vhdx");
        var row = await Row(work, path);
        Same((State.Connected, "/music", true), (row.State, row.Linux!.Folder, row.Returns));
        world.Restart(true);  // The PC was turned off.
        work = Work(world);
        Same(State.Asleep, (await Row(work, path)).State);
        world.Pc.Open(world.Ubuntu);  // Somebody opens Linux.
        Same(State.Connected, (await Row(work, path)).State);
        Ok(await work.Disconnect(path));
        row = await Row(work, path);
        Same((State.Off, false, true), (row.State, row.File.InUse, row.Returns));
        Same("free", (await work.OldName(world.Ubuntu.Info, "/music")).Name.State);
        world.Clean();
        world.Restart(true);
        world.Pc.Open(world.Ubuntu);
        Same(State.Off, (await Row(Work(world), path)).State);  // Nothing brings it back until the person connects it.
        Same("", string.Join('\n', log));
    }

    public async Task A_name_that_is_taken_changes_nothing()
    {
        using var world = new World();
        var work = Work(world);
        await work.Look();
        var plan = await work.Plan("work");
        Refused(Codes.Exists, await work.Create(plan));
        Refused(Codes.Title, await work.Create(plan with { Name = new string('m', 61) }));
        Refused(Codes.Occupied, await work.Create(plan with { Name = "music", Folder = "/data" }));
        Same(2, (await work.Look()).Overview.Disks.Length);
        Same(3, log.Count);
    }

    /// <summary>A look waits for Linux, and meanwhile a disk is made. What the old look saw must not count any more.</summary>
    public async Task A_look_that_began_earlier_and_ends_later_changes_nothing()
    {
        using var world = new World();
        var work = Work(world);
        await work.Look();
        var held = new TaskCompletionSource();
        world.Pc.Held = held.Task;
        var old = work.Look();
        True(SpinWait.SpinUntil(() => world.Pc.Held is null, 20_000), "The first look asks before the disk is made");
        Ok(await work.Create(await work.Plan("music")));
        await work.Look();
        Same(new FolderAnswer(FolderState.Disk, "music"), await work.CheckFolder(null, world.Ubuntu.Info.Id, "/music"));
        held.SetResult();
        Same(2, (await old).Overview.Disks.Length);
        Same(new FolderAnswer(FolderState.Disk, "music"), await work.CheckFolder(null, world.Ubuntu.Info.Id, "/music"));
    }

    public async Task Work_that_ends_during_a_look_did_not_stop_halfway()
    {
        using var world = new World();
        var held = new TaskCompletionSource();
        Task<Overview>? look = null;
        Ok(await world.Engine.Backup(Main, On('D', "Backups"), progress: step =>
        {
            if (step.Step != "copy" || look is not null) return;
            world.Pc.Held = held.Task;
            look = world.Engine.Look();
            True(SpinWait.SpinUntil(() => world.Pc.Held is null, 20_000), "The look has read what is open and waits for Windows now");
        }));
        held.SetResult();
        var row = (await look!).Disks.First(view => view.Disk.Path == Main);
        Same((State.Connected, true), (row.State, row.Unfinished is null));
        // Work that really stopped is still told.
        using var stop = new CancellationTokenSource();
        Same(End.Stopped, (await world.Engine.Backup(Main, On('D', "Backups"), progress: step => { if (step.Step == "copy") stop.Cancel(); }, cancel: stop.Token)).End);
        Same((State.Unfinished, false), (await world.Engine.Look()).Disks.First(view => view.Disk.Path == Main) is var now ? (now.State, now.Unfinished is null) : default);
    }

    /// <summary>A new disk comes into the list only at its end. Until then the work has a row of its own, otherwise nobody could answer it.</summary>
    public async Task A_new_disk_that_stopped_halfway_has_a_row_with_both_ways_out()
    {
        int rows = 0;
        foreach (bool undo in new[] { false, true })
            await AtEachPoint(() => new(), async world =>
            {
                var work = Work(world);
                try { await work.Look(); }
                catch (Cut) { return new(End.Unknown); }  // It stopped before the person had pressed anything.
                return await work.Create(new("music", Disks, 32L << 30, world.Ubuntu.Info, "/music"));
            }, async world =>
            {
                var work = Work(world);
                string path = Rules.Join(Disks, "music.vhdx");
                if ((await work.Look()).Overview.Disks.FirstOrDefault(view => view.Disk.Path == path) is not { Unfinished: { } open } row) return;
                rows++;
                Same(State.Unfinished, row.State);
                bool isFinished = world.Data.Disk(path) is not null;  // Then only the record is left. Somebody may have used the disk since, so it stays also after Undo.
                Ok(undo ? await work.Undo(open.Id) : await work.Continue(open.Id));
                Same(!undo || isFinished, (await work.Look()).Overview.Disks.Any(view => view is { State: State.Connected or State.Asleep or State.Off } && view.Disk.Path == path));
                world.Clean();
            });
        True(rows > 10, $"Only {rows} stops had a row.");
    }

    /// <summary>The setting only fills in the switch for a new disk. It never decides for one that is in the list.</summary>
    public async Task What_was_said_about_a_disk_counts_and_no_setting_speaks_for_it()
    {
        using var world = new World();
        kept = new(Disks, Safe, Returns: true);
        var work = Work(world);
        await work.Look();
        Same(true, (await work.Plan()).Returns);
        Ok(await work.Connect(Other));
        True((await Row(work, Other)).Returns != true, "A setting for new disks changed one of the list.");
        Ok(await work.SetReturns(Other, true));
        Ok(await work.Disconnect(Other));
        Same(true, (await Row(work, Other)).Returns);
        Ok(await work.Connect(Other, new(world.Ubuntu.Info.Id, "/elsewhere")));
        var row = await Row(work, Other);
        Same((true, "/elsewhere"), (row.Returns, row.Linux!.Folder));
        Ok(await work.SetReturns(Other, false));
        Ok(await work.Disconnect(Other));
        Ok(await work.Connect(Other));
        row = await Row(work, Other);
        Same((false, "/elsewhere"), (row.Returns, row.Linux!.Folder));
    }

    /// <summary>The owner asked for this. Before, the app took the default Linux without a word.</summary>
    public async Task A_disk_whose_Linux_was_removed_waits_until_the_person_chooses()
    {
        using var world = new World();
        world.Pc.Systems.Remove(world.Ubuntu);
        world.Pc.StopWsl();
        var work = Work(world);
        Same("Debian", (await work.Look()).Overview.Distributions.Single().Distribution.Name);
        Same(State.LinuxGone, (await Row(work, Main)).State);
        Refused(Codes.NoLinux, await work.Connect(Main));
        Same(State.LinuxGone, (await Row(work, Main)).State);
        var debian = world.Pc.Systems.Single().Info.Id;
        Ok(await work.Choose(Main, new(debian, "/data", false)));
        Same(State.Off, (await Row(work, Main)).State);
        Ok(await work.Connect(Main));
        var row = await Row(work, Main);
        Same((State.Connected, "Debian", "/data"), (row.State, row.Distribution!.Name, row.Linux!.Folder));
        world.Clean();
    }

    public async Task A_disk_without_a_choice_asks_once()
    {
        using var world = new World();
        string file = On('D', @"Films\films.vhdx");
        world.Add(file, [1, 2]);
        var work = Work(world);
        await work.Look();
        Ok((await work.AddFiles([file])).Single().Result);
        Refused(Codes.NoChoice, await work.Connect(file));
        Ok(await work.Connect(file, new(world.Ubuntu.Info.Id, "/films", Returns: true)));
        Ok(await work.Disconnect(file));
        Ok(await work.Connect(file));
        var row = await Row(work, file);
        Same((State.Connected, "/films", true), (row.State, row.Linux!.Folder, row.Returns));
    }

    public async Task Once_leaves_the_choice_that_is_saved()
    {
        using var world = new World();
        var work = Work(world);
        await work.Look();
        Ok(await work.Choose(Other, new(world.Ubuntu.Info.Id, "/other", true)));
        Ok(await work.Connect(Other, new(world.Ubuntu.Info.Id, "/tmp-other", IsOnce: true)));
        var row = await Row(work, Other);
        Same(("/tmp-other", true, "/other"), (row.Linux!.Folder, row.IsOnce, row.Home.Folder));
        Ok(await work.Disconnect(Other));
        Ok(await work.Connect(Other));
        row = await Row(work, Other);
        Same(("/other", false, true), (row.Linux!.Folder, row.IsOnce, row.Returns));
        world.Clean();
    }

    /// <summary>What stands below the field for the folder, before anybody presses a button.</summary>
    public async Task A_folder_says_before_connecting_whether_it_can_be_used()
    {
        using var world = new World();
        var work = Work(world);
        await work.Look();
        Guid ubuntu = world.Ubuntu.Info.Id, debian = world.Pc.Systems.Single(linux => linux != world.Ubuntu).Info.Id;
        Same(new(FolderState.Own), await work.CheckFolder(Main, ubuntu, "/data"));
        Same(new(FolderState.Disk, "Work"), await work.CheckFolder(Other, ubuntu, "/data"));
        Same(new(FolderState.Free), await work.CheckFolder(Other, ubuntu, "/music"));
        Same(new(FolderState.Wrong), await work.CheckFolder(Other, ubuntu, "/etc"));
        Same(new(FolderState.Wrong), await work.CheckFolder(Other, ubuntu, "music"));
        Ok(await work.Choose(Other, new(ubuntu, "/music", false)));
        Same(new(FolderState.Saved, "other"), await work.CheckFolder(null, ubuntu, "/music"));
        world.Pc.Systems.Single(linux => linux.Info.Id == debian).Running = false;
        await work.Look();
        int before = world.Pc.Actions;
        Same(new(FolderState.Sleeping), await work.CheckFolder(Other, debian, "/music"));
        Same(before, world.Pc.Actions);
        True(world.Pc.Systems.Single(linux => linux.Info.Id == debian).Running == false, "Asking about a folder started a Linux.");
    }

    public async Task A_new_disk_gets_a_free_name_and_can_stay_unconnected()
    {
        using var world = new World();
        var work = Work(world);
        await work.Look();
        Same("disk", (await work.Plan()).Name);
        Ok(await work.Create((await work.Plan()) with { Capacity = 32L << 30, Connects = false, Returns = true }));
        var next = await work.Plan();
        // The app remembers which of both the person used last.
        Same(("disk-2", "/disk-2", false), (next.Name, next.Folder, next.Connects));
        string path = Rules.Join(Disks, "disk.vhdx");
        var row = await Row(work, path);
        Same((State.Off, false, (bool?)null), (row.State, row.Home.IsMade, row.Returns == true ? true : null));
        Refused(Codes.NoChoice, await work.Connect(path));
        Ok(await work.Connect(path, new(world.Ubuntu.Info.Id, "/disk", false)));
        world.Clean();
    }

    /// <summary>WSL lets go of the file only a moment later. The app goes on by itself and the person can call it at once.</summary>
    public async Task A_disk_that_WSL_still_holds_becomes_free_without_a_restart()
    {
        using var world = new World();
        var work = Work(world);
        await work.Look();
        world.Pc.Stuck.Add(Main);
        var first = await work.Disconnect(Main);
        True(Release.Is(first), $"{first.End}, {first.Code}");
        var row = await Row(work, Main);
        Same((State.Unfinished, Kind.Disconnect, true), (row.State, row.Unfinished!.Kind, row.File.InUse == true));
        var why = await work.Why(Main);
        Same((0, false), (why.Programs.Length, why.IsFree));
        var release = new Release(work, Main, first, count => count < 3 ? TimeSpan.Zero : TimeSpan.FromMinutes(5));
        release.Changed += () =>
        {
            if (release is not { Count: 3, IsTrying: false }) return;
            world.Pc.Stuck.Remove(Main);  // Now WSL lets go, and the person does not wait for the next try.
            release.Now();
        };
        Ok(await release.Run(default));
        Same(4, release.Count);
        Same(State.Off, (await Row(work, Main)).State);
        world.Clean();
    }

    /// <summary>The person wanted this disk out. A restart is the last help for that, so it must not bring the disk back.</summary>
    public async Task A_restart_of_WSL_frees_a_disk_that_it_held_and_does_not_connect_it_again()
    {
        using var world = new World();
        var work = Work(world);
        await work.Look();
        world.Pc.Stuck.Add(Main);
        True(Release.Is(await work.Disconnect(Main)), "It is not held.");
        var back = await work.RestartWsl();
        Ok(back.Result);
        Same("", string.Join(", ", back.Disks.Select(item => item.Disk.Path)));
        var (disk, result) = back.Freed.Single();
        Same(Main, disk.Path);
        Ok(result);
        var row = await Row(work, Main);
        Same((State.Off, null as Work), (row.State, row.Unfinished));
        world.Clean();
    }

    /// <summary>The person can press Stop at every message. The first one that says otherwise is still early enough, because the button goes only then.</summary>
    public async Task Stop_works_until_the_one_change_that_has_to_finish_and_the_disk_is_back_at_its_place()
    {
        string backups = On('D', @"Backups");
        var open = Guid.Empty;
        foreach (var (name, act) in new (string, Func<EngineWork, Action<Progress>?, CancellationToken, Task<Result>>)[]
        {
            ("enlarge", (work, tell, stop) => work.Enlarge(Main, 96L << 30, new(true), tell, stop)), ("enlarge in place", (work, tell, stop) => work.Enlarge(Main, 96L << 30, new(false, true), tell, stop)),
            ("compact", (work, tell, stop) => work.GiveBack(Main, new(true), tell, stop)), ("compact in place", (work, tell, stop) => work.GiveBack(Main, new(false, true), tell, stop)),
            ("repair", (work, tell, stop) => work.Repair(Main, null, true, null, tell, stop)), ("back up and repair", (work, tell, stop) => work.Repair(Main, new(backups), false, null, tell, stop)),
            ("back up", (work, tell, stop) => work.BackUp(Main, new(backups), false, tell, stop)), ("check", (work, tell, stop) => work.Check(Main, null, tell, stop)),
            ("switch", (work, tell, stop) => work.Switch(open, tell, stop))
        })
        {
            World Make()
            {
                var world = new World(true);
                if (name != "switch") return world;
                world.Pc.Files[Other].Entries = [];
                Ok(world.Engine.MoveAll(Main, Other, "", look: true).GetAwaiter().GetResult());
                open = world.Engine.Unfinished.Single().Id;
                return world;
            }
            var told = new List<Progress>();
            using (var world = Make()) Ok(await act(Work(world), told.Add, default));
            int last = told.FindIndex(step => !step.CanStop);
            // Windows can leave a file at every moment of making it smaller. A check and a backup change nothing.
            if (name is "compact in place" or "check" or "back up") Same(-1, last);
            else
            {
                True(told[last..].All(step => !step.CanStop), name + ": Stop comes back.");
                True(last > told.FindIndex(step => step.Step == "disconnect") && last > told.FindLastIndex(step => step.Step is "copy" or "compare"), $"{name}: Stop goes at {told[last].Step}, before the long part.");
            }
            for (int at = 0; at < told.Count; at++)
            {
                using var world = Make();
                using var stop = new CancellationTokenSource();
                int heard = 0, asked = world.Engine.Unfinished.Length;
                long capacity = world.Pc.Files[Main].Capacity;
                var result = await act(Work(world), _ => { if (heard++ == at) stop.Cancel(); }, stop.Token);
                string where = $"{name}, stopped at {at} {told[at].Step}: {result.End} {result.Code}";
                if (result.Ok) { True(last < 0 ? told[at].Step is not ("copy" or "compare" or "examine") : at > last, where); continue; }
                Same((where, "/data", capacity, asked, Main), ($"{name}, stopped at {at} {told[at].Step}: {End.Stopped} {Codes.Cancelled}", world.Used(), world.Pc.Files[Main].Capacity, world.Engine.Unfinished.Length, world.Ubuntu.Auto.Values.Single()));
            }
        }
    }

    public async Task Closing_the_panel_ends_the_tries_and_a_program_is_no_reason_to_repeat()
    {
        using var world = new World();
        var work = Work(world);
        await work.Look();
        world.Pc.Stuck.Add(Main);
        var first = await work.Disconnect(Main);
        using var stop = new CancellationTokenSource();
        var release = new Release(work, Main, first, _ => TimeSpan.FromMinutes(5));
        var run = release.Run(stop.Token);
        stop.Cancel();
        try { await run; throw new InvalidOperationException("It went on after the panel was closed."); }
        catch (OperationCanceledException) { }
        Same(1, release.Count);
        True(!Release.Is(new(End.Refused, Codes.Busy)) && !Release.Is(new(End.Done)), "It would repeat what needs the person.");
    }

    public async Task A_pause_and_what_comes_back_are_said_and_done_for_the_whole_list()
    {
        using var world = new World();
        var work = Work(world);
        await work.Look();
        Ok(await work.SetReturns(Main, true));
        Ok(await work.Choose(Other, new(world.Ubuntu.Info.Id, "/other", true)));
        Ok(await work.Pause(true));
        Same((true, true), ((await work.Look()).Overview.Pause.Since is not null, (await Row(work, Main)).Returns == true));
        Ok(await work.Pause(false));
        Same(null, (await work.Look()).Overview.Pause.Since);
        var back = await work.BringBack();
        Same(Other, back.Disks.Single().Disk.Path);
        Ok(back.Disks.Single().Result);
        Same("/other", (await Row(work, Other)).Linux!.Folder);
        world.Clean();
    }

    public async Task A_Linux_that_sleeps_starts_only_when_the_person_asks()
    {
        using var world = new World();
        var work = Work(world);
        world.Debian.Running = false;
        Same(false, (await work.Look()).Overview.Distributions.Single(view => view.Distribution.Id == world.Debian.Info.Id).Distribution.Running);
        Ok(await work.Start(world.Debian.Info.Id));
        Same(true, (await work.Look()).Overview.Distributions.Single(view => view.Distribution.Id == world.Debian.Info.Id).Distribution.Running);
        Refused(Codes.NoLinux, await work.Start(Guid.NewGuid()));
        world.Debian.Running = false;
        world.Debian.Dead = true;
        Same(false, (await work.Start(world.Debian.Info.Id)).Ok);
    }

    public async Task There_is_one_switch_that_keeps_Linux_awake_and_it_shows_what_the_PC_says()
    {
        using var world = new World();
        var work = Work(world);
        Same(false, work.KeepsRunning);
        Ok(await work.SetKeepsRunning(true));
        Same(true, world.Pc.KeepsRunning);
        world.Pc.KeepsRunning = false;  // Another program changed it. Nothing here remembers it differently.
        Same(false, work.KeepsRunning);
        world.Pc.KeepsRunning = null;
        Same(null, work.KeepsRunning);
        Refused(Codes.Settings, await work.SetKeepsRunning(true));
        Same(null, work.KeepsRunning);
    }

    public async Task A_disk_from_elsewhere_is_found_in_a_known_folder_and_kept()
    {
        using var world = new World();
        string near = Rules.Join(Disks, "scans.vhdx"), far = On('D', @"Scans\far.vhdx");
        foreach (string file in new[] { near, far })
        {
            // No line of this app: something else connected it.
            world.Add(file, [1]);
            world.Pc.Attached.Add(file);
            world.Ubuntu.Mounts[world.Pc.Files[file].Image] = Under("mnt", Path.GetFileNameWithoutExtension(Rules.File(file)));
        }
        var work = Work(world);
        var others = (await work.Look()).Overview.Others;
        Same(2, others.Length);
        var (first, second) = (others.Single(item => item.Disk.Image == world.Pc.Files[near].Image).Disk, others.Single(item => item.Disk.Image == world.Pc.Files[far].Image).Disk);
        Same(near, await work.FileOf(first));
        Same(null, await work.FileOf(second));  // It lies where the list knows nothing. The person chooses the file.
        Same(far, await work.FileOf(second with { Path = far }));  // Linux noted the file, because it brings the disk back.
        Same(null, await work.FileOf(second with { Path = near }));  // The note is old, and another disk lies there now.
        Same(null, await work.FileOf(second with { Path = On('D', "gone.vhdx") }));
        Refused(Codes.Changed, await work.Keep(near, second, new(world.Ubuntu.Info.Id, Under("mnt", "far"), true)));
        Same(2, (await work.Look()).Overview.Disks.Length);
        Ok(await work.Keep(near, first, new(world.Ubuntu.Info.Id, Under("mnt", "scans"), true)));
        var row = await Row(work, near);
        Same((State.Connected, Under("mnt", "scans"), true, false), (row.State, row.Linux!.Folder, row.Returns, row.IsForeign));
    }

    public async Task A_disk_can_have_a_folder_of_its_own_for_backups()
    {
        using var world = new World();
        var work = Work(world);
        await work.Look();
        string own = On('D', "Work"), once = On('D', "Once");
        Same(Safe, work.BackupsOf(Main));
        Ok(await work.BackUp(Main, new BackupTo(once)));
        Same(once, Rules.Folder((await work.Backups(Main)).Single().Path));
        Same(Safe, work.BackupsOf(Main));
        Ok(await work.SetBackupsOf(Main, own));
        Ok(await work.BackUp(Main));
        Same((own, Safe), (Rules.Folder((await work.Backups(Main))[0].Path), work.BackupsOf(Other)));
        Ok(await work.SetBackupsOf(Main, null));
        Same(Safe, work.BackupsOf(Main));
        Refused(Codes.FileMissing, await work.SetBackupsOf(On('D', "nothing.vhdx"), own));
    }

    public async Task Without_a_Linux_the_window_says_so()
    {
        using var world = new World();
        world.Pc.Systems.Clear();
        world.Pc.StopWsl();
        var work = Work(world);
        Same(App.Wsl.NoLinux, (await work.Look()).Wsl);
        Refused(Codes.NoLinux, await work.Connect(Other));
    }

    public async Task While_the_drive_for_new_disks_is_away_another_one_is_proposed()
    {
        using var world = new World();
        kept = new(On('F', @"Mine\WSL"), Safe);
        world.Pc.Free['D'] = 950L << 30;
        var work = Work(world);
        await work.Look();
        Same(On('D', "WSL"), (await work.Plan("music")).Place);
    }

    public Task The_usual_folders_are_apart_and_never_on_a_drive_that_can_be_unplugged()
    {
        using var world = new World();
        string home = On('C', "People");
        Same(new Preferences(Rules.Join(home, "WSL Disks"), On('D', "WSL Backups")), EngineWork.Usual(world.Pc, home));
        world.Pc.External.Add('D');
        Same(new Preferences(Rules.Join(home, "WSL Disks"), Rules.Join(home, "WSL Backups")), EngineWork.Usual(world.Pc, home));
        return Task.CompletedTask;
    }

    // Moving

    private static async Task<Destination> Ready(EngineWork work, Way way)
    {
        await work.Look();
        return (await work.Places(Main)).All.First(to => to.Way == way) with { OldName = "Work, old" };
    }

    public async Task Everything_goes_to_another_drive_and_the_old_file_waits()
    {
        using var world = new World();
        var work = Work(world);
        var to = await Ready(work, Way.Drive);
        Same((On('D', "Disks"), "/data"), (to.Path, to.Folder));
        var result = await work.MoveAll(Main, to);
        Ok(result);
        string file = On('D', @"Disks\work.vhdx");
        var row = await Row(work, file);
        Same((State.Connected, "/data", "Work", result.Unfinished), (row.State, row.Linux!.Folder, row.Disk.Title, row.Unfinished!.Id));
        Ok(await work.Old(result.Unfinished!.Value, true));
        True(!world.Pc.Files.ContainsKey(Main), "The old file is still there.");
        world.Clean();
    }

    public async Task A_disk_comes_back_to_the_drive_where_its_old_file_was_kept()
    {
        using var world = new World();
        // It is called like its file, because nobody gave it another name.
        world.Data.Save(world.Data.Disk(Main)! with { Title = null });
        var work = Work(world);
        var there = await work.MoveAll(Main, await Ready(work, Way.Drive));
        Ok(there);
        Ok(await work.Old(there.Unfinished!.Value, false));
        await work.Look();
        string file = On('D', @"Disks\work.vhdx");
        var to = (await work.Places(file)).All.First(place => place.Way == Way.Drive && Rules.Folder(Main).StartsWith(place.Path[..2], StringComparison.OrdinalIgnoreCase));
        var back = await work.MoveAll(file, to with { Path = Rules.Folder(Main) });
        Ok(back);
        string next = Rules.Join(Rules.Folder(Main), "work-2.vhdx");
        var row = await Row(work, next);
        Same((State.Connected, "/data", "work"), (row.State, row.Linux!.Folder, row.Disk.Title));
        True(world.Pc.Files.ContainsKey(Main), "The file that the person kept is gone.");
        Ok(await work.Old(back.Unfinished!.Value, true));
        True(world.Pc.Files.ContainsKey(Main) && !world.Pc.Files.ContainsKey(file), "Another file than the one of this move was deleted.");
        world.Clean();
    }

    public async Task Everything_goes_to_a_new_disk_that_takes_the_name_and_the_folder()
    {
        using var world = new World();
        var work = Work(world);
        var to = await Ready(work, Way.NewDisk);
        var result = await work.MoveAll(Main, to with { Name = "work2", Capacity = 32L << 30 });
        Ok(result);
        string file = Rules.Join(Disks, "work2.vhdx");
        var (now, old) = (await Row(work, file), await Row(work, Main));
        Same((State.Connected, "/data", "Work"), (now.State, now.Linux!.Folder, now.Disk.Title));
        Same((State.Off, "Work, old"), (old.State, old.Disk.Title));
        True(world.Pc.Files[file].Entries.SetEquals(["one", "two", "three"]), "Not every file arrived.");
        Ok(await work.Old(result.Unfinished!.Value, false));
        world.Clean();
    }

    /// <summary>The name is a word for the person, and Linux takes only plain letters for a folder.</summary>
    public async Task A_new_disk_may_have_any_name_and_stands_in_the_folder_that_is_shown()
    {
        using var world = new World();
        var work = Work(world);
        var to = await Ready(work, Way.NewDisk);
        Same(Disks, to.Place ?? to.Folder);
        Ok(await work.MoveAll(Main, to with { Name = "Work 2027, new", Capacity = 32L << 30 }));
        string file = Rules.Join(Disks, "Work-2027-new.vhdx");
        Same((State.Connected, "/data"), ((await Row(work, file)).State, (await Row(work, file)).Linux!.Folder));
    }

    public async Task Every_new_disk_keeps_the_name_that_the_person_wrote()
    {
        foreach (var (name, plain) in new[] { ("projects copy", "projects-copy"), ("Poze părinți", "Poze-parinti"), ("con", "con-disk"), ("…", "disk"), ("plain", "plain") })
        {
            using var world = new World();
            var work = Work(world);
            await work.Look();
            string file = Rules.Join(Disks, plain + ".vhdx");
            var plan = await work.Plan(name);
            Same("/" + plain, plan.Folder);
            Ok(await work.Create(plan with { Connects = false }));
            Same((name, plain), ((await Row(work, file)).Disk.Title ?? name, plain));
            Refused(Codes.Exists, await work.MakeDisk(Main, Disks, name));
            Ok(await work.MakeDisk(Main, Disks, name + " 2"));
            Same(name + " 2", (await Row(work, Rules.Join(Disks, EngineWork.Plain(name + " 2") + ".vhdx"))).Disk.Title);
            Refused(Codes.Title, await work.MakeDisk(Main, Disks, new string('a', 61)));
        }
    }

    public async Task Everything_goes_into_a_folder_of_a_disk_with_files()
    {
        using var world = new World();
        var work = Work(world);
        await work.Look();
        Ok(await work.Connect(Other, new(world.Ubuntu.Info.Id, "/other")));
        var to = await Ready(work, Way.UsedDisk);
        Same("/other/Work", to.Folder);
        var result = await work.MoveAll(Main, to);
        Ok(result);
        Same("/other", (await Row(work, Other)).Linux!.Folder);
        Same(State.Off, (await Row(work, Main)).State);
    }

    // Care

    public async Task A_backup_says_whether_it_can_be_used_now()
    {
        using var world = new World();
        var work = Work(world);
        await work.Look();
        Ok(await work.BackUp(Main));
        var backup = (await work.Backups(Main)).Single();
        Same((true, true, ""), (backup.IsChecked, backup.IsApart, backup.Code));
        True((await work.Look()).Backed.ContainsKey(Main), "The row does not know its backup.");
        world.Pc.Free.Remove('D');  // Its drive was unplugged.
        backup = (await work.Backups(Main)).Single();
        Same((false, Codes.DriveMissing), (backup.IsChecked, backup.Code));
        True(!(await work.Look()).Backed.ContainsKey(Main), "A backup on a drive that is away was offered.");
    }

    /// <summary>The panel says "Stopped. work is as it was before." So nothing may wait for an answer afterwards.</summary>
    public async Task A_stopped_backup_leaves_everything_as_it_was_before()
    {
        foreach (string step in new[] { "linux", "copy", "compare" })
        {
            using var world = new World();
            var work = Work(world);
            await work.Look();
            using var stop = new CancellationTokenSource();
            var result = await work.BackUp(Main, null, false, progress => { if (progress.Step == step) stop.Cancel(); }, stop.Token);
            // In the last moment it is too late to stop, and then the backup is complete.
            if (step != "compare") Same((step, End.Stopped), (step, result.End));
            Same((Guid?)null, result.Unfinished);
            Same(State.Connected, (await Row(work, Main)).State);
            Same(result.Ok ? 1 : 0, (await work.Backups(Main)).Length);
            world.Clean();
        }
    }

    public async Task A_stopped_new_disk_leaves_nothing()
    {
        foreach (string step in new[] { "linux", "file", "attach" })
        {
            using var world = new World();
            var work = Work(world);
            await work.Look();
            using var stop = new CancellationTokenSource();
            var result = await work.Create(new("music", Disks, 32L << 30, world.Ubuntu.Info, "/music"), progress => { if (progress.Step == step) stop.Cancel(); }, stop.Token);
            if (result.Ok) continue;  // It was too late to stop, and then it is complete.
            Same((step, End.Stopped, (Guid?)null), (step, result.End, result.Unfinished));
            Same(2, (await work.Look()).Overview.Disks.Length);
            True(!world.Pc.Files.ContainsKey(Rules.Join(Disks, "music.vhdx")), "The new file is still there.");
            world.Clean();
        }
    }

    public async Task A_backup_whose_copy_differs_is_undone_and_can_be_tried_again()
    {
        using var world = new World();
        var work = Work(world);
        await work.Look();
        world.Pc.BadCopy = true;
        var result = await work.BackUp(Main);
        Refused(Codes.Different, result);
        Same(null, result.Unfinished);
        Same(State.Connected, (await Row(work, Main)).State);
        Ok(await work.BackUp(Main));
    }

    /// <summary>Earlier work belongs to the person. New work on the same disk names it and changes nothing.</summary>
    public async Task Earlier_work_is_never_undone_in_silence()
    {
        using var world = new World();
        world.Pc.CutAt = world.Pc.Actions + 8;
        await world.Engine.Move(Main, On('D', @"Disks\work.vhdx"));
        world.Restart(false);
        var open = world.Data.Works.Single();
        var work = Work(world);
        await work.Look();
        var result = await work.BackUp(Main);
        Refused(Codes.Unfinished, result);
        Same(open.Id, result.Unfinished);
        Same(open.Id, world.Data.Works.Single().Id);
    }

    public async Task A_disk_whose_file_is_gone_leaves_the_list_and_frees_its_name()
    {
        using var world = new World(auto: true) { Lost = Main };
        world.Pc.StopWsl();
        world.Pc.Files.Remove(Main);
        world.Pc.Open(world.Ubuntu);
        var work = Work(world);
        Same(State.FileMissing, (await Row(work, Main)).State);
        Ok(await work.Forget(Main));
        True((await work.Look()).Overview.Disks.All(view => view.Disk.Path != Main), "The row is still there.");
        world.Clean();
    }

    public async Task A_connected_disk_is_not_forgotten()
    {
        using var world = new World();
        var work = Work(world);
        await work.Look();
        Refused(Codes.Busy, await work.Forget(Main));
    }

    public async Task Podman_ends_only_with_the_containers_that_the_person_saw()
    {
        using var world = new World();
        world.Ubuntu.Podman = ["web"];
        var work = Work(world);
        var seen = (await work.Holders(Main)).Single();
        world.Ubuntu.Podman = ["web", "db"];
        Same(2, (await work.EndPodman(Main, seen))!.Containers.Length);
        world.Ubuntu.Stubborn = true;
        seen = (await work.Holders(Main)).Single();
        Same(seen, await work.EndPodman(Main, seen));
        True(log.Last().Contains("cannot stop web"), "The words of Podman are lost.");
        world.Ubuntu.Stubborn = false;
        Same(null, await work.EndPodman(Main, seen));
        Ok(await work.Disconnect(Main));
    }

    // Finding

    public async Task Found_disks_come_into_the_list_with_their_folder_and_their_backups()
    {
        using var world = new World();
        var work = Work(world);
        await work.Look();
        Ok(await work.BackUp(Main));
        Ok(await work.Disconnect(Main));
        foreach (string file in Directory.GetFiles(world.Folder)) File.Delete(file);  // The app was unpacked anew.
        world.Restart();
        work = Work(world);
        Same(0, (await work.Look()).Overview.Disks.Length);
        var finds = await work.Find(Everywhere);
        var found = finds.Disks;
        Same($"{Main}, {Other}", string.Join(", ", found.Select(disk => disk.Path).Order(StringComparer.Ordinal).Reverse()));
        var main = found.Single(disk => disk.Path == Main);
        Same(("Work", "/data"), (main.Name, main.Folder));
        Same(("Work", false), (finds.Backups.Single().Name, finds.Backups.Single().IsListed));
        Same(0, world.Data.Backups.Length);  // Looking adds nothing.
        Ok(await work.Add(found, finds.Backups));
        Same(1, (await work.Backups(Main)).Length);
        Ok(await work.Connect(Main, new(world.Ubuntu.Info.Id, main.Folder!, false)));
        Same("/data", (await Row(work, Main)).Linux!.Folder);
        finds = await work.Find(Everywhere);
        Same((0, 0), (finds.Disks.Length, finds.Backups.Length));
    }

    /// <summary>Only the place and the kind that the person chose. What was found stays after a stop, and the search can go on from there.</summary>
    public async Task A_search_keeps_to_its_place_and_goes_on_after_a_stop()
    {
        using var world = new World();
        string film = On('D', @"Films\film.vhdx"), scan = On('D', @"Scans\scan.vhdx");
        world.Add(film, [1]);
        world.Add(scan, [2]);
        var work = Work(world);
        await work.Look();
        Same(film, (await work.Find(new([On('D', "Films")]))).Disks.Single().Path);
        Same(0, (await work.Find(new([On('D', "Films")], Disks: false))).Disks.Length);
        using var stop = new CancellationTokenSource();
        var some = await work.Find(new([On('D', "Films"), On('D', "Scans")]), looking: step => { if (step.New is not null) stop.Cancel(); }, cancel: stop.Token);
        Same((true, 1), (some.IsStopped, some.Disks.Length));
        True(some.Left.Length > 0, "Nobody knows where it did not look.");
        var all = await work.Find(new([On('D', "Films"), On('D', "Scans")]), goesOn: true);
        Same((false, 2, 0), (all.IsStopped, all.Disks.Length, all.Left.Length));
        Same(2, (await work.Look()).Overview.Disks.Length);  // Still only what the person added.
    }

    /// <summary>A copy that anybody made by hand is no backup of this app. It is named, not hidden.</summary>
    public async Task A_backup_without_a_description_is_named_and_stays_readable()
    {
        using var world = new World();
        var work = Work(world);
        await work.Look();
        Ok(await work.BackUp(Main));
        var backup = (await work.Backups(Main)).Single();
        Same((Role.Backup, "Work", Main), (await work.Inspect([backup.Path]))[0] is { } known ? (known.Role, known.Note!.Title, known.Listed!.Path) : default);
        world.Pc.Describe(backup.Path, null);
        // The person can still look inside or make a disk from it, so what it is stays readable.
        Same((null, true), (await work.Inspect([backup.Path]))[0] is { } bare ? (bare.Note, bare.IsDisk) : default);
    }

    public async Task Several_files_get_an_answer_each()
    {
        using var world = new World();
        string film = On('D', @"Films\film.vhdx"), gone = On('D', @"Films\gone.vhdx");
        world.Add(film, [1]);
        var work = Work(world);
        await work.Look();
        var facts = await work.Inspect([film, Main, gone]);
        Same((true, true, Codes.FileMissing), (facts[0].IsDisk, facts[1].IsListed, facts[2].File.Fault));
        var answers = await work.AddFiles([film, gone]);
        Ok(answers[0].Result);
        Refused(Codes.FileMissing, answers[1].Result);
        Same(3, (await work.Look()).Overview.Disks.Length);
        Same(State.Off, (await Row(work, film)).State);  // It only came into the list.
    }

    /// <summary>A list that cannot be read is no reason to know nothing. The window says it, and the search brings the disks back.</summary>
    public async Task A_list_that_cannot_be_read_is_put_aside_and_said()
    {
        using var world = new World();
        await Work(world).Look();
        File.WriteAllText(Path.Combine(world.Folder, "disks.json"), "{ half a li");
        world.Restart();
        var work = Work(world);
        var seen = await work.Look();
        Same(0, seen.Overview.Disks.Length);
        Same(1, seen.PutAside.Length);
        True(File.ReadAllText(Path.Combine(world.Folder, seen.PutAside[0])) == "{ half a li", "The old list is not there any more.");
        Ok(await work.Add((await work.Find(Everywhere)).Disks));
        Same(2, (await work.Look()).Overview.Disks.Length);
    }

    /// <summary>The switch beside a disk says what is true, whether Linux has the disk, never had it or is gone.</summary>
    public async Task The_wish_to_come_back_can_be_changed_at_any_time()
    {
        using var world = new World();
        var work = Work(world);
        await work.Look();
        foreach (bool on in new[] { false, true, false })
        {
            foreach (string path in new[] { Main, Other }) Ok(await work.SetReturns(path, on));
            await work.Look();
            foreach (string path in new[] { Main, Other }) Same(on, (await Row(work, path)).Returns);
        }
        Same(State.Connected, (await Row(work, Main)).State);
    }

    public async Task A_disk_that_is_not_connected_is_named_as_a_place_that_needs_it()
    {
        using var world = new World();
        var work = Work(world);
        await work.Look();
        var off = (await work.Places(Main)).All.Single(place => place.IsOff);
        Same(Other, off.Path);
        Ok(await work.Connect(Other));
        await work.Look();
        Same(false, (await work.Places(Main)).All.Any(place => place.IsOff));
    }

    /// <summary>Windows was installed anew, and only the drive with the backups is left. The disk comes back with its name and its folder in Linux.</summary>
    public async Task A_disk_of_which_only_a_backup_is_left_is_made_again()
    {
        using var world = new World();
        var work = Work(world);
        await work.Look();
        Ok(await work.BackUp(Main));
        Ok(await work.Disconnect(Main));
        foreach (string file in Directory.GetFiles(world.Folder)) File.Delete(file);
        world.Pc.Files.Remove(Main);
        world.Restart();
        work = Work(world);
        Same(0, (await work.Look()).Overview.Disks.Length);
        var finds = await work.Find(Everywhere);
        Same(1, finds.Disks.Length);  // The other disk, which has no backup.
        var lost = finds.Lost.Single();
        Same("Work", lost.Name);
        Same(0, (await work.Holders(lost.Path)).Length);
        Ok(await work.PutBack(lost.Path, lost.Newest));
        await work.Look();
        var row = await Row(work, lost.Path);
        Same((State.Off, "Work"), (row.State, row.Disk.Title));
        // The backup knows the folder, but not which Linux is meant now. So the person is asked once.
        Same((false, "/data"), (row.Home.IsMade, row.Home.Folder));
        Refused(Codes.NoChoice, await work.Connect(lost.Path));
        Ok(await work.Connect(lost.Path, new(world.Ubuntu.Info.Id, row.Home.Folder!, false)));
        Same("/data", (await Row(work, lost.Path)).Linux!.Folder);
        Same(0, (await work.Find(Everywhere)).Lost.Length);
    }

    /// <summary>A repair and a disk of its own need a Linux only after the copy. Nobody waits an hour for the copy and hears then that there is none.</summary>
    public async Task Without_a_Linux_for_the_work_nothing_is_copied_first()
    {
        using var world = new World();
        world.Data.Save(world.Data.Disk(Other)! with { DistributionId = null, Mount = null });
        var work = Work(world);
        await work.Look();
        string before = Files(world);
        foreach (var act in new Func<Guid?, Task<Result>>[]
            { linux => work.Check(Other, linux), linux => work.Repair(Other, new(Safe), false, linux), linux => work.MakeDisk(Other, Disks, "second", linux), linux => work.Enlarge(Other, 200L << 30, new(true, false, linux)) })
        {
            int done = world.Pc.Did.Count;
            foreach (Guid? nobody in new Guid?[] { null, Guid.NewGuid() })
            {
                Refused(Codes.NoLinux, await act(nobody));
                True(!world.Pc.Did.Skip(done).Any(line => line.StartsWith("copy")), "It was copied before anybody noticed that no Linux is there.");
                Same(0, world.Engine.Unfinished.Length);
            }
            Same(before, Files(world));
            Ok(await act(world.Debian.Info.Id));
            before = Files(world);
        }
        static string Files(World world) => string.Join(' ', world.Pc.Files.Keys.Order());
    }

    /// <summary>The disk is in no list yet, so without a row of its own nobody could go on with it or take back what was begun.</summary>
    public async Task A_disk_that_was_coming_back_when_the_power_went_has_a_row_with_its_name_and_two_ways_out()
    {
        foreach (bool goesOn in new[] { true, false })
            foreach (bool isNew in new[] { true, false })
                await AtEachPoint(() =>
                {
                    var world = new World();
                    Ok(world.Engine.Backup(Main, On('D', "Backups")).GetAwaiter().GetResult());
                    Ok(world.Engine.Disconnect(Main).GetAwaiter().GetResult());
                    world.Engine.Forget(Main);
                    if (isNew) world.Pc.Files.Remove(world.Lost = Main);
                    return world;
                }, world => isNew ? world.Engine.PutBack(world.Data.Backups.Single().Output, Moved) : world.Engine.Clone(world.Data.Backups.Single().Output, Moved, "Work of December", world.Ubuntu.Info.Id), async world =>
                {
                    var work = Work(world);
                    await work.Look();
                    if (world.Engine.Unfinished.Length == 0) return;
                    var row = await Row(work, Moved);
                    Same((State.Unfinished, isNew ? "Work" : "Work of December"), (row.State, row.Disk.Title));
                    if (!goesOn && Engine.CanUndo(row.Unfinished!)) Ok(await work.Undo(row.Unfinished!.Id));
                    else Ok(await work.Continue(row.Unfinished!.Id));
                    var after = (await work.Look()).Overview.Disks.Where(view => view.Disk.Path == Moved).ToArray();
                    Same(world.Pc.Files.ContainsKey(Moved), after.Length == 1);
                    True(after.All(view => view.State == State.Off), "The disk came back and is not whole.");
                });
    }

    /// <summary>Windows was installed anew while a copy was half done. No list knows the file any more, and it can take as much room as the disk.</summary>
    public async Task An_unfinished_file_that_nobody_knows_can_be_deleted()
    {
        using var world = new World();
        var work = Work(world);
        await work.Look();
        string whole = On('D', $@"Backups\~{new string('a', 32)}.vhdx"), alone = On('D', $@"Backups\~{new string('b', 32)}.vhdx"), half = On('D', $@"Backups\~{new string('c', 32)}.vhdx");
        world.Pc.Files[whole] = world.Pc.Files[Main].Copy(world.Pc.NewId());
        world.Pc.Files[alone] = world.Pc.Files[Main].Copy(world.Pc.NewId());
        world.Pc.Files[alone].Image = Guid.NewGuid();
        world.Pc.Files[alone].Uuid = Guid.NewGuid();
        world.Pc.Files[half] = new() { Id = world.Pc.NewId(), Broken = true };
        var rests = (await work.Find(Everywhere)).Rests!.OrderBy(rest => rest.Path).ToArray();
        Same($"{whole} {Main} True, {alone}  True, {half}  False", string.Join(", ", rests.Select(rest => $"{rest.Path} {rest.Whole} {rest.IsDisk}")));
        // Between the look and the yes somebody put another file there.
        Same(Codes.Changed, (await work.DeleteRest(rests[0] with { FileId = "another" })).Code);
        foreach (var rest in rests) Ok(await work.DeleteRest(rest));
        Same(0, (await work.Find(Everywhere)).Rests!.Length);
        True(world.Pc.Files.ContainsKey(Main), "The disk itself went.");
    }

    /// <summary>Who knows where the file is now needs no search. The same row follows it, and a copy beside the disk is no moved file.</summary>
    public async Task A_moved_file_can_be_pointed_at_and_its_disk_keeps_its_row()
    {
        using var world = new World();
        var work = Work(world);
        await work.Look();
        Ok(await work.Disconnect(Main));
        string now = On('D', @"Elsewhere\moved.vhdx");
        world.Pc.Files[now] = world.Pc.Files[Main].Copy(world.Pc.NewId());
        Same((Main, false), ((await work.Inspect([now])).Single() is var copy ? copy.Listed!.Path : "", copy.IsMoved));
        world.Pc.Files.Remove(Main);
        Same((Main, true), ((await work.Inspect([now])).Single() is var moved ? moved.Listed!.Path : "", moved.IsMoved));
        world.Pc.Free.Remove('D', out long free);  // The drive of the list is away, so nobody knows whether the file moved.
        Same(false, (await work.Inspect([now])).Single().IsMoved);
        world.Pc.Free['D'] = free;
        Ok((await work.AddFiles([now])).Single().Result);
        Same(2, (await work.Look()).Overview.Disks.Length);
        Same(("Work", State.Off), ((await Row(work, now)).Disk.Title, (await Row(work, now)).State));
    }

    /// <summary>Somebody moved the file in Explorer. The row of the disk leads to the search, and adding it corrects the place in place of making a second row.</summary>
    public async Task A_disk_that_was_moved_by_hand_is_found_and_keeps_its_row()
    {
        using var world = new World();
        var work = Work(world);
        await work.Look();
        Ok(await work.Disconnect(Main));
        string now = On('D', @"Elsewhere\moved.vhdx");
        world.Pc.Files.Remove(Main, out var disk);
        world.Pc.Files[now] = disk!;
        Same(State.FileMissing, (await Row(work, Main)).State);
        var found = (await work.Find(Everywhere)).Disks.Single(one => one.Path == now);
        Same(Main, found.Was);
        Ok(await work.Add([found]));
        Same(2, (await work.Look()).Overview.Disks.Length);
        Same("Work", (await Row(work, now)).Disk.Title);
        Ok(await work.Connect(now));
        Same("/data", (await Row(work, now)).Linux!.Folder);
        world.Pc.Free.Remove('D');  // Its drive is away. That is no lost file.
        Same(0, (await work.Find(Everywhere)).Disks.Length);
    }

    /// <summary>Years later only reading it again can tell whether a backup is still whole. The disk stays connected meanwhile.</summary>
    public async Task A_backup_can_be_read_again_and_a_bad_one_is_named()
    {
        using var world = new World();
        var work = Work(world);
        await work.Look();
        Ok(await work.BackUp(Main));
        var backup = (await work.Backups(Main)).Single();
        Ok(await work.CheckBackup(backup));
        Same(State.Connected, (await Row(work, Main)).State);
        world.Pc.Files[backup.Path].Blocks[0]++;
        Refused(Codes.Different, await work.CheckBackup(backup));
        Same(false, (await work.Backups(Main)).Single().IsChecked);
    }

    public async Task A_backup_goes_only_with_its_description()
    {
        using var world = new World();
        var work = Work(world);
        await work.Look();
        var made = await work.BackUp(Main);
        Ok(made);
        var backup = (await work.Backups(Main)).Single();
        Same(backup.Path, made.Backup!.Output);
        Ok(await work.DeleteBackup(backup));
        True(!world.Pc.Files.ContainsKey(backup.Path) && !world.Pc.Texts.ContainsKey(backup.Path), "Something of the backup is left.");
        Same(0, (await work.Backups(Main)).Length);
        Same(State.Connected, (await Row(work, Main)).State);
    }

    public async Task A_file_that_is_no_disk_is_refused_with_its_reason()
    {
        using var world = new World();
        string file = On('C', @"Disks\letter.vhdx");
        world.Pc.Plain[file] = "";
        Refused(Codes.NoDisk, (await Work(world).AddFiles([file])).Single().Result);
    }

    // Old names

    public async Task Only_what_the_person_ticks_goes_and_what_is_left_is_not_counted_again()
    {
        using var world = new World();
        world.Ubuntu.Others.UnionWith(["/data2", "/photos", "/old"]);
        world.Ubuntu.Folders["/photos"] = ["a.jpg"];
        var work = Work(world);
        Same(2, (await work.Look()).OldNames);
        var (names, silent) = await work.OldNames();
        Same(0, silent.Length);
        Same("/data2, /old, /photos", string.Join(", ", names.Select(old => old.Name.Folder).Order(StringComparer.Ordinal)));
        True(names.All(old => old.Name.Folder != "/data"), "The folder of a connected disk was offered.");
        OldName One(string folder) => names.First(old => old.Name.Folder == folder);
        Same("free", (await work.FreeNames([One("/data2")])).Single().Name.State);
        True(world.Ubuntu.Others.Contains("/old") && world.Ubuntu.Others.Contains("/photos"), "More went than was ticked.");
        await work.LeaveNames([One("/old")]);
        Same(0, (await work.Look()).OldNames);
        Same(true, (await work.OldNames()).Names.First(old => old.Name.Folder == "/old").IsLeft);
    }

    public async Task A_Linux_that_does_not_answer_is_named()
    {
        using var world = new World();
        world.Debian.Dead = true;
        var work = Work(world);
        await work.Look();
        Same("Debian", string.Join(", ", (await work.OldNames()).Silent));
    }
}
