using System.Text;

namespace PhoneBox.Agent;

/// <summary>
/// The settings file of a first run. One file, config.default.json, holds it for all three systems: lines that are for some of
/// them only stand between "//@only windows" (or "//@only windows macos") and "//@end", each on a line of its own.
/// </summary>
internal static class DefaultSettings
{
    internal static readonly string[] Platforms = ["windows", "linux", "macos"];

    internal static string Platform => OperatingSystem.IsMacOS() ? "macos" : OperatingSystem.IsLinux() ? "linux" : "windows";

    /// <summary>The default settings of <paramref name="platform"/>, comments included and without the marks.</summary>
    internal static string For(string platform)
    {
        using var reader = new StreamReader(AppPaths.Resource("config.default.json")!);
        return Pick(reader.ReadToEnd(), platform);
    }

    /// <summary>The same as UTF-8, for what reads settings from a stream.</summary>
    internal static Stream Open(string platform) => new MemoryStream(Encoding.UTF8.GetBytes(For(platform)));

    /// <summary>Throws on a mark that is not understood: a default file that says something else than it means is a build mistake.</summary>
    internal static string Pick(string text, string platform)
    {
        if (!Platforms.Contains(platform)) throw new ArgumentException($"unknown platform '{platform}'", nameof(platform));
        var kept = new List<string>();
        string[]? only = null;
        foreach (var line in text.Split('\n'))
        {
            var mark = line.Trim();
            if (!mark.StartsWith("//@", StringComparison.Ordinal))
            {
                if (only is null || only.Contains(platform)) kept.Add(line);
            }
            else if (mark == "//@end" && only is not null) only = null;
            else if (mark.StartsWith("//@only ", StringComparison.Ordinal) && only is null
                && mark["//@only ".Length..].Split(' ') is var names && names.All(Platforms.Contains)) only = names;
            else throw new FormatException($"config.default.json: '{mark}' is not expected here");
        }
        return only is null ? string.Join('\n', kept) : throw new FormatException("config.default.json: an //@only without its //@end");
    }
}
