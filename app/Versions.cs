using System.Net.Http;
using System.Text.Json;

namespace WslDisks.App;

/// <summary>Whether a newer version of this app was published. It asks GitHub only when the person wants that, and the question says nothing about this PC.</summary>
public static class Versions
{
    private const string Address = "https://api.github.com/repos/24vlh/wsl-disk-manager/releases?per_page=30";

    public static async Task<string?> Newer(string mine, CancellationToken cancel)
    {
        using var web = new HttpClient { Timeout = TimeSpan.FromSeconds(20), MaxResponseContentBufferSize = 4 << 20 };
        // GitHub answers nobody without a name.
        web.DefaultRequestHeaders.UserAgent.ParseAdd("WSL-Disk-Manager");
        return Newest(await web.GetStringAsync(Address, cancel), mine);
    }

    /// <summary>The newest published version, when it is newer than this one. Only a try-out hears of other try-outs.</summary>
    public static string? Newest(string answer, string mine)
    {
        using var read = JsonDocument.Parse(answer);
        if (read.RootElement.ValueKind != JsonValueKind.Array) throw new JsonException("The answer is no list.");
        string? newest = null;
        foreach (var one in read.RootElement.EnumerateArray())
        {
            if (Is(one, "draft") || Is(one, "prerelease") && !mine.Split('+')[0].Contains('-')) continue;
            if (!one.TryGetProperty("tag_name", out var tag) || tag.GetString()?.TrimStart('v') is not { } name || !Version.TryParse(name.Split('-')[0], out _)) continue;
            if (Compare(name, newest ?? mine) > 0) newest = name;
        }
        return newest;
        static bool Is(JsonElement one, string name) => one.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.True;
    }

    /// <summary>What follows a line is a try-out of what stands before it, so 1.0.0-rc.2 comes before 1.0.0. Numbers count as numbers.</summary>
    public static int Compare(string one, string other)
    {
        string[] mine = one.Split('+')[0].Split('-', 2), yours = other.Split('+')[0].Split('-', 2);
        int order = Version.Parse(mine[0]).CompareTo(Version.Parse(yours[0]));
        if (order != 0 || mine.Length != yours.Length) return order != 0 ? order : yours.Length - mine.Length;
        if (mine.Length == 1) return 0;
        string[] left = mine[1].Split('.'), right = yours[1].Split('.');
        for (int at = 0; at < Math.Min(left.Length, right.Length); at++)
        {
            bool isNumber = long.TryParse(left[at], out long first), isOther = long.TryParse(right[at], out long second);
            order = isNumber && isOther ? first.CompareTo(second) : isNumber != isOther ? isNumber ? -1 : 1 : string.CompareOrdinal(left[at], right[at]);
            if (order != 0) return order;
        }
        return left.Length - right.Length;
    }
}
