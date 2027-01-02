using System.Text;
using System.Text.RegularExpressions;

namespace WslDisks;

/// <summary>
/// The settings of WSL for every Linux of this person, in a file that belongs to WSL and that other programs change too. This app keeps no copy of what stands there.
/// WSL reads it when it starts.
/// </summary>
internal sealed class WslSettings(string file)
{
    public static string Usual => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".wslconfig");

    /// <summary>Null when somebody wrote other times into the file, or when it cannot be read.</summary>
    public bool? KeepsRunning
    {
        get
        {
            try { return Idle.IsOn(Read().Text); }
            catch (Exception error) when (error is Refusal or IOException or UnauthorizedAccessException) { return null; }
        }
    }

    /// <summary>Everything else in the file stays, and the file before is kept beside it.</summary>
    public void KeepRunning(bool on) => Write(text => Idle.Change(text, on));

    /// <summary>What WSL may take of this PC. Null when the file cannot be read.</summary>
    public Limits? Limits
    {
        get
        {
            try { return Idle.Limits(Read().Text); }
            catch (Exception error) when (error is Refusal or IOException or UnauthorizedAccessException) { return null; }
        }
    }

    public string File => file;

    /// <summary>Only what the person changed is written. When another program changed the same value since the person saw it, nothing is.</summary>
    public void SetLimits(Limits seen, Limits wanted) => Write(text => Idle.Change(text, seen, wanted, file));

    private void Write(Func<string, string> change)
    {
        // Another program can write the file in the same moment. Then its text counts, and the change is made once more in that one.
        for (int left = 5; ; left--)
        {
            var (before, text) = Read();
            string after = change(text);
            if (after == text) return;
            string fresh = $"{file}.{Guid.NewGuid():N}.tmp";
            try
            {
                System.IO.File.WriteAllBytes(fresh, new UTF8Encoding(false).GetBytes(after));
                var (now, _) = Read();
                if (now is null != before is null || now is not null && !now.AsSpan().SequenceEqual(before))
                {
                    if (left > 1) continue;
                    throw new Refusal(Codes.Settings, "It is changed all the time.", ("file", file));
                }
                if (now is null) System.IO.File.Move(fresh, file);
                else
                {
                    // Two changes in one second: the older file is the one that the person had.
                    string kept = $"{file}.backup-{DateTime.Now:yyyyMMdd-HHmmss}";
                    if (!System.IO.File.Exists(kept)) System.IO.File.Copy(file, kept);
                    InTurn.Change(() => { if (after.Length > 0) System.IO.File.Replace(fresh, file, null); else System.IO.File.Delete(file); });
                }
                return;
            }
            finally { System.IO.File.Delete(fresh); }
        }
    }

    private (byte[]? Bytes, string Text) Read()
    {
        var there = new FileInfo(file);
        if (there.LinkTarget is null && !there.Exists && !Directory.Exists(file)) return (null, "");
        // A link leads to a file that belongs to something else, for example to a collection of settings.
        if (there.LinkTarget is not null || !there.Exists) throw new Refusal(Codes.Settings, "It is a link or a folder.", ("file", file));
        byte[] bytes = InTurn.Read(() => System.IO.File.ReadAllBytes(file));
        try { if (new UTF8Encoding(false, true).GetString(bytes) is var text && !text.Contains('\0')) return (bytes, text); }
        catch (DecoderFallbackException) { }
        throw new Refusal(Codes.Settings, "It is not saved as UTF-8.", ("file", file));
    }
}

/// <summary>Two lines in the settings of WSL. Without both WSL ends some seconds after the last program.</summary>
internal static partial class Idle
{
    private static readonly (string Section, string Key)[] keys = [("general", "instanceIdleTimeout"), ("wsl2", "vmIdleTimeout")];

    /// <summary>One line with the section in which it stands, read as WSL reads it: the first line with a key counts.</summary>
    private sealed class Line(string text, string section, bool isHead = false, string key = "", string value = "")
    {
        public string Text = text;
        public bool IsHead => isHead;
        public string Value => value;
        public bool In(string name) => section.Equals(name, StringComparison.OrdinalIgnoreCase);
        public bool Is((string Section, string Key) wanted) => In(wanted.Section) && key.Equals(wanted.Key, StringComparison.OrdinalIgnoreCase);
        public void End(string with) { if (!Text.EndsWith('\n') && !Text.EndsWith('\r')) Text += with; }
    }

    [GeneratedRegex(@"[^\r\n]*(?:\r\n|\r|\n)|[^\r\n]+\z")] private static partial Regex EachLine();
    [GeneratedRegex(@"\A\s*\[([^\]#]*)\]")] private static partial Regex Head();
    [GeneratedRegex(@"\A\s*([^=#\s]+)\s*=([^#\r\n]*)")] private static partial Regex Pair();
    [GeneratedRegex(@"\A-0*[1-9][0-9]*\z")] private static partial Regex Never();
    [GeneratedRegex(@"\A([^=]*=[ \t]*)([^#\r\n]*?)([ \t]*(?:#[^\r\n]*)?)(\r\n|\r|\n|\z)")] private static partial Regex Value();
    [GeneratedRegex(@"\r\n|\n|\r")] private static partial Regex Break();

