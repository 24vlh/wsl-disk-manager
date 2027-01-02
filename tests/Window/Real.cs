using System.Globalization;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Jsy.Desktop;
using Jsy.Desktop.Testing;
using Microsoft.Win32;
using static Jsy.Desktop.Testing.Checks;

namespace WslDisks.App.Tests;

/// <summary>
/// The window with the real engine, real disk files and a real Linux: "real PART FOLDER LINUX DRIVE". It works as a person does, with the buttons of the window,
/// and then asks Linux and Windows whether it is true. The parts belong together, and Windows is restarted between 1 and 2. Only for a virtual machine.
/// </summary>
/// <param name="folder">Pictures of every situation go here.</param>
/// <param name="linux">The name of a distribution that is there already.</param>
/// <param name="drive">A second drive of this machine, for example "V:".</param>
internal sealed class Real(Func<Task, MainWindow> open, string folder, string linux, string drive)
{
    private readonly Stopwatch clock = Stopwatch.StartNew();
    private TestWindow test = null!;
    private int failed, pictures;

    public static bool IsVirtual => Registry.GetValue(@"HKEY_LOCAL_MACHINE\HARDWARE\DESCRIPTION\System\BIOS", "SystemProductName", "") as string == "Virtual Machine";

    public int Run(string part)
    {
        if (!IsVirtual) throw new InvalidOperationException("Only for a virtual machine.");
        Directory.CreateDirectory(folder);
        (string Name, Action Do)[] jobs = part switch
        {
            "1" => [("make a disk and connect it", Make), ("it is still there after idle", Idle), ("names that are taken", Taken)],
            "2" => [("it is there after a restart of Windows", AfterRestart), ("disconnect it while a program uses it", Away), ("nothing brings it back", StaysAway), ("connect it again", Again)],
            "2a" => [("it is there after a restart of Windows", AfterRestart)],
            "3" => [("move everything to a new disk", ToNew), ("move the file to another drive", ToDrive)],
            "4" => [("leftover folders", Names), ("a damaged disk", Damaged), ("back up, change, put back", BackUp), ("restart WSL", RestartWsl)],
            "5" => [("a larger disk", Larger), ("room back to Windows", Smaller)],
            "5b" => [("stop a move and undo it", StopMove), ("a backup on a drive without room", NoRoom)],
            // The app ends in the middle, as after a crash. The next start goes on from what is really there.
            "6a" => [("the app ends while files move", () => EndDuring(() => MoveToNew("later"), "files"))],
            "6b" => [("the next start undoes the move", UndoMove)],
            "6c" => [("the app ends during a backup", () => EndDuring(StartBackup, "copy"))],
            "6d" => [("the next start finishes the backup", FinishBackup)],
            "7" => [("the list is damaged", DamagedList), ("only a backup is left", OnlyBackup)],
            "8" => [("a file moved by hand", MovedByHand), ("out of the list and found again", Forget)],
            "9" => [("two new disks", Two), ("copy files to another disk", CopyFiles), ("take files out to Windows", TakeOut), ("check a disk", CheckDisk)],
            "10" => [("several disks as one set", BackSet), ("a portable backup and a second disk from it", Second)],
            "11" => [("back up and remove", LeaveIt), ("get ready for a new WSL and come back", Rebuild)],
            // Between these two the Linux is removed and installed anew, which is what the person prepares for.
            "12" => [("get ready before Linux is removed", BeforeNewLinux)],
            "13" => [("the disks come to the new Linux", ToNewLinux)],
            // The step in Windows has just made the disk with the scripts of the project wsl, as they were released.
            "14" => [("a disk that the scripts connected until now", FromScripts)],
            // The step in Windows has taken Python away. A new Debian has none, so this is the first thing that many people see, and the app offers to install it.
            "15" => [("a Linux without Python", WithoutPython)],
            // The step in Windows says where the scripts of the project wsl are. Somebody uses them in a terminal while the app stands open.
            "16" => [("a terminal connects a disk while the app is open", Outside)],
            "17" => [("files of another account", OfAnother), ("a disk on the drive that will go away", OnDrive)],
            "18" => [("its drive was away, and WSL goes on", () => BackAgain(false))],
            "19" => [("its drive was away once more, and then WSL restarts", () => BackAgain(true))],
            _ => throw new ArgumentException(part)
        };
        foreach (var (name, work) in jobs)
        {
            Say($"== {name}");
            try
            {
                test = Open();
                try
                {
                    Until(() => Rows.Length > 0 || Has("No disk in the list") || Has("Disks on this PC"), "The list did not come", 60);
                    try { work(); }
                    catch (Exception) { Picture(name + " FAILED"); throw; }
                    Picture(name);
                }
                finally { test.Dispose(); }  // A job may have closed the window and opened another one.
                Say("   right");
            }
            catch (Exception error)
            {
                failed++;
                Say($"   WRONG  {error.Message}");
            }
        }
        Say(failed == 0 ? $"ALL RIGHT, part {part}" : $"{failed} WRONG, part {part}");
        return failed;
    }

    /// <summary>The test library first counts three announcements of its own. One of the app in between spoils that count, so the first look at the disks waits until the library listens.</summary>
    private TestWindow Open()
    {
        var gate = new TaskCompletionSource();
        var window = new TestWindow(open(gate.Task));
        gate.SetResult();
        return window;
    }

    // The jobs

    private void Make()
    {
        // Nothing is searched before the person asks for it.
        Until(() => Buttons().Any(button => IsCalled(button, "Create a disk…")), "The first page offers no new disk", 60);
        test.Wait(TimeSpan.FromSeconds(3));
        Check(!Has("Found so far") && !Has("folders were looked at"), "The first start searches by itself");
        Picture("first start");
        Search();
        Picture("a search of the whole PC");
        ((MainWindow)test.Window).ClosePanel();
        Press("Create a disk…");
        Type("Name", "music");
        // A new disk returns only when the person says so. The jobs after a restart need it.
        test.Steps.Press("Again after a restart");
        Picture("new disk");
        Press("Create and connect");
        Until(() => Has("/music") && Rows.Any(row => row.Contains("Connected")), "The disk was not made", 120);
        Row("music", "Connected", "/music");
        Same("hello", Sh("echo hello > /music/hello.txt; sync; cat /music/hello.txt"), "Linux cannot write to the new disk");
        Same("ext4 /music", Sh("findmnt -n -o FSTYPE,TARGET /music | tr -s ' '"), "Linux shows another disk there");
    }

    private void Idle()
    {
        // The window stays open meanwhile, so this also proves that it keeps nothing awake.
        Say($"   WSL ended by itself after {Sleep()} s, with the window open");
        Key(System.Windows.Input.Key.F5);
        Until(() => Rows.Any(row => row.Contains("music") && !row.Contains("Connected")), "The row still says connected", 20);
        string asleep = Rows.First(row => row.Contains("music"));
        Say("   the row says: " + asleep);
        Same("hello", Sh("cat /music/hello.txt"), "The disk is not there after idle");
        Key(System.Windows.Input.Key.F5);
        Row("music", "Connected", "/music");
        // Another way of counting differs by gigabytes, for example by what only root may use. What Linux writes when it ends is a tenth at most.
        var (slept, now) = (Room(asleep), Room(Rows.First(row => row.Contains("music"))));
        Check(slept.All == now.All && Math.Abs(slept.Free - now.Free) < 0.25, $"The row counts the free room in another way while Linux sleeps: {slept.Free} and {now.Free}");
        static (double Free, double All) Room(string row) => Regex.Match(row, @"([\d.]+) GB of ([\d.]+) GB") is { Success: true } found
            ? (double.Parse(found.Groups[1].Value, CultureInfo.InvariantCulture), double.Parse(found.Groups[2].Value, CultureInfo.InvariantCulture)) : throw new InvalidOperationException("The row says no room: " + row);
    }

