namespace WslDisks.App;

/// <summary>The time that the window shows. A picture of a screen has a fixed one, so that it changes only when the screen does.</summary>
internal static class Clock
{
    internal static DateTime? Fixed { get; set; }
    public static DateTime Now => Fixed ?? DateTime.Now;
}
