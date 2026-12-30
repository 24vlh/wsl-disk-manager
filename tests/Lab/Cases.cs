using System.IO.Compression;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text.Json;
using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using WslDisks;

/// <summary>
/// Whole situations on real disks, each with what must come out: a disk in use, a real restart of WSL, names, refusals, moves, an app that ends at any point and a power cut.
/// They stop WSL and end this program, so they run only inside a Hyper-V test machine, and only with a disk that they made themselves.
/// </summary>
/// <param name="second">A folder on another drive.</param>
/// <param name="seconds">How long it may take. The ends in the middle stop before that and go on in the next run.</param>
internal sealed partial class Cases(string data, string folder, string second, Distribution target, int seconds)
{
    private readonly Engine engine = new(new DiskFiles(), new Wsl(), data);
    private readonly string disk = Path.Combine(folder, "case.vhdx");
    /// <summary>The folder in Linux. Cases with another Data folder use another one, so they never meet.</summary>
    private readonly string mount = "/" + Path.GetFileName(data);
    private readonly Stopwatch clock = Stopwatch.StartNew();
    private int faults;
    private string rest = "";

    internal static void OnlyInTheTestMachine()
    {
        using var bios = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\BIOS");
        if (bios?.GetValue("SystemManufacturer") as string != "Microsoft Corporation" || bios.GetValue("SystemProductName") as string != "Virtual Machine")
            throw new InvalidOperationException("This runs only in a Hyper-V test machine.");
    }

    internal async Task<int> Run(string name)
    {
        OnlyInTheTestMachine();
        Directory.CreateDirectory(folder);
        Directory.CreateDirectory(second);
        await (name switch { "use" => Use(), "holders" => Holding(), "container" => Containing(), "move-all" => MovingAll(), "put-back" => PuttingBack(), "damaged" => Damaged(), "restart-app" => Restarting(), "by-administrator" => ByAdministrator(), "restart" => Restart(), "names" => Names(), "refusals" => Refusals(), "two" => Two(), "locks" => Locks(), "rights" => Rights(), "backup" => Backup(), "clone" => Clone(), "old-backup" => OldZip(), "files" => Files(), "from-backup" => FromBackup(), "look" => Looking(), "kept" => Kept(), "earlier" => Earlier(), "once" => Once(), "gone" => Gone(), "paused" => Paused(), "awake" => Awake(), "closed" => Closed(), "set" => Setting(), "search" => Searching(), "account" => Account(), "trouble" => Trouble(), "speed" => Speed(), "outside" => Outside(), "repair" => Repair(), "move" => Move(), "size" => Size(), "before-power-cut" => BeforePowerCut(),
            "after-power-cut" => AfterPowerCut(), _ when name.StartsWith("cut-") => Cuts(name[4..]), _ => throw new ArgumentException(name) });
        Console.WriteLine($"{name}: {(faults == 0 ? "no fault" : $"{faults} FAULTS")}{rest}");
        return faults == 0 ? 0 : 1;
    }

    /// <summary>A disk is not taken away from a program that uses it.</summary>
    private async Task Use()
    {
        await Prepare();
        using var user = Linux("--cd", mount, "--exec", "/bin/sleep", "20");
        await Task.Delay(2000);
        var refused = await engine.Disconnect(disk);
        Check("disconnect is refused while a program uses it", refused.End == End.Refused, Text(refused));
        await Shows(State.Connected);
        await Whole();
        await user.WaitForExitAsync();
        var done = await engine.Disconnect(disk);
        Check("disconnect works after the program ended", done.Ok, Text(done));
        await Shows(State.Off);
        // As a copy tool or a virus scanner does it. That says nothing about the content of the file.
        using (new FileStream(disk, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            await Shows(State.Unknown);
            await Refuses("a file that another program has open", engine.Connect(disk, target.Id, mount), Codes.InUse);
        }
        await Shows(State.Off);
    }

    /// <summary>Who holds a disk, each with its folder, and what happens when it is asked to end: an ordinary program, a terminal, one that does not listen, and Windows itself.</summary>
    private async Task Holding()
    {
        await Prepare();
        Check("nobody holds it", (await engine.Holders(disk)).Length == 0);
        await Linux("--exec", "/bin/mkdir", "-p", mount + "/shop").WaitForExitAsync();
        using var plain = Linux("--cd", mount + "/shop", "--exec", "/bin/sleep", "300");
        using var deaf = Linux("--cd", mount, "--exec", "/bin/bash", "-c", "trap '' TERM HUP; while :; do sleep 1; done");
        // A terminal of its own, as a window with Linux has one.
        using var terminal = Linux("--cd", mount, "--exec", "/usr/bin/script", "-qc", "bash --norc -i", "/dev/null");
        await Task.Delay(3000);
        var all = await engine.Holders(disk);
        foreach (var one in all) Console.WriteLine($"      {one.Name} ({one.Id}) {one.Kind} in {one.Place} since {one.Since.ToLocalTime():HH:mm:ss}");
        Check("the program is named with its folder", all.Any(one => one.Name == "sleep" && one.Place == mount + "/shop" && one.Since > DateTimeOffset.Now.AddMinutes(-2)));
        Check("the terminal is known as one", all.Any(one => one is { Name: "bash", Kind: HolderKind.Terminal } && one.Place == mount));
        Check("the list names them too", (await engine.Look()).Disks.Single(view => view.Disk.Path == disk).Holders.Length == all.Length);
        var refused = await engine.Disconnect(disk);
        Check("disconnect is refused", refused is { End: End.Refused, Code: Codes.Busy }, Text(refused));

        var watch = Stopwatch.StartNew();
        var left = await engine.EndHolders(disk, all);
        Console.WriteLine($"      asked, {watch.Elapsed.TotalSeconds:0} s, left: {string.Join(", ", left.Select(one => one.Name + " " + one.Kind))}");
        Check("only the one that does not listen is left", left.Length > 0 && left.All(one => one is { Kind: HolderKind.Program, Name: "bash" or "sleep" }));
        Check("by force it ends", (await engine.EndHolders(disk, await engine.Holders(disk), byForce: true)).Length == 0);

        // Windows holds a folder open through the file server of WSL.
        using (var windows = Process.Start(new ProcessStartInfo("cmd.exe", $"/c pushd {Path.Join(@"\\wsl.localhost", target.Name, mount.Replace('/', '\\'))} && ping -n 30 127.0.0.1") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true })!)
        {
            await Task.Delay(4000);
            foreach (var one in await engine.Holders(disk)) Console.WriteLine($"      with a Windows window: {one.Name} ({one.Id}) {one.Kind} in {one.Place}");
            windows.Kill(true);
        }
        await Task.Delay(3000);
        var free = await engine.Disconnect(disk);
        Check("disconnect works now", free.Ok, Text(free));
        await Shows(State.Off);
        await Must("connect again", engine.Connect(disk, target.Id, mount));
        await Whole();
    }

    /// <summary>A container has its own view of all mounts, and its first folder can be without a source. One without the disk disturbs nothing, one with the disk keeps it.</summary>
    private async Task Containing()
    {
        await Prepare();
        using (var apart = Container("/etc"))
        {
            await Task.Delay(3000);
            var (_, first) = await Say("grep -h ' / / ' /proc/$(pgrep -nx sleep)/mountinfo");
            Check("a container runs, and its first folder has no source", first.Contains(" - tmpfs  rw"), first);
            await Shows(State.Connected);
            var none = await engine.Holders(disk);
            Check("it does not hold the disk", none.Length == 0, string.Join(", ", none.Select(one => one.Name)));
            await Must("disconnect beside a container", engine.Disconnect(disk));
            await Shows(State.Off);
            await Must("connect beside a container", engine.Connect(disk, target.Id, mount));
            await Whole();
            await Say("pkill -x sleep");
        }
        using var box = Container(mount);
        await Task.Delay(3000);
        await Shows(State.Connected);
        var all = await engine.Holders(disk);
        foreach (var one in all) Console.WriteLine($"      {one.Name} ({one.Id}) {one.Kind} in {one.Place}");
        Check("the program in the container is named", all.Any(one => one.Name == "sleep"));
        var refused = await engine.Disconnect(disk);
        Check("the disk is not pulled away from the container", refused is { End: End.Refused, Code: Codes.Busy }, Text(refused));
        await Whole();
        Check("asked, the container ends", (await engine.EndHolders(disk, all)).Length == 0);
        await Must("disconnect works now", engine.Disconnect(disk));
        await Shows(State.Off);
        await Must("connect again", engine.Connect(disk, target.Id, mount));
        await Whole();
    }

    /// <summary>What Podman does, with the tools of Linux alone: a first folder of its own, the programs of Linux and one folder from outside.</summary>
    private Process Container(string folder) => Linux("--exec", "/usr/bin/unshare", "--mount", "--propagation", "private", "/bin/sh", "-c",
        "set -e; mount -t tmpfs '' /mnt; cd /mnt; mkdir usr proc old www; for name in bin lib lib64; do ln -s usr/$name $name; done; mount --rbind /usr usr; mount --rbind /proc proc; "
        + $"mount --rbind {folder} www; pivot_root . old; exec chroot . sh -c 'umount -l /old; exec sleep 600'");

    /// <summary>With Auto-mount the disk is there after a real start, with its files.</summary>
    private async Task Restart()
    {
        await Prepare();
        var set = await engine.SetAuto(disk, true);
        Check("Auto-mount is on", set is { Ok: true, Returns: true }, Text(set));
        await StopWsl();
        await Shows(State.Asleep);
        await Whole();
        await Shows(State.Connected);
        // Disconnected, but Auto-mount stays on: it comes back at the next real start.
        var off = await engine.Disconnect(disk);
        Check("disconnect says that it returns", off is { Ok: true, Returns: true }, Text(off));
        await StopWsl();
        await Whole();
        var stay = await engine.Disconnect(disk, stay: true);
        Check("disconnect for good says that it stays away", stay is { Ok: true, Returns: false }, Text(stay));
        await StopWsl();
        var (_, mounts) = await Say($"findmnt {mount}; cat /etc/fstab /etc/wsl-disks.json 2>/dev/null | grep {mount}");
        Check("after a real start nothing of it is mounted or remembered", mounts == "", mounts);
        await Shows(State.Off);

        // Moved while it is away, and the old file still waits for an answer. Only the new file may come back.
        await Must("connect", engine.Connect(disk, target.Id, mount, auto: true));
        await Must("disconnect", engine.Disconnect(disk));
        string there = Path.Combine(second, "case.vhdx");
        var moved = await engine.Move(disk, there);
        Check("moved while it was disconnected", moved.Ok, Text(moved));
        await StopWsl();
        await Whole();
        Check("the new file came back, the old one is free", new DiskFiles().Read(there).InUse == true && new DiskFiles().Read(disk).InUse == false);
        await Must("old file", engine.Old(engine.Unfinished[0].Id, true));
        await Must("disconnect", engine.Disconnect(there, stay: true));
    }

    /// <summary>A disconnected disk leaves no folder name behind, and a folder with files is never removed.</summary>
    private async Task Names()
    {
        await Prepare();
        var off = await engine.Disconnect(disk, stay: true);
        Check("disconnect frees the name", off.Ok && off.Names.All(name => name.State is not ("used" or "line")), Text(off));
        var (_, left) = await Say($"ls -d {mount} 2>/dev/null; grep -s {mount} /etc/fstab /etc/wsl-disks.json /etc/wsl-disk-names.json");
        Check("Linux has neither the folder nor a record of it", left == "", left);
        await Say("mkdir -p /full && echo mine > /full/file");
        foreach (var name in await engine.FreeNames(target.Id, ["/full", "/not-there"])) Console.WriteLine($"      {name.Folder}: {name.State} {name.Message}");
        var (_, kept) = await Say("cat /full/file");
        Check("a folder with files stays", kept == "mine", kept);
    }

