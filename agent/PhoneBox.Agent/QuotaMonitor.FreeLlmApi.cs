using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace PhoneBox.Agent;

public sealed class FreeLlmApiConfig
{
    internal const string ProviderId = "freellmapi";
    internal const string InvalidAddressMessage = "Enter the FreeLLMAPI server address using loopback HTTP or HTTPS";

    public string BaseUrl { get; set; } = "http://127.0.0.1:31415";
    public string? ApiKey { get; set; }

    internal static Uri? UsageEndpoint(string? address)
    {
        address = address?.Trim();
        if (address is not { Length: > 0 and <= 2048 } || address.IndexOfAny(['\\', '?', '#']) >= 0 ||
            !Uri.TryCreate(address, UriKind.Absolute, out var uri) || uri.UserInfo.Length > 0 ||
            uri.AbsolutePath is not ("/" or "/v1" or "/v1/") ||
            (uri.Scheme != Uri.UriSchemeHttps && (uri.Scheme != Uri.UriSchemeHttp || !uri.IsLoopback)))
            return null;
        return new Uri(uri, "/v1/usage");
    }

    internal static string? NormalizeKey(string? key)
    {
        key = key?.Trim();
        return key is { Length: > 0 and <= 4096 } && key.All(c => c is > ' ' and <= '~') ? key : null;
    }

    internal static void Redact(JsonObject settings)
    {
        if (settings["freeLlmApi"] is not JsonObject proxy) return;
        var saved = proxy["apiKey"] is JsonValue value && value.TryGetValue<string>(out var key) && key.Length > 0;
        proxy.Remove("apiKey");
        proxy["apiKeySet"] = saved;
    }

    internal static bool KeepApiKey(AgentConfig? proposed, FreeLlmApiConfig stored)
    {
        if (proposed?.FreeLlmApi is not { ApiKey: null } proxy || stored.ApiKey is null ||
            UsageEndpoint(stored.BaseUrl) is not { } oldEndpoint || oldEndpoint != UsageEndpoint(proxy.BaseUrl))
            return false;
        proxy.ApiKey = stored.ApiKey;
        return true;
    }
}

public sealed partial class QuotaMonitor
{
    internal HttpMessageHandler? FreeLlmApiHandler { get; init; }

    private const long FreeLlmApiIntervalMs = 180_000;
    private const string FreeLlmApiName = "FreeLLMAPI";
    private HttpClient? _freeLlmApiHttp;
    private volatile QuotaProvider? _freeLlmApi;
    private (Uri? Endpoint, string? Key) _freeLlmApiTarget;
    private long _freeLlmApiNextAt;

    internal async Task FreeLlmApiTickAsync(long nowMs, CancellationToken ct)
    {
        var current = config?.Get();
        if (current?.ShowFreeLlmApiUsage() != true)
        {
            _freeLlmApi = null;
            _freeLlmApiTarget = default;
            _freeLlmApiNextAt = 0;
            return;
        }

        var settings = current.FreeLlmApi;
        var endpoint = FreeLlmApiConfig.UsageEndpoint(settings.BaseUrl);
        var key = settings.ApiKey;
        if (_freeLlmApiTarget != (endpoint, key))
        {
            _freeLlmApiTarget = (endpoint, key);
            _freeLlmApi = null;
            _freeLlmApiNextAt = 0;
        }
        if (endpoint is null || key is null)
        {
            FreeLlmApiError(endpoint is null ? FreeLlmApiConfig.InvalidAddressMessage : "Add a FreeLLMAPI unified proxy key in AI settings");
            return;
        }

        if (_freeLlmApiNextAt - nowMs is > 0 and <= FreeLlmApiIntervalMs) return;
        _freeLlmApiNextAt = nowMs + FreeLlmApiIntervalMs;
        var http = _freeLlmApiHttp ??= new HttpClient(FreeLlmApiHandler ?? new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            UseProxy = false,
            UseCookies = false,
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
        }) { Timeout = TimeSpan.FromSeconds(5), MaxResponseContentBufferSize = 1024 * 1024 };

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, endpoint);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
            using var response = await http.SendAsync(request, ct);
            if (!response.IsSuccessStatusCode)
            {
                FreeLlmApiError(response.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden
                    ? "FreeLLMAPI refused the unified proxy key"
                    : $"FreeLLMAPI usage returned HTTP {(int)response.StatusCode}");
                return;
            }
            await using var body = await response.Content.ReadAsStreamAsync(ct);
            using var document = await JsonDocument.ParseAsync(body, cancellationToken: ct);
            if (ReadMonthlyUsage(document.RootElement) is not { } usage)
            {
                FreeLlmApiError("FreeLLMAPI sent an unrecognized usage reply");
                return;
            }
            _freeLlmApi = new(FreeLlmApiConfig.ProviderId, FreeLlmApiName, usage.Month, [], null, nowMs, null, MonthlyUsage: usage);
        }
        catch (JsonException) { FreeLlmApiError("FreeLLMAPI sent an unrecognized usage reply"); }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { FreeLlmApiError("The FreeLLMAPI usage request timed out"); }
        catch (HttpRequestException) { FreeLlmApiError("Could not read usage from FreeLLMAPI"); }
    }

    private static MonthlyUsage? ReadMonthlyUsage(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object ||
            !root.TryGetProperty("month", out var month) || month.ValueKind != JsonValueKind.String ||
            !DateOnly.TryParseExact(month.GetString(), "yyyy-MM", CultureInfo.InvariantCulture, DateTimeStyles.None, out _) ||
            !root.TryGetProperty("resetsAt", out var reset) || reset.ValueKind != JsonValueKind.String || !reset.TryGetDateTimeOffset(out var resetsAt) ||
            !root.TryGetProperty("tokens", out var tokens) || tokens.ValueKind != JsonValueKind.Number || !tokens.TryGetInt64(out var tokenCount) || tokenCount < 0 ||
            !root.TryGetProperty("requests", out var requests) || requests.ValueKind != JsonValueKind.Number || !requests.TryGetInt64(out var requestCount) || requestCount < 0)
            return null;
        return new MonthlyUsage(month.GetString()!, resetsAt.ToUnixTimeMilliseconds(), tokenCount, requestCount);
    }

    private void FreeLlmApiError(string error) =>
        _freeLlmApi = _freeLlmApi is { } previous ? previous with { Error = error }
            : new(FreeLlmApiConfig.ProviderId, FreeLlmApiName, "", [], null, null, error);

    public override void Dispose()
    {
        base.Dispose();
        _freeLlmApiHttp?.Dispose();
    }
}
