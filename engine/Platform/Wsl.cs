using System.ComponentModel;
using System.Diagnostics;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace WslDisks;

/// <summary>WSL through its own program wsl.exe. Only <see cref="Stop"/> ends it, and never one distribution alone.</summary>
public sealed partial class Wsl : IWsl
{
    [GeneratedRegex(@"\A[\p{L}\p{N}_][\p{L}\p{N}_. -]{0,255}\z")] private static partial Regex Plain();

    internal static Distribution[] Registered()
    {
        using var root = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Lxss");
        if (root is null) return [];
        Guid.TryParse(root.GetValue("DefaultDistribution") as string, out var first);
        var all = new List<Distribution>();
        foreach (var key in root.GetSubKeyNames())
        {
            using var item = root.OpenSubKey(key);
            if (!Guid.TryParse(key, out var id) || item?.GetValue("DistributionName") is not string name || string.IsNullOrWhiteSpace(name)) continue;
            string? file = null;
            if (item.GetValue("BasePath") is string folder)
                file = Rules.Join(folder.StartsWith(@"\\?\") ? folder[4..] : folder, item.GetValue("VhdFileName") as string ?? "ext4.vhdx");
            all.Add(new(id, name, item.GetValue("Version") as int? ?? 0, id == first, file, null, unchecked((uint)(item.GetValue("DefaultUid") as int? ?? 0))));
        }
        return [.. all.OrderByDescending(item => item.IsDefault).ThenBy(item => item.Name)];
    }

    /// <summary>WSL as a package of its own writes its version there and reads it there itself. The older one of Windows has none and cannot connect a disk file.</summary>
    public WslState State
    {
        get
        {
            using var root = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
            using var package = root.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Lxss\MSI");
            return StateOf(package?.GetValue("Version") as string, Registered().Length > 0, HasPlatform, isAsked);
        }
    }

    private readonly WslSettings settings = new(WslSettings.Usual);
    public bool? KeepsRunning => settings.KeepsRunning;
    public void SetKeepsRunning(bool on) => settings.KeepRunning(on);
    public Limits? Limits => settings.Limits;
    public string SettingsFile => settings.File;
    public void SetLimits(Limits seen, Limits wanted) => settings.SetLimits(seen, wanted);

    private volatile bool isAsked;

    /// <param name="hasPlatform">Only asked for without a Linux. Where one is, it was there.</param>
    /// <param name="isAsked">WSL said since this program started that it installed itself.</param>
    internal static WslState StateOf(string? version, bool hasLinux, Func<bool> hasPlatform, bool isAsked) => Version.TryParse(version, out _)
        // Without the part of Windows and without an installation from here, a restart alone would never bring it.
        ? hasLinux || hasPlatform() ? WslState.Ready : isAsked ? WslState.NeedsRestart : WslState.Missing
        : hasLinux ? WslState.TooOld : isAsked ? WslState.NeedsRestart : WslState.Missing;

    /// <summary>WSL looks for the same services of Windows. The third one is needed from Windows 11 22H2 on.</summary>
    private static bool HasPlatform() => Native.HasService("vmcompute") && Native.HasService("HNS") && (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22621) || Native.HasService("vfpext"));

    /// <summary>What WSL is asked for. The name of the Linux is the one that WSL itself takes when nobody names one.</summary>
    internal static string[] Wanted(WslState state) => state switch { WslState.Missing or WslState.NeedsRestart => ["--install"], WslState.TooOld => ["--update"], _ => ["--install", "--distribution", "Ubuntu"] };

    public async Task<bool> Get()
    {
        var before = State;
        // With a window of its own. WSL asks for the right of an administrator, and the new Linux for a name and a password.
        var how = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "wsl.exe"), Wanted(before)) { UseShellExecute = false, WorkingDirectory = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) };
        Process window;
        try { window = Process.Start(how)!; }
        catch (Win32Exception error) { throw new Refusal(Codes.NoWslCame, error.Message); }
        using (window)
        {
            await window.WaitForExitAsync(CancellationToken.None);
            bool isDone = window.ExitCode is 0 or 1641 or 3010;  // The last two: it worked, and Windows has to restart.
            isAsked |= isDone && before == WslState.Missing;
            // The first Linux opens in that window, and whoever closes it leaves with another number. So what is there counts.
            return isDone || Registered().Length > 0 && before != WslState.TooOld;
        }
    }

    /// <param name="program">Only a test names another program than wsl.exe.</param>
    internal static Process Start(IEnumerable<string> arguments, bool utf8 = true, string? program = null)
    {
        // Without a mark at the beginning of the input. wsl.exe fails when the program in Linux ends and has not read everything.
        Encoding text = utf8 ? new UTF8Encoding(false) : Encoding.Unicode;
        var process = new Process
        {
            StartInfo = new(program ?? Path.Combine(Environment.SystemDirectory, "wsl.exe"), arguments)
            {
                UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Environment.SystemDirectory,
                RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
                StandardInputEncoding = new UTF8Encoding(false), StandardOutputEncoding = text, StandardErrorEncoding = text
            }
        };
        process.StartInfo.Environment.Remove("WSL_UTF8");
        if (utf8) process.StartInfo.Environment["WSL_UTF8"] = "1";
        try { process.Start(); }
        catch (Win32Exception error) { throw new Refusal(Codes.NoLinux, error.Message); }
        return process;
    }

    /// <summary>Runs wsl.exe to its end, with an empty and closed input. A program that it left running can keep the output open, so that is not waited for.</summary>
    internal static async Task<(int Code, string Text)> Finish(string[] arguments, int seconds, bool utf8, CancellationToken cancel = default, string? program = null)
    {
        using var process = Start(arguments, utf8, program);
        process.StandardInput.Close();
        Task<string> output = process.StandardOutput.ReadToEndAsync(CancellationToken.None), errors = process.StandardError.ReadToEndAsync(CancellationToken.None);
        try { await process.WaitForExitAsync(cancel).WaitAsync(TimeSpan.FromSeconds(seconds), cancel); }
        catch (Exception error) when (error is TimeoutException or OperationCanceledException)
        {
            try { process.Kill(); } catch (InvalidOperationException) { }
            cancel.ThrowIfCancellationRequested();
            throw new Refusal(Codes.Timeout, $"wsl.exe took more than {seconds} seconds.") { IsUncertain = true };
        }
        try { await Task.WhenAll(output, errors).WaitAsync(TimeSpan.FromSeconds(5), CancellationToken.None); }
        catch (TimeoutException) { }
        return (process.ExitCode, (output.IsCompletedSuccessfully ? output.Result : "") + "\n" + (errors.IsCompletedSuccessfully ? errors.Result : ""));
    }

    /// <summary>Asks Windows only. It neither starts a distribution nor keeps one awake.</summary>
    public async Task<Distribution[]> Distributions(CancellationToken cancel)
    {
        var all = Registered();
        if (all.Length == 0) return all;
        try
        {
            var (code, text) = await Finish(["--list", "--running", "--quiet"], 30, true, cancel);
            // It ends with an error when nothing runs, and then says so in words in place of names.
            var names = code == 0 ? text.Split(['\r', '\n', '\0'], StringSplitOptions.RemoveEmptyEntries) : [];
            return names.All(name => all.Any(item => item.Name == name)) ? [.. all.Select(item => item with { Running = names.Contains(item.Name) })] : all;
        }
        catch (Refusal) { return all; }  // Then nobody knows which ones run.
    }

    private static void Guard(Distribution target)
    {
        var all = Registered();
        Refusal.Unless(target.Version == 2 && Plain().IsMatch(target.Name) && all.Any(item => item.Id == target.Id && item.Name == target.Name)
            && all.Count(item => item.Name.Equals(target.Name, StringComparison.OrdinalIgnoreCase)) == 1, Codes.NoLinux, facts: ("name", target.Name));
    }

    public async Task<ILinux> Open(Distribution target, Action<Progress> progress, CancellationToken cancel)
    {
        Guard(target);
        // Its own mount view is the one of the whole distribution, and nothing of the person's settings comes along.
        return await LinuxHelper.Greet(target, Start(["--distribution", target.Name, "--user", "root", "--cd", "/", "--exec", "/usr/bin/nsenter", "-t", "1", "-m", "--",
            "/usr/bin/env", "-i", "PATH=/usr/sbin:/usr/bin:/sbin:/bin", "LC_ALL=C", .. LinuxHelper.Command(target.User)]),
            () => Manager(target, cancel), progress, cancel);
    }

    // What the app lacks in a Linux

    private readonly System.Collections.Concurrent.ConcurrentDictionary<Guid, string> managers = new();

    public async Task<string> Manager(Distribution target, CancellationToken cancel)
    {
        if (managers.TryGetValue(target.Id, out var known)) return known;
        try
        {
            Guard(target);
            var (said, _) = await Installer.Run(target, ["which"], 60, cancel);
            return managers[target.Id] = said is "apt" or "dnf" ? said : "";
        }
        catch (Refusal) { return ""; }  // The person still gets the first refusal, which matters more, and does it in a terminal.
    }

    public async Task Fetch(Distribution target, Kit kit, CancellationToken cancel)
    {
        Guard(target);
        // A slow line needs its time, and the person can stop it at any moment.
        Installer.Check(target, await Installer.Run(target, ["fetch", Installer.Name(kit)], 3600, cancel));
    }

    public async Task Install(Distribution target, Kit kit)
    {
        Guard(target);
        Installer.Check(target, await Installer.Run(target, ["install", Installer.Name(kit)], 1800, default));
    }

    private static readonly Ways ways = Ways.Usual;

    public async Task Attach(string path)
    {
        ways.Forget(path);  // Of a time that ended with the PC or with WSL. They can go only while the disk is free.
        try { await Hand(path, ["--mount", path, "--vhd", "--bare"], Codes.Attach); }
        // Whoever asks has seen that nobody uses the file. So WSL only remembers its path from before its drive went away.
        catch (Refusal refusal) when (refusal.Code == Codes.Held)
        {
            try { await Hand(path, ["--mount", ways.Next(path), "--vhd", "--bare"], Codes.Attach); }
            catch (Exception error) when (error is Refusal or IOException or UnauthorizedAccessException or Win32Exception)
            {
                ways.Forget(path);
                throw new Refusal(refusal.Code, $"{refusal.Detail} By a second name: {(error as Refusal)?.Detail ?? error.Message}", [.. refusal.Facts.Select(fact => (fact.Key, (object?)fact.Value))]);
            }
        }
    }

    public async Task Detach(string path)
    {
        try
        {
            foreach (string name in ways.Of(path))
                try { await Hand(path, ["--unmount", name], Codes.Detach); return; }
                catch (Refusal) { }  // It can be one from before. The path itself decides then.
            await Hand(path, ["--unmount", path], Codes.Detach);
        }
        finally { ways.Forget(path); }
    }

    public async Task Stop()
    {
        var (code, text) = await Finish(["--shutdown"], 120, false);
        Refusal.Unless(code == 0, Codes.NotStopped, Reason(text));
    }

    private static async Task Hand(string path, string[] arguments, string failed)
    {
        Refusal.Unless(Rules.IsLocal(path) && Rules.IsImage(path), Codes.NotLocal, facts: ("path", path));
        Refusal.Unless(!Registered().Any(item => Rules.Paths.Equals(item.File, path)), Codes.SystemDisk, facts: ("path", path));
        var (code, text) = await Finish(arguments, 120, false);
        if (code == 0) return;
        var error = WslError.Read(code, text);
        throw new Refusal(error.IsDenied ? failed == Codes.Detach ? Codes.Held : Codes.Access : error.Code switch
        {
            "ERROR_SHARING_VIOLATION" or "ERROR_LOCK_VIOLATION" => Codes.OpenInWindows, "ERROR_FILE_NOT_FOUND" or "ERROR_PATH_NOT_FOUND" => Codes.FileMissing, "LINUX_16" => Codes.Busy,
            "WSL_E_USER_VHD_ALREADY_ATTACHED" or "WSL_E_DISK_ALREADY_ATTACHED" or "WSL_E_DISK_ALREADY_MOUNTED" => Codes.Held, _ => failed
        }, Reason(text), ("path", path), ("wsl", error.Code), ("exit", $"0x{code:X8}"));
    }

    /// <summary>The words of a program that failed, in one line. WSL mixes in lines of its own log, such as "&lt;3&gt;WSL (212 - Relay) ERROR: …".
    /// They are left out beside other words. Without other words they are the only place with the reason, for example when WSL could not even begin the program.</summary>
    internal static string Reason(string text)
    {
        text = Regex.Replace(text.Replace("\0", ""), @"If this error was unexpected,[^\r\n]*", "");  // A request to report the error.
        var lines = text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToLookup(line => Regex.IsMatch(line, @"^<\d>WSL \("));
        text = Regex.Replace(string.Join(' ', lines[false].Any() ? lines[false] : lines[true].Select(line => line[3..])), @"\s+", " ");
        return text.Length > 400 ? text[..400] + "…" : text;
    }

    /// <summary>The mutex belongs to a thread, so a thread of its own holds it. The disk scripts use the same name.</summary>
    public async Task<IDisposable> Gate(Action<Progress> progress, CancellationToken cancel)
    {
        var taken = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var hold = new Hold();
        new Thread(() =>
        {
            using var mutex = new Mutex(false, @"Local\WslDiskManager.DiskOperation");
            var clock = Stopwatch.StartNew();
            for (bool own = false; !own;)
            {
                try { own = mutex.WaitOne(250); }
                catch (AbandonedMutexException) { own = true; }
                if (own) break;
                if (cancel.IsCancellationRequested) { taken.SetCanceled(cancel); return; }
                if (clock.Elapsed > TimeSpan.FromMinutes(3)) { taken.SetException(new Refusal(Codes.Locked)); return; }
                progress(new("wait"));
            }
            taken.SetResult();
            hold.Wait();
            mutex.ReleaseMutex();
        }) { IsBackground = true, Name = "Disk gate" }.Start();
        await taken.Task;
        return hold;
    }

    private sealed class Hold : IDisposable
    {
        private readonly ManualResetEventSlim done = new();
        internal void Wait() => done.Wait();
        public void Dispose() => done.Set();
    }
}

