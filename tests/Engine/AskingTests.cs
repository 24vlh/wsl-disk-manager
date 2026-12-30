using WslDisks.App;
using static WslDisks.Tests.World;

namespace WslDisks.Tests;

/// <summary>What stands between the window and the disks: it asks when a Linux lacks a program, and the refused work goes on by itself after a yes.</summary>
internal sealed partial class WindowTests
{
    /// <summary>Everything that a person can begin with a disk and that needs its Linux.</summary>
    private static (string Name, Func<World, IDiskWork, Task<Result>> Act)[] Begun =>
    [
        ("connect", (w, e) => e.Connect(Other, new(w.Ubuntu.Info.Id, "/other", false))),
        ("connect with a folder that is saved first", (w, e) => e.Connect(Main, new(w.Ubuntu.Info.Id, "/songs", true))),
        ("disconnect", (_, e) => e.Disconnect(Main)),
        ("create", async (_, e) => await e.Create(await e.Plan("music") with { Folder = "/songs", Returns = true })),
        ("choose", (w, e) => e.Choose(Main, new(w.Ubuntu.Info.Id, "/data", true))),
        ("come back after a restart", (_, e) => e.SetReturns(Main, true)),
        ("enlarge", (_, e) => e.Enlarge(Main, 96L << 30, new(true))),
        ("make smaller", (_, e) => e.GiveBack(Main, new(true))),
        ("repair", (_, e) => e.Repair(Main, new(Safe))),
        ("check", (_, e) => e.Check(Main)),
        ("back up", (_, e) => e.BackUp(Main, new(Safe))),
        ("back up and leave", (_, e) => e.BackUp(Main, new(Safe), true)),
        ("move", async (_, e) => await e.MoveAll(Main, (await e.Places(Main)).All.First(to => to.Way == Way.Drive) with { OldName = "old" })),
        ("move to a new disk", async (_, e) => await e.MoveAll(Main, (await e.Places(Main)).All.First(to => to.Way == Way.NewDisk) with { Name = "roomy", OldName = "old" })),
        ("copy a disk", (_, e) => e.MakeDisk(Main, Disks, "second")),
        ("copy files", (_, e) => e.CopyFiles(Main, Other, new(Names: Clash.Both))),
        ("take files out", (_, e) => e.TakeOut(Main, null, On('D', "Out"))),
        ("look inside", (_, e) => e.LookInside(Main, "")),
        ("start", (w, e) => e.Start(w.Ubuntu.Info.Id))
    ];

    private static void Lose(World world, bool python)
    {
        foreach (var linux in new[] { world.Ubuntu, world.Debian }) (linux.NoPython, linux.MissingTools) = (python, python ? [] : ["mkfs.ext4"]);
    }

    /// <summary>A person who says yes, and what they were asked.</summary>
    private static Func<Lack, CancellationToken, Task<bool>> Yes(World world, List<string> asked) => async (lack, _) =>
    {
        asked.Add($"{lack.Kit} in {lack.Name}: {lack.Typed}");
        return (await world.Engine.Install(lack.Linux, lack.Kit)).Ok;
    };

    public async Task After_a_yes_and_an_installation_every_refused_work_is_done_with_what_the_person_had_filled_in()
    {
        int times = 0;
        foreach (bool python in new[] { true, false })
            foreach (var (name, act) in Begun)
                foreach (bool isOff in new[] { false, true })
                {
                    using var world = new World();
                    var asked = new List<string>();
                    var work = AskingWork.Around(Work(world), Yes(world, asked));
                    if (isOff) Ok(await work.Disconnect(Main));
                    await work.Look();
                    Lose(world, python);
                    var result = await act(world, work);
                    True(result.Ok, $"\"{name}\" does not go on ({(python ? "Python" : "tools")}, {(isOff ? "off" : "on")}): {result.End} {result.Code} {result.Detail}");
                    True(asked.Count < 3 && asked.All(line => line.StartsWith(python ? "Python in " : "Tools in ")), $"\"{name}\" asks for something else: {string.Join(" | ", asked)}");
                    Same(0, world.Engine.Unfinished.Count(open => !open.IsDone));
                    times += asked.Count;
                    if (name == "create")
                    {
                        var made = (await work.Look()).Overview.Disks.Single(view => view.Disk.Path == Rules.Join(Disks, "music.vhdx"));
                        Same(("/songs", true, State.Connected), (made.Home.Folder, made.Returns, made.State));
                    }
                }
        True(times > Begun.Length, "Hardly any work was refused, so this proves nothing: " + times);
    }