    private void Taken()
    {
        int before = Rows.Length;
        Press("New disk");
        Type("Name", "music");
        Key(System.Windows.Input.Key.Tab);  // Nobody is corrected in the middle of a word, so the answer comes when the person goes on.
        Until(() => Has("is a disk already"), "A name that is taken is not refused", 10);
        Type("Name", "music2");
        Type("Folder in Linux", "/music");
        Until(() => Has("music is connected there"), "A folder that is taken is not named", 30);
        Press("Create and connect");
        // Everything that was written stays, so another folder is one word away.
        Until(() => Buttons().Any(button => IsCalled(button, "Create and connect")), "The form does not stay", 20);
        Same(before, Rows.Length, "Another row came");
        Check(!File.Exists(Path.Combine(Disks, "music2.vhdx")), "The refused disk left a file");
    }

    private void AfterRestart()
    {
        string row = Rows.First(each => each.Contains("music"));
        Say("   the row says: " + row);
        foreach (string file in Files("*.vhdx")) Say($"   {file}: {Opened(file)}");
        Check(!row.Contains("administrator"), "The app takes its own file for one of an administrator");
        Same("hello", Sh("cat /music/hello.txt"), "The disk did not come back");
        Key(System.Windows.Input.Key.F5);
        Row("music", "Connected", "/music");
    }

    /// <summary>What Windows says about a disk file, and what the file says about itself. Both have to agree.</summary>
    private static string Opened(string file)
    {
        static string Try(Func<string> read) { try { return read(); } catch (Exception error) { return $"{error.GetType().Name} {(error as System.ComponentModel.Win32Exception)?.NativeErrorCode} {error.Message}"; } }
        string windows = Try(() => { using var disk = Native.OpenDisk(file); return $"{Native.Image(disk)} {Native.Capacity(disk)} kind {Native.Kind(disk)}{(Native.IsLoaded(disk) ? " connected" : "")}"; });
        return $"Windows says {windows}. The file says {Try(() => Volumes.Read(file).ToString())}. The app says {new DiskFiles().Read(file).Fault ?? "right"}";
    }

    private void Away()
    {
        using var user = Process.Start(new ProcessStartInfo(Wsl, $"-d {linux} --cd /music --exec sleep 900") { UseShellExecute = false, CreateNoWindow = true })!;
        Until(() => Sh("pgrep -x sleep | wc -l") == "1", "The program did not start", 20);
        Key(System.Windows.Input.Key.F5);
        Until(() => Rows.Any(row => row.Contains("sleep")), "The row does not name the program", 20);
        Press("music", "Disconnect");
        Until(() => Has("Ask sleep to end"), "The panel does not name the program", 30);
        Picture("in use");
        Check(Sh("mountpoint -q /music && echo yes") == "yes", "The disk went away while a program used it");
        Press("Ask sleep to end");
        Until(() => Has("Free since"), "The disk is not free", 90);
        Free("music", "/music");
    }

