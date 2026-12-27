using System.Diagnostics;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace PhoneBox.Agent;

/// <summary>
/// Watches active Spotify Connect playback via the local Spotify sidecar (e.g. Spotify playing on the user's iPhone
/// or controlled from the PWA) so Android Now Playing, Lyrics, Canvas, and media controls follow it seamlessly when
/// the PC itself is not playing audio.
/// </summary>
public sealed class SpotifyRemoteMonitor(ILogger<SpotifyRemoteMonitor> log) : BackgroundService
{
    internal const int FirstArtId = 1_800_000_000;
    internal const string SourceTag = "spotify-remote";
    private const string Origin = "http://127.0.0.1:18767";

    private static readonly HttpClient Client = new(new HttpClientHandler
    {
        UseProxy = false, AllowAutoRedirect = false, UseCookies = false,
    }) { Timeout = TimeSpan.FromSeconds(4), MaxResponseContentBufferSize = 4 * 1024 * 1024 };

    private volatile MediaSnapshot? _snap;
    private readonly object _artLock = new();
    private string? _artUrl;
    private int _artId = FirstArtId;
    private AlbumArt? _art;
    private string? _activeDeviceId;

    public MediaSnapshot? Peek() => _snap;

    public AlbumArt? Art(int id)
    {
        lock (_artLock) return _art is not null && id == _artId ? _art : null;
    }

    private static async Task<string?> ReadKeyAsync(CancellationToken ct)
    {
        var keyFile = Path.Combine(AppPaths.LocalDir, "spotify-panel.key");
        if (!File.Exists(keyFile)) return null;
        try
        {
            var key = (await File.ReadAllTextAsync(keyFile, ct)).Trim();
            return Regex.IsMatch(key, @"\A[a-f0-9]{48}\z") ? key : null;
        }
        catch { return null; }
    }

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            var delayMs = 3000;
            try
            {
                var key = await ReadKeyAsync(ct);
                if (key is null)
                {
                    Clear();
                    delayMs = 8000;
                }
                else
                {
                    await PollOnceAsync(key, ct);
                    delayMs = _snap is { Playing: true } ? 2000 : 3500;
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { break; }
            catch (Exception ex)
            {
                log.LogDebug("spotify-remote: {Msg}", ex.Message);
                Clear();
                delayMs = 5000;
            }
            await Task.Delay(delayMs, ct);
        }
    }

    private void Clear()
    {
        var prev = _snap;
        _snap = null;
        _activeDeviceId = null;
        if (prev is not null) StateSignal.Poke();
    }

    private async Task PollOnceAsync(string key, CancellationToken ct)
    {
        using var reply = await Client.GetAsync($"{Origin}/{key}/player", ct);
        if (!reply.IsSuccessStatusCode) { Clear(); return; }
        using var doc = await JsonDocument.ParseAsync(await reply.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
        var root = doc.RootElement;
        if (!root.TryGetProperty("track", out var track) || track.ValueKind != JsonValueKind.Object)
        {
            Clear();
            return;
        }
        var title = track.TryGetProperty("name", out var nEl) ? nEl.GetString() ?? "" : "";
        if (string.IsNullOrWhiteSpace(title)) { Clear(); return; }
        var artist = track.TryGetProperty("artist", out var aEl) ? aEl.GetString() ?? "" : "";
        var playing = root.TryGetProperty("isPlaying", out var pEl) && pEl.ValueKind == JsonValueKind.True;
        var posMs = root.TryGetProperty("progressMs", out var posEl) && posEl.TryGetInt64(out var p) ? Math.Max(0, p) : 0;
        var durMs = root.TryGetProperty("durationMs", out var durEl) && durEl.TryGetInt64(out var d) ? Math.Max(0, d) : 0;
        if (durMs <= 0 && track.TryGetProperty("durationMs", out var tdEl) && tdEl.TryGetInt64(out var td)) durMs = Math.Max(0, td);

        string deviceName = "";
        string? deviceId = null;
        if (root.TryGetProperty("activeDevice", out var dev) && dev.ValueKind == JsonValueKind.Object)
        {
            deviceName = dev.TryGetProperty("name", out var dn) ? dn.GetString() ?? "" : "";
            deviceId = dev.TryGetProperty("id", out var di) ? di.GetString() : null;
        }
        _activeDeviceId = deviceId;

        var imgPath = track.TryGetProperty("image", out var imEl) ? imEl.GetString() ?? "" : "";
        var artId = await EnsureArtAsync(key, imgPath, ct);

        var appLabel = string.IsNullOrWhiteSpace(deviceName) ? "Spotify" : $"Spotify · {deviceName}";
        var next = new MediaSnapshot(appLabel, title, artist, "", playing, posMs, durMs, artId, CanSeek: durMs > 0)
        {
            SampledAt = Stopwatch.GetTimestamp(),
            SourceId = SourceTag,
        };
        var before = _snap;
        _snap = next;
        if (StateSignal.MediaChanged(before, next)) StateSignal.Poke();
    }

    private async Task<int> EnsureArtAsync(string key, string imgPath, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(imgPath)) return 0;
        var url = imgPath.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || imgPath.StartsWith("https://", StringComparison.OrdinalIgnoreCase)
            ? imgPath
            : $"{Origin}/{key}/{imgPath.TrimStart('/')}";
        lock (_artLock)
        {
            if (string.Equals(_artUrl, url, StringComparison.Ordinal) && _art is not null)
                return _artId;
        }
        try
        {
            using var resp = await Client.GetAsync(url, ct);
            if (!resp.IsSuccessStatusCode) return 0;
            var mime = resp.Content.Headers.ContentType?.MediaType ?? "image/jpeg";
            if (!mime.StartsWith("image/", StringComparison.OrdinalIgnoreCase)) return 0;
            var bytes = await resp.Content.ReadAsByteArrayAsync(ct);
            if (bytes.Length == 0) return 0;
            lock (_artLock)
            {
                _artUrl = url;
                _artId++;
                _art = new AlbumArt(bytes, mime);
                return _artId;
            }
        }
        catch { return 0; }
    }

    public async Task<bool> ControlAsync(string action, long? ms, CancellationToken ct)
    {
        var key = await ReadKeyAsync(ct);
        if (key is null) return false;
        var cur = _snap;
        var spAction = action switch
        {
            "playpause" => cur?.Playing == true ? "pause" : "play",
            "play" => "play",
            "pause" => "pause",
            "next" => "next",
            "prev" => "previous",
            "seek" => "seek",
            _ => null,
        };
        if (spAction is null) return false;
        object payload = spAction == "seek"
            ? new { action = "seek", value = Math.Max(0, ms ?? 0), deviceId = _activeDeviceId }
            : new { action = spAction, deviceId = _activeDeviceId };
        using var req = new HttpRequestMessage(HttpMethod.Post, $"{Origin}/{key}/player/control");
        req.Headers.Add("Origin", Origin);
        req.Headers.Add("X-PhoneBox", "library");
        req.Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json");
        try
        {
            using var reply = await Client.SendAsync(req, ct);
            if (!reply.IsSuccessStatusCode) return false;
            _ = Task.Run(async () =>
            {
                try { await Task.Delay(350, CancellationToken.None); await PollOnceAsync(key, CancellationToken.None); }
                catch { }
            });
            return true;
        }
        catch { return false; }
    }
}
