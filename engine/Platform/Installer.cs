using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace WslDisks;

/// <summary>
/// Runs install.sh in one Linux as root. The script comes through the standard input like the helper, so nothing of it stays in Linux.
/// WSL lets the app start a program as root there, so nobody is asked for a password.
/// </summary>
internal static class Installer
{
    /// <summary>The shell reads as much as the script is long and nothing of what follows. So the rest of the input is free, and its end means stop.</summary>
    internal const string Load = "set -f; IFS=; eval $(head -c $0)";
    /// <summary>So long a download may take to end after a stop. It writes nothing that matters.</summary>
    private const int Leaving = 20;

    internal static string Name(Kit kit) => kit == Kit.Python ? "python" : "tools";

    private static string Script()
    {
        using var reader = new StreamReader(typeof(Installer).Assembly.GetManifestResourceStream("install.sh")!);
        return reader.ReadToEnd();
    }

    /// <param name="start">Only a test starts something else than wsl.exe.</param>
    /// <param name="script">Only a test has another one.</param>
    /// <returns>The last word of the script and everything before it.</returns>
    internal static async Task<(string Word, string Text)> Run(Distribution target, string[] words, int seconds, CancellationToken cancel, Func<string[], Process>? start = null, string? script = null)
    {
        cancel.ThrowIfCancellationRequested();
        script ??= Script();
        string[] arguments = ["/bin/sh", "-c", Load, Encoding.UTF8.GetByteCount(script).ToString(CultureInfo.InvariantCulture), .. words];
        using var process = start?.Invoke(arguments) ?? Wsl.Start(["--distribution", target.Name, "--user", "root", "--cd", "/", "--exec", .. arguments]);
        Task<string> output = process.StandardOutput.ReadToEndAsync(CancellationToken.None), errors = process.StandardError.ReadToEndAsync(CancellationToken.None);
        try
        {
            await process.StandardInput.WriteAsync(script);
            await process.StandardInput.FlushAsync(CancellationToken.None);
        }
        catch (IOException) { }  // It ended early. What it said tells why.
        try { await output.WaitAsync(TimeSpan.FromSeconds(seconds), cancel); }
        catch (Exception error) when (error is TimeoutException or OperationCanceledException)
        {
            await Close(process, output);
            // Also when the download ended in the same moment. Nothing was installed by it.
            if (cancel.IsCancellationRequested) throw new OperationCanceledException(cancel);
            throw new Refusal(Codes.Timeout, facts: ("name", target.Name)) { IsUncertain = words[0] == "install" };
        }
        await Close(process, output);
        string text = output.IsCompletedSuccessfully ? output.Result : "";
        var lines = text.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (lines.LastOrDefault() is { } last && last.StartsWith('=')) return (last[1..].Trim(), string.Join('\n', lines[..^1]));
        // Linux did not start, or it ended in the middle.
        string reason = "";
        try { reason = Wsl.Reason(text + "\n" + await errors.WaitAsync(TimeSpan.FromSeconds(5), CancellationToken.None)); }
        catch (TimeoutException) { }
        throw new Refusal(lines.Length == 0 && words[0] != "install" ? Codes.Start : Codes.Stopped, reason, ("name", target.Name)) { IsUncertain = words[0] == "install" };
    }

    /// <summary>Closes the input, which is the wish to stop, and gives Linux time to do it. Then only the program in Windows is ended.</summary>
    private static async Task Close(Process process, Task output)
    {
        try { process.StandardInput.Close(); }
        catch (IOException) { }
        try
        {
            await output.WaitAsync(TimeSpan.FromSeconds(Leaving), CancellationToken.None);
            await process.WaitForExitAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(5), CancellationToken.None);
        }
        catch (TimeoutException)
        {
            try { process.Kill(); }
            catch (InvalidOperationException) { }
        }
    }

    /// <summary>Says why it did not work, with the words of the package manager for the report.</summary>
    internal static void Check(Distribution target, (string Word, string Text) said)
    {
        if (said.Word == "ok") return;
        if (said.Word == "stopped") throw new Refusal(Codes.Cancelled);
        throw new Refusal(said.Word switch
        {
            "offline" => Codes.Offline, "source" => Codes.Source, "busy" => Codes.ManagerBusy, "room" => Codes.LinuxFull, "half" => Codes.Half, "readonly" => Codes.LinuxReadOnly, "unknown" => Codes.NoManager,
            _ => Codes.NotInstalled
        }, said.Text, ("name", target.Name));
    }
}
