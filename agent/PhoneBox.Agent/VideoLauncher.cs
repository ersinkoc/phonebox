using System.Diagnostics;
#if WINDOWS
using Microsoft.Win32;
#endif

namespace PhoneBox.Agent;

/// <summary>
/// Launches a video history entry (web URL or local video file) on the host PC immediately at the
/// saved timestamp, using site-specific URL timestamps, player CLI flags, and an auto-seek fallback.
/// </summary>
public sealed class VideoLauncher(VideoProgressStore progress, ILogger<VideoLauncher>? log = null)
{
    public sealed record LaunchResult(bool Ok, string? Target = null, long PosMs = 0, string? Method = null, string? Error = null);

    private static readonly HashSet<string> BlockedExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".exe", ".bat", ".cmd", ".ps1", ".vbs", ".msi", ".com", ".scr", ".lnk", ".pif", ".reg", ".wsf", ".hta",
    };

    /// <summary>
    /// Validates an HTTP(S) URL and injects a start timestamp parameter when the site supports it.
    /// Returns null for unsafe or invalid URLs.
    /// </summary>
    public static string? BuildTimestampedUrl(string? rawUrl, long posMs)
    {
        if (string.IsNullOrWhiteSpace(rawUrl)) return null;
        if (!Uri.TryCreate(rawUrl.Trim(), UriKind.Absolute, out var uri)) return null;
        if (uri.Scheme is not ("http" or "https")) return null;

        var posSec = (int)Math.Max(0, posMs / 1000);
        if (posSec <= 0) return uri.AbsoluteUri;

        var host = uri.Host.ToLowerInvariant();
        var path = uri.AbsolutePath;
        var pathLower = path.ToLowerInvariant();

        // YouTube (skip /shorts/).
        if (host is "youtube.com" or "www.youtube.com" or "m.youtube.com" or "youtu.be")
        {
            if (pathLower.StartsWith("/shorts/", StringComparison.Ordinal))
                return uri.AbsoluteUri;
            return SetQueryParam(uri, ["t", "start"], "t", $"{posSec}s");
        }

        // Twitch VODs.
        if ((host == "twitch.tv" || host.EndsWith(".twitch.tv", StringComparison.Ordinal))
            && pathLower.StartsWith("/videos/", StringComparison.Ordinal))
        {
            var ts = TimeSpan.FromSeconds(posSec);
            var formatted = $"{(int)ts.TotalHours}h{ts.Minutes}m{ts.Seconds}s";
            return SetQueryParam(uri, ["t"], "t", formatted);
        }

        // Vimeo uses fragment #t=XXs.
        if (host == "vimeo.com" || host.EndsWith(".vimeo.com", StringComparison.Ordinal))
        {
            var ub = new UriBuilder(uri) { Fragment = $"t={posSec}s" };
            return ub.Uri.AbsoluteUri;
        }

        // Dailymotion uses start=XX.
        if ((host == "dailymotion.com" || host.EndsWith(".dailymotion.com", StringComparison.Ordinal))
            && pathLower.StartsWith("/video/", StringComparison.Ordinal))
        {
            return SetQueryParam(uri, ["start"], "start", posSec.ToString());
        }

        // Bilibili uses t=XX.
        if ((host == "bilibili.com" || host.EndsWith(".bilibili.com", StringComparison.Ordinal))
            && pathLower.StartsWith("/video/", StringComparison.Ordinal))
        {
            return SetQueryParam(uri, ["t"], "t", posSec.ToString());
        }

        // Generic URLs are returned unchanged; auto-seek handles jumping once playback starts.
        return uri.AbsoluteUri;
    }

    private static string SetQueryParam(Uri uri, string[] removeKeys, string key, string value)
    {
        var rawQuery = uri.Query.TrimStart('?');
        var parts = new List<string>();
        if (rawQuery.Length > 0)
        {
            var removeSet = new HashSet<string>(removeKeys, StringComparer.OrdinalIgnoreCase);
            foreach (var part in rawQuery.Split('&', StringSplitOptions.RemoveEmptyEntries))
            {
                var eq = part.IndexOf('=');
                var name = eq >= 0 ? Uri.UnescapeDataString(part[..eq]) : Uri.UnescapeDataString(part);
                if (!removeSet.Contains(name))
                    parts.Add(part);
            }
        }
        parts.Add($"{Uri.EscapeDataString(key)}={Uri.EscapeDataString(value)}");
        var ub = new UriBuilder(uri) { Query = string.Join('&', parts) };
        return ub.Uri.AbsoluteUri;
    }

    /// <summary>
    /// Builds player executable name and timestamped launch arguments for supported local video players.
    /// Rejects executable/script file extensions for safety.
    /// </summary>
    public static (string ExeName, string Args)? BuildLocalPlayerArgs(string filePath, string? app, long posMs)
    {
        if (string.IsNullOrWhiteSpace(filePath) || IsBlockedFile(filePath)) return null;
        if (posMs < 1_000) return null;

        var clean = filePath.Trim().Trim('"');
        var posSec = Math.Max(1, (int)(posMs / 1000));
        var ts = TimeSpan.FromSeconds(posSec);
        var hhmmss = $"{(int)ts.TotalHours:D2}:{ts.Minutes:D2}:{ts.Seconds:D2}";

        return (app ?? "").Trim() switch
        {
            "VLC" => ("vlc.exe", $"--start-time={posSec} \"{clean}\""),
            "mpv" => ("mpv.exe", $"--start={posSec} \"{clean}\""),
            "MPC-HC" => ("mpc-hc64.exe", $"\"{clean}\" /start {posMs}"),
            "MPC-BE" => ("mpc-be64.exe", $"\"{clean}\" /start {posMs}"),
            "PotPlayer" => ("PotPlayerMini64.exe", $"\"{clean}\" /seek={hhmmss}"),
            _ => null,
        };
    }

    private static bool IsBlockedFile(string path)
    {
        try { return BlockedExtensions.Contains(Path.GetExtension(path.Trim().Trim('"'))); }
        catch { return true; }
    }

    public LaunchResult Open(VideoProgressStore.Entry entry, bool fromStart = false)
    {
        if (string.IsNullOrWhiteSpace(entry.SourcePath))
            return new LaunchResult(false, Error: "No saved file path or URL for this video.");

        var targetPosMs = (fromStart || entry.Completed) ? 0L : Math.Max(0L, entry.PosMs);
        var raw = entry.SourcePath.Trim();
        var isUrl = string.Equals(entry.SourceKind, "url", StringComparison.OrdinalIgnoreCase)
            || raw.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
            || raw.StartsWith("https://", StringComparison.OrdinalIgnoreCase);

        if (isUrl)
        {
            var targetUrl = BuildTimestampedUrl(raw, targetPosMs);
            if (targetUrl is null)
                return new LaunchResult(false, Error: "Invalid or unsupported URL.");

            if (targetPosMs >= 5_000)
                progress.ArmAutoSeek(entry.Key, entry.Title, targetPosMs);

            try
            {
                Process.Start(new ProcessStartInfo(targetUrl) { UseShellExecute = true });
                return new LaunchResult(true, Target: targetUrl, PosMs: targetPosMs, Method: "url");
            }
            catch (Exception ex)
            {
                log?.LogWarning("video-open url failed: {Msg}", ex.Message);
                return new LaunchResult(false, Error: ex.Message);
            }
        }

        // Local file launch.
        if (IsBlockedFile(raw))
            return new LaunchResult(false, Error: "Refusing to launch executable file type.");
        if (!File.Exists(raw))
            return new LaunchResult(false, Error: "File no longer exists on disk.");

        if (targetPosMs >= 5_000)
            progress.ArmAutoSeek(entry.Key, entry.Title, targetPosMs);

#if WINDOWS
        var spec = BuildLocalPlayerArgs(raw, entry.App, targetPosMs);
        if (spec is { } s)
        {
            var exePath = FindPlayerExe(s.ExeName);
            if (exePath is not null)
            {
                try
                {
                    Process.Start(new ProcessStartInfo(exePath, s.Args) { UseShellExecute = true });
                    return new LaunchResult(true, Target: raw, PosMs: targetPosMs, Method: s.ExeName);
                }
                catch (Exception ex)
                {
                    log?.LogDebug("player launch via {Exe} failed, falling back: {Msg}", exePath, ex.Message);
                }
            }
        }
#endif

        try
        {
            Process.Start(new ProcessStartInfo(raw) { UseShellExecute = true });
            return new LaunchResult(true, Target: raw, PosMs: targetPosMs, Method: "default");
        }
        catch (Exception ex)
        {
            log?.LogWarning("video-open file failed: {Msg}", ex.Message);
            return new LaunchResult(false, Error: ex.Message);
        }
    }

