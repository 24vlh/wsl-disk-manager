using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Xml.Linq;

namespace WslDisks;

/// <summary>The task scheduler of Windows. Tests have one of their own.</summary>
public interface ITasks
{
    bool Has(string name);
    /// <summary>Makes a task, or puts this one in its place.</summary>
    void Write(string name, string xml);
    void Remove(string name);
    /// <summary>The number by which Windows knows the person.</summary>
    string Person { get; }
}

/// <summary>
/// Windows starts this program once an hour, so that automatic backups are made while no window is open. There is one task as long as there is a plan, and none afterwards.
/// It runs only while the person is signed in, with their ordinary rights.
/// </summary>
/// <param name="folder">The folder of the data. The name of the task lies there, so the folder can move, and two copies of this program don't take the task from each other.</param>
public sealed class Hourly(ITasks tasks, string folder)
{
    /// <summary>What stands behind the program in the task.</summary>
    public const string Argument = "--backups";
    private string NameFile => Path.Combine(folder, "task.txt");
    private string Written => Path.Combine(folder, "task.xml");

    /// <summary>Changes something only when the task is not as it should be.</summary>
    /// <param name="program">The program file as it lies now. The person can have moved its folder.</param>
    public void Keep(bool isWanted, string program, DateTime now)
    {
        string? name = File.Exists(NameFile) ? File.ReadAllText(NameFile).Trim() : null;
        if (!isWanted)
        {
            if (name is null) return;
            if (tasks.Has(name)) tasks.Remove(name);
            File.Delete(Written);
            File.Delete(NameFile);
            return;
        }
        if (name is null) File.WriteAllText(NameFile, name = "WSL Disk Manager backups " + RandomNumberGenerator.GetHexString(8, true));
        string xml = Words(tasks.Person, program, now);
        if (File.Exists(Written) && File.ReadAllText(Written) == xml && tasks.Has(name)) return;
        tasks.Write(name, xml);
        File.WriteAllText(Written, xml);
    }

    private static string Words(string person, string program, DateTime now)
    {
        XNamespace of = "http://schemas.microsoft.com/windows/2004/02/mit/task";
        var month = new DateTime(now.Year, now.Month, 1);
        static string Time(DateTime time) => time.ToString("s", CultureInfo.InvariantCulture);
        return new XElement(of + "Task", new XAttribute("version", "1.2"),
            new XElement(of + "RegistrationInfo", new XElement(of + "Description", "WSL Disk Manager makes the automatic backups of your disks. It goes when the last one is turned off in WSL Disk Manager.")),
            // Every month the end moves on. When the person deletes the folder of the program, Windows removes the task by itself after a year.
            new XElement(of + "Triggers", new XElement(of + "TimeTrigger", new XElement(of + "Repetition", new XElement(of + "Interval", "PT1H")),
                new XElement(of + "StartBoundary", Time(month)), new XElement(of + "EndBoundary", Time(month.AddMonths(13))))),
            new XElement(of + "Principals", new XElement(of + "Principal", new XAttribute("id", "Person"),
                new XElement(of + "UserId", person), new XElement(of + "LogonType", "InteractiveToken"), new XElement(of + "RunLevel", "LeastPrivilege"))),
            new XElement(of + "Settings", new XElement(of + "MultipleInstancesPolicy", "IgnoreNew"),
                new XElement(of + "DisallowStartIfOnBatteries", "false"), new XElement(of + "StopIfGoingOnBatteries", "false"), new XElement(of + "StartWhenAvailable", "true"),
                // One that hangs would keep all others away. Ended in the middle, a backup goes on at the next one.
                new XElement(of + "ExecutionTimeLimit", "PT12H"), new XElement(of + "DeleteExpiredTaskAfter", "PT0S")),
            new XElement(of + "Actions", new XAttribute("Context", "Person"), new XElement(of + "Exec",
                new XElement(of + "Command", program), new XElement(of + "Arguments", Argument), new XElement(of + "WorkingDirectory", Path.GetDirectoryName(program))))).ToString();
    }
}

/// <summary>Speaks with the scheduler through the program that Windows has for it. Nobody has to be an administrator for a task of their own.</summary>
public sealed class WindowsTasks(string folder) : ITasks
{
    public string Person => OperatingSystem.IsWindows() ? WindowsIdentity.GetCurrent().User!.Value : "";
    public bool Has(string name) => Ask("/query", "/tn", name).Code == 0;
    public void Write(string name, string xml)
    {
        string file = Path.Combine(folder, "task-new.xml");
        try
        {
            File.WriteAllText(file, "<?xml version=\"1.0\" encoding=\"UTF-16\"?>\r\n" + xml, Encoding.Unicode);
            Do("/create", "/tn", name, "/xml", file, "/f");
        }
        finally { File.Delete(file); }
    }
    public void Remove(string name) => Do("/delete", "/tn", name, "/f");

    private static void Do(params string[] words)
    {
        var (code, said) = Ask(words);
        if (code != 0) throw new Refusal(Codes.NoTask, said.Trim());
    }

    private static (int Code, string Said) Ask(params string[] words)
    {
        using var process = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "schtasks.exe"), words) { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true })!;
        var wrong = process.StandardError.ReadToEndAsync();
        process.StandardOutput.ReadToEnd();
        process.WaitForExit();
        return (process.ExitCode, wrong.GetAwaiter().GetResult());
    }
}

/// <summary>Windows opens this program once at the next sign-in, when something waits for a restart of Windows. Windows takes the entry out before it starts the program.</summary>
public static class NextStart
{
    public static void Open(string program)
    {
        string command = $"\"{program}\"";
        if (command.Length > 260) return;  // Windows leaves out a longer one without a word. Then the person opens it.
        using var key = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\RunOnce");
        key.SetValue("WSL Disk Manager", command);
    }
}
