using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;

namespace WslDisks;

/// <summary>One running helper in Linux. It answers one line of JSON for each line, so an operation starts wsl.exe only once.</summary>
internal sealed class LinuxHelper : ILinux
{
    private sealed record Hello(uint Uid, string Login, string Boot);
    private sealed record Nothing;
    private sealed record Running(Program[] Programs);
    private sealed record Program(int Id, long Start, string Name, string Kind, string Place, long Since, string[]? Containers = null, string Account = "");
    private sealed record AfterPodman(Program? Program, string Said);
    private sealed record Missing(string[] Names);
    private sealed record Listed(FolderName[] Names);

    // Both programs arrive through the standard input. The first keeps its own text, so it can put itself into Linux.
    internal const string Load = "f=__import__('sys').stdin.buffer;SOURCE=f.read(int(f.readline()));exec(compile(SOURCE,'wsl-disk.py','exec'));" +
        "exec(compile(f.read(int(f.readline())),'disk-tasks.py','exec'))";
    // wsl.exe may end with an error of its own and without a word when the program in Linux ends before it has read everything. Then nobody learns that Python is missing.
    // So the shell reads it all where there is no Python. Without quotation marks, because the words pass through the command line of Windows.
    private const string Door = "set -f; IFS=; [ -x $0 ] && exec $0 -I -B -c $1 serve $2; head -c $3 >/dev/null; echo $0 is not there >&2; exit 127";
    private const int StartLimit = 180;
    // Linux says something every few seconds while it works. This long without a word means that it is stuck.
    private const int Silence = 600;
    private static readonly string[] Required = ["blkid", "mount", "umount", "sync", "e2fsck", "mkfs.ext4", "wipefs"];

    private readonly Process process;
    private readonly Task<string> errors;
    private readonly char[] buffer = new char[65536];
    private readonly SemaphoreSlim one = new(1);
    // Two threads may speak to Linux: the one that sends files, and the one that stops it. A line is never cut.
    private readonly SemaphoreSlim pen = new(1);
    private int from, until;
    private bool broken;
    private Hello? hello;

    private readonly Func<Task<string>> manager;

    public Distribution Target { get; }

    private LinuxHelper(Distribution target, Process process, Func<Task<string>> manager)
    {
        (Target, this.process, this.manager) = (target, process, manager);
        errors = process.StandardError.ReadToEndAsync();
    }