    private static List<Line> Lines(string text)
    {
        string section = "";
        var lines = new List<Line>();
        foreach (Match part in EachLine().Matches(text))
        {
            string plain = part.Value.TrimStart('\uFEFF');
            if (Head().Match(plain) is { Success: true } head) lines.Add(new(part.Value, section = head.Groups[1].Value.Trim(), true));
            else if (Pair().Match(plain) is { Success: true } pair) lines.Add(new(part.Value, section, false, pair.Groups[1].Value, pair.Groups[2].Value.Trim().Trim('"')));
            else lines.Add(new(part.Value, section));
        }
        return lines;
    }

    public static bool? IsOn(string text)
    {
        var lines = Lines(text);
        string?[] values = [.. keys.Select(key => lines.Find(line => line.Is(key))?.Value)];
        return values.All(value => value is not null && Never().IsMatch(value)) ? true : values.All(value => value is null) ? false : null;
    }

    /// <summary>The new text of the file. Everything else in it stays. An empty text means that the file is not needed.</summary>
    public static string Change(string text, bool on)
    {
        if (IsOn(text) == on) return text;
        var lines = Lines(text);
        string end = Break().Match(text) is { Success: true } found ? found.Value : "\r\n";
        foreach (var key in keys) Put(lines, key, on ? "-1" : null, end);
        return Whole(lines);
    }

    private static readonly (string Section, string Key)[] limits = [("wsl2", "memory"), ("wsl2", "processors"), ("wsl2", "swap"), ("wsl2", "networkingMode")];
    private static string?[] Values(Limits of) => [of.Memory, of.Processors, of.Swap, of.Network];

    public static Limits Limits(string text)
    {
        var lines = Lines(text);
        string?[] found = [.. limits.Select(key => lines.Find(line => line.Is(key))?.Value is { Length: > 0 } value ? value : null)];
        return new(found[0], found[1], found[2], found[3]);
    }

    public static string Change(string text, Limits seen, Limits wanted, string file)
    {
        string?[] now = Values(Limits(text)), before = Values(seen), after = Values(wanted);
        int[] changed = [.. Enumerable.Range(0, limits.Length).Where(at => before[at] != after[at])];
        Refusal.Unless(changed.All(at => now[at] == before[at] || now[at] == after[at]), Codes.SettingsChanged, facts: ("file", file));
        if (changed.All(at => now[at] == after[at])) return text;
        var lines = Lines(text);
        string end = Break().Match(text) is { Success: true } found ? found.Value : "\r\n";
        foreach (int at in changed) Put(lines, limits[at], after[at], end);
        return Whole(lines);
    }

    /// <summary>One key gets this value, or goes. WSL reads the first line with a key, so no second one stays behind it.</summary>
    private static void Put(List<Line> lines, (string Section, string Key) key, string? value, string end)
    {
        var old = lines.FindAll(line => line.Is(key));
        if (value is null) foreach (var line in old) Drop(lines, line);
        else if (old.Count > 0)
        {
            old[0].Text = Value().Replace(old[0].Text, part => part.Groups[1].Value + value + part.Groups[3].Value + part.Groups[4].Value);
            lines.RemoveAll(line => line != old[0] && line.Is(key));
        }
        else
        {
            int at = lines.FindIndex(line => line.IsHead && line.In(key.Section));
            if (at < 0)
            {
                if (lines.Count > 0) lines[^1].End(end);
                at = lines.Count;
                lines.Add(new($"[{key.Section}]{end}", key.Section, true));
            }
            lines[at].End(end);
            lines.Insert(at + 1, new($"{key.Key}={value}{end}", key.Section, false, key.Key, value));
        }
    }

    private static string Whole(List<Line> lines)
    {
        string result = string.Concat(lines.Select(line => line.Text));
        return string.IsNullOrWhiteSpace(result.TrimStart('\uFEFF')) ? "" : result;
    }

    /// <summary>A section that is empty without this line goes too. A comment counts as content.</summary>
    private static void Drop(List<Line> lines, Line line)
    {
        int head = lines.FindLastIndex(lines.IndexOf(line), one => one.IsHead);
        lines.Remove(line);
        int next = lines.FindIndex(head + 1, one => one.IsHead);
        if (next < 0) next = lines.Count;
        if (!lines[head].Text.Contains('#') && lines[(head + 1)..next].All(one => string.IsNullOrWhiteSpace(one.Text))) lines.RemoveRange(head, next - head);
    }
}
