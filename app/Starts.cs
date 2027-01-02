using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using Jsy.Desktop;

namespace WslDisks.App;

/// <summary>Hands the order of a shortcut to the window, whether that is open already or opens now.</summary>
internal static class OrderFile
{
    private const string Name = "asked.json";
    /// <summary>An older one was left by a start that never got a window. Nobody expects it any more.</summary>
    private static readonly TimeSpan Fresh = TimeSpan.FromMinutes(2);

    public static void Leave(string folder, StartOrder order)
    {
        // Without the folder the app opens, and the person connects the disk there.
        try
        {
            Directory.CreateDirectory(folder);
            string half = Path.Combine(folder, $"{Name}.{Environment.ProcessId}");
            File.WriteAllText(half, JsonSerializer.Serialize(order));
            File.Move(half, Path.Combine(folder, Name), true);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
    }

    public static StartOrder? Take(string folder)
    {
        string file = Path.Combine(folder, Name);
        try
        {
            if (!File.Exists(file)) return null;
            bool isFresh = DateTime.UtcNow - File.GetLastWriteTimeUtc(file) < Fresh;
            string text = File.ReadAllText(file);
            File.Delete(file);
            return isFresh && JsonSerializer.Deserialize<StartOrder>(text) is { Names: not null } order ? order : null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException) { return null; }
    }
}

/// <summary>The start of a script: no window, one line for each disk, and a number that says how it went.</summary>
internal static class Silent
{
    public static int Run(StartOrder order)
    {
        // A program with windows has no console. It takes the one that it was started from, unless its words go into a file or another program.
        if (GetStdHandle(-11) is 0 or -1) AttachConsole(-1);
        AppStart.Speak(Program.Options);
        using var say = new StreamWriter(Console.OpenStandardOutput()) { AutoFlush = true };
        try
        {
            var (unknown, ends) = Task.Run(() => Program.Real(new AppData()).Connect(order)).GetAwaiter().GetResult();
            foreach (string name in unknown) say.WriteLine(Lang.Say("script.unknown", name));
            if (unknown.Length > 0) return StartOrder.NotUnderstood;
            if (ends.Disks.Length == 0) say.WriteLine(Lang.Say("script.none"));
            foreach (var (disk, result) in ends.Disks) say.WriteLine(result.Ok ? Lang.Say("script.good", Rows.Title(disk), result.Folder ?? "") : Lang.Say("script.bad", Rows.Title(disk), new Problem(result).Message));
            return ends.Disks.All(item => item.Result.Ok) ? StartOrder.Good : StartOrder.NotAll;
        }
        catch (Refusal refusal)
        {
            say.WriteLine(new Problem(Result.Of(refusal, false)).Message);
            return StartOrder.NotAll;
        }
    }

    /// <summary>Windows starts this once an hour while there are automatic backups. What went wrong stands beside the disk the next time the app is open.</summary>
    public static int Backups()
    {
        var data = new AppData();
        try
        {
            var work = Program.Real(data);
            work.KeepTask();
            Task.Run(() => work.RunPlans()).GetAwaiter().GetResult();
            return StartOrder.Good;
        }
        catch (Exception error) when (error is Refusal or IOException or UnauthorizedAccessException)
        {
            data.Log("Automatic backups: " + error.Message);
            return StartOrder.NotAll;
        }
    }

    [DllImport("kernel32.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)] private static extern nint GetStdHandle(int which);
    [DllImport("kernel32.dll"), DefaultDllImportSearchPaths(DllImportSearchPath.System32)] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool AttachConsole(int process);
}