    public async Task Without_a_yes_nothing_is_installed_and_the_refusal_stays_as_it_was()
    {
        foreach (bool python in new[] { true, false })
            foreach (var (name, act) in Begun)
            {
                using var world = new World();
                int asked = 0;
                var work = AskingWork.Around(Work(world), (_, _) => { asked++; return Task.FromResult(false); });
                await work.Look();
                Lose(world, python);
                Result result;
                try { result = await act(world, work); }
                catch (Refusal refusal) { result = Result.Of(refusal, false); }
                Same(0, world.Pc.Did.Count(line => line.StartsWith("fetch") || line.StartsWith("install")));
                if (asked == 0) continue;
                Same(1, asked);
                Refused(python ? Codes.Python : Codes.Tools, result);
                True(Lack.Of(result) is { Manager: "apt" }, $"The refusal of \"{name}\" does not say how it comes");
            }
    }

    public async Task What_the_window_begins_by_itself_asks_nobody_and_says_why()
    {
        using var world = new World();
        var work = AskingWork.Around(Work(world), (lack, _) => throw new InvalidOperationException("A question came out of nothing: " + lack.Typed));
        await work.Look();
        Lose(world, true);
        await work.Look();
        var answer = await work.CheckFolder(null, world.Ubuntu.Info.Id, "/songs");
        Same((FolderState.Unknown, Codes.Python), (answer.State, answer.Why?.Code));
        Refused(Codes.Python, await work.CountInside(Main, null));
        True((await work.Look()).Overview.Distributions.Any(view => !view.Answered && Lack.Of(new(End.Refused, view.Code, Facts: view.Facts)) is not null), "The list of the Linux systems does not say what is missing");
    }

    public async Task A_Linux_whose_way_to_install_is_unknown_gets_no_question()
    {
        using var world = new World();
        world.Ubuntu.Manager = world.Debian.Manager = "";
        var work = AskingWork.Around(Work(world), (_, _) => throw new InvalidOperationException("It promises what the app cannot do"));
        await work.Look();
        Lose(world, true);
        Refused(Codes.Python, await work.Create(await work.Plan("music")));
    }

    public async Task A_stop_while_the_question_stands_there_ends_the_work_as_stopped()
    {
        using var world = new World();
        using var stop = new CancellationTokenSource();
        var work = AskingWork.Around(Work(world), (_, _) => { stop.Cancel(); return Task.FromResult(false); });
        await work.Look();
        Lose(world, true);
        var result = await work.Create(await work.Plan("music"), null, stop.Token);
        Same((End.Stopped, Codes.Cancelled), (result.End, result.Code));
        Same(true, world.Ubuntu.NoPython);
    }

    public async Task An_installation_that_fails_leaves_the_refusal_and_the_work_can_be_tried_again()
    {
        using var world = new World();
        var asked = new List<string>();
        var work = AskingWork.Around(Work(world), Yes(world, asked));
        await work.Look();
        Lose(world, true);
        world.Ubuntu.FetchFaults.Enqueue(Codes.Offline);
        var plan = await work.Plan("music");
        Refused(Codes.Python, await work.Create(plan));
        Ok(await work.Create(plan));
        Same(2, asked.Count);
    }

    public async Task Several_disks_ask_once_about_the_same_Linux()
    {
        using var world = new World();
        int asked = 0;
        var work = AskingWork.Around(Work(world), (_, _) => { asked++; return Task.FromResult(false); });
        await work.Look();
        Lose(world, true);
        await Task.Run(async () =>
        {
            AskingWork.AskOnce();
            for (int i = 0; i < 3; i++) Refused(Codes.Python, await work.Check(Main));
        });
        Same(1, asked);
        // The next work is another wish, so it asks again.
        Refused(Codes.Python, await work.Check(Main));
        Same(2, asked);
    }

