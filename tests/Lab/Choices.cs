using System.Diagnostics;
using System.Security.Cryptography;
using WslDisks;

/// <summary>Where a disk belongs, and what brings it back: a disk that something else connected, a place for one time, a Linux that is removed, the pause for all disks, the switch that keeps WSL awake, and a file with fewer rights.</summary>
internal sealed partial class Cases
{
    /// <summary>A script or another program connected the disk. It is not in the list, and it would be gone after the next pause of WSL.</summary>
    private async Task Kept()
    {
        await Prepare();
        var image = engine.Disks.Single(saved => saved.Path == disk).Image;
        await Must("disconnect", engine.Disconnect(disk, stay: true));
        engine.Forget(disk);

        // The folder of WSL for such disks. It goes with every restart, so the disk needs another one.
        await WslSays("--mount", disk, "--vhd", "--name", "case-of-others");
        var others = (await engine.Look()).Others.Where(other => other.Disk.Image == image).ToArray();
        Check("the look shows a disk that nobody has in the list", others.Length > 0 && others[0].Disk.IsConnected, string.Join(" and ", others.Select(other => $"{other.Distribution.Name} {other.Disk.Folder}")));
        var kept = await engine.Keep(disk, image, target.Id, mount, returns: true);
        Check("it is kept, in a folder that stays", kept.Ok, Text(kept));
        await Shows(State.Connected);
        await Whole();
        var (_, places) = await Say($"findmnt -rno TARGET -S $(findmnt -no SOURCE {mount})");
        Check("it is only in its new folder", places == mount, places);
        await StopWsl();
        await Whole();
        await Shows(State.Connected);

        // With a mount of its own, in the folder where it shall stay. A program uses it, so it must not leave the folder.
        await Must("disconnect", engine.Disconnect(disk, stay: true));
        engine.Forget(disk);
        var uuid = new DiskFiles().Read(disk).Volume?.Uuid;  // While WSL has the file, Windows cannot read it.
        await WslSays("--mount", disk, "--vhd", "--bare");
        var (_, by) = await Say($"for n in $(seq 50); do d=$(blkid -U {uuid}) && break; sleep 0.2; done; mkdir -p {mount} && mount $d {mount} && findmnt -no SOURCE {mount}");
        Check("a script mounted it", by.StartsWith("/dev/", StringComparison.Ordinal), by);
        using (var user = Linux("--cd", mount, "--exec", "/bin/sleep", "60"))
        {
            await Task.Delay(2000);
            await Refuses("another folder while a program uses it", engine.Keep(disk, image, target.Id, mount + "-new", returns: true), Codes.Busy);
            Check("the list is as it was", engine.Disks.All(saved => saved.Image != image));
            var there = await engine.Keep(disk, image, target.Id, mount, returns: true);
            Check("in the same folder it is kept while the program goes on", there.Ok && !user.HasExited, Text(there));
            await Say("pkill -x sleep");
            await user.WaitForExitAsync();
        }
        await StopWsl();
        await Whole();
        var moved = await engine.Connect(disk, target.Id, mount + "-new", isMoved: true);
        Check("without a program it goes to another folder", moved.Ok, Text(moved));
        await Must("back", engine.Connect(disk, target.Id, mount, isMoved: true));
        await Whole();
    }