    /// <summary>What "free" promises: Windows can take the file, and Linux has nothing left of it, so a new disk could use the name.</summary>
    private void Free(string name, string place)
    {
        Row(name, "Not connected");
        using (File.Open(Path.Combine(Disks, name + ".vhdx"), FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { }
        Same("gone", Sh($"[ -e {place} ] && echo there || echo gone"), "The folder is still in Linux");
        Same("0", Sh($"cat /etc/fstab /etc/wsl-disks.json 2>/dev/null | grep -c -w {place[1..]}"), "Linux still has a line for it");
        Same("again", Sh($"mkdir {place} && rmdir {place} && echo again"), "The name cannot be used again");
    }

    private void StaysAway()
    {
        Say($"   WSL ended by itself after {Sleep()} s");
        Same("gone", Sh("[ -e /music ] && echo there || echo gone"), "A start of Linux brought the folder back");
        Key(System.Windows.Input.Key.F5);
        Row("music", "Not connected");
    }

    private void Again()
    {
        Press("music", "Connect");
        Until(() => Rows.Any(row => row.Contains("Connected") && row.Contains("/music")), "It does not connect again", 90);
        Same("hello", Sh("cat /music/hello.txt"), "The file is gone");
    }

    private void ToNew()
    {
        Same("300", Sh("mkdir -p /music/a/b; for i in $(seq 299); do head -c $((i*997)) /dev/urandom > /music/a/b/f$i; done; chown 1000:1000 /music/a/b/f7; chmod 600 /music/a/b/f7; ln -s f7 /music/a/b/link; sync; find /music -type f | wc -l"), "The files were not made");
        string sum = Sum("/music");
        Move("A new disk");
        Type("Name", "store");
        Picture("where to");
        Press("Move everything");
        Until(() => Has("The new music is ready"), "The copy did not end", 240);
        // Until the person switches, the old disk works as always. What is written meanwhile comes along.
        Row("music", "The copy is ready", "/music");
        Sh("sleep 1; echo late > /music/late.txt; sync");
        Press("Look inside the new disk…");
        Until(() => Rows.Any(row => row.Contains("hello.txt")), "The new disk cannot be looked into", 30);
        Picture("inside the new disk");
        Press("Back");
        Until(() => Has("The new music is ready"), "It does not come back to the copy", 20);
        sum = Sum("/music");
        Picture("ready to switch");
        Press("Switch to it");
        Until(() => Has("The new music is in use"), "The switch did not end", 240);
        Same("late", Sh("cat /music/late.txt"), "What was written during the move did not come along");
        Picture("moved");
        Row("music", "Connected", "/music");
        Same(sum, Sum("/music"), "The files are not the same");
        Check(Sh("findmnt -n -o SOURCE /music").Length > 0, "Nothing is connected there");
        Press("Delete the old disk…");
        Until(() => Has("Delete the old disk?"), "It does not ask", 10);
        Picture("delete the old disk");
        Press("Delete the old disk");
        Until(() => !File.Exists(Path.Combine(Disks, "music.vhdx")), "The old file is still there", 60);
        Until(() => !Rows.Any(row => row.Contains("music.vhdx") || row.Contains("music, old")), "The old disk still has a row", 20);
        Same(sum, Sum("/music"), "The files are not the same after the old disk went");
    }

    private void ToDrive()
    {
        string sum = Sum("/music");
        Move(drive);
        Press("Move everything");
        Until(() => Has("Everything arrived"), "The move did not end", 240);
        Row("music", "Connected", drive);
        Same(sum, Sum("/music"), "The files are not the same");
        Press("Keep the old disk");
        Until(() => Rows.Any(row => row.Contains(drive)), "The row does not know the new place", 20);
        Check(File.Exists(Path.Combine(Disks, "store.vhdx")), "The file that was to stay is gone");
        File.Delete(Path.Combine(Disks, "store.vhdx"));
    }

    private void Names()
    {
        Sh("mkdir -p /data2 /data3 /backup_old; echo x > /backup_old/notes.txt");
        Press("Settings");
        Press("Show the names");
        Until(() => Has("/data2") && Has("/data3"), "The names did not come", 60);
        Picture("names");
        Check(!Has("/music in"), "The folder of a connected disk is offered");
        Check(!Has("/backup_old"), "A folder with files is offered");
        Check(!Regex.IsMatch(string.Join('\n', test.Steps.All<CheckBox>().Select(Words)), "/wsl[A-Pa-p]{6}"), "A folder of WSL itself is offered");
        var tick = test.Steps.All<CheckBox>().First(box => Words(box).Contains("/data2"));
        Check(test.Steps.All<CheckBox>().All(box => box.IsChecked != true || !Words(box).Contains("/data")), "Something was ticked beforehand");
        tick.IsChecked = true;
        Press("Remove /data2");
        Until(() => Has("Gone. The name can be used again"), "It did not go", 60);
        Same("gone there there", Sh("for d in /data2 /data3 /backup_old/notes.txt; do [ -e $d ] && printf 'there ' || printf 'gone '; done | sed 's/ $//'"), "Something else went, or nothing");
        Sh("rmdir /data3; rm -r /backup_old");
    }

    private void BackUp()
    {
        string sum = Sum("/music");
        Menu("music", "Backups…");
        Until(() => Has("Back up now"), "The backups did not come", 30);
        Press("Back up now");
        Until(() => Has("is complete, no difference"), "The backup did not end", 240);
        Picture("backed up");
        Same(sum, Sum("/music"), "The disk is not connected again as before");
        Sh("rm -r /music/a; echo later > /music/later.txt; sync");
        OpenBackup("music");
        Press("Compare it with music…");
        Press("Compare");
        Until(() => Has("music is different from this backup"), "The comparison did not end", 240);
        Check(Has("later.txt"), "The comparison does not name the new file");
        Picture("compared");
        OpenBackup("music");
        Press("Put it back over music…");
        Until(() => Buttons().Any(button => IsCalled(button, "Put it back")), "The question did not come", 20);
        Press("Put it back");
        Until(() => Has("is back, with its files"), "It did not come back", 240);
        Picture("put back");
        Same(sum, Sum("/music"), "The files are not those of the backup");
        Press("Delete it…");
        Until(() => Has("Delete the old file?"), "It does not ask", 10);
        Press("Delete it");
        Until(() => Rows.Any(row => row.Contains("Connected")) && !Has("is still there"), "The question stays", 60);
    }

    /// <summary>The newest backup of a disk, in its own panel.</summary>
    private void OpenBackup(string name)
    {
        bool IsBackup(LineButton line) => line.IsVisible && line.IsEnabled && (Words(line).Contains(".vhdx") || Words(line).Contains(".zip"));
        Menu(name, "Backups…");
        Until(() => Parts<LineButton>(test.Window).Any(IsBackup), "The backups did not come", 30);
        Press(Parts<LineButton>(test.Window).First(IsBackup));
    }

    private void Damaged()
    {
        // The same damage as in the cases of the engine: numbers in the filesystem that Linux notices when it uses them.
        string device = Sh("findmnt -n -o SOURCE /music");
        Sh($"sync; echo 1 > /sys/fs/ext4/{Path.GetFileName(device)}/trigger_fs_error");
        Key(System.Windows.Input.Key.F5);
        Until(() => Rows.Any(row => row.Contains("Linux found errors") || row.Contains("Has errors")), "The window does not see the errors", 30);
        Picture("errors");
        Check(Has("takes no more changes"), "The line above the list does not say it");
        // A check only reads. It says the same as Linux, and the disk stays out of Linux because it has errors.
        Menu("music", "Check…");
        Press("Check it");
        Until(() => Has("Nothing was changed"), "The check did not end", 240);
        Picture("a check that found errors");
        Press("Repair…");
        Until(() => Buttons().Any(button => IsCalled(button, "Copy, then repair")), "The panel did not come", 20);
        Picture("before the repair");
        Press("Copy, then repair");
        Until(() => Has("has no errors any more"), "The repair did not end", 240);
        Check(Has("The disk as it was before"), "The copy from before is not named");
        Picture("repaired");
        // The repair connects it again. The row says so as soon as the list was read anew.
        Row("music", "Connected", "/music");
        Same("yes", Sh("touch /music/after && rm /music/after && echo yes"), "Linux cannot write after the repair");
    }

    private void Larger()
    {
        string sum = Sum("/music");
        Menu("music", "Change the size…");
        Pick("Make it larger");
        Type("New size, GB", "150");
        Press("Make it larger");
        Until(() => Has("holds up to 150 GB now"), "It did not grow", 240);
        Check(int.Parse(Sh("df -BG --output=size /music | tail -1 | tr -dc 0-9")) > 140, "Linux does not see the new size");
        Same(sum, Sum("/music"), "The files are not the same");
        DeleteOld();
    }

    private void Smaller()
    {
        Sh("head -c 1500000000 /dev/urandom > /music/large; sync; rm /music/large; sync");
        string sum = Sum("/music"), file = Files("*.vhdx").MaxBy(path => new FileInfo(path).LastWriteTime)!;
        long before = new FileInfo(file).Length;
        Menu("music", "Change the size…");
        Pick("Give unused room back");
        var give = Buttons().First(button => button.IsEnabled && Words(button).StartsWith("Give ", StringComparison.Ordinal) && Words(button).EndsWith(" back", StringComparison.Ordinal));
        Press(Words(give));
        Until(() => Has("Before it was"), "It did not become smaller", 240);
        Same(sum, Sum("/music"), "The files are not the same");
        long now = new FileInfo(file).Length;
        Say($"   the file took {before >> 20} MB, now {now >> 20} MB");
        Check(now < before - (1L << 30), "The file did not become smaller");
        DeleteOld();
    }

    /// <summary>Such files in the folder for disks and on the whole second drive, where Windows keeps a folder that nobody may read.</summary>
    private string[] Files(string pattern) => [.. Directory.Exists(Disks) ? Directory.EnumerateFiles(Disks, pattern) : [], .. Directory.EnumerateFiles(drive + "\\", pattern, new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true })];

    private void DeleteOld()
    {
        Press("Delete it…");
        Until(() => Has("Delete the old file?"), "It does not ask", 10);
        Press("Delete it");
        Until(() => !Has("Delete the old file?") && !Has("is still there"), "The question stays", 30);
        Same(0, Files("*.before-*").Length, "The old file is still there");
        Row("music", "Connected", "/music");
    }

    /// <summary>Files that take a while, so there is a middle.</summary>
    private void Fill() => Sh("mkdir -p /music/big; for i in $(seq 12); do [ -e /music/big/$i ] || head -c 250000000 /dev/urandom > /music/big/$i; done; sync");

    private void MoveToNew(string name)
    {
        Fill();
        Move("A new disk");
        Type("Name", name);
        Pick("Switch at once");
        Press("Move everything");
    }

    private void StopMove()
    {
        MoveToNew("later");
        Until(() => Share() > 5, "The move does not begin", 120);
        Picture("moving");
        Press("Stop moving");
        Until(() => Has("You stopped the move"), "It does not stop", 60);
        Picture("stopped");
        string sum = Undo();
        Say("   the files are whole, " + sum);
    }

    private string Undo()
    {
        Check(Has("removes the new disk later with the copied part"), "It does not say that the new disk goes too");
        Press("Undo the move");
        Row("music", "Connected", "/music");
        Same("12", Sh("ls /music/big | wc -l"), "Files are missing");
        // The new disk was made for this move and held nothing else, so it goes with the copied part.
        Until(() => Rows.All(row => !row.Contains("later")), "The new disk is still in the list", 60);
        Same(0, Files("later*").Length, "The file of the new disk is still there");
        return Sum("/music");
    }

    private void UndoMove()
    {
        Say("   the row says: " + Rows.First(row => row.Contains("music")));
        Until(() => Has("stopped"), "Nobody says that the move stopped", 20);
        Press("music", "Go on…");
        Until(() => Has("was turned off while everything moved"), "The panel does not say what happened", 20);
        Picture("after a crash");
        Say("   the files are whole, " + Undo());
    }

    private void StartBackup()
    {
        Fill();
        Menu("music", "Backups…");
        Press("Back up now");
    }

    private void FinishBackup()
    {
        Say("   the row says: " + Rows.First(row => row.Contains("music")));
        int before = Directory.GetFiles(Backups, "*.vhdx").Count(file => !file.Contains('~'));
        Press("music", "Go on…");
        Until(() => Has("The backup of music stopped halfway"), "The panel does not say what happened", 20);
        Picture("a backup after a crash");
        Press("Go on");
        Until(() => Has("music is in order"), "The backup did not end", 240);
        Row("music", "Connected", "/music");
        Same("12", Sh("ls /music/big | wc -l"), "Files are missing");
        Same(before + 1, Directory.GetFiles(Backups, "*.vhdx").Count(file => !file.Contains('~')), "There is no new backup");
        Same(0, Directory.GetFiles(Backups, "~*").Length, "An unfinished file is left");
    }

    /// <summary>Begins work and ends this program at once in the middle of it, without any farewell.</summary>
    private void EndDuring(Action begin, string what)
    {
        begin();
        Until(() => Share() > 5, $"The work \"{what}\" does not begin", 120);
        Say("KILLED");
        Console.Out.Flush();
        Process.GetCurrentProcess().Kill();
    }

    /// <summary>How far the running work is, in percent.</summary>
    private double Share() => Parts<ProgressBar>(test.Window).Where(bar => bar is { IsVisible: true, IsIndeterminate: false }).Select(bar => 100 * (bar.Value - bar.Minimum) / Math.Max(1e-9, bar.Maximum - bar.Minimum)).DefaultIfEmpty(0).Max();

    private void NoRoom()
    {
        string sum = Sum("/music"), full = Path.Combine(drive + "\\", "full.bin");
        int before = Files("*").Count(path => path.Contains("WSL Backups", StringComparison.Ordinal));
        var room = new DriveInfo(drive);
        using (var file = File.Create(full)) file.SetLength(Math.Max(1, room.AvailableFreeSpace - (3L << 30)));
        try
        {
            Menu("music", "Backups…");
            Until(() => Has("Back up now"), "The backups did not come", 30);
            Press("Back up now");
            Until(() => Has("isn't enough room on the drive"), "It does not say that the drive is too full", 120);
            Picture("no room for a backup");
        }
        finally { File.Delete(full); }
        Same(before, Files("*").Count(path => path.Contains("WSL Backups", StringComparison.Ordinal)), "Something is left of the backup");
        Same(sum, Sum("/music"), "The files are not the same");
        Row("music", "Connected", "/music");
    }

    // The lists

    private string Data => Path.Combine(Path.GetDirectoryName(folder)!, "Data");
    private string Backups => Directory.GetDirectories(drive + "\\", "WSL Backups").Concat(Directory.GetDirectories(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "WSL Backups")).First();

    /// <summary>The window is closed and opened again with what the lists hold now.</summary>
    private void Reopen()
    {
        test.Dispose();
        test = Open();
    }

    /// <summary>The whole PC, and the wait until the search has ended by itself.</summary>
    private void Search()
    {
        _ = ((MainWindow)test.Window).Find();
        Pick("On this whole PC");
        Press("Search");
        Until(() => Buttons().Any(button => IsCalled(button, "Look somewhere else…")) && !Has("Stop searching"), "The search did not end", 300);
    }

    /// <summary>What was found comes with its ticks, so one button takes it into the list.</summary>
    private void AddFound()
    {
        static bool Adds(Button button) => Words(button) is "Add" || Words(button).StartsWith("Add ", StringComparison.Ordinal);
        Until(() => Buttons().Any(Adds), "Nothing was found that can be added", 20);
        Press(Buttons().First(Adds));
    }

    private void DamagedList()
    {
        Same("there", Sh("[ -d /music/big ] && echo there"), "The disk is not there");  // This also starts Linux.
        Key(System.Windows.Input.Key.F5);
        Row("music", "Connected", "/music");
        File.WriteAllText(Path.Combine(Data, "disks.json"), "[{ half");
        Reopen();
        Until(() => Has("couldn't read one of its lists"), "Nobody says that the list is damaged", 60);
        Picture("a damaged list");
        Search();
        AddFound();
        Until(() => Rows.Any(row => row.Contains("Connected") && row.Contains("/music")), "The disk is not back in the list", 30);
        Same("12", Sh("ls /music/big | wc -l"), "Files are missing");
    }

    private void OnlyBackup()
    {
        string sum = Sum("/music"), name = Rows.Single().Contains("store") ? "store" : "music";
        Menu(name, "Backups…");
        Press("Back up now");
        Until(() => Has("is complete, no difference"), "The backup did not end", 240);
        Press(name, "Disconnect");
        Until(() => Has("Free since"), "The disk is not free", 60);
        // Windows is installed anew: no lists, no disk file, only the drive with the backups.
        foreach (string list in Directory.GetFiles(Data, "*.json")) File.Delete(list);
        foreach (string disk in Files("*.vhdx").Where(file => file.StartsWith(drive, StringComparison.OrdinalIgnoreCase)).Where(file => !file.Contains("Backups"))) File.Delete(disk);
        foreach (string disk in Directory.GetFiles(Disks, "*.vhdx")) File.Delete(disk);
        // The drive is small. The older backups would leave no room for the disk.
        foreach (string older in Files("*.vhdx").Where(file => file.Contains("Backups")).OrderByDescending(File.GetLastWriteTimeUtc).Skip(1)) File.Delete(older);
        Reopen();
        Search();
        Picture("only a backup is left");
        Press("Put back…");
        Press("Put it back");
        Until(() => Has("is back, with its files"), "It was not made again", 240);
        // The backup knows the folder. The Linux is the choice of the person.
        Press("Connect…");
        Press("Save and connect");
        Until(() => Rows.Any(row => row.Contains("Connected") && row.Contains("/music")), "It does not connect", 90);
        Same(sum, Sum("/music"), "The files are not those of the backup");
    }

    // Files, sets and a new WSL

    private void NewDisk(string name)
    {
        Press("New disk");
        Type("Name", name);
        Press("Create and connect");
        Until(() => Rows.Any(row => row.Contains(name) && row.Contains("Connected")), $"{name} was not made", 120);
    }

    private void Two()
    {
        NewDisk("alpha");
        NewDisk("beta");
        Same("ready", Sh("mkdir -p '/alpha/docs/deep' '/alpha/Größe ß' && cd /alpha/docs && echo one > one.txt && echo two > deep/two.txt && ln -s deep/two.txt link && ln one.txt same.txt && chown 1000:1000 one.txt && chmod 640 one.txt && head -c 60000000 /dev/urandom > big.bin && echo ă > '/alpha/Größe ß/ț.txt' && echo mine > /beta/mine && sync && echo ready"), "The files were not made");
    }

    private void CopyFiles()
    {
        string sum = Sum("/alpha");
        Copy("Copy ");
        Until(() => Has("files were copied."), "The copy did not end", 240);
        Picture("files copied");
        Same(sum, Sum("/beta/alpha"), "The copied files are not the same, with owner, rights and links");
        Same(sum, Sum("/alpha"), "The disk that they come from has changed");
        // The same once more: one file is different now, so it is asked about before anything is copied.
        Sh("echo changed > /alpha/docs/deep/two.txt; sync");
        Copy("Copy ", "Skip it when it is the same, otherwise ask");
        Until(() => Has("1 name is already there"), "The name that is taken is not asked about", 120);
        Picture("a name that is taken");
        Same("two", Sh("cat /beta/alpha/docs/deep/two.txt"), "Something was replaced before the answer");
        Press("Copy them");
        Until(() => Has("1 name twice, both kept"), "The copy did not end after the answer", 120);
        Same("two", Sh("cat /beta/alpha/docs/deep/two.txt"), "The old file is not as it was");
        Same("2", Sh("ls /beta/alpha/docs/deep | wc -l"), "The new file does not stand beside it");
        Same("mine", Sh("cat /beta/mine"), "Something else has changed");
    }

    /// <summary>The form for a copy from alpha to beta, filled in.</summary>
    private void Copy(string go, string? names = null)
    {
        // While the work before it still ends, the menu offers nothing that needs the disk.
        Row("alpha", "Connected");
        Row("beta", "Connected");
        Menu("alpha", "Copy files to another disk…");
        Until(() => Parts<Picker<string>>(test.Window).Any(pick => pick.IsVisible), "The form for a copy did not come", 30);
        test.Steps.Take(Parts<Picker<string>>(test.Window).First(pick => pick.IsVisible), "beta");
        if (names is not null) Pick(names);
        Button? Find() => Buttons().LastOrDefault(button => button.IsEnabled && Words(button).StartsWith(go, StringComparison.Ordinal) && Words(button).Contains(" file"));
        Until(() => Find() is not null, "The number of files did not come", 60);
        Picture("what to copy");
        Press(Find()!);
    }

    private void TakeOut()
    {
        string to = Path.Combine(drive + "\\", "Taken out");
        Menu("alpha", "Look inside…");
        Until(() => Rows.Any(row => row.Contains("docs")), "The folders of the disk do not come", 60);
        test.Steps.Tick(Array.FindIndex(Rows, row => row.StartsWith("docs", StringComparison.Ordinal)));
        Picture("inside a disk");
        Press("Take out…");
        Pick("To a folder on Windows");
        Type("Folder on Windows", to);
        Press("Take them out");
        Until(() => Has("files were copied") || Has("files are copied") || Has("is copied"), "The files did not come out", 120);
        Picture("files on Windows");
        Same(Sh("sha256sum /alpha/docs/big.bin | cut -c1-64"), Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(Path.Combine(to, "docs", "big.bin")))), "The file on Windows is not the same");
        Same("one", File.ReadAllText(Path.Combine(to, "docs", "one.txt")).Trim(), "The small file is not the same");
        Directory.Delete(to, true);
        Row("alpha", "Connected");
    }

    private void CheckDisk()
    {
        string sum = Sum("/alpha");
        Menu("alpha", "Check…");
        Press("Check it");
        Until(() => Has("alpha was checked"), "The check did not end", 120);
        Picture("a disk in order");
        Check(Has("In order") && Has("Reading and writing work"), "It does not say that everything works");
        Row("alpha", "Connected");
        Same(sum, Sum("/alpha"), "The check changed something");
    }

    private void BackSet()
    {
        // The parts before left large backups on the small second drive, and this one needs room for a whole set.
        string kept = Path.Combine(drive + "\\", "WSL Backups");
        if (Directory.Exists(kept)) foreach (string old in Directory.GetFiles(kept, "music-*")) File.Delete(old);
        string sum = Sum("/alpha");
        ((MainWindow)test.Window).BackUpSeveral();
        Type("Name of the set", "Before the update");
        Picture("which disks");
        PressFirst("Back up ", " disks");
        Until(() => Has("disks are backed up"), "The set did not end", 280);
        Check(!Has("The set is not complete"), "The set is not complete");
        Row("alpha", "Connected");
        Row("beta", "Connected");
        Same(sum, Sum("/alpha"), "The files are not the same");
        Press("Open the set");
        Until(() => Has("Every disk has its backup"), "The set does not say that it is complete", 30);
        Picture("a set");
        Press("Check the set");
        Until(() => Has("backups are complete"), "The check of the set did not end", 240);
    }

    private void PressFirst(string begins, string ends)
    {
        Button? Find() => Buttons().LastOrDefault(button => button.IsEnabled && Words(button).StartsWith(begins, StringComparison.Ordinal) && Words(button).EndsWith(ends, StringComparison.Ordinal));
        Until(() => Find() is not null, $"There is no button \"{begins}…{ends}\"", 30);
        Press(Find()!);
    }

    private void Second()
    {
        string sum = Sum("/alpha");
        Menu("alpha", "Backups…");
        Press("Another folder…");
        Pick("One portable file");
        Press("Back up now");
        Until(() => Has("is complete, no difference"), "The backup did not end", 240);
        OpenBackup("alpha");
        Until(() => Has("One portable file"), "The newest backup is not the portable one", 20);
        Press("Make a second disk from it…");
        Until(() => Buttons().Any(button => IsCalled(button, "Make the disk")), "The form did not come", 30);
        Type("Name", "gamma");
        Picture("a second disk");
        Press("Make the disk");
        Until(() => Rows.Any(row => row.Contains("gamma")), "The second disk is not in the list", 240);
        // The place of the first one is taken, so the person says where this one goes.
        Until(() => Buttons().Any(button => IsCalled(button, "Save and connect")), "It does not ask where to connect it", 60);
        Type("Folder in Linux", "/gamma");
        Press("Save and connect");
        Row("gamma", "Connected", "/gamma");
        Same(sum, Sum("/gamma"), "The second disk has other files");
        Check(Sh("findmnt -no UUID /alpha") != Sh("findmnt -no UUID /gamma"), "Both disks have the same number");
        Row("alpha", "Connected");
    }

    private void LeaveIt()
    {
        string file = ((MainWindow)test.Window).Disks.First(row => row.Title == "gamma").Path;
        Menu("gamma", "Back up and remove…");
        Press("Back up and remove");
        Until(() => Has("gamma is backed up and out of the list"), "It did not end", 240);
        Picture("backed up and removed");
        Until(() => Rows.All(row => !row.Contains("gamma")), "It is still in the list", 20);  // The list is read anew after the work, and that takes a moment.
        Check(File.Exists(file), "The disk file is gone");
        Same("gone", Sh("[ -e /gamma ] && echo there || echo gone"), "Linux still has its folder");
        Press("Put it back in the list");
        Until(() => Rows.Any(row => row.Contains("gamma")), "It does not come back into the list", 30);
        Menu("gamma", "Remove only from the list…");
        Press("Remove it");
        Until(() => Rows.All(row => !row.Contains("gamma")), "It is still in the list", 20);
        File.Delete(file);
    }

    private void Rebuild()
    {
        string sum = Sum("/alpha"), other = Sum("/beta");
        Parts<MenuButton>(test.Window).First(menu => menu.IsVisible && (AutomationProperties.GetName(menu) == "More" || Equals(menu.Content, "More"))).Open();
        test.Wait(TimeSpan.FromMilliseconds(300));
        test.Steps.Item("Prepare for a new WSL…");
        Until(() => Has("WSL itself is not touched here"), "The panel did not come", 20);
        Picture("before a new WSL");
        PressFirst("Prepare ", " disks");
        Until(() => Has("You can rebuild WSL now"), "The disks did not get ready", 240);
        Picture("ready for a new WSL");
        Same("gone", Sh("[ -e /alpha ] || [ -e /beta ] && echo there || echo gone"), "Linux still has a folder of them");
        foreach (var row in ((MainWindow)test.Window).Disks) using (File.Open(row.Path, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) { }
        // A Linux that is ended and starts again must not bring them back either.
        Ask($"--terminate {linux}");
        Same("gone", Sh("[ -e /alpha ] && echo there || echo gone"), "A new start brought them back");
        Press("Bring them back…");
        Picture("bring them back");
        PressFirst("Connect ", " disks");
        Until(() => Has("disks are connected."), "They did not come back", 240);
        Same(sum, Sum("/alpha"), "The files are not the same");
        Same(other, Sum("/beta"), "The files of the other one are not the same");
    }

    private string Sums => Path.Combine(folder, "sums.txt");

    private void BeforeNewLinux()
    {
        File.WriteAllLines(Sums, [Ask("--list --quiet"), Sum("/alpha"), Sum("/beta")]);
        Parts<MenuButton>(test.Window).First(menu => menu.IsVisible && (AutomationProperties.GetName(menu) == "More" || Equals(menu.Content, "More"))).Open();
        test.Wait(TimeSpan.FromMilliseconds(300));
        test.Steps.Item("Prepare for a new WSL…");
        Until(() => Has("WSL itself is not touched here"), "The panel did not come", 20);
        PressFirst("Prepare ", " disks");
        Until(() => Has("You can rebuild WSL now"), "The disks did not get ready", 240);
    }

    private void ToNewLinux()
    {
        // It has the name of the one before and nothing of what that one knew.
        Same("new", Sh("[ -e /alpha ] || grep -q wsl-disk /etc/fstab || [ -e /etc/wsl-disks.json ] && echo old || echo new"), "This is still the Linux of before");
        string[] sums = File.ReadAllLines(Sums);
        Until(() => Has("Bring them back…"), "Nobody says that the disks wait", 60);
        Picture("disks wait for the new Linux");
        Press("Bring them back…");
        Picture("bring them to the new Linux");
        PressFirst("Connect ", " disks");
        Until(() => Has("disks are connected."), "They did not come back", 240);
        Same(sums[1], Sum("/alpha"), "The files are not the same");
        Same(sums[2], Sum("/beta"), "The files of the other one are not the same");
        Until(() => Rows.All(row => row.Contains("Connected")), "The list does not show them all", 30);
        Ask($"--terminate {linux}");
        Same(sums[1], Sum("/alpha"), "The new Linux forgot the disk after a pause");
    }

    /// <summary>Somebody used only the scripts until now, and works on that disk. The app takes it over, and nobody has to look for its file or say again that it comes back.</summary>
    private void FromScripts()
    {
        string file = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Older disks", "older.vhdx"), sum = Sum("/older");
        global::Tests.PageMenu(test.Steps).Pick("Disks in Linux…");
        Until(() => Has("/older"), "The disk in Linux is not shown", 60);
        Picture("a disk of the scripts in Linux");
        using (var worker = Process.Start(new ProcessStartInfo(Wsl, $"-d {linux} --cd /older --exec /bin/sleep 600") { UseShellExecute = false, CreateNoWindow = true })!)
        {
            test.Wait(TimeSpan.FromSeconds(2));
            Press("Keep…");
            Until(() => Buttons().Any(button => IsCalled(button, "Keep it")), "The panel does not come", 30);
            Check(!Has("The app didn't find its file"), "It asks for a file that Linux knows");
            Check(Parts<CheckBox>(test.Window).Single(box => box.IsVisible && AutomationProperties.GetName(box) == "Connect it again after a restart").IsChecked == true, "Keeping it would end that it comes back");
            Picture("keep a disk of the scripts");
            Press("Keep it");
            Row("older", "Connected", "/older");
            Check(!worker.HasExited, "The program that used the disk was ended");
            Same(sum, Sum("/older"), "The files are not the same");
            Check(File.Exists(file), "The file is not where it was");
            Press("older", "Disconnect");
            Until(() => Has("Ask sleep to end"), "The panel does not name the program", 60);
            Picture("a disk of the scripts in use");
            Same("yes", Sh("mountpoint -q /older && echo yes"), "The disk went away while a program used it");
            ((MainWindow)test.Window).ClosePanel();
            Sh("pkill -x sleep");
            worker.WaitForExit(10_000);
        }
        _ = ((MainWindow)test.Window).RestartWsl();
        Until(() => Has("Restart WSL?"), "It does not ask", 10);
        Press("Restart WSL");
        // The parts before this one can have left disks that come back with it.
        Until(() => Has("WSL runs again.") && Rows.Any(row => row.Contains("older") && row.Contains("Connected")), "The disk did not come back", 180);
        Same(sum, Sum("/older"), "The files are not the same after the restart");
        // Another part may follow, so nothing of this one stays.
        Press("older", "Disconnect");
        Until(() => Has("Free since"), "The disk is not free", 60);
        Menu("older", "Remove only from the list…");
        Until(() => Has("from the list?"), "It does not ask", 10);
        Press("Remove it");
        Until(() => !Rows.Any(row => row.Contains("older")), "It is still in the list", 20);
        File.Delete(file);
    }

    /// <summary>Somebody unplugs a drive because its row says yes. So no row may go on saying it after a terminal has connected the disk.</summary>
    private void Outside()
    {
        const string name = "outside", place = "/outside", taken = "Disconnect first";
        string script = Environment.GetEnvironmentVariable("WSL_DISK_SCRIPT") is { Length: > 0 } path && File.Exists(path) ? path : throw new InvalidOperationException("The scripts of the project wsl are not there.");
        string file = Path.Combine(Disks, name + ".vhdx");
        // A terminal works beside the app, so the window goes on meanwhile.
        void Terminal(params string[] words)
        {
            using var process = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, @"WindowsPowerShell\v1.0\powershell.exe"),
                ["-NoProfile", "-ExecutionPolicy", "Bypass", "-File", script, .. words, "-Distribution", linux]) { UseShellExecute = false, CreateNoWindow = true })!;
            Until(() => process.HasExited, $"The terminal did not end: {words[0]}", 90);
            Same(0, process.ExitCode, $"The terminal could not {words[0]}");
        }
        string Now() => Rows.Single(row => row.Contains(name));
        bool IsYes() => Regex.IsMatch(Now(), @"\byes\b", RegexOptions.IgnoreCase);
        void Changes(Func<bool> met, string what)
        {
            var since = Stopwatch.StartNew();
            Until(met, what, 45);
            Say($"   after {since.Elapsed.TotalSeconds:0.0} s the row says: {Now()}");
        }

        NewDisk(name);
        Press(name, "Disconnect");
        Until(() => Has("Free since"), "The disk is not free", 90);
        // Beside a panel the small window has no room for the column that is read here.
        ((MainWindow)test.Window).ClosePanel();
        Changes(IsYes, "The free disk is not called free");

        // Whoever works in a terminal keeps Linux on. Without this it sleeps before the window looks again, and a sleeping Linux says nothing.
        using var keeper = Process.Start(new ProcessStartInfo("wsl.exe", ["-d", linux, "--exec", "sleep", "900"]) { UseShellExecute = false, CreateNoWindow = true })!;

        // The window only stands there.
        Terminal("connect", file, "-Folder", place);
        Check(Sh($"mountpoint -q {place} && echo yes") == "yes", "The terminal did not connect the disk");
        Changes(() => Now().Contains(taken), "The row does not say what the terminal did");
        Picture("connected by a terminal");
        Terminal("disconnect", file);
        Changes(IsYes, "The row does not say that the disk is free again");

        // The person works in another window, and comes back.
        var other = new Window { Width = 300, Height = 200, ShowActivated = true };
        other.Show();
        Until(() => other.IsActive && !test.Window.IsActive, "The other window is not in front", 10);
        Terminal("connect", file, "-Folder", place);
        Say($"   before the person is back the row says: {Now()}");
        bool saidYes = false;
        other.Close();
        test.Window.Activate();
        var back = Stopwatch.StartNew();
        Until(() => test.Window.IsActive, "The window did not come to the front", 10);
        Say($"   the first words, after {back.ElapsedMilliseconds} ms: {Now()}");
        Until(() => { saidYes |= IsYes(); return Now().Contains(taken); }, "The row does not say what the terminal did", 15);
        Check(!saidYes, "The row called the disk free after the person was back");
        Say($"   after {back.ElapsedMilliseconds} ms the row says: {Now()}");
        Terminal("disconnect", file);
        Changes(IsYes, "The row does not say that the disk is free at the end");
        keeper.Kill(true);
        Sh("pkill -f 'sleep 90[0]'; true");
        Say($"   WSL ended by itself after {Sleep()} s, with the window open");
    }

    private void OfAnother()
    {
        NewDisk("closed");
        ((MainWindow)test.Window).ClosePanel();
        Sh("cd /closed && mkdir -p deep && echo secret > deep/key && echo run > tool && ln -s deep/key link && chmod 600 deep/key && chmod 750 tool && chmod 700 deep . && chown -Rh 0:0 . && sync");
        string Mine(string command) => Sh($"su -s /bin/sh $(getent passwd 1000 | cut -d: -f1) -c '{command}' 2>&1; true");
        string before = Sum("/closed");
        Check(Mine("cat /closed/deep/key").Contains("denied"), "The account can read it already");
        ((MainWindow)test.Window).ShowDisk(((MainWindow)test.Window).Disks.Single(row => row.Title == "closed").Path);
        Until(() => Has("Give access…"), "It does not say why nothing opens", 60);
        Press("Give access…");
        Picture("before the access is given");
        Press("Give access");
        Until(() => Has("can use every file"), "The access did not come", 90);
        Same("secret", Mine("cat /closed/deep/key"), "The account cannot read the file");
        Same("", Mine("echo more >> /closed/tool"), "The account cannot change the file");
        Same("0 0", Sh("stat -c '%u %g' /closed/deep/key"), "The owner changed");
        Sh("printf 'run\\n' > /closed/tool; sync");
        Picture("after the access is given");
        ((MainWindow)test.Window).ShowDisk(((MainWindow)test.Window).Disks.Single(row => row.Title == "closed").Path);
        Press("Take it back…");
        Press("Take it back");
        Until(() => Has("rights it had before"), "The access did not go", 90);
        Same(before, Sum("/closed"), "The files are not as they were");
        Check(Mine("cat /closed/deep/key").Contains("denied"), "The account can still read it");
        ((MainWindow)test.Window).ClosePanel();
        Press("closed", "Disconnect");
        Until(() => Has("Free since"), "The disk is not free", 90);
    }

    private void OnDrive()
    {
        ((MainWindow)test.Window).ClosePanel();
        Press("New disk");
        Type("Name", "lost");
        Type("Folder on Windows for the file", drive + @"\Lost");
        Press("Create and connect");
        Row("lost", "Connected", drive);
        Same("first", Sh("echo first > /lost/word; sync -f /lost; cat /lost/word"), "Linux could not write");
    }

    /// <summary>The step before this one took the drive away while Linux used the disk, and brought it back.</summary>
    private void BackAgain(bool isLast)
    {
        string Keeper() => Sh("pgrep -f 'sleep 333[3]' | paste -sd,");
        string keeper = Keeper(), word = Sh("cat /root/word");
        string file = ((MainWindow)test.Window).Disks.Single(row => row.Title == "lost").Path;
        Check(keeper.Length > 0, "No program keeps Linux on, so this proves nothing");
        void IsFree() { using var open = File.Open(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None); }
        Row("lost", "Its drive was away");
        Picture("its drive was away");
        Press("lost", "Connect");
        Row("lost", "Connected");
        Picture("it is connected again");
        Same(word, Sh("cat /lost/word"), "The file is not the one from before");
        Same(word + "x", Sh($"echo {word}x > /lost/word && sync -f /lost && cat /lost/word | tee /root/word"), "Linux cannot write to it");
        Same(keeper, Keeper(), "The programs in Linux did not go on");
        // The same disk can leave and come back as often as somebody wants.
        for (int round = 0; round < 2; round++)
        {
            Press("lost", "Disconnect");
            Until(() => Has("Free since"), "The disk is not free", 90);
            IsFree();
            ((MainWindow)test.Window).ClosePanel();
            Press("lost", "Connect");
            Row("lost", "Connected");
            Same(word + "x", Sh("cat /lost/word"), "The file is not there any more");
        }
        string links = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WslDataDisks", "ways");
        int Links() => Directory.Exists(links) ? Directory.GetDirectories(links).Length : 0;
        Say($"   {Links()} links to the folder");
        Same(keeper, Keeper(), "The programs in Linux did not go on");
        if (!isLast) return;
        _ = ((MainWindow)test.Window).RestartWsl();
        Press("Restart WSL");
        Until(() => Has("WSL runs again."), "WSL did not come back", 120);
        ((MainWindow)test.Window).ClosePanel();
        Row("lost", "Connected");
        Same(word + "x", Sh("cat /lost/word"), "The file is not there after the restart");
        Same(0, Links(), "A link stayed behind");
        Press("lost", "Disconnect");
        Until(() => Has("Free since"), "The disk is not free", 90);
        IsFree();
    }

    private void WithoutPython()
    {
        int before = Rows.Length;
        Same("", Sh("command -v python3"), "Python is still there");
        Press("New disk");
        Type("Name", "plain");
        Press("Create and connect");
        Until(() => Has("Install Python 3"), "It does not offer what is missing", 120);
        Picture("a Linux without Python");
        Press("Not now");
        // A Linux that sleeps was not asked while the form was filled in, so the whole reason stands at its end. Otherwise it stands above, and the end only points there.
        Until(() => !Has("Not now") && Has("has no Python 3"), "It does not say why nothing was made", 20);
        Same("", Sh("command -v python3"), "It was installed without a yes");
        Same(before, Rows.Length, "A disk that was not made is in the list");
        Same(0, Files("*plain*").Length, "Something is left of the disk that was not made");
        // Where the package manager itself needs Python, the step in Windows only moved it. There it comes back by hand, and the same press works.
        bool isMoved = Sh("test ! -e /usr/bin/python3.away || echo yes") == "yes";
        if (isMoved) Sh("mv /usr/bin/python3.away /usr/bin/python3");
        Press("Create and connect");
        if (!isMoved)
        {
            Until(() => Has("Install Python 3"), "It does not ask again", 120);
            Press("Install Python 3");
            Until(() => Rows.Any(row => row.Contains("plain") && row.Contains("Connected")), "It does not go on after the installation", 240);
        }
        Row("plain", "Connected", "/plain");
        Same("ready", Sh("echo text > /plain/file && sync && echo ready"), "Nobody can write to the disk");
        Picture("with Python it goes on");
        // Another part may follow, so nothing of this one stays.
        Press("plain", "Disconnect");
        Until(() => Has("Free since"), "The disk is not free", 60);
        Menu("plain", "Remove only from the list…");
        Until(() => Has("from the list?"), "It does not ask", 10);
        Press("Remove it");
        Until(() => !Rows.Any(row => row.Contains("plain")), "It is still in the list", 20);
        foreach (string file in Files("*plain*")) File.Delete(file);
    }

    private void MovedByHand()
    {
        string sum = Sum("/music"), file = Directory.GetFiles(Disks, "*.vhdx").Single(), elsewhere = Path.Combine(drive + "\\", "By hand");
        Press(Path.GetFileNameWithoutExtension(file), "Disconnect");
        Until(() => Has("Free since"), "The disk is not free", 60);
        Directory.CreateDirectory(elsewhere);
        string now = Path.Combine(elsewhere, Path.GetFileName(file));
        File.Move(file, now);
        Key(System.Windows.Input.Key.F5);
        Until(() => Rows.Any(row => row.Contains("Its file is gone")), "The row does not say that the file is gone", 20);
        Search();
        Until(() => Has("In your list it is still at"), "The search does not find the file", 20);
        Picture("a file moved by hand");
        AddFound();
        Until(() => Rows is [var only] && only.Contains(drive), "The row does not follow the file", 30);
        Press(Path.GetFileNameWithoutExtension(file), "Connect");
        Until(() => Rows.Any(row => row.Contains("Connected") && row.Contains("/music")), "It does not connect", 90);
        Same(sum, Sum("/music"), "The files are not the same");
    }

    private void Forget()
    {
        string name = Rows.Single().Contains("store") ? "store" : "music";
        Press(name, "Disconnect");
        Until(() => Has("Free since"), "The disk is not free", 60);
        Menu(name, "Remove only from the list…");
        Until(() => Has("from the list?"), "It does not ask", 10);
        Press("Remove it");
        Until(() => Rows.Length == 0, "It is still in the list", 20);
        Search();
        AddFound();
        Until(() => Rows.Length == 1, "It is not in the list again", 20);
    }

    private void RestartWsl()
    {
        string sum = Sum("/music");
        string before = Sh("cat /proc/sys/kernel/random/boot_id");
        _ = ((MainWindow)test.Window).RestartWsl();
        Until(() => Has("Restart WSL?"), "It does not ask", 10);
        Picture("restart WSL");
        Press("Restart WSL");
        Until(() => Has("WSL runs again. music is back."), "The disk did not come back", 180);
        Check(before != Sh("cat /proc/sys/kernel/random/boot_id"), "WSL did not restart");
        Same(sum, Sum("/music"), "The files are not the same");
    }

    // The window

    private string Disks => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "WSL Disks");
    private void Say(string text) => Console.WriteLine($"{clock.Elapsed.TotalSeconds,6:0.0}  {text}");
    private static string Words(DependencyObject part) => string.Join(" ", Parts<TextBlock>(part).Where(text => text.IsVisible && text.Text.Length > 0).Select(text => text.Text)).Replace('\u00a0', ' ');
    private bool Has(string words) => Words(test.Window).Contains(words);
    private ListBoxItem[] Items => [.. Parts<ListBoxItem>(test.Window).Where(row => row.Focusable && row.IsVisible)];
    private string[] Rows => [.. Items.Select(Words)];

    private void Row(string name, params string[] words)
    {
        Until(() => Rows.Any(row => row.Contains(name) && words.All(row.Contains)), $"The row of {name} does not say {string.Join(" and ", words)}", 40);
        Say("   the row says: " + Rows.First(row => row.Contains(name)));
    }

    private IEnumerable<Button> Buttons() => Parts<Button>(test.Window).Where(button => button.IsVisible);

    /// <summary>The same way as a screen reader presses it, with everything that a click does.</summary>
    private void Press(string words)
    {
        Button? Find() => Buttons().LastOrDefault(button => button.IsEnabled && IsCalled(button, words));
        Until(() => Find() is not null, $"There is no button \"{words}\" that can be pressed", 20);
        Press(Find()!);
    }

    private void Press(Button button)
    {
        ((IInvokeProvider)new ButtonAutomationPeer(button).GetPattern(PatternInterface.Invoke)!).Invoke();
        test.Wait(TimeSpan.FromMilliseconds(300));
    }

    private static bool IsCalled(Button button, string words) => Words(button) == words || AutomationProperties.GetName(button) == words || Equals(button.Content, words)
        || button is LineButton && Parts<TextBlock>(button).Any(text => text.IsVisible && text.Text == words);

    /// <summary>The button in the row of this disk.</summary>
    private void Press(string row, string words)
    {
        Button? Find() => Items.Where(item => Words(item).Contains(row)).SelectMany(Parts<Button>).FirstOrDefault(button => button is { IsVisible: true, IsEnabled: true } && Equals(button.Content, words));
        Until(() => Find() is not null, $"The row of {row} has no button \"{words}\"", 20);
        Press(Find()!);
    }

    private void Menu(string row, string item)
    {
        // Right after a job the row says what is true, but the menu offers nothing that needs the disk until the look at all disks has ended.
        Until(() =>
        {
            test.Steps.Menu(Array.FindIndex(Rows, words => words.Contains(row)));
            if (Speech.WhyOff(item) is null) return true;
            foreach (var menu in Parts<MenuButton>(test.Window)) menu.Close();
            return false;
        }, $"The menu of {row} does not offer \"{item}\"", 40);
        test.Steps.Item(item);
        test.Wait(TimeSpan.FromMilliseconds(300));
    }

    private void Move(string to)
    {
        Menu("music", "Move everything…");
        Pick(to);
    }

    private void Pick(string what)
    {
        RadioButton? Find() => Parts<RadioButton>(test.Window).FirstOrDefault(pick => pick is { IsVisible: true, IsEnabled: true } && Words(pick).Contains(what));
        Until(() => Find() is not null, $"\"{what}\" is not offered", 60);
        Find()!.IsChecked = true;
        test.Wait(TimeSpan.FromMilliseconds(300));
    }

    private void Type(string field, string text)
    {
        test.Steps.Type(field, text);
        test.Wait(TimeSpan.FromMilliseconds(400));
    }

    private void Key(System.Windows.Input.Key key)
    {
        test.Press(key);
        test.Wait(TimeSpan.FromSeconds(3));
    }

    private void Until(Func<bool> met, string otherwise, int seconds)
    {
        var limit = Stopwatch.StartNew();
        bool isSeen = false;
        while (!met())
        {
            // The VM ends a long part from outside. Then only this picture tells what it was waiting for.
            if (limit.Elapsed.TotalSeconds > 45 && !isSeen) { isSeen = true; Picture("waits long"); Say($"         waits for 45 s now. The window says: {Words(test.Window)}"); }
            NoFault();
            if (limit.Elapsed.TotalSeconds > seconds) throw new InvalidOperationException($"{otherwise} after {seconds} s. The window says: {Words(test.Window)}");
            test.Wait(TimeSpan.FromMilliseconds(250));
        }
    }

    /// <summary>A mistake of the app itself ends the wait at once, with its place in the program.</summary>
    private void NoFault()
    {
        if (((MainWindow)test.Window).Jobs.All.FirstOrDefault(job => job.Error is { } error && MainWindow.IsFault(error)) is { } job) throw new InvalidOperationException($"\"{job.Title}\" ended with a mistake of the app: {job.Error}");
    }

    private void Same<T>(T expected, T actual, string otherwise) => Check(Equals(expected, actual), $"{otherwise}. Expected \"{expected}\", but it is \"{actual}\".");

    private void Picture(string name)
    {
        test.Render();
        var content = (FrameworkElement)test.Window.Content;
        var picture = new RenderTargetBitmap((int)content.ActualWidth, (int)content.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        picture.Render(content);
        var file = new PngBitmapEncoder { Frames = { BitmapFrame.Create(picture) } };
        using var stream = File.Create(Path.Combine(folder, $"{clock.Elapsed.TotalSeconds:000}-{++pictures:00}-{name.Replace(' ', '-').Replace(',', ' ')}.png"));
        file.Save(stream);
    }

    // Linux and Windows, asked without the app

    private static string Wsl => Path.Combine(Environment.SystemDirectory, "wsl.exe");

    private static string Ask(string arguments)
    {
        using var process = Process.Start(new ProcessStartInfo(Wsl, arguments) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardInput = true, StandardOutputEncoding = Encoding.UTF8, Environment = { ["WSL_UTF8"] = "1" } })!;
        process.StandardInput.Close();
        string text = process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        return text.Trim();
    }

    /// <summary>The command travels as base64, so no quotation mark gets lost on the way.</summary>
    private string Sh(string command) => Ask($"-d {linux} -u root --cd / --exec /bin/sh -c \"echo {Convert.ToBase64String(Encoding.UTF8.GetBytes(command))} | base64 -d | sh\"");

    /// <summary>Every file with its content, owner, rights and links in one number.</summary>
    private string Sum(string place) => Sh($"cd {place} && (find . -path ./lost+found -prune -o -printf '%p %y %U %G %m %l\\n' | LC_ALL=C sort; find . -path ./lost+found -prune -o -type f -print0 | LC_ALL=C sort -z | xargs -0 sha256sum) | sha256sum | cut -c1-16");

    /// <summary>Waits until WSL has ended by itself, and says how long that took.</summary>
    private int Sleep()
    {
        var limit = Stopwatch.StartNew();
        while (Process.GetProcessesByName("vmmemWSL").Length > 0)
        {
            Check(limit.Elapsed.TotalSeconds < 200, "WSL does not end by itself while the window is open");
            test.Wait(TimeSpan.FromSeconds(1));
        }
        return (int)limit.Elapsed.TotalSeconds;
    }
}

