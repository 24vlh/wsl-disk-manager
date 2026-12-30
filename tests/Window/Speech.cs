using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using Jsy.Desktop;
using Jsy.Desktop.Testing;

namespace WslDisks.App.Tests;

/// <summary>
/// The tests name a button by its English words. In Romanian the same button says something else, and this finds what, in the words of the app and of the library.
/// "Give 18 GB back" is there as "Give {0} back", so what stands in place of {0} moves to its place in the other language.
/// </summary>
internal static class Speech
{
    private const string English = "en";

    private static readonly Dictionary<string, string[]>[] All = [.. new[] { typeof(MainWindow).Assembly, typeof(Lang).Assembly }.SelectMany(Read), .. Subjects(typeof(MainWindow).Assembly)];

    /// <summary>
    /// Press the button with these English words, in the language of the window. A panel comes when its answer is there, and on a busy PC that takes longer.
    /// So this waits for the button and not for a time.
    /// </summary>
    public static Screen Push(this Screen screen, string words)
    {
        words = Now(words);
        for (var clock = Stopwatch.StartNew(); ; screen.Wait())
        {
            var option = screen.All<RadioButton>().FirstOrDefault(pick => pick.IsVisible && Checks.Parts<TextBlock>(pick).Any(text => text.Text == words));
            try { screen.Press(words); }
            catch (Exception error) when (error is InvalidOperationException or ElementNotEnabledException && clock.Elapsed < TimeSpan.FromSeconds(10)) { continue; }
            return option is { IsVisible: true } ? screen.Option(option) : screen;
        }
    }

    /// <summary>
    /// Choose this option as a click does, so the keyboard is there too. Without that the frame of the keyboard stays around the option that the panel began with, and the picture shows two that look chosen.
    /// </summary>
    public static Screen Option(this Screen screen, RadioButton option)
    {
        option.IsChecked = true;
        option.Focus();
        return screen.Wait();
    }

    /// <summary>Choose the line with these English words in the open menu. One that is off fails with its reason, because a press on it does nothing and nobody would notice.</summary>
    public static Screen Pick(this Screen screen, string words) => WhyOff(words) is { } reason ? throw new InvalidOperationException($"\"{words}\" cannot be chosen: {reason}") : screen.Item(Now(words));

    /// <summary>Why the line with these English words in the open menu is off. Null when it can be chosen or is not there.</summary>
    public static string? WhyOff(string words) => PresentationSource.CurrentSources.OfType<HwndSource>().Select(source => source.RootVisual).Where(root => root is not null and not Window)
        .SelectMany(Checks.Parts<MenuItem>).FirstOrDefault(item => AutomationProperties.GetName(item) == Now(words)) is { IsEnabled: false } off ? AutomationProperties.GetHelpText(off) : null;

