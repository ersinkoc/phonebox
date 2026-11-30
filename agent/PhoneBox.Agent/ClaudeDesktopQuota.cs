using System.Text.Json;

namespace PhoneBox.Agent;

/// <summary>Reads the numeric usage history Claude Desktop already keeps locally.</summary>
internal static class ClaudeDesktopQuota
{
    internal const string Source = "claude-desktop-cache";

    internal static IEnumerable<string> Files()
    {
        if (!OperatingSystem.IsWindows()) yield break;
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var packageData = Path.Combine(local, "Claude-Data");
        if (Directory.Exists(packageData))
            foreach (var dir in Directory.EnumerateDirectories(packageData, "claude_*"))
                yield return Path.Combine(dir, "plan-usage-history.json");
        yield return Path.Combine(roaming, "Claude", "plan-usage-history.json");
    }

    internal static QuotaProvider? Read(string file, long now)
    {
        try
        {
            var info = new FileInfo(file);
            if (!info.Exists || info.Length is < 2 or > 2 * 1024 * 1024) return null;
            using var doc = JsonDocument.Parse(File.ReadAllText(file));
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object ||
                !root.TryGetProperty("version", out var version) || version.ValueKind != JsonValueKind.Number ||
                !version.TryGetInt32(out var format) || format != 2 ||
                !root.TryGetProperty("samples", out var samples) || samples.ValueKind != JsonValueKind.Array) return null;

            long latestTime = 0;
            JsonElement latest = default;
            foreach (var sample in samples.EnumerateArray())
            {
                if (sample.ValueKind != JsonValueKind.Object ||
                    !sample.TryGetProperty("t", out var time) || time.ValueKind != JsonValueKind.Number ||
                    !time.TryGetInt64(out var updated) || updated <= latestTime || updated > now ||
                    !sample.TryGetProperty("u", out var values) || values.ValueKind != JsonValueKind.Object) continue;
                if (!values.TryGetProperty("fh", out _) && !values.TryGetProperty("sd", out _)) continue;
                latestTime = updated;
                latest = values;
            }
            if (latestTime == 0) return null;

            var limits = new List<QuotaLimit>(2);
            Append(limits, latest, "fh", "5-hour", 5 * 3600, latestTime, now);
            Append(limits, latest, "sd", "7-day", 7 * 86400, latestTime, now);
            return limits.Count == 0 ? null :
                new QuotaProvider("claude", "Claude", "Claude Desktop", limits, "Last saved reading",
                    latestTime, null, Source: Source);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { return null; }
    }

    private static void Append(List<QuotaLimit> limits, JsonElement usage, string key, string label, int seconds, long updated, long now)
    {
        if (now - updated >= seconds * 1000L || !usage.TryGetProperty(key, out var value) ||
            value.ValueKind != JsonValueKind.Number || !value.TryGetDouble(out var percent) ||
            !double.IsFinite(percent) || percent is < 0 or > 100) return;
        limits.Add(new(label, percent, null, seconds, percent >= 95 ? "critical" : percent >= 80 ? "warning" : "normal"));
    }
}