    /// <param name="manager">How this Linux installs programs. It is asked only when one is missing.</param>
    internal static async Task<LinuxHelper> Greet(Distribution target, Process process, Func<Task<string>> manager, Action<Progress> progress, CancellationToken cancel, int seconds = StartLimit)
    {
        var linux = new LinuxHelper(target, process, manager);
        try
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            limit.CancelAfter(TimeSpan.FromSeconds(seconds));
            var send = linux.Send(Programs(), limit.Token);
            string? first;
            try { first = await linux.Line(limit.Token); }
            catch (OperationCanceledException) when (!cancel.IsCancellationRequested) { throw new Refusal(Codes.Start, facts: [("name", target.Name), ("seconds", seconds)]); }
            if (first?.StartsWith('{') != true) throw await linux.Ended(first);
            await send;
            linux.hello = JsonSerializer.Deserialize<Hello>(first, JsonSerializerOptions.Web);
            return linux;
        }
        catch
        {
            linux.broken = true;
            await linux.DisposeAsync();
            throw;
        }
    }

    /// <param name="python">Only a test names another one.</param>
    internal static string[] Command(uint user, string python = "/usr/bin/python3") =>
        ["/bin/sh", "-c", Door, python, Load, user.ToString(CultureInfo.InvariantCulture), Encoding.UTF8.GetByteCount(Programs()).ToString(CultureInfo.InvariantCulture)];

    internal static string Programs()
    {
        var all = new StringBuilder();
        foreach (var name in new[] { "wsl-disk.py", "disk-tasks.py" })
        {
            using var reader = new StreamReader(typeof(LinuxHelper).Assembly.GetManifestResourceStream(name)!);
            var text = reader.ReadToEnd();
            all.Append(CultureInfo.InvariantCulture, $"{Encoding.UTF8.GetByteCount(text)}\n{text}");
        }
        return all.ToString();
    }

    private async Task Send(string text, CancellationToken cancel)
    {
        await pen.WaitAsync(cancel);
        try
        {
            await process.StandardInput.WriteAsync(text.AsMemory(), cancel);
            await process.StandardInput.FlushAsync(cancel);
        }
        catch (IOException) { }  // It ended early. What it said last tells why.
        finally { pen.Release(); }
    }

    /// <summary>Sends the files of a disk while Linux writes them. Its last line is always finish or cancel, because Linux waits for one of the two before it hears the next request.</summary>
    private sealed class Feed(LinuxHelper linux) : IGiver
    {
        private const int Most = 768 * 1024;
        private bool isOver;

        /// <summary>Linux has answered already or somebody stopped it, so nothing more is wanted.</summary>
        public sealed class Over : Exception;

        private void Put(string line)
        {
            linux.pen.Wait();
            try
            {
                if (isOver) throw new Over();
                linux.process.StandardInput.Write(line);
            }
            catch (IOException) { throw new Over(); }
            finally { linux.pen.Release(); }
        }

        /// <summary>The first end counts.</summary>
        public void End(bool isWhole)
        {
            linux.pen.Wait();
            try
            {
                if (isOver) return;
                isOver = true;
                linux.process.StandardInput.Write(isWhole ? "{\"finish\":true}\n" : "cancel\n");
                linux.process.StandardInput.Flush();
            }
            catch (IOException) { }
            finally { linux.pen.Release(); }
        }

        private void Say(object line) => Put(JsonSerializer.Serialize(line, Lines) + "\n");
        private static readonly JsonSerializerOptions Lines = new(JsonSerializerOptions.Web) { DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull };

        public void Entry(string path, DiskEntry entry, string? same)
        {
            var has = entry.Has!;
            if (same is not null) Say(new { path, kind = "same", target = same });
            else Say(new
            {
                path, kind = entry.Kind.ToString().ToLowerInvariant(), mode = has.Mode, uid = has.Owner, gid = has.Group, time = has.Nanoseconds, size = entry.Size, target = entry.Target, device = has.Device,
                attributes = has.Attributes.ToDictionary(mark => mark.Key, mark => Convert.ToBase64String(mark.Value))
            });
        }

        public void Data(long at, ReadOnlyMemory<byte> part)
        {
            for (int done = 0; done < part.Length; done += Most)
                Put(string.Create(CultureInfo.InvariantCulture, $"{{\"data\":\"{Convert.ToBase64String(part.Span[done..Math.Min(done + Most, part.Length)])}\",\"at\":{at + done}}}\n"));
        }

        public void End(string sha256) => Say(new { end = sha256 });
        public void Unread(string path) => Say(new { unread = path });
    }

    private async Task<string?> Line(CancellationToken cancel)
    {
        var text = new StringBuilder();
        while (true)
        {
            int end = Array.IndexOf(buffer, '\n', from, until - from);
            text.Append(buffer, from, (end < 0 ? until : end) - from);
            if (text.Length > 4 << 20) throw new InvalidDataException();
            if (end >= 0)
            {
                from = end + 1;
                return text.ToString();
            }
            from = 0;
            until = await process.StandardOutput.ReadAsync(buffer.AsMemory(), cancel).AsTask().WaitAsync(cancel);
            if (until == 0) return text.Length == 0 ? null : text.ToString();
        }
    }

    private async Task<Refusal> Ended(string? said)
    {
        broken = true;
        var text = new StringBuilder(said);
        using var limit = new CancellationTokenSource(5000);
        try
        {
            while (text.Length < 4000 && await Line(limit.Token) is { } more) text.Append('\n').Append(more);
            await process.WaitForExitAsync(limit.Token);
            text.Append('\n').Append(await errors.WaitAsync(limit.Token));
        }
        catch (Exception error) when (error is OperationCanceledException or IOException) { }
        string reason = Wsl.Reason(text.ToString());
        (string, object?)[] facts = [("name", Target.Name), ("exit", process.HasExited ? process.ExitCode : null)];
        if (hello is not null) return new(Codes.Stopped, reason, facts) { IsUncertain = true };
        return reason.Contains("python3") ? new(Codes.Python, reason, [.. facts, ("linux", Target.Id), ("manager", await manager())]) : new(Codes.Start, reason, facts);
    }

    /// <param name="seconds">The limit for the whole answer. 0 is for work whose length depends on the disk. That one has Cancel instead.</param>
    private async Task<T> Ask<T>(object request, int seconds, Action<Progress>? progress = null, CancellationToken cancel = default, Action<JsonElement>? hear = null, Action<IGiver>? give = null)
    {
        await one.WaitAsync(CancellationToken.None);
        try
        {
            cancel.ThrowIfCancellationRequested();
            Refusal.Unless(!broken, Codes.Stopped, facts: ("name", Target.Name));
            await Send(JsonSerializer.Serialize(request, JsonSerializerOptions.Web) + "\n", default);
            var feed = give is null ? null : new Feed(this);
            using var limit = new CancellationTokenSource();
            void Extend(int wait) => limit.CancelAfter(TimeSpan.FromSeconds(wait));
            Extend(seconds > 0 ? seconds : Silence);
            // Linux stops at a safe point and cleans up first. It gets some time for that, but not for ever.
            long stopBy = 0;
            // What arrives cannot be kept, for example because the drive is full. Linux is asked to stop, and only its answer ends the conversation in good order.
            Exception? failed = null;
            var sending = feed is null ? Task.CompletedTask : Task.Run(() =>
            {
                try
                {
                    give!(feed);
                    feed.End(true);
                }
                catch (Feed.Over) { }
                catch (Exception reason)
                {
                    failed = reason;
                    feed.End(false);
                }
            }, CancellationToken.None);
            void Halt()
            {
                if (feed is null) _ = Send("cancel\n", default);
                else _ = Task.Run(() => feed.End(false));
            }
            using var stop = cancel.Register(() =>
            {
                Halt();
                stopBy = Environment.TickCount64 + 600_000;
                Extend(60);
            });
            while (true)
            {
                string line;
                try { line = await Line(limit.Token) ?? throw await Ended(null); }
                catch (OperationCanceledException)
                {
                    broken = true;
                    throw new Refusal(Codes.Timeout, facts: ("name", Target.Name)) { IsUncertain = true };
                }
                if (!line.StartsWith('{')) throw await Ended(line);
                using var json = JsonDocument.Parse(line);
                var root = json.RootElement;
                if (root.TryGetProperty("result", out _) || root.TryGetProperty("error", out _))
                {
                    // It may have answered before it heard everything. What is on the way must end before the next request.
                    feed?.End(false);
                    await sending;
                }
                if (failed is not null && !cancel.IsCancellationRequested && (root.TryGetProperty("result", out _) || root.TryGetProperty("error", out _))) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(failed);
                if (root.TryGetProperty("result", out var result)) return result.Deserialize<T>(JsonSerializerOptions.Web) ?? throw new InvalidDataException();
                if (root.TryGetProperty("error", out var error))
                {
                    string code = error.GetString() ?? Codes.Other;
                    if (code == Codes.Cancelled && cancel.IsCancellationRequested) throw new OperationCanceledException(cancel);
                    if (code == Codes.Cancelled) throw await Ended(null);  // Its input was closed, so it ends now.
                    string? words = root.TryGetProperty("message", out var message) ? message.GetString() : null;
                    if (code == Codes.Tools) throw new Refusal(code, words, ("name", Target.Name), ("linux", Target.Id), ("manager", await manager()));
                    throw new Refusal(code, words, ("name", Target.Name)) { IsUncertain = code == Codes.Timeout };
                }
                if (cancel.IsCancellationRequested)
                {
                    if (Environment.TickCount64 < stopBy) Extend(60);  // It still writes what it had begun.
                    continue;
                }
                if (seconds == 0) Extend(Silence);
                if (failed is null && hear is not null)
                    try { hear(root); }
                    catch (Exception reason) when (reason is IOException or Refusal)
                    {
                        failed = reason;
                        Halt();
                    }
                if (failed is null && root.TryGetProperty("total", out var total))
                    try { progress?.Invoke(new(root.TryGetProperty("stage", out var stage) ? stage.GetString()! : "", root.GetProperty("done").GetInt64(), total.GetInt64())); }
                    catch (Exception reason)
                    {
                        // Leaving here at once would let the next question read the rest of this answer.
                        failed = reason;
                        Halt();
                    }
            }
        }
        catch (JsonException) { throw await Ended(null); }
        finally { one.Release(); }
    }

    private Task<T> Disk<T>(int seconds, params string[] args) => Ask<T>(new { @do = "disk", args }, seconds);
    private static string Text(Guid id) => id.ToString("D");
    private static string Text(long number) => number.ToString(CultureInfo.InvariantCulture);

    public async Task<string[]> MissingTools(bool all = false)
    {
        var names = (await Ask<Missing>(new { @do = "missing" }, 30)).Names;
        return all ? names : [.. names.Intersect(Required)];
    }
    public async Task<LinuxState> Look(IReadOnlyCollection<Guid> images) => await Ask<LinuxState>(new { @do = "look", images }, 60);
    public async Task<string> Reach(Guid image) => (await Ask<Reached>(new { @do = "reach", image }, 30)).State;
    private sealed record Reached(string State);
    public Task LetGo(Guid image) => Ask<object>(new { @do = "let_go", image }, 90);
    public Task Wait(Guid image) => Ask<Nothing>(new { @do = "wait", image }, 30);
    public Task Ready(Guid image) => Ask<Nothing>(new { @do = "ready", image }, 60);
    public Task<Answer> Flush(Guid image, Action<Progress> progress, CancellationToken cancel) => Ask<Answer>(new { @do = "flush", image }, 0, progress, cancel);
    public Task Format(Guid image, long capacity, string folder, Guid uuid, string? label) =>
        Disk<Nothing>(1900, ["format", Text(image), Text(capacity), folder, Text(uuid), Text(hello!.Uid), .. label is null ? Array.Empty<string>() : [label]]);
    public Task<Trial> Try(Guid image) => Ask<Trial>(new { @do = "trial", image }, 60);
    public Task<Holder[]> Holders(Guid image) => Programs(new { @do = "holders", image });
    public Task<Holder[]> End(Guid image, IReadOnlyCollection<Holder> programs, bool byForce) =>
        Programs(new { @do = "end", image, programs = programs.Select(program => new { id = program.Id, start = program.Start }), force = byForce });

    public async Task<(Holder? Left, string Said)> EndPodman(Guid image, Holder podman)
    {
        // Podman gives every container some seconds to end, so this takes longer than an ordinary question.
        var answer = await Ask<AfterPodman>(new { @do = "podman", image, program = new { id = podman.Id, start = podman.Start, containers = podman.Containers } }, 180);
        return (answer.Program is { } left ? Seen(left) : null, answer.Said);
    }

    private async Task<Holder[]> Programs(object request) => [.. (await Ask<Running>(request, 60)).Programs.Select(Seen)];

    private Holder Seen(Program program) => new(program.Id, program.Start, program.Kind == "podman" ? "Podman" : program.Name, program.Place,
        DateTimeOffset.FromUnixTimeSeconds(program.Since), program.Kind switch { "terminal" => HolderKind.Terminal, "windows" => HolderKind.Windows, "container" => HolderKind.Container, "podman" => HolderKind.Podman, "copy" => HolderKind.Copy, _ => HolderKind.Program }, Target.Id) { Containers = program.Containers ?? [], Account = program.Account };

    public Task Guard(DiskPart disk) => Ask<Nothing>(new { @do = "guard", disk }, 60);
    public Task<Answer> Connect(Guid image, long capacity, string folder, Guid? uuid, bool? auto, string path) =>
        Disk<Answer>(120, "connect", Text(image), Text(capacity), folder, uuid is { } id ? Text(id) : "-", auto switch { true => "on", false => "off", null => "keep" }, path);
    public Task<Answer> Disconnect(Guid image, long capacity) => Disk<Answer>(120, "disconnect", Text(image), Text(capacity));
    public Task<Answer> Auto(Guid image, bool on, string path) => Disk<Answer>(60, "auto", Text(image), on ? "on" : "off", path);
    public Task<Shared> Share(DiskPart disk, bool on, Action<Progress> progress, CancellationToken cancel) => Ask<Shared>(new { @do = "share", disk, on }, 0, progress, cancel);
    public Task Witness(Guid image) => Disk<Nothing>(60, "witness", Text(image));
    public Task<Health> Maintain(Guid image, long capacity, Guid? uuid, string action, Action<Progress> progress, CancellationToken cancel) =>
        Ask<Health>(new { @do = "maintain", disk = new { image, capacity, uuid }, action }, 0, progress, cancel);
    public async Task Renew(Guid image, long capacity, Guid uuid, Guid fresh, Action<Progress> progress) =>
        await Ask<object>(new { @do = "renew", disk = new { image, capacity, uuid }, uuid = fresh }, 0, progress, default);
    private sealed record Parts([property: System.Text.Json.Serialization.JsonPropertyName("parts")] OpenCopy[] All);
    private static string Word(Clash names) => names.ToString().ToLowerInvariant();
    public Task<CopiedFiles> Transfer(DiskPart source, DiskPart dest, CopyChoice choice, long room, Guid work, Action<Progress> progress, CancellationToken cancel) => Ask<CopiedFiles>(new
    {
        @do = "transfer", source, dest, folder = choice.Folder, room, work = Text(work), picks = choice.Picks, names = Word(choice.Names == Clash.Ask ? Clash.Refuse : choice.Names),
        answers = choice.Answers?.ToDictionary(answer => answer.Key, answer => Word(answer.Value))
    }, 0, progress, cancel);
    public Task<CopiedFiles> Receive(Guid source, DiskPart dest, CopyChoice choice, NamePlan? plan, long bytes, long room, Guid work, Action<IGiver> give, Action<Progress> progress, CancellationToken cancel) =>
        Ask<CopiedFiles>(new { @do = "receive", source = Text(source), dest, folder = choice.Folder, work = Text(work), bytes, room, picked = choice.Picks is not null, plan }, 0, progress, cancel, give: give);
    public Task<Clashes> Clashes(DiskPart source, DiskPart dest, CopyChoice choice, Action<Progress> progress, CancellationToken cancel) =>
        Ask<Clashes>(new { @do = "clashes", source, dest, folder = choice.Folder, picks = choice.Picks }, 0, progress, cancel);
    private sealed record Found(Met[] Names);
    public async Task<Met[]> Meets(DiskPart dest, string folder, IReadOnlyList<DiskEntry> entries, Action<Progress> progress, CancellationToken cancel)
    {
        var all = new List<Met>();
        // One request is one line, and a line has a limit.
        foreach (var some in entries.Chunk(4000))
            all.AddRange((await Ask<Found>(new { @do = "meets", dest, folder, items = some.Select(entry => new object[] { entry.Path, entry.Kind.ToString().ToLowerInvariant(), entry.Size }) }, 0, progress, cancel)).Names);
        return [.. all];
    }
    private sealed record Closed(long Time);
    public async Task<long> CloseCopy(Guid source, DiskPart dest, string folder) => (await Ask<Closed>(new { @do = "close", source = new { image = source }, dest, folder }, 600)).Time;
    public Task<CopiedFiles> Refresh(DiskPart source, DiskPart dest, long moment, Action<Progress> progress, CancellationToken cancel) => Ask<CopiedFiles>(new { @do = "refresh", source, dest, moment }, 0, progress, cancel);
    public Task<Changes> Since(DiskPart disk, long moment, CancellationToken cancel) => Ask<Changes>(new { @do = "since", disk, moment }, 0, null, cancel);
    private sealed record Dropped(bool Stays);
    public async Task<bool> DropCopy(Guid source, DiskPart dest, string folder, Action<Progress> progress) => (await Ask<Dropped>(new { @do = "drop", source = new { image = source }, dest, folder }, 0, progress)).Stays;
    public async Task<OpenCopy[]> OpenCopies(DiskPart disk) => (await Ask<Parts>(new { @do = "parts", disk }, 600)).All;
    private sealed record Bare(bool Empty);
    public async Task<bool> IsEmpty(DiskPart disk) => (await Ask<Bare>(new { @do = "empty", disk }, 600)).Empty;
    private sealed record Named(string Name, EntryKind Kind, long Size, long Time, string? Target = null);
    private sealed record Inside(Named[] Entries, bool Limited);
    public async Task<Listing> List(DiskPart disk, string folder, CancellationToken cancel)
    {
        var inside = await Ask<Inside>(new { @do = "list", disk, path = folder }, 0, null, cancel);
        return new([.. inside.Entries.Select(entry => new DiskEntry(folder == "" ? entry.Name : $"{folder}/{entry.Name}", entry.Kind, entry.Size, DateTimeOffset.FromUnixTimeSeconds(entry.Time)) { Target = entry.Target })], inside.Limited);
    }
    public Task<Amount> Count(DiskPart disk, string[]? picks, CancellationToken cancel) => Ask<Amount>(new { @do = "count", disk, picks }, 0, null, cancel);
    public Task Take(DiskPart disk, string[]? picks, ITaker taker, Action<Progress> progress, CancellationToken cancel)
    {
        long at = 0;
        return Ask<Amount>(new { @do = "take", disk, picks }, 0, progress, cancel, line =>
        {
            if (line.TryGetProperty("data", out var data))
            {
                byte[] part = data.GetBytesFromBase64();
                taker.Data(at, part);
                at += part.Length;
            }
            else if (line.TryGetProperty("end", out _)) taker.End(line.GetProperty("sha256").GetString()!, at);
            else if (line.TryGetProperty("folder", out var folder)) taker.Folder(folder.GetString()!);
            else if (line.TryGetProperty("left", out var left)) taker.Left(left.GetString()!, line.GetProperty("why").GetString()!);
            else if (line.TryGetProperty("file", out var file))
            {
                at = 0;
                taker.File(file.GetString()!, line.GetProperty("size").GetInt64(), DateTimeOffset.FromUnixTimeSeconds(line.GetProperty("time").GetInt64()));
            }
        });
    }
    public async Task<FolderName[]> Names(IReadOnlyCollection<string> folders) => (await Disk<Listed>(120, ["names", .. folders])).Names;
    public async Task<FolderName[]> FinishNames(IReadOnlyCollection<string> folders) => (await Disk<Listed>(120, ["finish", .. folders])).Names;
    public Task<FolderName> FreeName(string folder) => Disk<FolderName>(120, "free", folder);

    /// <summary>Closing the input ends the helper. Only this one wsl.exe is ever stopped, never a distribution or WSL.</summary>
    public async ValueTask DisposeAsync()
    {
        try
        {
            if (!broken)
            {
                process.StandardInput.Close();
                await process.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));
            }
        }
        catch (Exception error) when (error is IOException or TimeoutException) { }
        try { if (!process.HasExited) process.Kill(); }
        catch (Exception error) when (error is InvalidOperationException or System.ComponentModel.Win32Exception) { }
        process.Dispose();
    }
}