    /// <summary>
    /// The released scripts of the project wsl connected a disk that comes back, and a program uses it all the time. So a PC looks that was set up with them before this app was there.
    /// They lie in the folder "script-before", with the helper of that release.
    /// </summary>
    private async Task Earlier()
    {
        const string installed = "/usr/local/lib/wsl-disk.py";
        string tools = Path.Combine(AppContext.BaseDirectory, "script-before"), file = Path.Combine(folder, "earlier.vhdx"), at = $"{mount}-earlier", sums = $"/root{at}.sum";
        if (!File.Exists(Path.Combine(tools, "wsl-disk.py"))) { Check("the released scripts of the project wsl are packed too", false); return; }
        string before = Sum(Path.Combine(tools, "wsl-disk.py")), now = Sum(Path.Combine(AppContext.BaseDirectory, "script", "wsl-disk.py"));
        static string Sum(string path) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))).ToLowerInvariant();
        async Task Same(string when, string helper)
        {
            var (_, whole) = await Say($"n=0; until mountpoint -q {at} || [ $n = 40 ]; do sleep 0.5; n=$((n+1)); done; sha256sum -c {sums}");
            Check($"{when} the file is whole", whole == at + "/file: OK", whole);
            var (_, has) = await Say($"sha256sum {installed} | cut -c1-64");
            Check($"{when} Linux starts with the {(helper == before ? "released" : "present")} script", has == helper, has);
        }
        Check("the released script is another one", before != now, before[..8] + " and " + now[..8]);
        await ScriptWorks(tools, "made by the script", "create", file, "-Folder", at, "-SizeGB", "2", "-AutoMount", "on");
        await Say($"head -c 50000000 /dev/urandom > {at}/file; sha256sum {at}/file > {sums}; sync");
        await StopWsl();
        await Same("after a restart of WSL", before);

        using (var user = Linux("--cd", at, "--exec", "/bin/sleep", "300"))
        {
            await Task.Delay(2000);
            var met = (await engine.Look()).Others.Where(other => other.Disk.Folder == at).ToArray();
            Check("the app finds the disk in Linux", met.Length == 1 && met[0].Disk.IsConnected, string.Join(" and ", met.Select(other => $"{other.Distribution.Name} {other.Disk.Folder}")));
            if (met.Length != 1) return;
            Check("Linux knows its file, so nobody has to look for it", met[0].Disk.Path == file && met[0].Disk.Auto, met[0].Disk.Path ?? "no file");
            var kept = await engine.Keep(file, met[0].Disk.Image, target.Id, at, returns: true);
            Check("it comes into the list while the program goes on", kept.Ok && !user.HasExited, Text(kept));
            await Same("while it is used", now);
            await Refuses("disconnect while a program uses it", engine.Disconnect(file), Codes.Busy);
            Check("the program still runs", !user.HasExited);
            await Say("pkill -x sleep");
            await user.WaitForExitAsync();
        }
        await StopWsl();
        await Same("after another restart", now);
        var view = (await engine.Look()).Disks.Single(item => item.Disk.Path == file);
        Check("it is connected and comes back", view.State == State.Connected && view.Returns == true, $"{view.State} {view.Returns}");
        await Must("disconnect", engine.Disconnect(file, stay: true));
        await StopWsl();
        var (_, left) = await Say($"mountpoint -q {at} && echo mounted; ls -d {at} 2>/dev/null; grep -c '{at}' /etc/fstab");
        Check("it stays away, and nothing of it is left in Linux", left == "0", left);
    }

    /// <summary>Connected for one time at another place. After it, the disk belongs where it was saved.</summary>
    private async Task Once()
    {
        await Prepare();
        string other = mount + "-once";
        async Task Belongs(string when)
        {
            var view = (await engine.Look()).Disks.Single(item => item.Disk.Path == disk);
            Check($"{when} it belongs to its saved folder", view.Home.Folder == mount && view.Home.Distribution == target.Id, $"{view.State} {view.Home}");
        }
        var saved = await engine.Choose(disk, target.Id, mount, returns: true);
        Check("the choice is saved", saved.Ok, Text(saved));
        await Must("disconnect", engine.Disconnect(disk));
        var once = await engine.Connect(disk, target.Id, other, isOnce: true);
        Check("connected for one time", once.Ok, Text(once));
        Check("the list says that it is for one time", (await engine.Look()).Disks.Single(item => item.Disk.Path == disk).IsOnce);
        await Belongs("meanwhile");
        var (_, whole) = await Say($"sed 's|{mount}/|{other}/|' /root{mount}.sum | sha256sum -c");
        Check("the file is whole there", whole == other + "/file: OK", whole);
        await Must("disconnect", engine.Disconnect(disk));
        await Belongs("after it");

        await Must("connect for one time again", engine.Connect(disk, target.Id, other, isOnce: true));
        await StopWsl();
        var (_, there) = await Say($"findmnt {other}; findmnt {mount}");
        Console.WriteLine($"      after the restart Linux itself mounted: {(there == "" ? "nothing" : there)}");
        await Belongs("after a restart");
        var back = await engine.BringBack();
        Check("what comes back goes to its saved folder", back.Disks.All(item => item.Result.Ok), string.Join(", ", back.Disks.Select(item => Text(item.Result))));
        await Whole();
        await Shows(State.Connected);
        (_, there) = await Say($"findmnt {other}");
        Check("nothing is left at the other place", there == "", there);
        await Must("connect it no more by itself", engine.Choose(disk, target.Id, mount, returns: false));
    }

    /// <summary>The Linux of a disk is removed while the disk belongs to it. The disk says so, and another Linux gets it only when the person chooses it.</summary>
    private async Task Gone()
    {
        await Prepare();
        const string name = "ForAWhile";
        string home = Path.Combine(folder, name), tar = Path.Combine(folder, name + ".tar");
        await Must("disconnect", engine.Disconnect(disk, stay: true));
        await WslSays("--unregister", name);
        await WslSays("--export", target.Name, tar);
        await WslSays("--import", name, home, tar);
        File.Delete(tar);
        var second = (await new Wsl().Distributions(default)).FirstOrDefault(item => item.Name == name);
        Check("a second Linux is there", second is not null);
        if (second is null) return;
        var there = await engine.Connect(disk, second.Id, mount, auto: true);
        Check("the disk belongs to it", there.Ok, Text(there));
        await WslSays("--unregister", name);
        var view = (await engine.Look()).Disks.Single(item => item.Disk.Path == disk);
        Console.WriteLine($"      right after it: {view.State} {view.Code}, Linux {view.LinuxName}");
        // The machine of WSL runs on, and it can still have the file.
        await StopWsl();
        view = (await engine.Look()).Disks.Single(item => item.Disk.Path == disk);
        Check("the list says that its Linux is gone, with its name", view is { State: State.LinuxGone, LinuxName: name }, $"{view.State} {view.Code} {view.LinuxName}");
        var back = await engine.BringBack();
        Check("nothing takes another Linux by itself", back.Disks.All(item => !item.Result.Ok) && (await engine.Look()).Disks.Single(item => item.Disk.Path == disk).State == State.LinuxGone, string.Join(", ", back.Disks.Select(item => Text(item.Result))));
        var chosen = await engine.Connect(disk, target.Id, mount, isMoved: true);
        Check("the Linux that the person chooses gets it", chosen.Ok, Text(chosen));
        await Whole();
        await Shows(State.Connected);
        await Must("connect it no more by itself", engine.Choose(disk, target.Id, mount, returns: false));
    }

    /// <summary>Two disks that come back. Paused, neither does, and no wish is lost. One of them is away when everything goes on.</summary>
    private async Task Paused()
    {
        await Prepare();
        string more = Path.Combine(second, "more.vhdx"), at = mount + "-more";
        if (engine.Disks.All(saved => saved.Path != more)) await Must("the second disk", engine.Create(new(more, 1L << 30, target.Id, at)));
        else await Must("the second disk", engine.Connect(more, target.Id, at));
        foreach (var (path, place) in new[] { (disk, mount), (more, at) }) await Must("it comes back", engine.Choose(path, target.Id, place, returns: true));
        async Task<string> Mounted() => (await Say($"for m in {mount} {at}; do findmnt -no TARGET $m; done")).Text.ReplaceLineEndings(" ");
        async Task<bool?[]> Wishes() => [.. (await engine.Look()).Disks.Where(view => view.Disk.Path == disk || view.Disk.Path == more).Select(view => view.Returns)];

        var paused = await engine.PauseAll();
        Check("paused", paused.Ok && engine.Paused.Since is not null && engine.Paused.Silent is null or [], $"{Text(paused)} {string.Join(", ", engine.Paused.Silent ?? [])}");
        Check("what is connected stays connected", await Mounted() == $"{mount} {at}", await Mounted());
        await StopWsl();
        Check("after a restart nothing comes back", await Mounted() == "", await Mounted());
        var wishes = await Wishes();
        Check("both wishes are still there", wishes is [true, true], string.Join(" ", wishes));

        var now = await engine.BringBack();
        Check("they can be connected now without ending the pause", now.Disks.Length == 2 && now.Disks.All(item => item.Result.Ok) && engine.Paused.Since is not null, string.Join(", ", now.Disks.Select(item => Text(item.Result))));
        await StopWsl();
        Check("still paused, nothing comes back", await Mounted() == "", await Mounted());

        await Must("connect again", engine.Connect(disk, target.Id, mount));
        await Must("connect again", engine.Connect(more, target.Id, at));
        var on = await engine.GoOn();
        Check("it goes on", on.Ok && engine.Paused.Since is null, Text(on));
        await StopWsl();
        Check("now both come back by themselves", await Mounted() == $"{mount} {at}", await Mounted());
        await Whole();

        // The file of one is away, as with a drive that is not plugged in. The other one comes back all the same.
        await Must("disconnect", engine.Disconnect(more));
        await StopWsl();
        File.Move(more, more + ".away");
        try
        {
            var part = await engine.BringBack();
            var missing = part.Disks.Where(item => !item.Result.Ok).ToArray();
            Check("the one that is away is named, with its reason", missing is [{ Disk.Path: var path, Result.Code: Codes.FileMissing }] && path == more, string.Join(", ", part.Disks.Select(item => item.Disk.Path + " " + Text(item.Result))));
            await Whole();
        }
        finally { File.Move(more + ".away", more); }
        var last = await engine.BringBack();
        Check("back again, it comes too", last.Disks.All(item => item.Result.Ok) && await Mounted() == $"{mount} {at}", string.Join(", ", last.Disks.Select(item => Text(item.Result))));
        foreach (var (path, place) in new[] { (disk, mount), (more, at) }) await Must("it comes back no more", engine.Choose(path, target.Id, place, returns: false));
        await Must("disconnect", engine.Disconnect(more, stay: true));
    }

    /// <summary>The one setting of WSL for the whole PC. Other lines and remarks of the person stay, and it does what it says.</summary>
    private async Task Awake()
    {
        await Prepare();
        await Must("it comes back", engine.SetAuto(disk, true));
        string settings = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".wslconfig");
        string? before = File.Exists(settings) ? File.ReadAllText(settings) : null;
        const string own = "# written by hand\r\n[wsl2]\r\nmemory=2GB # enough here\r\n\r\n[experimental]\r\nsparseVhd=false\r\n";
        static bool Runs() => Process.GetProcessesByName("vmmemWSL").Length > 0;
        try
        {
            File.WriteAllText(settings, own);
            Check("without a word of its own WSL may sleep", engine.KeepsRunning == false, $"{engine.KeepsRunning}");
            var on = await engine.SetKeepsRunning(true);
            string text = File.ReadAllText(settings);
            Console.WriteLine("      " + text.ReplaceLineEndings(" / "));
            var lines = text.ReplaceLineEndings("\n").Split('\n');
            Check("it is on, and every line of the person is still there", on.Ok && engine.KeepsRunning == true && own.ReplaceLineEndings("\n").Split('\n').All(lines.Contains), Text(on));
            await StopWsl();
            await Whole();
            await Task.Delay(TimeSpan.FromSeconds(100));
            Check("Linux still runs after 100 seconds without a program", Runs());
            var off = await engine.SetKeepsRunning(false);
            Check("off again, the file is as the person wrote it", off.Ok && File.ReadAllText(settings) == own, File.ReadAllText(settings).ReplaceLineEndings(" / "));
            await StopWsl();
            await Whole();
            // Falling asleep is no restart, so a disk without the switch is there again too.
            await Must("it comes back no more", engine.SetAuto(disk, false));
            var watch = Stopwatch.StartNew();
            while (Runs() && watch.Elapsed < TimeSpan.FromSeconds(110)) await Task.Delay(1000);
            Check("then WSL sleeps by itself", !Runs(), $"after {watch.Elapsed.TotalSeconds:0} s");
            await Whole();
        }
        finally
        {
            if (before is null) File.Delete(settings); else File.WriteAllText(settings, before);
            await StopWsl();
        }
    }

    /// <summary>Windows lets the account only read the file, or not even that.</summary>
    private async Task Closed()
    {
        await Prepare();
        await Must("disconnect", engine.Disconnect(disk, stay: true));
        async Task Rights(params string[] words)
        {
            using var process = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "icacls.exe"), [disk, .. words]) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true })!;
            await process.StandardOutput.ReadToEndAsync();
            await process.WaitForExitAsync();
        }
        const string everyone = "*S-1-5-11";
        try
        {
            await Rights("/inheritance:r", "/grant:r", everyone + ":RX");
            var view = (await engine.Look()).Disks.Single(item => item.Disk.Path == disk);
            Console.WriteLine($"      only to be read, not connected: {view.State} {view.Code}, protected {view.File.IsProtected}, may be written {view.File.Fault ?? "no fault"}");
            var tried = await engine.Connect(disk, target.Id, mount);
            Console.WriteLine($"      connect: {Text(tried)}");
            view = (await engine.Look()).Disks.Single(item => item.Disk.Path == disk);
            Check("it never says connected and writable when Linux cannot write", view.State != State.Connected || (await Say($"touch {mount}/try && rm {mount}/try && echo written")).Text == "written", $"{view.State} {view.Code}");
            if (tried.Ok) await Must("disconnect", engine.Disconnect(disk, stay: true));

            await Rights("/inheritance:r", "/deny", everyone + ":(R)");
            view = (await engine.Look()).Disks.Single(item => item.Disk.Path == disk);
            Check("a file that Windows does not open says so", view.State == State.NotAllowed, $"{view.State} {view.Code}");
            var refused = await engine.Connect(disk, target.Id, mount);
            Check("and it is not connected", !refused.Ok, Text(refused));
        }
        finally { await Rights("/reset"); }
        await Must("with its rights it connects again", engine.Connect(disk, target.Id, mount));
        await Shows(State.Connected);
        await Whole();
    }

    private static async Task WslSays(params string[] words)
    {
        using var process = Wsl(words);
        string said = await process.StandardOutput.ReadToEndAsync();
        await process.WaitForExitAsync();
        Console.WriteLine($"      wsl {string.Join(' ', words)}: {process.ExitCode} {said.Trim().ReplaceLineEndings(" / ")}");
    }
}
