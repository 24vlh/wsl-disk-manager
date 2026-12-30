using System.Diagnostics;
using System.Reflection;
using WslDisks;

// Runs every public method of the test classes. Without an argument several processes share them. A name runs only the tests that contain it, "2/6" after it the second sixth of those,
// and "5-8/40" these four of forty parts side by side. Every name has a colon, so ":" stands for all. Whoever wants to see which tests ran gives a folder in TESTS_NAMES.
// Each test writes and flushes a Data folder of its own, so they lie in memory where there is such a place. All of a run lie in one folder that goes with it,
// because what stays there takes memory from everything else on this computer. Whoever starts the tests and may end them in the middle gives a folder in TESTS_IN.
using var place = new Place();
if (args.Length < 2 && OperatingSystem.IsWindows())
    Console.WriteLine($"{typeof(Program).Assembly.GetTypes().SelectMany(type => type.GetMethods()).Count(OnlyInLinuxAttribute.Is)} tests run only in Linux: they start its programs or save hundreds of thousands of times. Run the tests there too.");
if (args.Length == 0) return await Together(":", 1, Math.Clamp(Environment.ProcessorCount, 1, 8), Math.Clamp(Environment.ProcessorCount, 1, 8));
if (args.Length > 1 && args[1].Split('-', '/') is [var from, var to, var all]) return await Together(args[0], int.Parse(from), int.Parse(to), int.Parse(all));
Engine.Pause = TimeSpan.Zero;
Engine.Patience = TimeSpan.FromMilliseconds(300);
int failed = 0, passed = 0, count = 0;
var ran = new List<string>();
// Windows writes each saved file to a real drive before a test goes on, and some tests save thousands of times.
var Limit = TimeSpan.FromMinutes(OperatingSystem.IsWindows() ? 15 : 3);
int[] share = args.Length > 1 ? [.. args[1].Split('/').Select(int.Parse)] : [1, 1];
foreach (var type in typeof(Program).Assembly.GetTypes().Where(type => type.Name.EndsWith("Tests")).OrderBy(type => type.Name))
    foreach (var test in type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
    {
        if (test.Name == nameof(IDisposable.Dispose)) continue;  // It cleans up after a test and is none.
        string name = $"{type.Name[..^5]}: {test.Name.Replace('_', ' ')}";
        if (args.Length > 0 && !name.Contains(args[0], StringComparison.OrdinalIgnoreCase)) continue;
        if (OperatingSystem.IsWindows() && OnlyInLinuxAttribute.Is(test)) continue;
        if (count++ % share[1] != share[0] - 1) continue;
        ran.Add(name + (OnlyInLinuxAttribute.Is(test) ? "\tonly in Linux" : ""));
        var clock = Stopwatch.StartNew();
        try
        {
            // A test that waits for ever is a fault with a name, and the others still run.
            object tests = Activator.CreateInstance(type)!;
            try { await Task.Run(() => test.Invoke(tests, null) as Task ?? Task.CompletedTask).WaitAsync(Limit); }
            finally { (tests as IDisposable)?.Dispose(); }
            passed++;
            if (clock.Elapsed.TotalSeconds > 20) Console.WriteLine($"slow, {clock.Elapsed.TotalSeconds:0} s: {name}");
        }
        catch (Exception error)
        {
            failed++;
            var real = error is TargetInvocationException { InnerException: { } inner } ? inner : error;
            Console.WriteLine($"FAILED  {name}\n        {real.Message}\n        {real.StackTrace?.Split('\n').FirstOrDefault(line => line.Contains("Tests.cs"))?.Trim()}");
        }
    }
if (Environment.GetEnvironmentVariable("TESTS_NAMES") is { } names)
    File.WriteAllText(Path.Combine(Directory.CreateDirectory(names).FullName, $"{share[0]}-of-{share[1]}.txt"), string.Concat(ran.Select(name => name + "\n")));
Console.WriteLine($"{passed} passed, {failed} failed.");
return failed == 0 ? 0 : 1;

static async Task<int> Together(string words, int from, int to, int parts)
{
    string program = Environment.ProcessPath!;
    string[] first = Path.GetFileNameWithoutExtension(program) == "dotnet" ? [typeof(Program).Assembly.Location] : [];
    var runs = Enumerable.Range(from, to - from + 1).Select(async part =>
    {
        using var process = Process.Start(new ProcessStartInfo(program, [.. first, words, $"{part}/{parts}"]) { RedirectStandardOutput = true })!;
        string[] said = (await process.StandardOutput.ReadToEndAsync()).ReplaceLineEndings("\n").Split('\n', StringSplitOptions.RemoveEmptyEntries);
        await process.WaitForExitAsync();
        // Without a last line this part ended in the middle, and that is no success.
        bool ended = said.LastOrDefault()?.EndsWith(" failed.") == true;
        foreach (string line in ended ? said[..^1] : [.. said, $"FAILED  part {part} of {parts} ended in the middle, exit {process.ExitCode}"]) Console.WriteLine(line);
        int[] counts = ended ? [.. said[^1].Split(' ').Where(word => int.TryParse(word, out _)).Select(int.Parse)] : [0, 1];
        return counts;
    });
    int[][] all = await Task.WhenAll(runs);
    Console.WriteLine($"{all.Sum(one => one[0])} passed, {all.Sum(one => one[1])} failed.");
    return all.All(one => one[1] == 0) ? 0 : 1;
}

/// <summary>
/// The test, or each one of its class, starts programs that only Linux has. Or it tries so many stops in the model that it saves hundreds of thousands of times.
/// Linux does that in memory. Windows would write each one to a real drive, for hours. In Windows it is left out and counted.
/// </summary>
[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
internal sealed class OnlyInLinuxAttribute : Attribute
{
    public static bool Is(MethodInfo test) => test.IsPublic && test.DeclaringType!.Name.EndsWith("Tests")
        && test.Name != nameof(IDisposable.Dispose) && (test.IsDefined(typeof(OnlyInLinuxAttribute)) || test.DeclaringType.IsDefined(typeof(OnlyInLinuxAttribute)));
}

/// <summary>The folder for everything that the tests of this run write.</summary>
file sealed class Place : IDisposable
{
    private readonly string? folder;

    public Place()
    {
        // A part of a run writes into the folder of the whole.
        if (Environment.GetEnvironmentVariable("TESTS_PART") is not null) return;
        string home = Environment.GetEnvironmentVariable("TESTS_IN") ?? (Directory.Exists("/dev/shm") ? "/dev/shm" : Path.GetTempPath());
        folder = Directory.CreateDirectory(Path.Combine(home, "disk-tests-" + Path.GetRandomFileName())).FullName;
        foreach (string name in new[] { "TMPDIR", "TMP", "TEMP" }) Environment.SetEnvironmentVariable(name, folder);
        Environment.SetEnvironmentVariable("TESTS_PART", "1");
    }

    public void Dispose()
    {
        if (folder is null) return;
        int left = Directory.GetFileSystemEntries(folder).Length;
        if (left > 0) Console.WriteLine($"{left} folders were left by tests and are removed now.");
        try { Directory.Delete(folder, true); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { Console.WriteLine($"{folder} could not be removed: {error.Message}"); }
    }
}
