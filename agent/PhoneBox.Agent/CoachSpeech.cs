using System.Net.Http.Headers;
using System.Text.Json;

namespace PhoneBox.Agent;

/// <summary>The Call coach's calls to its OpenAI-compatible speech server. One try each, no redirects, nothing logged but
/// the kind of a failure.</summary>
internal sealed class CoachSpeech(HttpMessageHandler? handler = null) : IDisposable
{
    private readonly HttpClient _http = Client(handler);

    private static HttpClient Client(HttpMessageHandler? handler)
    {
        var http = new HttpClient(handler ?? Handler()) { Timeout = TimeSpan.FromSeconds(30), MaxResponseContentBufferSize = 256 * 1024 };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("PhoneBox/" + AppPaths.Version);
        return http;
    }

    /// <summary>A server that counts as on this network by its name (<see cref="CoachConfig.IsOnline"/>) is reached only at an
    /// address on it: "speech" or a Tailscale Funnel name can lead to the internet, which the phone would not have said.</summary>
    internal static SocketsHttpHandler Handler(Func<string, CancellationToken, Task<System.Net.IPAddress[]>>? resolve = null) => new()
    {
        AllowAutoRedirect = false,
        UseCookies = false,
        UseProxy = false,
        ConnectTimeout = TimeSpan.FromSeconds(5),
        PooledConnectionLifetime = TimeSpan.FromMinutes(5),
        ConnectCallback = async (ctx, ct) =>
        {
            var host = ctx.DnsEndPoint.Host;
            resolve ??= System.Net.Dns.GetHostAddressesAsync;
            var addresses = System.Net.IPAddress.TryParse(host, out var literal) ? [literal] : await resolve(host, ct);
            if (GiteaConfig.LocalAddress(host)) addresses = [.. addresses.Where(a => KlipperConfig.IsLocal(a) || FeedHttp.IsPrivate(a))]; // the second for Tailscale
            if (addresses.Length == 0) throw new HttpRequestException("no address for the speech server");
            var socket = new System.Net.Sockets.Socket(System.Net.Sockets.SocketType.Stream, System.Net.Sockets.ProtocolType.Tcp) { NoDelay = true };
            try
            {
                await socket.ConnectAsync(addresses, ctx.DnsEndPoint.Port, ct);
                return new System.Net.Sockets.NetworkStream(socket, ownsSocket: true);
            }
            catch { socket.Dispose(); throw; }
        },
    };

    public void Dispose() => _http.Dispose();

    /// <summary>"http://host" and "https://host/v1" both work: "/v1" is added only to an address without a path.</summary>
    internal static Uri Endpoint(string url, string path) =>
        new(url.TrimEnd('/') + (new Uri(url).AbsolutePath == "/" ? "/v1/" : "/") + path);

    public async Task<string> Transcribe(CoachConfig c, string? language, byte[] wav, CancellationToken ct)
    {
        using var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(wav);
        file.Headers.ContentType = new MediaTypeHeaderValue("audio/wav");
        form.Add(file, "file", "speech.wav");
        form.Add(new StringContent(c.SpeechModel.Length > 0 ? c.SpeechModel : "whisper-1"), "model");
        form.Add(new StringContent("json"), "response_format");
        if (!string.IsNullOrWhiteSpace(language)) form.Add(new StringContent(language.Trim()), "language");
        using var answer = await Send(Endpoint(c.SpeechUrl, "audio/transcriptions"), c.SpeechKey, form, ct);
        if (answer.RootElement.ValueKind != JsonValueKind.Object) throw new CoachException("answer");
        return Said(answer.RootElement.TryGetProperty("text", out var t) && t.ValueKind == JsonValueKind.String ? t.GetString() : null);
    }

    /// <summary>One line; "" for what a speech model writes when nobody speaks, such as "[BLANK_AUDIO]" or "(music)".</summary>
    internal static string Said(string? text)
    {
        var line = Dictation.Clean(text);
        var words = System.Text.RegularExpressions.Regex.Replace(line, @"\[[^\]]*\]|\([^)]*\)|\*[^*]*\*|[♪♫]", "");
        return words.Any(char.IsLetterOrDigit) ? Dictation.Clean(words) : "";
    }

    private async Task<JsonDocument> Send(Uri url, string? key, HttpContent content, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, url) { Content = content };
        if (key is not null) request.Headers.TryAddWithoutValidation("Authorization", "Bearer " + key);
        try
        {
            using var response = await _http.SendAsync(request, ct);
            if (!response.IsSuccessStatusCode) throw new CoachException((int)response.StatusCode is 401 or 403 ? "key" : (int)response.StatusCode == 429 ? "limit" : "status");
            return JsonDocument.Parse(await response.Content.ReadAsByteArrayAsync(ct));
        }
        catch (JsonException) { throw new CoachException("answer"); }
        catch (HttpRequestException) { throw new CoachException("unreachable"); }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw new CoachException("slow"); }
    }
}

/// <summary>Why the server gave nothing: key, limit, status, answer, unreachable or slow.</summary>
internal sealed class CoachException(string kind) : Exception(kind)
{
    public string Kind => Message;
}