    public async Task The_clock_of_a_step_begins_again_with_the_work_and_only_after_an_installation()
    {
        using var world = new World();
        var asked = new List<string>();
        var told = new List<string>();
        await Task.Run(async () =>
        {
            var work = AskingWork.Around(Work(world), async (lack, _) => { told.Add("question"); return (await world.Engine.Install(lack.Linux, lack.Kit)).Ok; });
            await work.Look();
            Lose(world, true);
            world.Ubuntu.FetchFaults.Enqueue(Codes.Offline);
            AskingWork.WhenItGoesOn(() => told.Add("again"));
            var plan = await work.Plan("music");
            // Without internet nothing goes on, so nothing begins again.
            Refused(Codes.Python, await work.Create(plan, step => told.Add(step.Step)));
            Same("question", told[^1]);
            told.Clear();
            Ok(await work.Create(plan, step => told.Add(step.Step)));
            Same(1, told.Count(line => line == "again"));
            Same("again", told[told.IndexOf("question") + 1]);
            True(told.IndexOf("format") > told.IndexOf("again"), "The work was done before its clock began: " + string.Join(' ', told));
        });
        // It belongs to that one piece of work. Another one, begun elsewhere, has its own.
        told.Clear();
        var other = AskingWork.Around(Work(world), Yes(world, asked));
        Lose(world, true);
        Ok(await other.Check(Main));
        Same("1 ", $"{asked.Count} {string.Join(' ', told)}");
    }

    public async Task A_set_begins_again_only_when_nothing_of_it_was_done()
    {
        using var world = new World();
        var asked = new List<string>();
        var real = Work(world);
        var work = AskingWork.Around(real, Yes(world, asked));
        await work.Look();
        Lose(world, true);
        var set = await work.BackUpSet([Main, Other], "both", new(Safe));
        True(set.Ok, "The set is not complete: " + string.Join(", ", set.Disks.Select(disk => disk.Result.Code)));
        True(asked.Count is 1 or 2, "It asked " + asked.Count + " times");

        // Half of it is done. A second time would back up the first disk twice, so the person gets the answer and the panel offers what is missing.
        int began = 0;
        var half = AskingWork.Around(Half.Of(() => began++), (_, _) => Task.FromResult(began < 3));
        var answer = await half.BackUpSet([Main, Other], "both", new(Safe));
        Same((1, 1), (began, answer.Disks.Count(disk => disk.Result.Ok)));
    }

    /// <summary>A PC on which the second disk of every set lacks Python, also after an installation.</summary>
    public class Half : System.Reflection.DispatchProxy
    {
        private Action began = null!;
        public static IDiskWork Of(Action began)
        {
            var half = Create<IDiskWork, Half>();
            ((Half)half).began = began;
            return half;
        }
        protected override object? Invoke(System.Reflection.MethodInfo? method, object?[]? args)
        {
            began();
            var lack = new Result(End.Refused, Codes.Python, Facts: new Dictionary<string, string> { ["linux"] = Guid.NewGuid().ToString(), ["manager"] = "apt" });
            return Task.FromResult(new SetResult(new(Guid.NewGuid(), "both", DateTimeOffset.Now, []), [new(Main, new(End.Done)), new(Other, lack)]));
        }
    }

    public async Task After_a_restart_the_disks_that_waited_for_Python_come_back_too()
    {
        using var world = new World();
        var asked = new List<string>();
        var work = AskingWork.Around(Work(world), Yes(world, asked));
        Ok(await work.SetReturns(Main, true));
        world.Restart(true);
        await work.Look();
        Lose(world, true);
        await work.Look();
        var back = await work.BringBack();
        True(back.Disks.All(item => item.Result.Ok), "A disk stays away: " + string.Join(", ", back.Disks.Select(item => item.Result.Code)));
        Same(back.Disks.Length, back.Disks.Select(item => item.Item1.Path).Distinct().Count());
    }
}
