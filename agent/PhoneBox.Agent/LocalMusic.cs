using System.Diagnostics;
using System.Text;

namespace PhoneBox.Agent;

public sealed record LocalTrack(int Index, string Name, string Folder);

/// <summary>
/// Local music widget (a queue without Spotify Premium): lists the audio files of the folder set in the widget and plays
/// them in the computer's default music player through a temporary playlist, so Now Playing shows and controls them.
/// "Play" starts at a track and continues with the rest of the folder; "Queue" collects tracks and "Play queue" plays
/// them in that order. Only files under the widget's folder can be played.
/// </summary>
public sealed class LocalMusic(ConfigStore config)
{
    internal static readonly string[] Extensions = [".mp3", ".flac", ".m4a", ".aac", ".wav", ".ogg", ".opus", ".wma"];
    internal const int MaxTracks = 1000;
    private readonly object _gate = new();
    private readonly List<int> _queue = [];
    private (string Folder, long At, List<string> Files) _cache = ("", 0, []);

    private WidgetConfig? Widget(string id) =>
        config.Get().Widgets(enabledPagesOnly: true).FirstOrDefault(w => w.Type == "local-music" && w.Id == id);

    internal static List<string> Scan(string folder)
    {
        if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder)) return [];
        var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, MaxRecursionDepth = 4 };
        return Directory.EnumerateFiles(folder, "*", options)
            .Where(f => Extensions.Contains(Path.GetExtension(f), StringComparer.OrdinalIgnoreCase))
            .OrderBy(f => f, StringComparer.OrdinalIgnoreCase).Take(MaxTracks).ToList();
    }

    private List<string> Files(string folder)
    {
        lock (_gate)
        {
            if (_cache.Folder == folder && Environment.TickCount64 - _cache.At < 60_000) return _cache.Files;
            _cache = (folder, Environment.TickCount64, Scan(folder));
            _queue.RemoveAll(i => i >= _cache.Files.Count);
            return _cache.Files;
        }
    }

    public object List(string widgetId)
    {
        var w = Widget(widgetId);
        var folder = Environment.ExpandEnvironmentVariables(w?.Str("folder") ?? "");
        if (w is null) return new { error = "Widget not found", tracks = Array.Empty<LocalTrack>(), queue = Array.Empty<int>() };
        if (folder.Length == 0) folder = Environment.GetFolderPath(Environment.SpecialFolder.MyMusic);
        var files = Files(folder);
        lock (_gate)
            return new
            {
                error = files.Count == 0 ? $"No music files in {folder}" : null,
                tracks = files.Select((f, i) => new LocalTrack(i, Path.GetFileNameWithoutExtension(f),
                    Path.GetFileName(Path.GetDirectoryName(f)) ?? "")).ToList(),
                queue = _queue.ToList(),
            };
    }

    /// <summary>play (from a track), queue (add a track), clear, playqueue, shuffle.</summary>
    public (bool Ok, string? Error) Act(string widgetId, string action, int? index)
    {
        var w = Widget(widgetId);
        if (w is null) return (false, "Widget not found");
        var folder = Environment.ExpandEnvironmentVariables(w.Str("folder") ?? "");
        if (folder.Length == 0) folder = Environment.GetFolderPath(Environment.SpecialFolder.MyMusic);
        var files = Files(folder);
        List<string> list;
        lock (_gate)
        {
            switch (action)
            {
                case "play" when index is >= 0 && index < files.Count:
                    list = files.Skip(index.Value).Concat(files.Take(index.Value)).ToList(); break;
                case "queue" when index is >= 0 && index < files.Count:
                    if (_queue.Count < 200) _queue.Add(index.Value);
                    return (true, null);
                case "clear":
                    _queue.Clear(); return (true, null);
                case "playqueue" when _queue.Count > 0:
                    list = _queue.Where(i => i < files.Count).Select(i => files[i]).ToList(); _queue.Clear(); break;
                case "shuffle" when files.Count > 0:
                    list = files.OrderBy(_ => Random.Shared.Next()).ToList(); break;
                default:
                    return (false, "Nothing to play");
            }
        }
        return Open(list);
    }

    internal static string Playlist(IEnumerable<string> files)
    {
        var sb = new StringBuilder("#EXTM3U\r\n");
        foreach (var f in files) sb.Append(f).Append("\r\n");
        return sb.ToString();
    }

    private static (bool, string?) Open(List<string> files)
    {
        if (files.Count == 0) return (false, "Nothing to play");
        try
        {
            var dir = Path.Combine(Path.GetTempPath(), "PhoneBox");
            Directory.CreateDirectory(dir);
            var path = Path.Combine(dir, "phonebox-queue.m3u8");
            File.WriteAllText(path, Playlist(files), new UTF8Encoding(false));
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true })?.Dispose();
            return (true, null);
        }
        catch (Exception ex) { return (false, ex.Message); }
    }
}