    /// <summary>What cannot work is refused before anything is made or changed.</summary>
    private async Task Refusals()
    {
        await Prepare();
        await Say("mkdir -p /full && echo mine > /full/file");
        string other = Path.Combine(folder, "other.vhdx");
        const long size = 2L << 30;
        await Refuses("a file that exists", engine.Create(new(disk, size, target.Id, "/other")), Codes.Exists);
        await Refuses("a system folder of Linux", engine.Create(new(other, size, target.Id, "/etc/other")), Codes.Path);
        char missing = Enumerable.Range('D', 23).Select(letter => (char)letter).Last(letter => !Directory.Exists(letter + @":\"));
        await Refuses("a drive that is not there", engine.Create(new($@"{missing}:\disks\other.vhdx", size, target.Id, "/other")), Codes.DriveMissing, Codes.NotLocal);
        await Refuses("a distribution that is not there", engine.Create(new(other, size, Guid.NewGuid(), "/other")), Codes.NoLinux);
        await Refuses("a folder with files", engine.Create(new(other, size, target.Id, "/full")), Codes.FolderFiles);
        await Refuses("the folder of a connected disk", engine.Create(new(other, size, target.Id, mount)), Codes.Occupied);
        Check("nothing was made", !File.Exists(other) && Directory.GetFiles(folder, "~*").Length == 0);
        Check("no work is left", engine.Unfinished.Length == 0);

        // A copy has the same identity. Linux cannot tell both apart, so the second one is never connected.
        await engine.Disconnect(disk);
        string twin = Path.Combine(folder, "twin.vhdx");
        File.Copy(disk, twin, true);
        var back = await engine.Connect(disk, target.Id, mount);
        Check("the first one connects", back.Ok, Text(back));
        await Refuses("a copy of a connected disk", engine.Connect(twin, target.Id, "/twin"), Codes.Twin);
        await Whole();
        File.Delete(twin);
        Check("the copy was never held by WSL", !File.Exists(twin));
    }

    /// <summary>
    /// The app ends while Linux repairs a disk. Its wsl.exe keeps Linux awake, so the repair must finish by itself. When that one is ended too, Windows stops Linux
    /// after some seconds as in a power cut. Then Continue must still bring back a healthy disk.
    /// </summary>
    private async Task Repair()
    {
        await Prepare();
        var off = await engine.Disconnect(disk, stay: true);
        Check("the disk is free", off.Ok, Text(off));
        await Slow(true);
        try
        {
            Console.WriteLine("-- only the app ends, and nobody asks Linux anything");
            await Damage();
            string start = await EndInRepair(false);
            await Task.Delay(TimeSpan.FromSeconds(25));
            var (_, log) = await Say("cat /root/check.log");
            Check("the repair finished without the app", log.Contains("end 1"), log);
            Check("Linux was awake all the time", await Started() == start);
            await Finish();

            Console.WriteLine("-- only the app ends, and the next one goes on at once");
            await Damage();
            await EndInRepair(false);
            await Finish();
            var (_, order) = await Say("cat /root/check.log");
            Check("two repairs never overlap", order.Contains("end 1") && !order.Replace("\n", " ").Contains("begin begin"), order);

            Console.WriteLine("-- the app and its wsl.exe end");
            await Damage();
            start = await EndInRepair(true);
            await Task.Delay(TimeSpan.FromSeconds(25));
            var (_, cut) = await Say("cat /root/check.log");
            Console.WriteLine($"      Linux {(await Started() == start ? "stayed awake" : "was stopped by Windows")}, the repair {(cut.Contains("end") ? "finished" : "was cut off")}");
            await Finish();
        }
        finally { await Slow(false); }
        var back = await engine.Connect(disk, target.Id, mount);
        Check("it connects", back.Ok, Text(back));
        await Whole();
    }

    /// <summary>When the first program of this Linux began. A Linux that was stopped in between has another time.</summary>
    private async Task<string> Started() => (await Say("cut -d' ' -f22 /proc/1/stat; cat /proc/sys/kernel/random/boot_id")).Text;

    /// <summary>To another drive and back to a folder on it. The files stay whole, and the old file waits for a yes.</summary>
    private async Task Move()
    {
        await Prepare();
        string there = Path.Combine(second, "new", "case.vhdx"), beside = Path.Combine(second, "sub", "case.vhdx");
        await Refuses("a folder that is not there", engine.Move(disk, Path.Combine(second, "none", "none", "case.vhdx")), Codes.Folder);
        var moved = await engine.Move(disk, there);
        Check("moved to another drive", moved.Ok, Text(moved));
        await Whole();
        Check("the old file waits", File.Exists(disk) && engine.Unfinished is [{ Step: "old" }]);
        var gone = await engine.Old(engine.Unfinished[0].Id, true);
        Check("the old file is deleted after a yes", gone.Ok && !File.Exists(disk), Text(gone));
        Directory.CreateDirectory(Path.GetDirectoryName(beside)!);
        moved = await engine.Move(there, beside);
        Check("moved on the same drive", moved.Ok && !File.Exists(there) && engine.Unfinished.Length == 0, Text(moved));
        await Whole();
        var health = await engine.Check(beside);
        Check("the check finds no error and connects it again", health is { Ok: true, Health.Outcome: "healthy" }, $"{Text(health)} {health.Health?.Outcome}");
        await Whole();
        moved = await engine.Move(beside, disk);
        Check("moved back", moved.Ok, Text(moved));
        gone = await engine.Old(engine.Unfinished[0].Id, true);
        Check("nothing is left", gone.Ok && Parts() == 0 && engine.Unfinished.Length == 0);
        await Whole();
    }

    /// <summary>Larger and smaller again, on a copy and in the file itself. The files stay whole, and Windows gets the room of deleted files back.</summary>
    private async Task Size()
    {
        await Prepare();
        long capacity = 2;
        foreach (bool copy in new[] { true, false })
        {
            string way = copy ? "on a copy" : "in place";
            Console.WriteLine("-- " + way);
            var larger = await engine.Enlarge(disk, ++capacity << 30, copy, true);
            Check("larger " + way, larger.Ok && larger.Health?.Total == capacity << 30, $"{Text(larger)} {larger.Health}");
            await Whole();
            var (_, room) = await Say($"df --output=size -B1M {mount} | tail -1");
            Check("Linux has the new room", int.TryParse(room, out int size) && size > capacity * 1024 * 9 / 10, room);
            await Asked(copy);

            await Say($"head -c 900000000 /dev/urandom > {mount}/large; sync; rm {mount}/large; sync");
            long before = new DiskFiles().Read(disk).Length;
            var smaller = await engine.Compact(disk, copy, true);
            long after = new DiskFiles().Read(disk).Length;
            Check("compact " + way, smaller.Ok && before - after > 600L << 20, $"{Text(smaller)} {before >> 20} MB, then {after >> 20} MB");
            await Whole();
            await Asked(copy);
        }
        await Refuses("a smaller disk", engine.Enlarge(disk, 1L << 30), Codes.Size);
        await Shows(State.Connected);
    }

    private async Task Asked(bool copy)
    {
        Check(copy ? "the old file waits" : "nothing is left", copy ? engine.Unfinished is [{ Step: "old" } work] && File.Exists(work.Kept) : engine.Unfinished.Length == 0);
        if (engine.Unfinished.FirstOrDefault() is { } left) await Must("old file", engine.Old(left.Id, true));
        Check("one file is there", Directory.GetFiles(folder, "case*.vhdx") is [var only] && only == disk && Parts() == 0);
    }

    private static readonly EnumerationOptions Everywhere = new() { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint };
    private int Parts() => new[] { folder, second }.Where(Directory.Exists).Sum(place => Directory.GetFiles(place, "~*", Everywhere).Length);

    /// <summary>
    /// One operation is ended before each of its actions. Then it goes on after an even one and is undone after an odd one, and nothing may be lost or left.
    /// A long operation is tried in two halves, NAME-even and NAME-odd.
    /// </summary>
    private async Task Cuts(string name)
    {
        // A test machine ends a script after five minutes, and nobody knows how many steps fit into them. So the next step and the number of ends stand in a file, and the next run goes on there.
        string memory = Path.Combine(data, name + ".next");
        int[]? earlier = File.Exists(memory) ? [.. File.ReadAllText(memory).Split(' ').Select(int.Parse)] : null;
        if (earlier is [< 0, _]) { rest = ", done in an earlier run"; return; }
        await Prepare();
        var parts = Regex.Match(name, @"\A(?<what>.+?)(?:-(?<half>even|odd))?\z");
        name = parts.Groups["what"].Value;
        int by = parts.Groups["half"].Success ? 2 : 1, start = earlier?[0] ?? (parts.Groups["half"].Value == "odd" ? 1 : 0), ended = earlier?[1] ?? 0;
        var longest = TimeSpan.Zero;
        Directory.CreateDirectory(Path.Combine(folder, "sub"));
        string place = disk;
        if (name is "files" or "set" && engine.Disks.All(saved => saved.Path != Beside)) await MakeBeside();
        string store = Path.Combine(second, "Backups"), taken = Path.Combine(second, "Taken");
        for (int cut = start; ; cut += by)
        {
            // One more has to fit in, with the way back at the end and a half more, because the computer can get slower.
            if (clock.Elapsed + 1.5 * longest + TimeSpan.FromSeconds(20) > TimeSpan.FromSeconds(seconds))
            {
                File.WriteAllText(memory, $"{cut} {ended}");
                rest = $", goes on at {cut}";
                break;
            }
            var began = clock.Elapsed;
            File.WriteAllText(memory, $"{cut + by} {ended}");  // If this one breaks the test, the next run says so by its text and goes on behind it.
            string to = name == "rename" ? Path.Combine(folder, place == disk ? "sub" : "", "case.vhdx") : Path.Combine(place == disk ? second : folder, "case.vhdx");
            string fresh = Path.Combine(folder, $"new{cut}.vhdx");
            string bare = Path.Combine(second, $"empty{cut}.vhdx");
            if (name is "move-all" or "look-first" or "take-over" or "go-back") await MakeEmpty(new Engine(new DiskFiles(), new Wsl(), data), bare);
            if (name is "take-over" or "go-back") await Must("ready", new Engine(new DiskFiles(), new Wsl(), data).MoveAll(place, bare, "", "old", look: name == "take-over"));
            if (name == "connect") await Must("ready", new Engine(new DiskFiles(), new Wsl(), data).Disconnect(place));
            string backup = "";
            if (name == "put-back") backup = (await new Engine(new DiskFiles(), new Wsl(), data).Backup(place, Path.Combine(second, "Backups"))).Backup?.Output ?? "";
            string[] words = name switch
            {
                "put-back" => ["put-back", backup, place],
                "restart" => ["restart"],
                "create" => ["create", fresh, "1", target.Name, $"/new{cut}"], "connect" => ["connect", place, target.Name, mount], "disconnect" => ["disconnect", place],
                "check" => ["check", place], "repair" => ["repair", place],
                "look-first" => ["move-look", place, bare], "take-over" => ["switch"], "go-back" => ["go-back"], "take-out" => ["take-out", place, taken],
                "portable" => ["backup", place, store, "portable"], "set" => ["set", store, place, Beside],
                "enlarge" => ["enlarge", place, Larger(place)], "enlarge-in-place" => ["enlarge", place, Larger(place), "in-place"],
                "compact" => ["compact", place], "compact-in-place" => ["compact", place, "in-place"], "backup" => ["backup", place, Path.Combine(second, "Backups")], "clone" => ["clone", place, Path.Combine(second, "clone.vhdx")], "files" => ["copy-files", place, Beside, $"new{cut}"], "move-all" => ["move-all", place, bare], _ => ["move", place, to]
            };
            using var app = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, ["--data", data, "--log", "--cut", $"{cut}", .. words])
                { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true })!;
            var said = app.StandardError.ReadToEndAsync();
            string answer = (await app.StandardOutput.ReadToEndAsync()).Trim();
            string at = (await said).Split('\n').LastOrDefault(line => Regex.IsMatch(line, @"^\s*[\d.]+\s+\d+  \S"))?.Trim() ?? "";
            await app.WaitForExitAsync();
            await Freed();
            // 0 is a finished operation and 1 a refused one. Every other end is the one that was wanted here.
            bool killed = app.ExitCode is not (0 or 1);
            int before = faults;
            if (app.ExitCode == 1) Check(answer.Length > 0 ? "the operation is not refused" : "nobody else ends it", false, answer);
            if (killed) ended++;
            else if (ended < 2) Check("it was ended at several points", false, $"only {ended}");

            var next = new Engine(new DiskFiles(), new Wsl(), data);
            string way = "nothing";
            // Only a set has more than one piece of work, one for each disk, and each of them has its own row in the window.
            foreach (var left in next.Unfinished.Where(work => work.Step is not ("old" or "look")).Take(name == "set" ? 2 : 1))
            {
                bool undo = cut % 2 == 1 && Engine.CanUndo(left);
                way = undo ? "undo" : "continue";
                await Must(way, undo ? next.Undo(left.Id) : next.Continue(left.Id));
            }
            // A copy that waits is used after an even end and left as it is after an odd one.
            bool isLeft = false;
            if (next.Unfinished.FirstOrDefault(work => work.Step == "look") is { } waits)
            {
                isLeft = cut % 2 == 1;
                await Must(isLeft ? "leave the copy" : "take over", isLeft ? next.EndLook(waits.Id, false) : next.Switch(waits.Id));
            }
            if (next.Unfinished.FirstOrDefault(work => work.Step == "old") is { } old) await Must("old file", next.Old(old.Id, true));
            if (next.Unfinished.Length > 0) Check("no work is left", false, string.Join(", ", next.Unfinished.Select(work => $"{work.Kind} {work.Step}")));
            if (Parts() > 0) Check("no part of a file is left", false);
            if (name == "create" && File.Exists(fresh))
            {
                if (next.Disks.Any(saved => saved.Path == fresh)) await Must("disconnect the new one", next.Disconnect(fresh, stay: true));
                next.Forget(fresh);
                File.Delete(fresh);
            }
            if (Directory.GetFiles(folder, "*.before-*").Length > 0) Check("no old file is left", false);
            // A backup is complete, described and in the list, or it is not there.
            foreach (var view in next.Backups()) await Must("a finished backup is right", next.Verify(view.Record.Output));
            foreach (var view in next.Backups()) await Must("delete the backup", next.DeleteBackup(view.Record.Output));
            if (Directory.Exists(store) && Directory.GetFiles(store).Length > 0) Check("no other file is left", false, string.Join(", ", Directory.GetFiles(store)));
            if (name == "files") await Copied(next, $"new{cut}", way == "continue" || !killed);
            if (name == "take-out")
            {
                bool isWhole = File.Exists(Path.Combine(taken, "file")) && await IsRight(Path.Combine(taken, "file"));
                if (isWhole != (way == "continue" || !killed)) Check("everything is out, or nothing", false, $"{way}, whole: {isWhole}");
                if (!isWhole && Directory.Exists(taken) && Directory.EnumerateFileSystemEntries(taken).Any()) Check("nothing half is left", false);
                if (Directory.Exists(taken)) Directory.Delete(taken, true);
            }
            // A clone is complete, in the list and has IDs of its own, or it is not there.
            if (name == "clone")
            {
                string made = Path.Combine(second, "clone.vhdx");
                var entry = next.Disks.FirstOrDefault(saved => saved.Path == made);
                if (File.Exists(made) != entry is not null) Check("the clone and the list agree", false);
                if (entry is not null)
                {
                    await Twins(next, next.Disks.First(saved => saved.Path == place), entry);
                    next.Forget(made);
                    File.Delete(made);
                }
            }
            if (name is "move-all" or "look-first" or "take-over" or "go-back")
            {
                // Either everything is on the new disk and the old one was deleted, or the new one is as empty as before. A copy that was left is complete.
                string kept = File.Exists(place) ? place : bare, other = kept == place ? bare : place;
                if (next.Disks.Any(saved => saved.Path == other) != File.Exists(other)) Check("the other disk and the list agree", false);
                if (File.Exists(other))
                {
                    var inside = await next.LookInside(other);
                    bool isEmpty = inside is { Ok: true, Listing.Entries: [] or [{ Name: "lost+found" }] };
                    // Linux had finished and the app had not noted it yet. Files that have their place already stay after Undo, all of them and whole.
                    bool isPlaced = way == "undo" && at.EndsWith("copied files"), isThere = inside.Listing?.Entries.Any(entry => entry.Name == "file") == true;
                    if (isPlaced && isThere)
                    {
                        string half = string.Join(", ", inside.Listing!.Entries.Where(entry => entry.Name.StartsWith(".transfer")).Select(entry => entry.Name));
                        if (half != "") Check("nothing half stays beside the finished copy", false, half);
                        await Must("take the file out", next.TakeOut(other, ["file"], taken));
                        if (!await IsRight(Path.Combine(taken, "file"))) Check("the finished copy is whole", false);
                        Directory.Delete(taken, true);
                    }
                    else if (isLeft ? !isThere : !isEmpty) Check(isLeft ? "the copy that was left is complete" : "the other disk is empty again", false, $"{Text(inside)} {string.Join(", ", inside.Listing?.Entries.Select(entry => entry.Name) ?? [])}");
                    next.Forget(other);
                    File.Delete(other);
                }
                place = kept;
            }
            else if (new[] { disk, Path.Combine(folder, "sub", "case.vhdx"), Path.Combine(second, "case.vhdx") }.Where(File.Exists).ToArray() is not [var found] || next.Disks.All(saved => saved.Path != found))
                Check("one file, and the list names it", false);
            else place = found;
            if ((await next.Look()).Disks.First(view => view.Disk.Path == place).State != State.Connected) await Must("connect", next.Connect(place, target.Id, mount));
            if (await Say($"sha256sum -c /root{mount}.sum 2>&1") is var (_, sum) && sum != mount + "/file: OK") Check("the file is whole", false, sum);
            // Other cases may run at the same time, so only the names of this one count.
            var names = (await next.Names(target.Id)).Where(item => item.State is not ("used" or "files") && (item.Folder == mount || item.Folder.StartsWith("/new"))).ToArray();
            if (names.Length > 0) Check("no name is left", false, string.Join(", ", names.Select(item => $"{item.Folder} {item.State}")));
            Console.WriteLine($"{(faults == before ? "ok   " : "FAULT")}  {name} {(killed ? "ended before" : "finished after")} {at}, then {way}");
            if (!killed)
            {
                File.WriteAllText(memory, $"-1 {ended}");
                break;
            }
            longest = TimeSpan.FromTicks(Math.Max(longest.Ticks, (clock.Elapsed - began).Ticks));
        }
        if (place != disk)
        {
            var back = new Engine(new DiskFiles(), new Wsl(), data);
            await Must("back", back.Move(place, disk));
            if (back.Unfinished.FirstOrDefault() is { } old) await Must("old file", back.Old(old.Id, true));
        }
    }

