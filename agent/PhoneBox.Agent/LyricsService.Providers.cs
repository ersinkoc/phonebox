using System.Globalization;
using System.Text.Json;
using System.Xml;
using System.Xml.Linq;

namespace PhoneBox.Agent;

public sealed partial class LyricsService
{
    private readonly Dictionary<string, long> _providerRetry = new();

    private async Task<LyricsResult?> AdditionalLyrics(string title, string artist, string album, int seconds, bool wordSync)
    {
        var song = Uri.EscapeDataString(title);
        var singer = Uri.EscapeDataString(FirstArtist(artist));
        var urls = new[]
        {
            $"https://lyricsplus.binimum.org/v2/lyrics/get?title={song}&artist={singer}&duration={seconds}",
            $"https://api.betterlyrics.org/getLyrics?s={song}&a={singer}&al={Uri.EscapeDataString(album)}&d={seconds}"
        };
        foreach (var url in urls.Where(u => u.Contains("lyricsplus.binimum.org/") == wordSync))
        {
            var host = new Uri(url).Host;
            lock (_gate) if (_providerRetry.GetValueOrDefault(host) > _clock()) continue;
            try
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                using var response = await _http.GetAsync(url, timeout.Token);
                if ((int)response.StatusCode is 401 or 404) continue;
                if (!response.IsSuccessStatusCode)
                {
                    var wait = response.Headers.RetryAfter?.Delta ?? TimeSpan.FromMinutes(1);
                    lock (_gate) _providerRetry[host] = _clock() + (long)wait.TotalMilliseconds;
                    continue;
                }
                using var json = JsonDocument.Parse(await response.Content.ReadAsStringAsync(timeout.Token));
                var root = json.RootElement;
                if (root.ValueKind != JsonValueKind.Object) continue;
                var plus = host == "lyricsplus.binimum.org";
                var lines = new List<string>();
                var timings = new List<LyricCue[]>();
                void Add(double ms, string? line)
                {
                    if (!double.IsFinite(ms) || ms < 0 || ms > (seconds > 0 ? seconds + 10 : 86400) * 1000L
                        || string.IsNullOrWhiteSpace(line)) return;
                    var text = line.Trim().Replace('\r', ' ').Replace('\n', ' ');
                    lines.Add(FormattableString.Invariant($"[{(int)(ms/60000):00}:{ms/1000%60:00.00}]{text}"));
                }
                if (plus && root.TryGetProperty("lyrics", out var rows) && rows.ValueKind == JsonValueKind.Array)
                {
                    foreach (var row in rows.EnumerateArray())
                        if (row.TryGetProperty("time", out var time) && time.TryGetDouble(out var ms)
                            && row.TryGetProperty("text", out var text))
                        {
                            var before = lines.Count;
                            Add(ms, text.GetString());
                            if (before == lines.Count) continue;
                            var cues = new List<LyricCue>();
                            if (row.TryGetProperty("syllabus", out var parts) && parts.ValueKind == JsonValueKind.Array)
                                foreach (var part in parts.EnumerateArray())
                                    if (part.TryGetProperty("time", out var start) && start.TryGetInt64(out var at)
                                        && part.TryGetProperty("text", out var token) && token.GetString() is string value)
                                        cues.Add(new LyricCue(at, value));
                            timings.Add(cues.ToArray());
                        }
                }
                else if (!plus && root.TryGetProperty("ttml", out var payload) && payload.GetString() is string xml)
                {
                    using var reader = XmlReader.Create(new StringReader(xml), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
                    var document = XDocument.Load(reader, LoadOptions.PreserveWhitespace);
                    foreach (var p in document.Descendants().Where(e => e.Name.LocalName == "p"))
                    {
                        var stamp = (string?)p.Attribute("begin");
                        if (stamp is null) continue;
                        var parts = stamp.TrimEnd('s').Split(':');
                        double elapsed = 0;
                        foreach (var part in parts)
                        {
                            if (!double.TryParse(part, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var value))
                            { elapsed = double.NaN; break; }
                            elapsed = elapsed * 60 + value;
                        }
                        Add(elapsed * 1000, p.Value);
                    }
                }
                if (lines.Count > 0) return new LyricsResult("ok", Synced: string.Join('\n', lines), Source: plus ? "LyricsPlus" : "Better Lyrics", Cues: plus ? timings : null);
            }
            catch (Exception ex) when (ex is OperationCanceledException or HttpRequestException or JsonException or XmlException or IOException or InvalidOperationException)
            {
                lock (_gate) _providerRetry[host] = _clock() + 30000;
                _log.LogInformation("Lyrics provider {Host} failed ({Kind})", host, ex.GetType().Name);
            }
        }
        return null;
    }
}
