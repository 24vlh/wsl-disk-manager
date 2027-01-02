using System.Reflection;
using Jsy.Desktop;

namespace WslDisks.App;

public static class Program
{
    /// <summary>With the word behind the number, so a preview or a candidate never passes for the release.</summary>
    private static string Version => typeof(Program).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion;

    /// <summary>The tests start the application with the same options and another folder.</summary>
    public static AppOptions Options { get; } = new("WSL Disk Manager") { Accent = Accent.Blue, From = typeof(Program).Assembly, Version = Version };

    [STAThread]
    private static int Main(string[] arguments)
    {
        if (arguments.Contains(Hourly.Argument)) return Silent.Backups();
        if (StartOrder.Read(arguments) is { } order)
        {
            if (order.IsSilent) return Silent.Run(order);
            // The window that is open already gets it too, so a shortcut always works in the one that the person sees.
            OrderFile.Leave(new AppData().Folder, order);
        }
        // In another language the window is made again. The disks and what is known about them stay.
        EngineWork? work = null;
        return AppStart.Run(Options, arguments, app =>
        {
            if (work is null)
            {
                work = Real(app.Data);
                // The person can have moved the folder of the program since, and the task of Windows has to find it.
                _ = Task.Run(work.KeepTask);
            }
            return new MainWindow(app, work);
        });
    }

    /// <summary>The disks of this PC, with the lists of the engine in the folder Data beside the program.</summary>
    public static EngineWork Real(AppData data)
    {
        var files = new DiskFiles();
        Preferences Read(Func<Preferences> usual)
        {
            // What the app chose by itself is not written down. So it follows the PC until the person decides.
            string disks = data.Get("disks", ""), backups = data.Get("backups", "");
            return new(disks.Length > 0 ? disks : usual().Disks, backups.Length > 0 ? backups : usual().Backups,
                data.Get("returns", false), data.Get("connects", true), data.Get("compact", false), data.Get("search", false));
        }
        void Keep(Preferences before, Preferences now)
        {
            if (now.Disks != before.Disks) data.Set("disks", now.Disks);
            if (now.Backups != before.Backups) data.Set("backups", now.Backups);
            if (now.Returns != before.Returns) data.Set("returns", now.Returns);
            if (now.Connects != before.Connects) data.Set("connects", now.Connects);
            if (now.IsCompact != before.IsCompact) data.Set("compact", now.IsCompact);
            if (now.HasSearch != before.HasSearch) data.Set("search", now.HasSearch);
        }
        return new(new Engine(files, new WslDisks.Wsl(), data.Folder), files, () => EngineWork.Usual(files, Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)), Read, Keep, data.Log) { Program = Environment.ProcessPath, Hourly = new(new WindowsTasks(data.Folder), data.Folder), Orders = () => OrderFile.Take(data.Folder) };
    }
}