/// <summary>The code that WSL prints. Its sentences are translated and can repeat a path, so they prove nothing.</summary>
internal sealed partial record WslError(string Code)
{
    [GeneratedRegex(@"^\s*The disk failed to detach:\s*Linux error (\d{1,4})\.", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)] private static partial Regex FromLinux();
    [GeneratedRegex(@"^\s*(?:[^:\\/]{1,80}:\s*)?Wsl/(?:[A-Za-z0-9_]+/)*([A-Za-z0-9_]{1,96})\s*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)] private static partial Regex FromWsl();
    [GeneratedRegex(@"^\s*(?:[^:\\/]{1,80}:\s*)?(E_ACCESSDENIED|0x80070005|0x800702E4|ERROR_ELEVATION_REQUIRED)\s*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)] private static partial Regex Bare();

    internal bool IsDenied => Code is "E_ACCESSDENIED" or "ERROR_ACCESS_DENIED" or "WSL_E_ELEVATION_NEEDED_TO_MOUNT_DISK" or "ERROR_ELEVATION_REQUIRED" or "0X800702E4";

    internal static WslError Read(int exit, string output)
    {
        string code = "", linux = "";
        foreach (var line in output.Replace("\0", "").Split(['\r', '\n']))
        {
            if (FromLinux().Match(line) is { Success: true } reason) linux = "LINUX_" + reason.Groups[1].Value;
            var match = FromWsl().Match(line);
            if (!match.Success) match = Bare().Match(line);
            if (!match.Success) continue;
            string found = match.Groups[1].Value.ToUpperInvariant();
            if (code != "" && found != code) return new("CONFLICTING_WSL_ERRORS");
            code = found;
        }
        if (code == "") code = linux != "" ? linux : $"0X{exit:X8}";
        return new(code switch
        {
            "0X80040312" => "WSL_E_USER_VHD_ALREADY_ATTACHED", "0X80040315" => "WSL_E_ELEVATION_NEEDED_TO_MOUNT_DISK", "0X80040318" => "WSL_E_DISK_ALREADY_ATTACHED",
            "0X80040319" => "WSL_E_DISK_ALREADY_MOUNTED", "0X80070005" => "E_ACCESSDENIED", "0X80070020" => "ERROR_SHARING_VIOLATION", "0X80070002" => "ERROR_FILE_NOT_FOUND",
            "0X80070003" => "ERROR_PATH_NOT_FOUND", _ => code
        });
    }
}
