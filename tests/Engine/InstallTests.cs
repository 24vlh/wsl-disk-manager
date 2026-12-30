using static WslDisks.Tests.World;

namespace WslDisks.Tests;

/// <summary>What the app lacks in a Linux and installs there when the person presses the button.</summary>
internal sealed class InstallTests
{
    private static World Without(bool python = true)
    {
        var world = new World();
        if (python) world.Ubuntu.NoPython = true;
        else (world.Ubuntu.MissingTools, world.Ubuntu.SeldomMissing) = (["mkfs.ext4"], ["fstrim"]);
        return world;
    }

    public async Task A_refusal_names_the_Linux_and_how_it_installs_programs()
    {
        foreach (bool python in new[] { true, false })
        {
            using var world = Without(python);
            var result = await world.Engine.Create(world.Choice());
            Refused(python ? Codes.Python : Codes.Tools, result);
            Same($"Ubuntu {world.Ubuntu.Info.Id} apt", $"{result.Facts!["name"]} {result.Facts["linux"]} {result.Facts["manager"]}");
            Same(null, result.Unfinished);
            world.Clean();
        }
    }

    public async Task Nothing_is_installed_by_anything_but_the_wish_of_the_person()
    {
        // Every way in which the app speaks to a Linux by itself or for another job.
        using var world = Without();
        world.Debian.NoPython = true;
        await world.Engine.Look();
        await world.Engine.Look();
        await world.Engine.Why(Main);
        await world.Engine.Create(world.Choice());
        await world.Engine.Connect(Other, world.Ubuntu.Info.Id, "/other");
        await world.Engine.Disconnect(Main);
        await world.Engine.BringBack();
        await world.Engine.PauseAll();
        await world.Engine.GoOn();
        await world.Engine.Start(world.Debian.Info.Id);
        await world.Engine.Restart();
        world.Restart();
        await world.Engine.Look();
        Same(0, world.Pc.Did.Count(line => line.StartsWith("fetch") || line.StartsWith("install")));
        Same(true, world.Ubuntu.NoPython && world.Debian.NoPython);
    }

    public async Task What_is_missing_comes_and_the_refused_work_succeeds()
    {
        foreach (var kit in new[] { Kit.Python, Kit.Tools })
        {
            using var world = Without(kit == Kit.Python);
            Same(false, (await world.Engine.Create(world.Choice())).Ok);
            var steps = new List<Progress>();
            var result = await world.Engine.Install(world.Ubuntu.Info.Id, kit, steps.Add);
            Ok(result);
            Same(world.Ubuntu.Info.Id, result.Distribution);
            Same($"fetch {kit} Ubuntu, install {kit} Ubuntu", string.Join(", ", world.Pc.Did.Where(line => line.StartsWith("fetch") || line.StartsWith("install"))));
            // It can be stopped as long as nothing was installed.
            Same("linux True, fetch True, install False, check False", string.Join(", ", steps.Select(step => $"{step.Step} {step.CanStop}")));
            Same(0, world.Ubuntu.SeldomMissing.Length);
            Ok(await world.Engine.Create(world.Choice()));
            world.Clean();
        }
    }

    public async Task What_is_there_already_is_not_installed_again()
    {
        using var world = new World();
        Ok(await world.Engine.Install(world.Ubuntu.Info.Id, Kit.Python));
        Ok(await world.Engine.Install(world.Ubuntu.Info.Id, Kit.Tools));
        Same(0, world.Pc.Did.Count(line => line.StartsWith("fetch") || line.StartsWith("install")));
        // A program that only a few operations need is missing too.
        world.Ubuntu.SeldomMissing = ["fstrim"];
        Ok(await world.Engine.Install(world.Ubuntu.Info.Id, Kit.Tools));
        Same(1, world.Pc.Did.Count(line => line.StartsWith("install")));
    }

    public async Task It_is_done_only_when_Python_really_starts()
    {
        foreach (var kit in new[] { Kit.Python, Kit.Tools })
        {
            using var world = Without(kit == Kit.Python);
            world.Ubuntu.InstallsNothing = true;
            var result = await world.Engine.Install(world.Ubuntu.Info.Id, kit);
            Refused(Codes.NotInstalled, result);
            Same("Ubuntu", result.Facts!["name"]);
        }
    }

    public async Task Each_reason_is_told_and_a_second_attempt_can_succeed()
    {
        foreach (string code in new[] { Codes.Offline, Codes.Source, Codes.ManagerBusy, Codes.LinuxFull, Codes.Half, Codes.LinuxReadOnly, Codes.NoManager, Codes.NotInstalled })
            foreach (bool late in new[] { false, true })
            {
                using var world = Without();
                (late ? world.Ubuntu.InstallFaults : world.Ubuntu.FetchFaults).Enqueue(code);
                var result = await world.Engine.Install(world.Ubuntu.Info.Id, Kit.Python);
                Refused(code, result);
                Same("E: The words of the package manager", result.Detail);
                Same(true, world.Ubuntu.NoPython);
                Ok(await world.Engine.Install(world.Ubuntu.Info.Id, Kit.Python));
            }
    }

    public async Task A_stop_before_the_installation_changes_nothing()
    {
        using var world = Without();
        world.Ubuntu.Fetching = new TaskCompletionSource().Task;
        using var stop = new CancellationTokenSource(100);
        var result = await world.Engine.Install(world.Ubuntu.Info.Id, Kit.Python, cancel: stop.Token);
        Same($"{End.Stopped} {Codes.Cancelled}", $"{result.End} {result.Code}");
        // In the last moment too, when the download has just ended.
        world.Ubuntu.Fetching = null;
        using var late = new CancellationTokenSource();
        result = await world.Engine.Install(world.Ubuntu.Info.Id, Kit.Python, step => { if (step.Step == "install") late.Cancel(); }, late.Token);
        Same(End.Stopped, result.End);
        Same(0, world.Pc.Did.Count(line => line.StartsWith("install")));
        world.Clean();
    }

    public async Task Nothing_is_installed_when_the_drive_of_that_Linux_is_full()
    {
        using var world = Without();
        world.Ubuntu.Info = world.Ubuntu.Info with { File = On('C', @"Linux\ext4.vhdx") };
        world.Pc.Free['C'] = 500 << 20;
        var result = await world.Engine.Install(world.Ubuntu.Info.Id, Kit.Python);
        Refused(Codes.LinuxFull, result);
        Same(0, world.Pc.Did.Count(line => line.StartsWith("fetch")));
        world.Pc.Free['C'] = 5L << 30;
        Ok(await world.Engine.Install(world.Ubuntu.Info.Id, Kit.Python));
    }

    public async Task WSL_is_not_ended_while_something_is_installed()
    {
        // The model refuses an installation that does not hold the gate, and a restart waits for the same one.
        using var world = Without();
        var gate = await world.Pc.Gate(_ => { }, default);
        var work = world.Engine.Install(world.Ubuntu.Info.Id, Kit.Python);
        await Task.Delay(100);
        Same(false, work.IsCompleted || world.Pc.Did.Any(line => line.StartsWith("install")));
        gate.Dispose();
        Ok(await work);
    }

    public async Task What_is_shown_of_a_Linux_says_how_it_can_be_helped()
    {
        using var world = Without();
        var view = (await world.Engine.Look()).Distributions.Single(view => view.Distribution.Id == world.Ubuntu.Info.Id);
        Same($"False {Codes.Python} apt", $"{view.Answered} {view.Code} {view.Facts!["manager"]}");
    }
}
