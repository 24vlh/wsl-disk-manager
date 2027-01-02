using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Jsy.Desktop.Testing;
using static Jsy.Desktop.Testing.Checks;

/// <summary>
/// Takes the place of the test window of JSY Desktop in the build for Wine, see <c>work.py window</c>. Wine has no client for UI Automation, and a window with a listener waits for it without an end.
/// So this asks the window itself for what it would tell a screen reader. It proves the flows. What a screen reader really gets and how Windows draws, only Windows can show.
/// </summary>
internal sealed class TestWindow : IDisposable
{
    [DllImport("user32.dll")] private static extern nint GetFocus();
    [DllImport("user32.dll", EntryPoint = "PostMessageW")] private static extern bool PostMessage(nint window, int message, nint key, nint data);

    private readonly HashSet<string> said = [];

    public Window Window { get; }

    public TestWindow(Window window)
    {
        (Window = window).ShowInTaskbar = false;
        Window.Show();
        Window.Activate();
        Render();
    }

    public Screen Steps => (Screen)Activator.CreateInstance(typeof(Screen), BindingFlags.Instance | BindingFlags.NonPublic, null, [Window], null)!;

    /// <summary>Everything that waits is done, and a panel that slides in has arrived. The steps of a screen wait in the same way.</summary>
    public void Render()
    {
        Steps.Wait(0);
        Window.UpdateLayout();
    }

    public void Wait(TimeSpan time) => Steps.Wait((int)time.TotalMilliseconds);

    public void Until(Func<bool> met, string otherwise)
    {
        for (int i = 0; i < 100 && !met(); i++) Wait(TimeSpan.FromMilliseconds(100));
        Check(met(), otherwise);
    }

    public void Invoke(string name)
    {
        Use<IInvokeProvider>(name, PatternInterface.Invoke, "button").Invoke();
        Render();
    }

    public void Toggle(string name)
    {
        Use<IToggleProvider>(name, PatternInterface.Toggle, "switch and no tick box").Toggle();
        Render();
    }

    private static T Use<T>(string name, PatternInterface pattern, string what) where T : class
    {
        // A button in a row also names its line, such as "Open, Projects". The short name counts when nothing has it alone, as in TestWindow.
        var peer = All().FirstOrDefault(peer => peer.GetName() == name && peer.GetPattern(pattern) is T)
            ?? All().FirstOrDefault(peer => peer.GetName().StartsWith(name + ", ", StringComparison.Ordinal) && peer.GetPattern(pattern) is T)
            ?? throw new InvalidOperationException($"There is no {what} \"{name}\". There are: {string.Join(", ", All().Where(peer => peer.GetPattern(pattern) is T).Select(peer => $"\"{peer.GetName()}\""))}.");
        // For a screen reader a button that is off is none.
        if (!peer.IsEnabled()) throw new ElementNotEnabledException($"\"{name}\" is off.");
        return (T)peer.GetPattern(pattern);
    }

    /// <summary>The words that the window would have read aloud and that were not there the last time.</summary>
    public string[] Heard()
    {
        Render();
        return [.. All().Where(peer => peer.GetLiveSetting() != AutomationLiveSetting.Off && !peer.IsOffscreen()).Select(peer => peer.GetName()).Where(words => words.Length > 0 && said.Add(words))];
    }

    public void Press(Key key)
    {
        nint window = GetFocus() is var focus && focus != 0 ? focus : new WindowInteropHelper(Window).Handle;
        int code = KeyInterop.VirtualKeyFromKey(key);
        Check(PostMessage(window, 0x100, code, 1) && PostMessage(window, 0x101, code, unchecked((int)0xc0000001)), $"{key} does not reach the window.");
        Render();
    }

    /// <summary>What the parts of the window and of everything open above it tell a screen reader, a menu is a window of its own. It does not see what is hidden.</summary>
    private static IEnumerable<AutomationPeer> All() => PresentationSource.CurrentSources.Cast<PresentationSource>().Select(source => source.RootVisual).OfType<UIElement>().ToArray()
        .SelectMany(root => Parts<UIElement>(root).Where(part => part.IsVisible)).Select(UIElementAutomationPeer.CreatePeerForElement).OfType<AutomationPeer>();

    public void Dispose() => Window.Close();
}

/// <summary>A photograph of the screen stays black in Wine. So the window, its menus and its hints are drawn once more into a picture, without the screen.</summary>
internal static class Drawn
{
    public static void Save(Window window, string file)
    {
        var origin = window.PointToScreen(default);
        var all = new DrawingVisual();
        using (var paper = all.RenderOpen())
        {
            var roots = PresentationSource.CurrentSources.OfType<HwndSource>().Select(source => source.RootVisual).OfType<FrameworkElement>().Where(root => root.IsVisible && root.ActualWidth > 0 && root.ActualHeight > 0);
            // A menu lies above the window it belongs to.
            foreach (var root in roots.OrderBy(root => root is Window ? 0 : 1))
            {
                var part = new RenderTargetBitmap((int)Math.Ceiling(root.ActualWidth), (int)Math.Ceiling(root.ActualHeight), 96, 96, PixelFormats.Pbgra32);
                part.Render(root);
                paper.DrawImage(part, new Rect((Point)(root.PointToScreen(default) - origin), new Size(part.Width, part.Height)));
            }
        }
        var picture = new RenderTargetBitmap((int)window.ActualWidth, (int)window.ActualHeight, 96, 96, PixelFormats.Pbgra32);
        picture.Render(all);
        var form = new PngBitmapEncoder { Frames = { BitmapFrame.Create(picture) } };
        using var target = File.Create(file);
        form.Save(target);
    }
}