    /// <summary>In MB. A little more than the disk has now, so an earlier attempt that was finished does not matter.</summary>
    private static string Larger(string path) => $"{(new DiskFiles().Read(path).Capacity >> 20) + 64}";

    /// <summary>How long Windows needs to free the lock of a program that was ended.</summary>
    private async Task Locks()
    {
        for (int round = 0; round < 6; round++)
        {
            string file = Path.Combine(data, "locks", $"round{round}.lock");
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            using var app = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, ["hold-lock", file]) { UseShellExecute = false, RedirectStandardOutput = true })!;
            await app.StandardOutput.ReadLineAsync();
            Check("it is held", !IsFree(file));
            app.Kill();
            await app.WaitForExitAsync();
            Console.WriteLine($"      free after {await Freed()} ms");
        }
    }

    private static bool IsFree(string file)
    {
        try { new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.None).Dispose(); return true; }
        catch (IOException) { return false; }
    }

    /// <summary>Windows frees the locks of a program some milliseconds after its end. Nobody starts the app again that fast, but a case would. More than a second is a fault.</summary>
    private async Task<long> Freed()
    {
        var watch = Stopwatch.StartNew();
        string locks = Path.Combine(data, "locks");
        while (Directory.Exists(locks) && !Directory.GetFiles(locks).All(IsFree))
        {
            if (watch.ElapsedMilliseconds > 1000) { Check("Windows frees the locks of an ended program", false); break; }
            await Task.Delay(2);
        }
        return watch.ElapsedMilliseconds;
    }

    /// <summary>
    /// Which files WSL accepts without a question of Windows. The first ones belong to this account, the others were made by an administrator before this case. It only looks and attaches, so no question of Windows appears.
    /// </summary>
    private async Task Rights()
    {
        await Prepare();
        await Must("disconnect", engine.Disconnect(disk, stay: true));
        using var me = WindowsIdentity.GetCurrent();
        using var policy = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System");
        Console.WriteLine($"      this account works as administrator: {new WindowsPrincipal(me).IsInRole(WindowsBuiltInRole.Administrator)}");
        Console.WriteLine($"      questions of Windows: {string.Join(", ", new[] { "EnableLUA", "ConsentPromptBehaviorAdmin", "ConsentPromptBehaviorUser", "PromptOnSecureDesktop" }.Select(name => $"{name} {policy?.GetValue(name)}"))}");
        async Task<string> Icacls(params string[] words)
        {
            using var process = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "icacls.exe"), words) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true })!;
            string text = await process.StandardOutput.ReadToEndAsync() + await process.StandardError.ReadToEndAsync();
            await process.WaitForExitAsync();
            return $"{process.ExitCode} {Regex.Replace(text, @"\s+", " ").Trim()}";
        }
        async Task<string> Try(string file)
        {
            var wsl = new Wsl();
            var seen = new DiskFiles().Read(file);
            try { await wsl.Attach(file); }
            catch (Refusal refusal) { return $"reading says {seen.Fault ?? "right"}, WSL refuses it: {refusal.Code} {refusal.Detail}"; }
            await wsl.Detach(file);
            return $"reading says {seen.Fault ?? "right"}, WSL accepts it";
        }
        // WSL adds rights of its own when it accepts a file, so each kind gets a fresh copy.
        const string everyone = "*S-1-5-11";
        foreach (var (name, rights) in new[] { ("everyone may change it, as on a second drive", "M"), ("everyone may only read it", "RX") })
        {
            string file = Path.Combine(folder, $"mine-{rights}.vhdx");
            File.Copy(disk, file, true);
            await Icacls(file, "/inheritance:r", "/grant:r", $"{everyone}:{rights}");
            Console.WriteLine($"      mine, {name}: {await Try(file)}");
            Console.WriteLine($"        afterwards {await Icacls(file)}");
        }
        foreach (string file in Directory.GetFiles(Path.GetDirectoryName(folder)!, "admin-*.vhdx"))
        {
            Console.WriteLine($"      of an administrator, {Path.GetFileNameWithoutExtension(file)}: {await Try(file)}");
            Console.WriteLine($"        the right without a question: {await Icacls(file, "/grant", $"*{me.User!.Value}:F")}");
        }
        string secret = Path.Combine(Path.GetDirectoryName(folder)!, "admin-secret.vhdx");
        try { engine.Add(secret); Check("a file that nobody may read is not added", false); }
        catch (Refusal refusal) { Check("a file that nobody may read is not added", refusal.Code == Codes.Access, refusal.Code); }
    }

    /// <summary>The app was started twice. While one moves a disk, the other one shows it as busy and leaves it alone. When the first one ends, the other one can go on.</summary>
    private async Task Two()
    {
        await Prepare();
        string there = Path.Combine(second, "case.vhdx");
        using var first = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, ["--data", data, "--log", "--hold", "compare", "move", disk, there]) { UseShellExecute = false, RedirectStandardError = true })!;
        string line = "";
        while (!line.Contains("holds here") && await first.StandardError.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(60)) is { } next) line = next;
        Check("the first program waits in the middle of a move", line.Contains("holds here"), line.Trim());
        Check("the second one does not call it unfinished", engine.Unfinished.Length == 0);
        await Shows(State.Working);
        await Refuses("a connection by the second program", engine.Connect(disk, target.Id, mount), Codes.Working);
        await Refuses("a change by the second program", engine.Compact(disk, false, true), Codes.Working);
        first.Kill();
        await first.WaitForExitAsync();
        await Freed();
        Check("now it is unfinished", engine.Unfinished is [{ Kind: Kind.Move }]);
        var refused = await engine.Connect(disk, target.Id, mount);
        Check("anything else is refused and names the open work", refused.Code == Codes.Unfinished && refused.Unfinished == engine.Unfinished[0].Id, Text(refused));
        var end = await engine.Continue(engine.Unfinished[0].Id);
        Check("the second one goes on with it", end.Ok, Text(end));
        await Whole();
        await Must("old file", engine.Old(engine.Unfinished[0].Id, true));
        await Must("back", engine.Move(there, disk));
        await Must("old file", engine.Old(engine.Unfinished[0].Id, true));
        Check("nothing is left", engine.Unfinished.Length == 0 && Parts() == 0);
        await Whole();
    }

    /// <summary>Back up a connected disk, find a damaged byte, lose the disk, put it back and connect it.</summary>
    private async Task Backup()
    {
        await Prepare();
        string store = Path.Combine(second, "Backups");
        await Must("Auto-mount", engine.SetAuto(disk, true));
        var made = await engine.Backup(disk, store);
        Check("backed up", made.Ok && made.Backup?.Verified is not null, Text(made));
        if (made.Backup is not { } row) return;
        await Shows(State.Connected);
        await Whole();
        Check("the description lies beside it", File.Exists(row.Output + ".json"));
        await Refuses("a backup as a disk", engine.Connect(row.Output, target.Id, "/copy"), Codes.Protected);
        Check("reading it back finds no fault", (await engine.Verify(row.Output)).Ok);
        await Refuses("putting it back beside the disk", engine.PutBack(row.Output, Path.Combine(second, "again.vhdx")), Codes.Twin);

        // One wrong byte, with the old date.
        var date = File.GetLastWriteTimeUtc(row.Output);
        void Flip()
        {
            using var file = new FileStream(row.Output, FileMode.Open, FileAccess.ReadWrite);
            file.Position = file.Length / 2;
            int old = file.ReadByte();
            file.Position--;
            file.WriteByte((byte)(old ^ 1));
            file.Flush(true);
        }
        Flip();
        File.SetLastWriteTimeUtc(row.Output, date);
        await Refuses("one wrong byte in the backup", engine.Verify(row.Output), Codes.Different);
        Flip();
        Check("right again", (await engine.Verify(row.Output)).Ok);

        await Must("disconnect", engine.Disconnect(disk));
        File.Delete(disk);
        var back = await engine.PutBack(row.Output, disk);
        Check("put back", back.Ok && back.Disk?.Path == disk, Text(back));
        Check("it connects", (await engine.Connect(disk, target.Id, mount)).Ok);
        await Whole();

        // The same on a PC that knows nothing: a new Data folder, only the files are there.
        await Must("disconnect", engine.Disconnect(disk, stay: true));
        File.Delete(disk);
        var fresh = new Engine(new DiskFiles(), new Wsl(), data + "-fresh");
        var found = fresh.FindBackups(store);
        Check("the backup is found without a list", found is [{ Code: Codes.Unverified } view] && view.Record.Mount == mount);
        back = await fresh.PutBack(row.Output, disk);
        Check("put back with its folder", back.Ok && back.Disk?.Mount == mount, Text(back));
        Check("it connects there too", (await fresh.Connect(disk, target.Id, mount)).Ok);
        await Whole();
        Check("the backup can be deleted", (await fresh.DeleteBackup(row.Output)).Ok && Directory.GetFiles(store).Length == 0);
    }

    /// <summary>A backup takes the place of a disk that is still there: first a connected one, then one whose file Windows cannot read any more.</summary>
    private async Task PuttingBack()
    {
        await Prepare();
        string store = Path.Combine(second, "Backups");
        await Must("Auto-mount", engine.SetAuto(disk, true));
        if ((await engine.Backup(disk, store)).Backup is not { } row) { Check("backed up", false); return; }
        async Task Replaced(string what)
        {
            var back = await engine.PutBack(row.Output, disk);
            Check(what, back.Ok, Text(back));
            if (back.Disk?.Connected == false) await Must("connect", engine.Connect(disk, target.Id, mount));
            await Shows(State.Connected);
            await Whole();
            Check("what came later is not in it", (await Say($"[ -e {mount}/later ] || echo gone")).Text == "gone");
            var old = engine.Unfinished.FirstOrDefault();
            Check("the file of today waits beside it", old is { Step: "old" } && File.Exists(old.Kept));
            if (old is null) return;
            await Must("delete it", engine.Old(old.Id, true));
            Check("only the disk is left", !File.Exists(old.Kept) && Parts() == 0 && engine.Unfinished.Length == 0);
        }
        await Say($"echo new > {mount}/later; sync");
        await Replaced("put back over a connected disk");

        await Say($"echo new > {mount}/later; sync");
        await Must("disconnect", engine.Disconnect(disk));
        using (var file = new FileStream(disk, FileMode.Open, FileAccess.Write))
        {
            file.Write(new byte[1 << 20]);  // The part by which Windows recognises a disk file.
            file.Flush(true);
        }
        var seen = new DiskFiles().Read(disk);
        Check("Windows cannot read it any more", seen.Fault is Codes.Damaged or Codes.NoDisk, $"{seen.Fault}");
        await Replaced("put back over a damaged disk");
    }

    /// <summary>One command of wsl-disk.ps1, as a person gives it.</summary>
    /// <param name="tools">The folder with the script and its helper.</param>
    private async Task<(int Code, string Text)> ScriptSays(string tools, params string[] words)
    {
        var info = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"),
            ["-NoProfile", "-ExecutionPolicy", "Bypass", "-File", Path.Combine(tools, "wsl-disk.ps1"), .. words, "-Distribution", target.Name])
            { UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true };
        using var process = Process.Start(info)!;
        process.StandardInput.Close();
        var wrong = process.StandardError.ReadToEndAsync();
        string text = Regex.Replace(await process.StandardOutput.ReadToEndAsync() + await wrong, @"\s+", " ").Trim();
        await process.WaitForExitAsync();
        Console.WriteLine($"      > {words[0]} [{process.ExitCode}] {text}");
        return (process.ExitCode, text);
    }

    private async Task ScriptWorks(string tools, string what, params string[] words)
    {
        var (code, text) = await ScriptSays(tools, words);
        Check(what, code == 0, code == 0 ? "" : text);
    }

    /// <summary>
    /// A disk whose filesystem really is damaged, used through the scripts of the project wsl as a person does.
    /// wsl-disk.ps1 and the common helper lie as ordinary files in the folder "script" beside this program.
    /// </summary>
    private async Task Damaged()
    {
        string tools = Path.Combine(AppContext.BaseDirectory, "script"), file = Path.Combine(folder, "scripts.vhdx"), at = $"{mount}-scripts";
        if (!File.Exists(Path.Combine(tools, "wsl-disk.ps1"))) { Check("the scripts of the project wsl are packed too", false); return; }
        Task Works(string what, params string[] words) => ScriptWorks(tools, what, words);
        Task<(int Code, string Text)> Script(params string[] words) => ScriptSays(tools, words);
        const string told = "Linux found errors in the filesystem of this disk.";
        string sums = $"/root{at}.sum";
        Console.WriteLine($"-- the helper {Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(Path.Combine(tools, "wsl-disk.py"))))[..8].ToLowerInvariant()}");
        await Works("made", "create", file, "-Folder", at, "-SizeGB", "2");
        await Say($"for i in 1 2 3; do mkdir {at}/d$i; head -c 3000000 /dev/urandom > {at}/d$i/file; done; sha256sum {at}/d?/file > {sums}; stat -c %i {at}/d2 > {sums}.folder; sync");
        await Works("taken away", "disconnect", file);

        var read = new DiskFiles().Read(file);
        var wsl = new Wsl();
        string device = $"for i in 1 2 3 4 5 6 7 8 9 10; do d=$(blkid -U {read.Volume?.Uuid}) && break; sleep 1; done\n";
        async Task<string> Free(string script)
        {
            await wsl.Attach(file);
            try { return (await Say(device + script)).Text; }
            finally { await wsl.Detach(file); }
        }
        // The block with the names of one folder is overwritten while nothing mounts the disk.
        string hit = await Free($"""
            size=$(dumpe2fs -h $d 2>/dev/null | sed -n 's/^Block size: *//p')
            block=$(debugfs -R "blocks <$(cat {sums}.folder)>" $d 2>/dev/null | tr -d ' ')
            [ "$block" -gt 0 ] && dd if=/dev/urandom of=$d bs=$size seek=$block count=1 conv=notrunc,fsync 2>/dev/null && echo "block $block"
            """);
        Check("the disk is damaged", hit.StartsWith("block "), hit);

        await Works("it still connects", "connect", file, "-Folder", at);
        var (_, rule) = await Say($"dumpe2fs -h $(findmnt -no SOURCE {at}) 2>/dev/null | sed -n 's/^Errors behavior: *//p'");
        Check("what Linux does at an error", rule == "Remount read-only", rule);
        var (_, wrote) = await Say($"ls {at}/d2 > /dev/null 2>&1; echo more > {at}/after-the-error && echo written || echo refused");
        Check("nothing more is written after the error", wrote.EndsWith("refused"), wrote);
        var (_, whole) = await Say($"sha256sum -c {sums} 2>/dev/null | grep -c OK");
        Check("the other files can be read", whole == "2", whole);
        var (_, status) = await Script("status");
        Check("status tells about it", status.Contains(told));
        Console.WriteLine($"      {(await Say($"grep ' {at} ' /proc/self/mountinfo | cut -d' ' -f3-")).Text}");
        Check("status says that nothing gets worse", status.Contains("It takes no more changes"));
        var (stopped, why) = await Script("connect", file, "-Folder", at);
        Check("connecting it again now is refused with the reason", stopped != 0 && why.Contains("It takes no more changes"));

        using (var user = Linux("--cd", at, "--exec", "/bin/sleep", "120"))
        {
            await Task.Delay(3000);
            var (code, _) = await Script("disconnect", file);
            Check("it is not taken away from a program", code != 0);
            var (_, programs) = await Say($"python3 -I -B /usr/local/lib/wsl-disk.py programs {read.Image}");
            Check("the program is named with its folder", programs.Contains("\"sleep\"") && programs.Contains(at), programs);
            await Say("pkill -x sleep");
            await user.WaitForExitAsync();
        }
        await Works("it can be taken away", "disconnect", file);
        Check("Windows has the file for itself", IsFree(file));
        var (again, said) = await Script("connect", file, "-Folder", at);
        Check("connect tells about it", again == 0 && said.Contains(told));
        await Works("taken away for the repair", "disconnect", file);

        string repair = await Free("e2fsck -fy $d > /dev/null 2>&1; echo \"first $?\"; e2fsck -fn $d > /dev/null 2>&1; echo \"then $?\"");
        Check("e2fsck repairs it", repair.EndsWith("then 0"), repair);
        await Works("it connects after the repair", "connect", file, "-Folder", at);
        var (_, back) = await Say($"cut -d' ' -f1 {sums} | sort > {sums}.a; sha256sum {at}/d1/file {at}/d3/file {at}/lost+found/* 2>/dev/null | cut -d' ' -f1 | sort > {sums}.b; comm -12 {sums}.a {sums}.b | grep -c .; echo more > {at}/after-the-repair && echo written");
        Check("all three files are whole, and it takes changes again", back.Replace("\n", " ") == "3 written", back);
        (_, status) = await Script("status");
        Check("status is silent again", !status.Contains(told));
        await Works("taken away at the end", "disconnect", file);
        var (_, left) = await Say($"ls -d {at} 2>/dev/null; grep {at} /etc/fstab; echo end");
        Check("its name is gone from Linux", left == "end", left);
    }

    /// <summary>How long a backup of a larger disk takes, and how long the disk is away for it. Windows itself copies the same file for comparison.</summary>
    private async Task Speed()
    {
        var made = await engine.Create(new(disk, 20L << 30, target.Id, mount));
        Check("ready", made.Ok, Text(made));
        await Say($"head -c 6442450944 /dev/urandom > {mount}/large; echo small > {mount}/file; sha256sum {mount}/file > /root{mount}.sum; sync");
        var steps = new List<(string Step, double Began)>();
        async Task<double> Time(string what, Func<Action<Progress>, Task<Result>> work)
        {
            steps.Clear();
            var watch = Stopwatch.StartNew();
            await Must(what, work(step => { lock (steps) if (steps.Count == 0 || steps[^1].Step != step.Step) steps.Add((step.Step, watch.Elapsed.TotalSeconds)); }));
            double all = watch.Elapsed.TotalSeconds;
            Console.WriteLine($"      {what}: {all:0.0} s, " + string.Join(", ", steps.Select((step, i) => $"{step.Step} {(i + 1 < steps.Count ? steps[i + 1].Began : all) - step.Began:0.0}")));
            return all;
        }
        string store = Path.Combine(second, "Backups"), plain = Path.Combine(second, "plain.vhdx");
        await Time("backup", tell => engine.Backup(disk, store, progress: tell));
        Console.WriteLine($"      the file has {new FileInfo(disk).Length / 1e9:0.00} GB");
        await Shows(State.Connected);
        await Must("disconnect", engine.Disconnect(disk));
        var clock = Stopwatch.StartNew();
        File.Copy(disk, plain);
        Console.WriteLine($"      Windows copies the same file in {clock.Elapsed.TotalSeconds:0.0} s, without comparing it");
        File.Delete(plain);
        var row = engine.Backups().Single().Record;
        await Time("verify", tell => engine.Verify(row.Output, tell));
        await Must("connect", engine.Connect(disk, target.Id, mount));
        await Whole();
    }

    /// <summary>
    /// Linux without its tools, a filesystem error while the disk is used, and what is left in Linux when nobody asks anything. The first two change the whole Linux, so no other case runs beside it.
    /// </summary>
    private async Task Trouble()
    {
        const string python = "ps -eo args | grep -i [p]ython | sort";
        var (_, programs) = await Say(python);
        await Say("mv /usr/sbin/mkfs.ext4 /root/mkfs.ext4.kept");
        try { await Refuses("a new disk without the tools", engine.Create(new(disk, 2L << 30, target.Id, mount)), Codes.Tools); }
        finally { await Say("mv /root/mkfs.ext4.kept /usr/sbin/mkfs.ext4"); }
        Check("nothing was made", !File.Exists(disk) && Parts() == 0 && engine.Unfinished.Length == 0);

        await Prepare();
        var (_, device) = await Say($"findmnt -no SOURCE {mount}");
        var (_, rule) = await Say($"dumpe2fs -h {device} 2>/dev/null | grep -i 'errors behavior'");
        Check("the disk stops writing after an error", rule.Contains("Remount read-only"), rule);
        await Say($"echo 1 > /sys/fs/ext4/{device.Split('/')[^1]}/trigger_fs_error; sleep 1");
        var (_, write) = await Say($"echo more 2>/dev/null > {mount}/more && echo written || echo refused");
        Check("Linux takes no more changes", write == "refused", write);
        await Whole();
        await Shows(State.HasErrors);
        var off = await engine.Disconnect(disk);
        Check("it can be disconnected", off.Ok, $"{Text(off)} lost {off.Lost} {string.Join(" ", off.Notes)}");
        await Shows(State.HasErrors);
        var looked = await engine.Check(disk);
        Check("a check that only reads names it, with numbers", looked is { Ok: true, Health: { IsDamaged: true, Total: > 0 } }, $"{Text(looked)} {looked.Health}");
        await Shows(State.HasErrors);  // Looking corrects nothing.
        await Refuses("a repair without a copy that nobody accepted", engine.Repair(disk), Codes.NeedsBackup);
        string store = Path.Combine(second, "Backups");
        var repaired = await engine.Repair(disk, store);
        Check("the repair ends it, after a compared copy", repaired is { Ok: true, Health.Outcome: "repaired", Backup.Verified: not null }, $"{Text(repaired)} {repaired.Health}");
        if (repaired.Backup is { } kept)
        {
            Check("the copy is the disk before the repair", (await engine.Verify(kept.Output)).Ok);
            await Must("delete the copy", engine.DeleteBackup(kept.Output));
        }
        await Must("connect again", engine.Connect(disk, target.Id, mount));
        await Shows(State.Connected);
        await Whole();
        (_, write) = await Say($"echo more > {mount}/more && echo written");
        Check("it takes changes again", write == "written", write);

        var (_, after) = await Say(python);
        Check("nothing of the engine runs in Linux", after == programs, after);
        var watch = Stopwatch.StartNew();
        while (Process.GetProcessesByName("vmmemWSL").Length > 0 && watch.Elapsed < TimeSpan.FromSeconds(200)) await Task.Delay(1000);
        Check("WSL sleeps by itself with the disk connected", watch.Elapsed < TimeSpan.FromSeconds(200), $"after {watch.Elapsed.TotalSeconds:0} s");
        await Whole();  // The first command after it reads the file on the disk, not an empty folder.
    }

    /// <summary>Search all drives of a real Windows, with copies that were made by hand, a backup, a rest, a link and a file that was moved in Explorer.</summary>
    private async Task Searching()
    {
        await Prepare();
        string copy = Path.Combine(second, "By hand", "copy.vhdx"), moved = Path.Combine(second, "Moved", "case.vhdx"), rest = Path.Combine(second, $"~{Guid.NewGuid():N}.vhdx"), half = Path.Combine(folder, $"~{Guid.NewGuid():N}.vhdx");
        foreach (string file in new[] { copy, moved }) Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        var row = (await engine.Backup(disk, Path.Combine(second, "Backups"))).Backup;
        Check("backed up", row is not null);
        await Must("disconnect", engine.Disconnect(disk, stay: true));
        File.Copy(disk, copy);
        File.Copy(disk, rest);
        File.WriteAllBytes(half, new byte[1 << 20]);
        // A junction, because an ordinary account may not make a symbolic link.
        using (var link = Process.Start(new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{Path.Combine(second, "Loop")}\" \"{second}\"") { UseShellExecute = false, CreateNoWindow = true })!) await link.WaitForExitAsync();
        Check("there is a folder that leads back to itself", Directory.Exists(Path.Combine(second, "Loop", "Loop", "By hand")));
        await Must("connect again", engine.Connect(disk, target.Id, mount, auto: false));

        async Task<Findings> Find(string what)
        {
            var watch = Stopwatch.StartNew();
            int told = 0;
            var result = await engine.Search(looking: _ => told++);
            Check(what, result.Ok && told > 0, Text(result));
            var all = result.Findings!;
            Console.WriteLine($"      {watch.ElapsedMilliseconds} ms, told {told} times, {all.Disks.Length} disks, {all.Unclear.Length} unclear, {all.Systems} of Linux, {all.Others} others, {all.Closed} closed folders");
            foreach (var file in all.Unclear) Console.WriteLine($"      unclear: {file.Path} {file.Fault} in use {file.InUse}");
            foreach (var one in all.Disks) Console.WriteLine($"      {one.Title} {one.Folder} {one.Why} {one.Best}: {string.Join(", ", one.Files.Select(file => $"{file.Role} {file.File.Path}"))}");
            return all;
        }
        string Seen(Findings all) => all.Disks.FirstOrDefault(one => one.Listed?.Path == disk || one.Listed?.Path == moved) is { } mine ? $"{mine.Why} {mine.Best}: {string.Join(", ", mine.Files.Select(file => file.File.Path))}" : "not found";

        var found = await Find("the first search");
        Check("everything of the disk is together, the connected file is the best one", Seen(found) == $"used {disk}: {disk}, {copy}, {row?.Output}, {rest}", Seen(found));
        Check("the half file is a rest", found.Disks.Any(one => one.Files is [{ Role: Role.Rest } only] && only.File.Path == half));
        Check("the disk of this Linux is only counted", found.Systems > 0 && found.Disks.SelectMany(one => one.Files).All(file => file.File.Path != target.File));
        await Find("the second search, with a warm cache");

        // The list was lost, and Linux still has the disk.
        var fresh = new Engine(new DiskFiles(), new Wsl(), data + "-fresh");
        var lost = (await fresh.Search()).Findings!.Disks.FirstOrDefault(one => one.Files.Any(file => file.File.Path == disk));
        Check("without a list the connected disk is found with its folder", lost is { Why: "used", Listed: null, Linux.IsConnected: true } && lost.Best == disk && lost.Folder == mount, $"{lost?.Why} {lost?.Best} {lost?.Folder} {lost?.Linux?.State}");
        if (lost?.Best is { } again)
        {
            fresh.Add(again, lost);
            var view = (await fresh.Look()).Disks.Single();
            Check("the new list says Connected", view.State == State.Connected && view.Disk.DistributionId == target.Id, $"{view.State} {view.Code}");
        }

        string Id(string file) => new DiskFiles().Read(file).FileId!;
        await Refuses("a rest that looks like a disk, without a file that stays", engine.DeleteRest(rest, Id(rest)), Codes.NeedsBackup);
        await Must("delete the rest", engine.DeleteRest(rest, Id(rest), disk));
        await Must("delete the half file", engine.DeleteRest(half, Id(half)));
        Check("both are gone", !File.Exists(rest) && !File.Exists(half) && Parts() == 0);
        await Whole();

        await Must("disconnect", engine.Disconnect(disk));
        File.Delete(copy);
        File.Move(disk, moved);
        found = await Find("after it was moved by hand");
        Check("the moved file is found", Seen(found) == $"only {moved}: {moved}, {row?.Output}", Seen(found));
        await Must("connect it at its new place", engine.Connect(moved, target.Id, mount));
        Check("the list has it once", engine.Disks.Count(saved => saved.Image == row!.Image) == 1 && engine.Disks.Any(saved => saved.Path == moved));
        await Whole();
        await Must("disconnect", engine.Disconnect(moved, stay: true));

        using var stop = new CancellationTokenSource(200);
        var clock = Stopwatch.StartNew();
        var some = await engine.Search(cancel: stop.Token);
        Check("a search stops at once and keeps what it found", some.End == End.Stopped && some.Findings is not null && clock.ElapsedMilliseconds < 3000, $"{Text(some)} after {clock.ElapsedMilliseconds} ms");
    }

    /// <summary>A new disk with nothing on it, in the list and not connected.</summary>
    private async Task MakeEmpty(Engine by, string path)
    {
        await Must("an empty disk", by.Create(new(path, 4L << 30, target.Id, mount + "-empty", Connect: false)));
    }

    /// <summary>Everything moves to an empty disk, which then stands where the old one was, also after a restart of WSL. Then into a new folder of a disk with files.</summary>
    private async Task MovingAll()
    {
        await Prepare();
        await Must("it comes back by itself", engine.SetAuto(disk, true));
        await Say($"mkdir -p {mount}/shop/deep {mount}/closed && chmod 700 {mount}/closed && echo secret > {mount}/closed/key && ln -s ../file {mount}/shop/link && ln {mount}/file {mount}/shop/deep/same && python3 -c 'import os; os.setxattr(\"{mount}/file\", \"user.colour\", b\"blue\")'; sync");
        var (_, before) = await Say($"cd {mount} && find . -path ./lost+found -prune -o -printf '%p %y %m %U %G %s %n %l\\n' | sort | sha256sum");
        await MakeBeside();
        await Refuses("a disk with files can't take the place", engine.MoveAll(disk, Beside), Codes.NotEmpty);
        string empty = Path.Combine(second, "empty.vhdx");
        await MakeEmpty(engine, empty);
        Console.WriteLine($"      WSL is {(await engine.Look()).Wsl}");
        await Must("the empty one is connected", engine.Connect(empty, target.Id, mount + "-empty"));
        var places = await engine.Places(disk);
        foreach (var drive in new DiskFiles().Drives()) Console.WriteLine($"      drive {drive.Folder} {drive.Free >> 30} of {drive.Total >> 30} GB{(drive.IsRemovable ? ", external" : "")}");
        foreach (var place in places.All) Console.WriteLine($"      {place.Path} has {place.Free >> 20} MB free, {place.Missing >> 20} MB too few{(place.Disk is null ? "" : place.IsEmpty ? ", empty" : ", with files")}");
        var (_, counted) = await Say($"find {mount} -mindepth 1 -path {mount}/lost+found -prune -o -mindepth 1 -printf '%i\n' | sort -u | wc -l");
        Check("Linux knows how many files there are", $"{places.Files}" == counted, $"{places.Files} {counted}");
        Check("the empty disk is known as empty, the one with files is not", places.All.Any(place => place.Path == empty && place.IsEmpty) && !places.All.Any(place => place.Path == Beside && place.IsEmpty));
        Check("the other drive is offered, its own is not", places.All.Any(place => place.Disk is null && place.Path[0] == second[0]) && !places.All.Any(place => place.Disk is null && place.Path[0] == disk[0]));
        using (var user = Linux("--cd", mount, "--exec", "/bin/sleep", "300"))
        {
            await Task.Delay(2000);
            await Refuses("a disk in use", engine.MoveAll(disk, empty), Codes.Busy);
            await engine.EndHolders(disk, await engine.Holders(disk));
        }
        await Shows(State.Connected);
        await Whole();

        var watch = Stopwatch.StartNew();
        var steps = new List<string>();
        var moved = await engine.MoveAll(disk, empty, "", "Old one", progress: step => { lock (steps) if (steps.LastOrDefault() != step.Step) steps.Add(step.Step); });
        Check("everything moved", moved is { Ok: true, Unfinished: not null, Returns: true }, $"{Text(moved)} {moved.Copied} in {watch.Elapsed.TotalSeconds:0} s");
        Console.WriteLine($"      steps: {string.Join(' ', steps)}");
        await Whole();
        var (_, after) = await Say($"cd {mount} && find . -path ./lost+found -prune -o -printf '%p %y %m %U %G %s %n %l\\n' | sort | sha256sum");
        Check("names, rights, links and sizes are the same", before == after, $"{before} {after}");
        var (_, colour) = await Say($"python3 -c 'import os; print(os.getxattr(\"{mount}/file\", \"user.colour\").decode())' 2>&1");
        Check("the extra note on the file is there", colour == "blue", colour);
        var there = engine.Disks.First(saved => saved.Path == empty);
        var (_, uuid) = await Say($"findmnt -no UUID {mount}");
        Check("the new disk stands in the old place", uuid == $"{there.Uuid}" && there is { Title: "case", Connected: true } && there.Mount == mount, $"{uuid} {there}");
        await Shows(State.Off);

        await StopWsl();
        await Whole();
        Check("after a restart the new disk is back, and only that one", (await Say($"findmnt -no UUID {mount}")).Text == $"{there.Uuid}" && new DiskFiles().Read(disk).InUse == false);
        await Must("delete the old disk", engine.Old(moved.Unfinished!.Value, true));
        Check("its file is gone, and the list knows", !File.Exists(disk) && engine.Disks.All(saved => saved.Path != disk));
        await Whole();

        var into = await engine.MoveAll(empty, Beside, "projects", "Old one");
        Check("everything moved into a folder", into.Ok, Text(into));
        var (_, sum) = await Say($"sed 's# {mount}/# {mount}-beside/projects/#' /root{mount}.sum | sha256sum -c 2>&1; cat {mount}-beside/mine; ls -d {mount} 2>&1 | tail -1");
        Check("it is whole there, and the old folder is gone", sum.StartsWith($"{mount}-beside/projects/file: OK") && sum.Contains("mine") && sum.Contains("No such file"), sum);
        await Must("keep the old disk", engine.Old(into.Unfinished!.Value, false));
        Check("both are in the list", engine.Disks.Length == 2 && File.Exists(empty));
        var names = (await engine.Names(target.Id)).Where(item => item.State is not ("used" or "files") && item.Folder.StartsWith(mount)).ToArray();
        Check("no name is left", names.Length == 0, string.Join(", ", names.Select(item => $"{item.Folder} {item.State}")));
    }

    /// <summary>An administrator owns the file and connected it. WSL then cannot take its own right from the file and refuses, but the disk is out. The script that calls this has prepared it.</summary>
    private async Task ByAdministrator()
    {
        await Shows(State.Connected);
        var done = await engine.Disconnect(disk);
        Check("an ordinary program takes it away", done.Ok, Text(done));
        Check("Windows can open the file", new DiskFiles().Read(disk) is { InUse: false, Fault: null });
        Check("nothing is left open", !engine.Unfinished.Any());
        await Shows(State.Off);
        // Only WSL itself, because the engine would ask Windows for the right, and nobody is there to answer.
        string again = "connected";
        try { await new Wsl().Attach(disk); await new Wsl().Detach(disk); }
        catch (Refusal refusal) { again = $"{refusal.Code} {refusal.Detail}"; }
        Console.WriteLine($"      WSL connects it again without a restart: {again}");
        await Shows(State.Off);
    }

    /// <summary>A second disk in the list that nobody uses.</summary>
    private string Beside => Path.Combine(second, "beside.vhdx");

    /// <summary>The app itself restarts WSL while a program works on a disk. One disk returns by itself, the other one only because the app connects it again.</summary>
    private async Task Restarting()
    {
        await Prepare();
        await Must("Auto-mount", engine.SetAuto(disk, true));
        await MakeBeside();
        await Must("connect the second one", engine.Connect(Beside, target.Id, mount + "-beside", auto: false));
        using var user = Linux("--cd", mount, "--exec", "/bin/sh", "-c", $"echo late > {mount}/late; exec sleep 300");
        await Task.Delay(2000);
        string start = await Started();
        var watch = Stopwatch.StartNew();
        var steps = new List<string>();
        var back = await engine.Restart(step => { lock (steps) steps.Add(step.Step); });
        Check("every disk is back", back.Ok && back.Disks.Length == 2, $"{Text(back.Result)} {string.Join(", ", back.Disks.Select(item => $"{Path.GetFileName(item.Disk.Path)} {Text(item.Result)}"))} in {watch.Elapsed.TotalSeconds:0} s, {string.Join(' ', steps)}");
        Check("Linux had written everything", back.Unconfirmed.Length == 0);
        Check("Linux really started again", await Started() != start);
        await Shows(State.Connected);
        await Whole();
        var (_, said) = await Say($"cat {mount}/late {mount}-beside/mine | tr '\\n' ' '");
        Check("what was written last is there", said == "late mine", said);
        var seen = (await engine.Look()).Disks;
        Check("each one keeps its wish", seen.First(view => view.Disk.Path == disk).Returns == true && seen.First(view => view.Disk.Path == Beside).Returns == false);
    }

    private async Task MakeBeside()
    {
        await Must("a second disk", engine.Create(new(Beside, 4L << 30, target.Id, mount + "-beside")));
        await Say($"echo mine > {mount}-beside/mine; sync");
        await Must("disconnect it", engine.Disconnect(Beside, stay: true));
    }

    /// <summary>The folder on the second disk is complete with every byte, or not there at all, and WSL has the disk no more.</summary>
    private async Task Copied(Engine by, string name, bool isWanted)
    {
        // Nobody uses the second disk, so Windows reads it itself, without giving it to WSL.
        string[] Paths(Result inside) => [.. (inside.Listing?.Entries ?? []).Select(entry => entry.Path)];
        var inside = await by.LookInside(Beside);
        string[] paths = Paths(inside);
        bool isThere = paths.Contains(name) && Paths(await by.LookInside(Beside, name)).Contains(name + "/file");
        if (!inside.Ok || !paths.Contains("mine") || paths.Any(path => path.StartsWith(".transfer"))) Check("the second disk is in order", false, Text(inside) + " " + string.Join(", ", paths));
        if (isWanted && !isThere) Check("the files are there", false, string.Join(", ", paths));
        if (isThere)
        {
            string taken = Path.Combine(second, "taken");
            await Must("take the file out", by.TakeOut(Beside, [name + "/file"], taken));
            if (!await IsRight(Path.Combine(taken, "file"))) Check("the copied file is whole", false);
            Directory.Delete(taken, true);
        }
        if (new DiskFiles().Read(Beside).InUse != false) Check("WSL has the second disk no more", false);
    }

    /// <summary>Whether this copy on Windows is the file that the disk began with.</summary>
    private async Task<bool> IsRight(string file) => Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(file))) == (await Say($"cut -c1-64 /root{mount}.sum")).Text;

    /// <summary>Copy the files of a connected disk to one that is not connected, into a folder and into the disk itself, and look inside.</summary>
    private async Task Files()
    {
        await Prepare();
        await Say($"mkdir -p {mount}/deep/er && echo text > {mount}/deep/er/note && ln -s note {mount}/deep/er/link && chmod 600 {mount}/deep/er/note && chown nobody {mount}/deep/er/note; sync");
        await MakeBeside();
        var copied = await engine.CopyFiles(disk, Beside, new("new"));
        Check("copied into a new folder", copied is { Ok: true, Copied.Files: 3 }, $"{Text(copied)} {copied.Copied}");
        await Copied(engine, "new", true);
        await Refuses("the same folder again", engine.CopyFiles(disk, Beside, new("new")), Codes.Conflict);
        await Refuses("a disk onto itself", engine.CopyFiles(disk, disk, new("new")), Codes.Twin);
        Check("nothing is open", engine.Unfinished.Length == 0);
        await Whole();
        await Must("connect the second one", engine.Connect(Beside, target.Id, mount + "-beside"));
        var (_, seen) = await Say($"cd {mount}-beside/new/deep/er; cat note; readlink link; stat -c '%a %U' note; getfattr -dm- {mount}-beside/new 2>/dev/null | grep -c wsl-disk; ls -A {mount}-beside | tr '\n' ' '");
        Check("owner, rights and links came along, and no note is left", seen.ReplaceLineEndings(" ") is var line && line.StartsWith("text note 600 nobody 0") && !line.Contains(".transfer"), seen.ReplaceLineEndings(" "));
        copied = await engine.CopyFiles(disk, Beside);
        Check("copied into the disk itself, both connected", copied.Ok, Text(copied));
        var (_, sum) = await Say($"sed 's# {mount}/# {mount}-beside/#' /root{mount}.sum | sha256sum -c 2>&1; ls -A {mount}-beside | grep -c transfer");
        Check("every byte is there and no part is left", sum.ReplaceLineEndings(" ") == mount + "-beside/file: OK 0", sum);
        await Shows(State.Connected);
        await Refuses("a folder of the person on Windows", engine.TakeOut(disk, ["file"], second), Codes.Exists);

        // The same name with another content: a question first, then every answer.
        await Say($"echo other > {mount}-beside/new/deep/er/note; sync");
        var asked = await engine.CopyFiles(disk, Beside, new("new", ["deep"], Clash.Ask));
        Check("a name that is taken is asked about, and nothing is copied", asked is { Ok: false, Code: Codes.Names, Clashes.Names: [{ Path: "new/deep/er/note" or "deep/er/note" }] }, $"{Text(asked)} {string.Join(", ", (asked.Clashes?.Names ?? []).Select(name => name.Path))}");
        copied = await engine.CopyFiles(disk, Beside, new("new", ["deep"], Clash.Both));
        Check("both stay", copied is { Ok: true, Copied: { BothCount: 1, Stamp.Length: > 0 } }, $"{Text(copied)} {copied.Copied}");
        (_, seen) = await Say($"cd {mount}-beside/new/deep/er; cat note; ls | grep -c note; cat *'{copied.Copied?.Stamp}'*");
        Check("the old one is as it was, the new one stands beside it", seen.ReplaceLineEndings(" ") == "other 2 text", seen.ReplaceLineEndings(" "));
        copied = await engine.CopyFiles(disk, Beside, new("new", ["deep"], Clash.Replace));
        Check("the new one takes the place", copied is { Ok: true, Copied: { ReplacedCount: 1, Aside.Length: > 0 } }, $"{Text(copied)} {copied.Copied}");
        (_, seen) = await Say($"cd {mount}-beside; cat new/deep/er/note; find '{copied.Copied?.Aside}' -type f -exec cat {{}} +");
        Check("the old one lies aside", seen.ReplaceLineEndings(" ") == "text other", seen.ReplaceLineEndings(" "));
        await Whole();
        Check("nothing is open at the end", engine.Unfinished.Length == 0);
    }

    /// <summary>Files come out of a backup without a restore: to Windows, and to a disk. The backup stays as it is, and the reader of Windows gives the same bytes as Linux.</summary>
    private async Task FromBackup()
    {
        await Prepare();
        await Say($"mkdir -p {mount}/deep/er '{mount}/Größe ß' && echo text > {mount}/deep/er/note && ln -s note {mount}/deep/er/link && ln {mount}/deep/er/note {mount}/deep/same && chown 1000:1000 {mount}/deep/er/note && chmod 640 {mount}/deep/er/note && echo utf > '{mount}/Größe ß/ă.txt' && truncate -s 3G {mount}/sparse && for i in $(seq 700); do echo $i > {mount}/deep/n$i; done; sync");
        var (_, sums) = await Say($"cd {mount} && find . -path ./lost+found -prune -o -type f ! -name sparse -print0 | LC_ALL=C sort -z | xargs -0 sha256sum");
        var (_, facts) = await Say($"cd {mount} && find . -path ./lost+found -prune -o -printf '%p %y %m %U %G %s %l\n' | LC_ALL=C sort | sha256sum");
        var row = (await engine.Backup(disk, Path.Combine(second, "Backups"))).Backup;
        var zip = (await engine.Backup(disk, Path.Combine(second, "Portable"), isPortable: true)).Backup;
        Check("a disk file and one portable file", row is { Verified: not null } && zip is { Verified: not null } && zip.Output.EndsWith(".zip") && !File.Exists(zip.Output + ".json"), $"{row?.Output} {zip?.Output}");
        if (row is null || zip is null) return;
        var time = File.GetLastWriteTimeUtc(row.Output);
        await Say($"rm -r {mount}/deep; echo today > {mount}/today; sync");
        await MakeBeside();
        foreach (var from in new[] { row.Output, zip.Output })
        {
            Console.WriteLine($"-- {Rules.File(from)}");
            var listed = await engine.LookInside(from, "deep");
            Check("a full folder is listed", listed.Listing?.Entries.Length == 702, $"{Text(listed)} {listed.Listing?.Entries.Length}");
            string taken = Path.Combine(second, "Taken");
            var watch = Stopwatch.StartNew();
            var done = await engine.TakeOut(from, ["deep", "Größe ß", "file"], taken);
            Check("files go to Windows", done is { Ok: true, Copied: { Files: 704, LeftCount: 1 } }, $"{Text(done)} {done.Copied} in {watch.Elapsed.TotalSeconds:0.0} s");
            var wrong = sums.Split('\n').Select(line => line.TrimEnd('\r').Split("  ./", 2)).Where(line => line.Length == 2)
                .Where(line => !File.Exists(Path.Combine(taken, line[1].Replace('/', '\\'))) || Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(Path.Combine(taken, line[1].Replace('/', '\\'))))) != line[0]).Select(line => line[1]).ToArray();
            Check("each of them is what Linux had", wrong.Length == 0, string.Join(", ", wrong.Take(5)));
            if (Directory.Exists(taken)) Directory.Delete(taken, true);
            await engine.CopyFiles(from, Beside, new("old"));
            await Must("connect the second one", engine.Connect(Beside, target.Id, mount + "-beside"));
            var (_, there) = await Say($"cd {mount}-beside/old && find . -path ./lost+found -prune -o -printf '%p %y %m %U %G %s %l\n' | LC_ALL=C sort | sha256sum; stat -c '%h %b' deep/same sparse | tr '\n' ' '");
            Check("on the other disk everything has its owner, rights, links and sizes", there.StartsWith(facts), there);
            Console.WriteLine($"      links and blocks of the hard link and of the empty 3 GB: {there.Split('\n').Last()}");
            var (_, again) = await Say($"cd {mount}-beside/old && find . -path ./lost+found -prune -o -type f ! -name sparse -print0 | LC_ALL=C sort -z | xargs -0 sha256sum | cmp - <(cd {mount}-beside/old && echo '{Convert.ToBase64String(Encoding.UTF8.GetBytes(sums.ReplaceLineEndings("\n") + "\n"))}' | base64 -d) && echo same");
            Check("and its bytes", again == "same", again);
            await Say($"rm -r {mount}-beside/old; sync");
            await Must("disconnect the second one", engine.Disconnect(Beside, stay: true));
        }
        Check("the backup was not written to", File.GetLastWriteTimeUtc(row.Output) == time && (await engine.Verify(row.Output)).Ok && (await engine.Verify(zip.Output)).Ok);
        var differs = await engine.Compare(disk, row.Output);
        Check("the comparison names what changed", differs.Compared is { IsSame: false, Added: ["today"], GoneCount: > 700 }, $"{Text(differs)} added {string.Join(", ", differs.Compared?.Added ?? [])} gone {differs.Compared?.GoneCount} changed {string.Join(", ", differs.Compared?.Changed ?? [])}");
        await Shows(State.Connected);
        await Must("put back from the portable file", engine.PutBack(zip.Output, disk));
        if (engine.Unfinished.FirstOrDefault() is { } old) await Must("delete the one of today", engine.Old(old.Id, true));
        await Whole();
        var (_, back) = await Say($"cd {mount} && find . -path ./lost+found -prune -o -printf '%p %y %m %U %G %s %l\n' | LC_ALL=C sort | sha256sum");
        Check("everything is back", back == facts, back);
        foreach (var from in new[] { row.Output, zip.Output }) await Must("delete the backup", engine.DeleteBackup(from));
    }

    /// <summary>Move with a look first: the disk in use stays, then the copy takes over with what was written meanwhile. Then back to the old one.</summary>
    private async Task Looking()
    {
        await Prepare();
        string empty = Path.Combine(second, "new.vhdx");
        await MakeEmpty(engine, empty);
        var ready = await engine.MoveAll(disk, empty, "", "Old one", look: true, isNew: true);
        Check("the copy is ready and waits", ready.Ok && engine.Unfinished is [{ Step: "look" }], Text(ready));
        await Shows(State.Connected);
        await Whole();
        Check("the copy can be looked into", (await engine.LookInside(empty)).Listing?.Entries.Any(entry => entry.Name == "file") == true);
        await Task.Delay(1500);
        await Say($"echo late > {mount}/late; sync");
        var since = await engine.Since(engine.Unfinished[0].Id);
        Check("what was written since then is named", since.Changes?.Names.Contains("late") == true, $"{Text(since)} {string.Join(", ", since.Changes?.Names ?? [])}");
        var switched = await engine.Switch(engine.Unfinished[0].Id);
        Check("the copy takes over", switched.Ok, Text(switched));
        await Whole();
        Check("with the late file", (await Say($"cat {mount}/late")).Text == "late");
        var uuid = engine.Disks.First(saved => saved.Path == empty).Uuid;
        Check("it is the new disk", (await Say($"findmnt -no UUID {mount}")).Text == $"{uuid}");
        await Task.Delay(1500);
        await Say($"echo newer > {mount}/newer; sync");
        var question = engine.Unfinished.Single();
        since = await engine.Since(question.Id);
        Check("what only the new disk has is named", since.Changes?.Names is ["newer"], $"{Text(since)} {string.Join(", ", since.Changes?.Names ?? [])}");
        var back = await engine.GoBack(question.Id);
        Check("back to the old disk", back.Ok, Text(back));
        await Shows(State.Connected);
        await Whole();
        Check("it has what it had when it left", (await Say($"cat {mount}/late; ls {mount}/newer 2>/dev/null")).Text == "late");
        Check("the new disk is still complete", (await engine.LookInside(empty)).Listing?.Entries.Any(entry => entry.Name == "newer") == true);
        await Must("the new one goes now", engine.Old(engine.Unfinished.Single().Id, true));
        Check("nothing is left", !File.Exists(empty) && engine.Unfinished.Length == 0 && Parts() == 0);

        // The other answer: the copy goes, and nothing has changed.
        await MakeEmpty(engine, empty);
        await Must("another copy", engine.MoveAll(disk, empty, "", "Old one", look: true, isNew: true));
        await Must("delete the copy", engine.EndLook(engine.Unfinished.Single().Id, true));
        Check("only the disk is left", !File.Exists(empty) && engine.Disks.Length == 1 && engine.Unfinished.Length == 0);
        await Shows(State.Connected);
        await Whole();
    }

    /// <summary>Two disks backed up as one set while both are connected, one of them again, and both prepared for a new WSL and brought back.</summary>
    private async Task Setting()
    {
        await Prepare();
        await Must("it comes back by itself", engine.SetAuto(disk, true));
        await MakeBeside();
        await Must("connect the second one", engine.Connect(Beside, target.Id, mount + "-beside"));
        string store = Path.Combine(second, "Backups");
        var set = await engine.BackUpSet([disk, Beside], store, "Before the update");
        Check("both are backed up", set.Ok && set.Disks.Count == 2, string.Join(", ", set.Disks.Select(one => Text(one.Result))));
        Check("the set is complete", engine.Sets() is [{ IsComplete: true, Parts.Count: 2 }]);
        await Shows(State.Connected);
        await Whole();
        Check("the second one is back too", (await Say($"cat {mount}-beside/mine")).Text == "mine");
        foreach (var part in engine.Sets().Single().Parts) await Must("its backup is right", engine.Verify(part.Backup!.Record.Output));
        await Must("one of them goes", engine.DeleteBackup(engine.Sets().Single().Parts.First(part => part.Disk.Image == engine.Disks.First(saved => saved.Path == Beside).Image).Backup!.Record.Output));
        Check("the set says that it is not complete", engine.Sets() is [{ IsComplete: false }]);
        await Must("this one again", engine.BackUpMissing(engine.Sets().Single().Set.Id, Beside));
        Check("complete again, and one is later", engine.Sets() is [{ IsComplete: true } whole] && whole.Parts.Count(part => part.IsLater) == 1);
        foreach (var view in engine.Backups()) await Must("delete the backup", engine.DeleteBackup(view.Record.Output));

        string list = Path.Combine(second, "disks.json");
        var ready = await engine.PrepareRebuild([disk, Beside], list);
        Check("both are out of Linux", ready.Ok && File.Exists(list), string.Join(", ", ready.Disks.Select(one => Text(one.Result))));
        var (_, left) = await Say($"ls -d {mount} {mount}-beside 2>/dev/null; grep -c x-wsl-disk /etc/fstab; echo end");
        Check("Linux has nothing of them", !left.Contains(mount + "\n") && left.EndsWith("end"), left);
        // As on a new Windows: only the list and the disk files are there.
        var fresh = new Engine(new DiskFiles(), new Wsl(), data + "-new");
        var read = fresh.OpenList(list);
        Check("the list names both", read.Disks.Length == 2 && read.Disks.All(row => row.IsThere) && read.Disks.Any(row => row.Folder == mount && row.Returns), string.Join(", ", read.Disks.Select(row => $"{row.Title} {row.Folder} {row.Linux} {row.IsThere}")));
        foreach (var row in read.Disks) await Must("bring it back", fresh.Connect(row.Path, target.Id, row.Folder!, row.Returns));
        await Whole();
        Check("nothing waits any more", fresh.Waiting is null);
        foreach (var row in read.Disks) await Must("disconnect", fresh.Disconnect(row.Path, stay: true));
        await Must("connect it here again", engine.Connect(disk, target.Id, mount));
        await Whole();
    }

    /// <summary>
    /// The default account of this Linux is root, who may read everything. For this case an ordinary one takes its place, as on most PCs. It holds for the whole Linux, so no other case runs beside it.
    /// </summary>
    private async Task Account()
    {
        await Prepare();
        await Say($"mkdir {mount}/mine {mount}/closed && echo open > {mount}/mine/open && echo secret > {mount}/mine/secret && echo hidden > {mount}/closed/hidden && ln -s ../closed/hidden {mount}/mine/link && chmod 600 {mount}/mine/secret && chmod 700 {mount}/closed; sync");
        await Say("cp -a /etc/wsl.conf /root/wsl.conf.before 2>/dev/null; useradd -m tester; printf '[user]\\ndefault=tester\\n' > /etc/wsl.conf");
        try
        {
            var tried = await engine.Try(disk);
            Check("it says that this account can read and not write, and whose folder it is", tried.Trial is { Read: "", Write: "rights", Account: "tester", Owner: "root" }, $"{Text(tried)} {tried.Trial}");
            // Looking inside shows what is on the disk, also what this account may not open. The person asked for it, and taking it out needs no account in Linux.
            var inside = await engine.LookInside(disk, "mine");
            string seen = string.Join(' ', (inside.Listing?.Entries ?? []).Select(entry => entry.Name).Order(StringComparer.Ordinal));
            Check("every name is shown", inside.Ok && seen == "link open secret", $"{Text(inside)} {seen}");
            string to = Path.Combine(second, "Taken");
            var taken = await engine.TakeOut(disk, ["mine", "closed"], to);
            Check("closed files come out too, a link does not", taken is { Ok: true, Copied: { Files: 3, LeftCount: 1 } } && File.ReadAllText(Path.Combine(to, "mine", "secret")) == "secret\n", $"{Text(taken)} {taken.Copied}");
            if (Directory.Exists(to)) Directory.Delete(to, true);
            foreach (string file in new[] { "../root/wsl.conf.before", "none", "" })
            {
                await Refuses(file, engine.TakeOut(disk, [file], to), file == "none" ? "gone" : "path");
                Check("no half folder is left", !Directory.Exists(to));
            }
            await Shows(State.ReadOnly);  // The folder belongs to root, so this account cannot write there.
        }
        finally { await Say("rm -f /etc/wsl.conf; mv /root/wsl.conf.before /etc/wsl.conf 2>/dev/null; userdel -r tester"); }
        await Whole();
    }

    /// <summary>Both disks are connected at once, each with its own files, and the second one is disconnected again.</summary>
    private async Task Twins(Engine by, SavedDisk one, SavedDisk two)
    {
        if (one.Image == two.Image || one.Uuid == two.Uuid || two.Uuid is null) Check("the clone has IDs of its own", false);
        if (!one.Connected) await Must("connect the first one", by.Connect(one.Path, target.Id, mount));
        await Must("connect both", by.Connect(two.Path, target.Id, mount + "-second"));
        var (_, seen) = await Say($"findmnt -no UUID {mount}; findmnt -no UUID {mount}-second");
        if (seen.Split('\n', StringSplitOptions.TrimEntries) is not [var first, var other] || first != $"{one.Uuid}" || other != $"{two.Uuid}") Check("Linux sees two filesystems", false, seen);
        var (_, sum) = await Say($"sed 's# {mount}/# {mount}-second/#' /root{mount}.sum | sha256sum -c 2>&1");
        if (sum != mount + "-second/file: OK") Check("the file in the clone is whole", false, sum);
        await Must("disconnect the second one", by.Disconnect(two.Path, stay: true));
    }

    /// <summary>A second disk from a connected one, from a disconnected one and from a backup. Each can be used beside the first.</summary>
    private async Task Clone()
    {
        await Prepare();
        string made = Path.Combine(second, "clone.vhdx");
        SavedDisk Saved() => engine.Disks.First(saved => saved.Path == disk);
        async Task Try(string name, string source)
        {
            int before = faults;
            var result = await engine.Clone(source, made, "Second", target.Id);
            Check(name, result is { Ok: true, Disk: { Connected: false, Title: "Second" } }, Text(result));
            if (result.Disk is not { } copy) return;
            await Twins(engine, Saved(), copy);
            Check("both are used side by side", faults == before);
            await engine.Connect(made, target.Id, mount + "-second");
            await Say($"echo changed > {mount}-second/file");
            await Whole();
            await Must("disconnect", engine.Disconnect(made, stay: true));
            engine.Forget(made);
            File.Delete(made);
        }
        await Try("a clone of a connected disk", disk);
        await Must("disconnect", engine.Disconnect(disk));
        await Try("a clone of a disconnected disk", disk);
        var row = (await engine.Backup(disk, Path.Combine(second, "Backups"))).Backup;
        Check("backed up", row is not null);
        if (row is null) return;
        await Try("a disk from a backup, beside the original", row.Output);
        Check("the backup is still right", (await engine.Verify(row.Output)).Ok);
        await Must("delete the backup", engine.DeleteBackup(row.Output));
    }

    /// <summary>A backup as version 4 wrote it: a ZIP with the whole disk and its description, both without compression.</summary>
    private async Task OldZip()
    {
        await Prepare();
        await Must("disconnect", engine.Disconnect(disk));
        var saved = engine.Disks.First(item => item.Path == disk);
        string store = Path.Combine(second, "Old"), zip = Path.Combine(store, "work.zip");
        Directory.CreateDirectory(store);
        using (var output = new FileStream(zip, FileMode.Create))
        using (var pack = new ZipArchive(output, ZipArchiveMode.Create))
        {
            string sum;
            using (var source = File.OpenRead(disk)) sum = Convert.ToHexStringLower(await SHA256.HashDataAsync(source));
            using (var source = File.OpenRead(disk))
            using (var entry = pack.CreateEntry("disk.vhdx", CompressionLevel.NoCompression).Open()) await source.CopyToAsync(entry, 1 << 20);
            string set = JsonSerializer.Serialize(new { Id = Guid.NewGuid(), Members = new[] { new { saved.Image, saved.Uuid, Title = "Old one", Mount = mount } } });
            using var note = pack.CreateEntry("disk.json", CompressionLevel.NoCompression).Open();
            JsonSerializer.Serialize(note, new { Version = 2, Created = DateTimeOffset.UtcNow, saved.Image, saved.Uuid, saved.Capacity, Bytes = new FileInfo(disk).Length, Sha256 = sum, Companion = false, Inventory = set });
        }
        var fresh = new Engine(new DiskFiles(), new Wsl(), data + "-fresh");
        Check("the ZIP is found", fresh.FindBackups(store) is [{ Record.Title: "Old one" }]);
        var right = await fresh.Verify(zip);
        Check("reading it finds no fault", right.Ok, Text(right));
        File.Delete(disk);
        var back = await fresh.PutBack(zip, disk);
        Check("put back from the ZIP", back.Ok && back.Disk?.Mount == mount, Text(back));
        await Must("connect", fresh.Connect(disk, target.Id, mount));
        await Whole();
        string made = Path.Combine(second, "clone.vhdx");
        var copy = await fresh.Clone(zip, made, "Second", target.Id);
        Check("a second disk from the ZIP", copy.Ok, Text(copy));
        if (copy.Disk is { } two) await Twins(fresh, fresh.Disks.First(item => item.Path == disk), two);

        // One wrong byte in the middle of the disk inside.
        using (var file = new FileStream(zip, FileMode.Open, FileAccess.ReadWrite))
        {
            file.Position = file.Length / 2;
            int old = file.ReadByte();
            file.Position--;
            file.WriteByte((byte)(old ^ 1));
        }
        await Refuses("one wrong byte in the ZIP", fresh.Verify(zip), Codes.Different);
        await Must("disconnect", fresh.Disconnect(disk, stay: true));
        File.Delete(disk);
        await Refuses("putting back the damaged ZIP", fresh.PutBack(zip, disk), Codes.Damaged);
        Check("nothing of it is left", !File.Exists(disk) && Parts() == 0);
    }

    /// <summary>A copy was begun, and then the original is deleted in Windows. Nothing can go on, but the person gets out of it, and what is left of the data stays.</summary>
    private async Task Outside()
    {
        await Prepare();
        string there = Path.Combine(second, "case.vhdx");
        foreach (bool isWhole in new[] { false, true })
        {
            Console.WriteLine(isWhole ? "-- the copy is complete" : "-- the copy is not compared yet");
            using var app = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, ["--data", data, "--log", "--hold", isWhole ? "rename " + second : "compare", "move", disk, there]) { UseShellExecute = false, RedirectStandardError = true })!;
            string line = "";
            while (!line.Contains("holds here") && await app.StandardError.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(60)) is { } next) line = next;
            app.Kill();
            await app.WaitForExitAsync();
            await Freed();
            var left = engine.Unfinished.Single();
            Console.WriteLine($"      ended at {left.Step}");
            string aside = disk + ".aside";
            File.Move(disk, aside);
            var on = await engine.Continue(left.Id);
            Check("Continue says what is missing", on.Code == Codes.FileMissing, Text(on));
            var end = await engine.Settle(left.Id);
            Check("Settle closes it", end.Ok && engine.Unfinished.Length == 0, Text(end));
            string part = end.Left ?? there;
            Check("the copy stays, because it is all there is", File.Exists(part), part);
            File.Delete(part);
            if (part == there) engine.Forget(there);
            File.Move(aside, disk);
            Check("the original can be used again", (await engine.Connect(disk, target.Id, mount)).Ok);
            await Whole();
        }
    }

    private async Task Must(string what, Task<Result> attempt)
    {
        var result = await attempt;
        if (!result.Ok) Check(what, false, Text(result));
    }

    /// <summary>Two operations wait in the middle, one in a copy and one right after a new name. The caller then cuts the power of the machine.</summary>
    private async Task BeforePowerCut()
    {
        foreach (string name in new[] { "copy", "name" })
        {
            string file = Path.Combine(folder, name + ".vhdx"), own = data + name;
            var made = await new Engine(new DiskFiles(), new Wsl(), own).Create(new(file, 4L << 30, target.Id, "/" + name, Auto: true));
            Check("made " + name, made.Ok, Text(made));
            await Say($"head -c {(name == "copy" ? 1500000000 : 50000000)} /dev/urandom > /{name}/file; sha256sum /{name}/file > /root/{name}.sum; sync");
            string to = Path.Combine(name == "copy" ? second : folder, "after", name + ".vhdx"), log = own + ".txt";
            Directory.CreateDirectory(Path.GetDirectoryName(to)!);
            var app = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, ["--data", own, "--log", "--hold", name == "copy" ? "saved 1073741824" : "renamed", "move", file, to])
                { UseShellExecute = false, RedirectStandardError = true })!;
            string line = "";
            while (!line.Contains("holds here") && await app.StandardError.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(60)) is { } next) line = next;
            Check($"{name} waits in the middle", line.Contains("holds here"), line.Trim());
        }
    }

    private async Task AfterPowerCut()
    {
        foreach (string name in new[] { "copy", "name" })
        {
            string to = Path.Combine(name == "copy" ? second : folder, "after", name + ".vhdx"), own = data + name;
            var next = new Engine(new DiskFiles(), new Wsl(), own);
            Check($"{name}: the app knows its work", next.Unfinished.Length == 1, string.Join(", ", next.Unfinished.Select(work => $"{work.Kind} {work.Step} {work.Copied}")));
            if (next.Unfinished.Length == 0) continue;
            var end = await next.Continue(next.Unfinished[0].Id);
            Check($"{name}: Continue finishes it", end.Ok, Text(end));
            var (_, sum) = await Say($"sha256sum -c /root/{name}.sum 2>&1");
            Check($"{name}: the file is whole", sum == $"/{name}/file: OK", sum);
            if (next.Unfinished.FirstOrDefault(work => work.Step == "old") is { } old) Check($"{name}: the old file is deleted after a yes", (await next.Old(old.Id, true)).Ok);
            Check($"{name}: nothing is left", next.Unfinished.Length == 0 && Parts() == 0 && File.Exists(to) && !File.Exists(Path.Combine(folder, name + ".vhdx")));
        }
    }

    private async Task Finish()
    {
        var left = engine.Unfinished;
        Check("the app knows the unfinished repair", left.Length == 1, string.Join(", ", left.Select(work => $"{work.Kind} {work.Step}")));
        if (left.Length == 0) return;
        var end = await engine.Continue(left[0].Id, step => Console.WriteLine($"      {step.Step}"));
        Check("Continue ends with a healthy disk", end.Ok, Text(end));
        Check("nothing is left", engine.Unfinished.Length == 0);
    }

    /// <summary>Starts this program again with a repair and ends it as soon as Linux writes, alone or with the wsl.exe that it started.</summary>
    private async Task<string> EndInRepair(bool everything)
    {
        await Say("rm -f /root/check.log");
        string start = await Started();
        using var app = Process.Start(new ProcessStartInfo(Environment.ProcessPath!, ["--data", data, "repair", disk]) { UseShellExecute = false })!;
        for (int i = 0; i < 60 && !(await Say("cat /root/check.log 2>/dev/null")).Text.Contains("begin"); i++) await Task.Delay(300);
        Check("the app still works on the repair", !app.HasExited);
        app.Kill(everything);
        await app.WaitForExitAsync();
        await Freed();
        return start;
    }

    /// <summary>Two wrong numbers in the filesystem of the test disk. e2fsck can correct both.</summary>
    private async Task Damage()
    {
        var file = new DiskFiles().Read(disk);
        var wsl = new Wsl();
        await wsl.Attach(disk);
        try
        {
            var (_, said) = await Say($"""
                for i in 1 2 3 4 5 6 7 8 9 10; do d=$(blkid -U {file.Volume?.Uuid}) && break; sleep 1; done
                debugfs -w -R 'set_super_value free_blocks_count 5' $d 2>/dev/null
                debugfs -w -R 'set_inode_field <2> links_count 9' $d 2>/dev/null
                sync; e2fsck -fn $d > /dev/null 2>&1; echo "check $?"
                """);
            Check("the disk is damaged now", said.EndsWith("check 4"), said);
        }
        finally { await wsl.Detach(disk); }
    }

    /// <summary>Puts a program in front of e2fsck that waits before a repair, so there is time to end the app. It keeps the name, by which the engine finds a running repair.</summary>
    private async Task Slow(bool on)
    {
        if (!on) { await Say("[ ! -e /usr/sbin/e2fsck.real ] || mv /usr/sbin/e2fsck.real /usr/sbin/e2fsck"); return; }
        await Say("[ -e /usr/sbin/e2fsck.real ] || mv /usr/sbin/e2fsck /usr/sbin/e2fsck.real");
        await Write("/usr/sbin/e2fsck", """
            #!/bin/bash
            case " $* " in *" -fp "*) exec -a /usr/sbin/e2fsck /bin/bash /root/slow-check.sh "$@";; esac
            exec /usr/sbin/e2fsck.real "$@"
            """);
        await Write("/root/slow-check.sh", """
            echo begin >> /root/check.log
            sleep 20
            /usr/sbin/e2fsck.real "$@"
            result=$?
            echo "end $result" >> /root/check.log
            exit $result
            """);
    }

    /// <summary>Every case begins with a connected disk that has a file and its checksum.</summary>
    private async Task Prepare()
    {
        if (engine.Disks.Any(saved => saved.Path == disk))
        {
            var back = await engine.Connect(disk, target.Id, mount, auto: false);
            Check("ready", back.Ok, Text(back));
            return;
        }
        var made = await engine.Create(new(disk, 2L << 30, target.Id, mount));
        Check("ready", made.Ok, Text(made));
        await Say($"head -c 50000000 /dev/urandom > {mount}/file; sha256sum {mount}/file > /root{mount}.sum; sync");
    }

    private async Task Whole()
    {
        var (_, said) = await Say($"sha256sum -c /root{mount}.sum 2>&1");
        Check("the file is whole", said == mount + "/file: OK", said);
        if (said == mount + "/file: OK") return;
        // A start of Linux that went wrong cannot be repeated at will, so what it noted is kept at once.
        var (_, start) = await Say("cat /proc/uptime; cat /run/wsl-disk-boot.json; echo; cat /etc/wsl-disks.json; echo; journalctl -b -u wsl-disks -o short-monotonic --no-pager | tail -n 15; systemctl is-system-running; systemctl --failed --no-legend");
        foreach (var line in start.Split('\n')) Console.WriteLine("      | " + line.TrimEnd());
    }

    private async Task Shows(State state)
    {
        var view = (await engine.Look()).Disks.FirstOrDefault(item => item.Disk.Path == disk);
        Check($"the list says {state}", view?.State == state, $"{view?.State} {view?.Code}");
    }

    private async Task Refuses(string what, Task<Result> attempt, params string[] codes)
    {
        var result = await attempt;
        Check("refused: " + what, result.End == End.Refused && codes.Contains(result.Code), Text(result));
    }

    private void Check(string what, bool good, string said = "")
    {
        if (!good) faults++;
        Console.WriteLine($"{(good ? "ok   " : "FAULT")}  {what}{(said == "" ? "" : $"  ({said.Replace("\n", " / ")})")}");
    }

    private static string Text(Result result) => $"{result.End} {result.Code} {result.Detail}".Trim();

    private static async Task StopWsl()
    {
        using var process = Wsl("--shutdown");
        await process.WaitForExitAsync();
        await Task.Delay(3000);
        Console.WriteLine("-- WSL was stopped");
    }

    /// <summary>WSL opens a terminal ten seconds after a start, also when the disks are not back yet. The app waits for the start step, and so do these commands.</summary>
    private const string Patient = "while [ -e /usr/local/lib/wsl-disk.py ] && [ ! -e /run/wsl-disk-boot.json ] && [ $(cut -d. -f1 /proc/uptime) -lt 60 ]; do sleep 0.3; done\n";

    private async Task<(int Code, string Text)> Say(string script)
    {
        using var process = Linux("--cd", "/", "--exec", "/bin/bash", "-s");
        await process.StandardInput.WriteAsync(Patient + script.ReplaceLineEndings("\n") + "\n");
        process.StandardInput.Close();
        string text = await process.StandardOutput.ReadToEndAsync();
        await process.WaitForExitAsync();
        return (process.ExitCode, text.Trim());
    }

    private async Task Write(string path, string text)
    {
        using var process = Linux("--cd", "/", "--exec", "/usr/bin/install", "-m", "755", "/dev/stdin", path);
        await process.StandardInput.WriteAsync(text.ReplaceLineEndings("\n") + "\n");
        process.StandardInput.Close();
        await process.WaitForExitAsync();
        Check("wrote " + path, process.ExitCode == 0);
    }

    private Process Linux(params string[] command) => Wsl(["--distribution", target.Name, "--user", "root", .. command]);

    private static Process Wsl(params string[] arguments)
    {
        var info = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "wsl.exe"), arguments)
        {
            UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Environment.SystemDirectory, RedirectStandardInput = true, RedirectStandardOutput = true,
            StandardInputEncoding = new UTF8Encoding(false), StandardOutputEncoding = new UTF8Encoding(false)
        };
        info.Environment["WSL_UTF8"] = "1";
        return Process.Start(info)!;
    }
}
