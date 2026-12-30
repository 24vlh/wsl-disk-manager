using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;

namespace WslDisks.App.Tests;

/// <summary>Writes beside a picture where its buttons are, so that the reviewer can press them. The numbers are percent of the picture.</summary>
internal static class Links
{
    /// <summary>What <see cref="Jsy.Desktop.Testing.Pictures"/> photographs around the window.</summary>
    private const double Rim = 20;

    /// <summary>Shortly before the picture is taken, when nothing moves any more.</summary>
    public static void Later(Window window, string file)
    {
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(380) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            File.WriteAllText(file, JsonSerializer.Serialize(Of(window)));
        };
        timer.Start();
    }

    private static object[] Of(Window window)
    {
        var from = window.PointToScreen(new Point(-Rim, -Rim));
        var to = window.PointToScreen(new Point(window.ActualWidth + Rim, window.ActualHeight + Rim));
        var picture = new Rect(new Point(Math.Max(0, from.X), Math.Max(0, from.Y)), to);
        // An open menu is a window of its own.
        return [.. PresentationSource.CurrentSources.Cast<PresentationSource>().Where(source => source.RootVisual is not null).SelectMany(source => Inside(source.RootVisual))
            .Where(part => part.IsVisible && part.IsEnabled && part.ActualWidth > 0 && part is Button or MenuItem or ToggleButton or ListBoxItem)
            .Select(part => (part, place: Rect.Intersect(new Rect(part.PointToScreen(default), part.PointToScreen(new Point(part.ActualWidth, part.ActualHeight))), picture)))
            .Where(item => !item.place.IsEmpty)
            .Select(item => (item.part, item.place, text: Name(item.part)))
            .Select(item => new
            {
                // The reviewer reads the text. What leads where is written down in English.
                item.text, english = Speech.InEnglish(item.text), kind = item.part.GetType().Name,
                x = Percent(item.place.X - picture.X, picture.Width), y = Percent(item.place.Y - picture.Y, picture.Height),
                w = Percent(item.place.Width, picture.Width), h = Percent(item.place.Height, picture.Height)
            })];
    }

    private static double Percent(double part, double whole) => Math.Round(100 * part / whole, 2);
    private static string Name(FrameworkElement part) => UIElementAutomationPeer.CreatePeerForElement(part)?.GetName() is { Length: > 0 } name ? name : (part as ContentControl)?.Content as string ?? "";

    private static IEnumerable<FrameworkElement> Inside(DependencyObject from)
    {
        if (from is FrameworkElement part) yield return part;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(from); i++)
            foreach (var inner in Inside(VisualTreeHelper.GetChild(from, i))) yield return inner;
    }
}