#if WINDOWS
    private static string? FindPlayerExe(string exeName)
    {
        // 1. App Paths in registry (HKCU then HKLM).
        foreach (var root in new[] { Registry.CurrentUser, Registry.LocalMachine })
        {
            try
            {
                using var k = root.OpenSubKey($@"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\{exeName}");
                var val = k?.GetValue("") as string;
                if (!string.IsNullOrWhiteSpace(val))
                {
                    var clean = val.Trim().Trim('"');
                    if (File.Exists(clean)) return clean;
                }
            }
            catch { }
        }

        // 2. Standard Program Files locations.
        var pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        var pfx86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
        string[] candidates = exeName.ToLowerInvariant() switch
        {
            "vlc.exe" => [Path.Combine(pf, "VideoLAN", "VLC", "vlc.exe"), Path.Combine(pfx86, "VideoLAN", "VLC", "vlc.exe")],
            "mpv.exe" => [Path.Combine(pf, "mpv", "mpv.exe"), Path.Combine(pfx86, "mpv", "mpv.exe")],
            "mpc-hc64.exe" => [Path.Combine(pf, "MPC-HC", "mpc-hc64.exe"), Path.Combine(pfx86, "MPC-HC", "mpc-hc.exe")],
            "mpc-be64.exe" => [Path.Combine(pf, "MPC-BE x64", "mpc-be64.exe"), Path.Combine(pf, "MPC-BE", "mpc-be64.exe"), Path.Combine(pfx86, "MPC-BE", "mpc-be.exe")],
            "potplayermini64.exe" => [Path.Combine(pf, "DAUM", "PotPlayer", "PotPlayerMini64.exe"), Path.Combine(pfx86, "DAUM", "PotPlayer", "PotPlayerMini.exe")],
            _ => [],
        };
        foreach (var c in candidates)
            if (File.Exists(c)) return c;

        // 3. PATH environment variable.
        var pathEnv = Environment.GetEnvironmentVariable("PATH");
        if (!string.IsNullOrWhiteSpace(pathEnv))
        {
            foreach (var dir in pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
            {
                try
                {
                    var full = Path.Combine(dir.Trim(), exeName);
                    if (File.Exists(full)) return full;
                }
                catch { }
            }
        }

        return null;
    }
#endif
}