/// <summary>The real work of the window, only that the first look at the disks waits. Everything else passes through.</summary>
public class LateWork : DispatchProxy
{
    private IDiskWork real = null!;
    private Task ready = Task.CompletedTask;
    private int looks;

    public static IDiskWork After(Task ready, IDiskWork real)
    {
        var late = Create<IDiskWork, LateWork>();
        ((LateWork)(object)late).real = real;
        ((LateWork)(object)late).ready = ready;
        return late;
    }

    protected override object? Invoke(MethodInfo? method, object?[]? values) =>
        method!.Name == nameof(IDiskWork.Look) ? Look() : method.Invoke(real, BindingFlags.DoNotWrapExceptions, null, values, null);

    private async Task<Seen> Look()
    {
        await ready;
        // When the list does not follow, this says whether the answer was late, wrong or never came.
        int number = ++looks;
        var clock = Stopwatch.StartNew();
        Console.WriteLine($"         look {number} begins");
        try
        {
            var seen = await real.Look();
            Console.WriteLine($"         look {number} ends after {clock.Elapsed.TotalSeconds:0.0} s with {seen.Overview.Disks.Length} disks and {seen.OldNames} old names");
            return seen;
        }
        catch (Exception error)
        {
            Console.WriteLine($"         look {number} fails after {clock.Elapsed.TotalSeconds:0.0} s: {error.GetType().Name} {error.Message}");
            throw;
        }
    }
}
