namespace WslDisks.App;

/// <summary>
/// Goes on until Windows has the file of a disk back. Linux let go of it already, only WSL still holds the file, and often that ends by itself after some seconds.
/// It knows no control.
/// </summary>
/// <param name="first">How the disconnection ended that led here.</param>
/// <param name="wait">How long it waits after so many tries.</param>
public sealed class Release(IDiskWork work, string path, Result first, Func<int, TimeSpan>? wait = null)
{
    private TaskCompletionSource again = new();

    /// <summary>The first try is the one that led here. What it began is still open, so every other one goes on with it.</summary>
    public int Count { get; private set; } = 1;
    public DateTimeOffset Since { get; } = DateTimeOffset.Now;
    /// <summary>What the last try said.</summary>
    public Result Last { get; private set; } = first;
    public bool IsTrying { get; private set; }
    /// <summary>It comes from the thread that called <see cref="Run"/>.</summary>
    public event Action? Changed;

    /// <summary>Whether a disconnection ended like this. Every other reason needs the person, so nothing is tried again by itself.</summary>
    public static bool Is(Result result) => result is { Ok: false, Code: Codes.Held or Codes.Detach };

    /// <summary>Tries until the disk is free, until another reason stands in the way, or until it is cancelled. Then the disk is as the last try left it.</summary>
    public async Task<Result> Run(CancellationToken cancel)
    {
        while (true)
        {
            var called = again;
            await Task.WhenAny(Task.Delay((wait ?? Pause)(Count), cancel), called.Task);
            cancel.ThrowIfCancellationRequested();
            if (called.Task.IsCompleted) again = new();
            IsTrying = true;
            Changed?.Invoke();
            try { Last = Last.Unfinished is { } open ? await work.Continue(open, null, cancel) : await work.Disconnect(path, null, cancel); }
            finally { IsTrying = false; }
            Count++;
            Changed?.Invoke();
            if (!Is(Last)) return Last;
        }
    }

    /// <summary>The person does not want to wait for the next try.</summary>
    public void Now() => again.TrySetResult();

    /// <summary>Soon at first, because WSL often needs only a moment. Later it disturbs less.</summary>
    private static TimeSpan Pause(int count) => TimeSpan.FromSeconds(count < 4 ? 5 : count < 10 ? 20 : 60);
}
