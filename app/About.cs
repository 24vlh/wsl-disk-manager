using System.Reflection;
using Jsy.Desktop;

namespace WslDisks.App;

/// <summary>The version and the licences as a subject of the help. Its text stands with the others, and only what is true for this build comes from here.</summary>
internal static class About
{
    public const string Subject = "about";

    /// <summary>The build of JSY Desktop that this program was made with.</summary>
    internal static string Library => typeof(About).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().Single(one => one.Key == "JsyDesktop").Value!;

    public static HelpSubjects Add(HelpSubjects subjects, AppStarted app)
    {
        if (subjects.Text(Subject) is not { } text) return subjects;
        return subjects.Add(Lang.Current, Subject, text.Replace("{version}", app.Options.Version).Replace("{net}", Environment.Version.ToString())
            .Replace("{library}", Library).Replace("{windows}", Environment.OSVersion.Version.ToString()));
    }
}
