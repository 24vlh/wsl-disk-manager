using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
using Jsy.Desktop;
using Jsy.Desktop.Testing;

namespace WslDisks.App.Tests;

/// <summary>
/// What went wrong after a press has to be in front of the person without scrolling. With a Linux without Python "Create and connect" seemed to do nothing,
/// because the reason stood at the end of the form, below the visible part of a low window. So this measures every refusal at the moment when it comes, in every test and on the way to every screen.
/// </summary>
internal sealed class InView
{
    /// <summary>The window is this high in the tests, a little more than the lowest that a person can make it.</summary>
    public const double Low = 480;

    private static readonly List<InView> All = [];
    private readonly MainWindow window;
    private Dictionary<FrameworkElement, string> there = [];
    private bool waits, pressed, answered;

    /// <summary>
    /// The person read the panel to its end before they press the button below it. Something that comes at the top is then out of sight, as something at the end is before.
    /// The tests press from where a panel begins, and the ways to the screens from its end.
    /// </summary>
    public bool IsFromTheEnd { get; set; }

    // Before the command of the button. What it does moves the panel again, and that is what is measured.
    static InView() => EventManager.RegisterClassHandler(typeof(ButtonBase), ButtonBase.ClickEvent, (RoutedEventHandler)((sender, _) =>
    {
        var button = (ButtonBase)sender;
        if (All.Find(eyes => eyes.IsFromTheEnd && eyes.window == Window.GetWindow(button)) is not { } eyes || eyes.Scrolls(button)) return;
        foreach (var view in Checks.Parts<SidePanel>(eyes.window).Where(panel => panel.IsVisible).SelectMany(Checks.Parts<ScrollViewer>)) view.ScrollToEnd();
        eyes.window.UpdateLayout();
    }));

    private bool Scrolls(DependencyObject button) => Checks.Parts<ScrollViewer>(window).Any(view => view.IsVisible && view.IsAncestorOf(button));

    public InView(MainWindow window)
    {
        this.window = window;
        All.Add(this);
        window.Closed += (_, _) => All.Remove(this);
        window.LayoutUpdated += (_, _) =>
        {
            if (waits) return;
            waits = true;
            // What the app does after the refusal, such as going to the wrong field, belongs to it.
            window.Dispatcher.BeginInvoke(Look, DispatcherPriority.ContextIdle);
        };
        window.AddHandler(ButtonBase.ClickEvent, (RoutedEventHandler)((_, e) =>
        {
            (pressed, answered) = (true, false);
            // The buttons of a panel stand below what scrolls. A field that was wrong before such a press has to come into view by it.
            if (Scrolls((DependencyObject)e.OriginalSource)) return;
            foreach (var line in there.Keys.Where(part => part is not Notice).ToArray()) there.Remove(line);
            window.InvalidateArrange();
        }), true);
        // While a person writes, a field far below can turn wrong by it. Going there would take the line that they write out of sight. The next press goes there.
        window.AddHandler(TextBoxBase.TextChangedEvent, (TextChangedEventHandler)((_, _) => pressed = false));
    }

    /// <summary>The refusals that came while they were out of sight, with the place where they stood.</summary>
    public List<string> Missed { get; } = [];

    private void Look()
    {
        waits = false;
        var now = new Dictionary<FrameworkElement, string>();
        var hidden = new List<(bool IsField, string Words)>();
        foreach (var panel in Checks.Parts<SidePanel>(window).Where(panel => panel.IsVisible))
            foreach (var part in Checks.Parts<FrameworkElement>(panel).Where(part => part.IsVisible && IsRefusal(part)))
            {
                now[part] = string.Join(" ", Checks.Parts<TextBlock>(part).Where(text => text.IsVisible && text.Text.Length > 0).Select(text => text.Text));
                if (there.GetValueOrDefault(part) == now[part]) continue;
                if (Hidden(part) is { } where) hidden.Add((part is not Notice, $"{panel.Title}: \"{now[part]}\" {where}"));
                else answered = true;
            }
        // Of several wrong fields the first one comes into view.
        if (pressed) Missed.AddRange(hidden.Where(one => !one.IsField || !answered).Select(one => one.Words));
        there = now;
    }

    /// <summary>The line below a field or a form with its red sign, and a notice about something that did not go well.</summary>
    private static bool IsRefusal(FrameworkElement part) => part is Notice { Outcome: Outcome.Failure or Outcome.Warning or Outcome.Partial or Outcome.Unknown }
        || part.GetType().Name == "FieldNote" && Checks.Parts<Symbol>(part).Any(sign => sign is { IsVisible: true, Glyph: "error" });

    private static string? Hidden(FrameworkElement part)
    {
        for (DependencyObject? around = VisualTreeHelper.GetParent(part); around is not null; around = VisualTreeHelper.GetParent(around))
            if (around is ScrollContentPresenter seen)
            {
                double top = part.TranslatePoint(default, seen).Y, end = top + part.ActualHeight, room = seen.ActualHeight;
                // One that is higher than the room begins at its top.
                if (top < -1 || end > room + 1 && top > 1 && part.ActualHeight <= room || top > room - 1) return $"stands from {top:0} to {end:0}, and the person sees 0 to {room:0}";
            }
        return null;
    }
}