    /// <summary>
    /// Open the list with this choice and take the option with these words, as a person does with the pointer. A choice that the program sets itself tells nobody, so a panel would not follow it.
    /// </summary>
    public static Screen Take(this Screen screen, ContentControl picker, string option)
    {
        ((IExpandCollapseProvider)UIElementAutomationPeer.CreatePeerForElement(picker).GetPattern(PatternInterface.ExpandCollapse)).Expand();
        screen.Wait(250);
        var row = PresentationSource.CurrentSources.OfType<HwndSource>().Select(source => source.RootVisual).Where(root => root is not null and not Window)
            .SelectMany(Checks.Parts<ListBoxItem>).FirstOrDefault(row => AutomationProperties.GetName(row) == option) ?? throw new InvalidOperationException($"The list has no \"{option}\".");
        if (!row.IsEnabled) throw new InvalidOperationException($"\"{option}\" cannot be chosen: {AutomationProperties.GetHelpText(row)}");
        row.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left) { RoutedEvent = UIElement.PreviewMouseUpEvent });
        return screen.Wait(200);
    }

    /// <summary>These English words in the language of the window.</summary>
    public static string Now(string words) => Lang.Current == English ? words
        : Between(words, English, Lang.Current) is [var one, ..] ? one : throw new InvalidOperationException($"The app has no words for \"{words}\" in \"{Lang.Current}\".");

    /// <summary>What these words of the window can be in English. More than one only when the app says the same for two things. None for a name, such as that of a disk.</summary>
    public static string[] InEnglish(string words) => Lang.Current == English ? [words] : Between(words, Lang.Current, English);

    private static string[] Between(string words, string from, string to)
    {
        // The button of a row carries the name of its disk, and a command its keys: "Repair… · projects". No text of the app has this dot itself.
        if (words.Split(" · ", 2) is [var button, var row]) return [.. Between(button, from, to).Select(one => $"{one} · {row}")];
        var found = new List<(int Letters, string Words)>();
        foreach (var (fits, letters, other) in Table(from, to))
            // The space that keeps a number and its unit together has the same length, so what stood in a place is taken as it was.
            if (fits.Match(words.Replace('\u00a0', ' ')) is { Success: true } match)
                found.Add((letters, Regex.Replace(other, Place, place => match.Groups["p" + place.Groups[1].Value] is var part ? Number(words.Substring(part.Index, part.Length), from, to) : "")));
        if (found.Count > 0) return [.. found.Where(one => one.Letters == found.Max(other => other.Letters)).Select(one => one.Words).Distinct()];
        // A button that opens a group is called "Change: The rest is set".
        return words.Split(": ", 2) is [var first, var second] && Between(first, from, to) is [var verb, ..] && Between(second, from, to) is [var what, ..] ? [$"{verb}: {what}"] : [];
    }

    /// <summary>A long number has other marks in another language: 214,806 is 214.806 in Romanian.</summary>
    private static string Number(string words, string from, string to) => long.TryParse(words, NumberStyles.AllowThousands, CultureInfo.GetCultureInfo(from), out long number) && words.Length > 4 ? number.ToString("N0", CultureInfo.GetCultureInfo(to)) : words;

    private const string Place = @"\{(\d)[^}]*\}";
    private static readonly Dictionary<string, (Regex Fits, int Letters, string Other)[]> Tables = [];

    /// <summary>All words of one language and the same in the other. The more letters of the words are fixed, the better they fit. "{0}" alone would fit everything and is left out.</summary>
    private static (Regex Fits, int Letters, string Other)[] Table(string here, string there)
    {
        if (!Tables.TryGetValue(here + there, out var table)) Tables[here + there] = table =
            [.. from entry in All
                from form in Enumerable.Range(0, entry[here].Length)
                let words = entry[here][form].Replace('\u00a0', ' ')
                let letters = Regex.Replace(words, Place, "").Length
                where letters > 0
                // Escape puts a sign before "{", and none before "}".
                select (new Regex("^" + Regex.Replace(Regex.Escape(words), @"\\\{(\d)[^}]*\}", "(?<p$1>.+?)") + "$", RegexOptions.Singleline), letters, entry[there][Math.Min(form, entry[there].Length - 1)])];
        return table;
    }

    /// <summary>The subjects of the help are buttons too. Their titles are in the first line of each text.</summary>
    private static IEnumerable<Dictionary<string, string[]>> Subjects(Assembly assembly) =>
        from name in assembly.GetManifestResourceNames().Select(name => name.Replace('\\', '/'))
        where name.StartsWith("Help/", StringComparison.Ordinal)
        group name by Path.GetFileName(name) into subject
        select subject.ToDictionary(name => name.Split('/')[1], name => new[] { Title(assembly, name) });

    private static string Title(Assembly assembly, string name)
    {
        using var text = new StreamReader(assembly.GetManifestResourceStream(name) ?? assembly.GetManifestResourceStream(name.Replace('/', '\\'))!);
        return text.ReadLine()!.TrimStart('#', ' ');
    }

    /// <summary>The names under which this program keeps its texts.</summary>
    public static string[] Keys(Assembly assembly) => [.. Entries(assembly).Select(entry => entry.Name)];

    private static IEnumerable<Dictionary<string, string[]>> Read(Assembly assembly) => Entries(assembly).Select(entry => entry.Words);

    private static IEnumerable<(string Name, Dictionary<string, string[]> Words)> Entries(Assembly assembly)
    {
        foreach (string name in assembly.GetManifestResourceNames().Where(name => name.Contains("Words", StringComparison.Ordinal) && name.EndsWith(".json", StringComparison.Ordinal)))
        {
            using var stream = assembly.GetManifestResourceStream(name)!;
            using var words = JsonDocument.Parse(stream);
            foreach (var entry in words.RootElement.EnumerateObject())
                yield return (entry.Name, entry.Value.EnumerateObject().ToDictionary(language => language.Name, language => language.Value.ValueKind == JsonValueKind.Array ? [.. language.Value.EnumerateArray().Select(form => form.GetString()!)] : new[] { language.Value.GetString()! }));
        }
    }
}
