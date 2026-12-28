using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace PhoneBox.Agent;

/// <summary>
/// Google Colab status on the panel: the subscription tier and the runtimes assigned to the account,
/// from the official colaboratory.googleapis.com API. The OAuth credentials (client id, refresh token)
/// stay on this computer, exactly like Spotify's: the user signs in once from desktop settings and the
/// agent refreshes the token itself afterwards. The API reports the tier and assigned runtimes, not a
/// numeric GPU-hours quota — Google publishes no per-user usage endpoint — so the widget shows what
/// the platform answers and says nothing it does not have.
/// </summary>
public sealed class ColabControl : IDisposable
{
    private sealed record Token(string ClientId, string Access, string Refresh, long Expires);
    private sealed record Pending(string State, string Verifier, string ClientId, long Expires);

    private const string Scope = "https://www.googleapis.com/auth/colaboratory";
    private const string AuthEndpoint = "https://accounts.google.com/o/oauth2/v2/auth";
    private const string TokenEndpoint = "https://oauth2.googleapis.com/token";
    private const string ApiBase = "https://colaboratory.googleapis.com/v1beta";

    private readonly ConfigStore _config;
    private readonly AgentEndpoint _endpoint;
    private readonly HttpClient _http;
    private readonly SemaphoreSlim _tokenGate = new(1, 1);
    private readonly Lock _gate = new();
    private Pending? _pending;
    private Token? _token;
    // Bumped by Disconnect: a sign-in whose exchange was in flight must not save after the user disconnected
    private long _generation;
    // a snapshot is reused for a short while: the widget polls, and Google answers in about a second
    private long _readAt;
    private JsonObject? _snapshot;
    private long _retryAt;

    private string CredentialPath => _config.Path + ".colab.json";
    public string RedirectUri => $"http://127.0.0.1:{_endpoint.Port}/api/controls/colab/callback";
    private long Now => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
    private static string Base64(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    public ColabControl(ConfigStore config, AgentEndpoint endpoint) : this(config, endpoint,
        new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(8) }) { }

    internal ColabControl(ConfigStore config, AgentEndpoint endpoint, HttpClient http)
    {
        _config = config; _endpoint = endpoint; _http = http;
    }

    /// <summary>Starts a sign-in: builds the consent URL with a PKCE verifier and a state the callback must
    /// carry back. The user opens it on any browser; the redirect lands on this computer's loopback.</summary>
    public string Begin()
    {
        var client = _config.Get().Controls.ColabClientId;
        if (string.IsNullOrWhiteSpace(client) || client.Length > 128) throw new InvalidOperationException("Save a Google OAuth Client ID in desktop settings first");
        var pending = new Pending(Base64(RandomNumberGenerator.GetBytes(32)), Base64(RandomNumberGenerator.GetBytes(48)), client, Now + 600_000);
        lock (_gate) _pending = pending;
        var query = new[]
        {
            ("client_id", pending.ClientId),
            ("redirect_uri", RedirectUri),
            ("response_type", "code"),
            ("scope", Scope),
            ("state", pending.State),
            ("code_challenge_method", "S256"),
            ("code_challenge", Base64(SHA256.HashData(Encoding.ASCII.GetBytes(pending.Verifier)))),
            ("access_type", "offline"),
            ("prompt", "consent"),
        };
        return AuthEndpoint + "?" + string.Join('&', query.Select(p => Uri.EscapeDataString(p.Item1) + "=" + Uri.EscapeDataString(p.Item2)));
    }

    /// <summary>The callback is allowed without a pairing key only while a sign-in this computer started is
    /// still pending and carries the same state (the same rule the Spotify callback follows).</summary>
    public bool HasPendingState(string? state)
    {
        lock (_gate) return !string.IsNullOrEmpty(state) && _pending is { } pending
            && pending.Expires > Now && CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(state), Encoding.UTF8.GetBytes(pending.State));
    }

    /// <summary>Exchanges the code the callback brought for tokens and saves them. False when the state does
    /// not match a pending sign-in, or Google refused the exchange.</summary>
    public async Task<bool> Complete(string? state, string? code, CancellationToken ct)
    {
        Pending pending;
        long generation;
        lock (_gate)
        {
            if (!HasPendingState(state) || string.IsNullOrEmpty(code) || code.Length > 4096) return false;
            pending = _pending!; _pending = null;
            generation = _generation;
        }
        if (pending.ClientId != (_config.Get().Controls.ColabClientId ?? "")) return false;
        try
        {
            var token = await TokenRequest(new()
            {
                ["client_id"] = pending.ClientId,
                ["grant_type"] = "authorization_code",
                ["code"] = code,
                ["redirect_uri"] = RedirectUri,
                ["code_verifier"] = pending.Verifier,
            }, ct);
            // A disconnect that landed while the exchange was in flight wins: the connection stays off, and
            // the sign-in in flight must not bring the credential file back. The cached "not connected"
            // answer must not outlive the sign-in either.
            lock (_gate)
            {
                if (_generation != generation) return false;
                _snapshot = null;
                _retryAt = 0;
            }
            await SaveAsync(token, ct);
            return true;
        }
        catch (Exception ex) when (ex is IOException or HttpRequestException or TaskCanceledException)
        {
            return false;
        }
    }

    /// <summary>What the panel shows: connected, the subscription tier, and the runtimes assigned. Errors are
    /// reported as text, never thrown: a sign-in that expired says so and points at desktop settings.</summary>
    public async Task<JsonObject> Snapshot(CancellationToken ct)
    {
        lock (_gate)
        {
            if (_snapshot is not null && Now - _readAt < 20_000) return _snapshot;
            if (Now < _retryAt) return _snapshot ?? new JsonObject { ["connected"] = false, ["error"] = "retry later" };
        }
        var json = new JsonObject();
        try
        {
            var access = await Access(false, ct);
            if (access is null)
            {
                Publish(new JsonObject { ["connected"] = false, ["error"] = "Connect Colab in desktop settings" });
                return (JsonObject)_snapshot!;
            }
            var subscription = await GetAsync($"{ApiBase}/subscription", access, ct);
            var runtimes = await GetAsync($"{ApiBase}/runtimes", access, ct);
            json["connected"] = true;
            json["tier"] = subscription?["tier"]?.GetValue<string>() ?? "SUBSCRIPTION_TIER_UNSPECIFIED";
            var list = new JsonArray();
            if (runtimes?["runtimes"] is JsonArray assigned)
                foreach (var runtime in assigned.OfType<JsonObject>())
                {
                    var spec = runtime["runtimeSpec"] as JsonObject;
                    // the API names the variant VARIANT_GPU and friends; the panel's labels are the bare names
                    var variant = spec?["variant"]?.GetValue<string>();
                    if (variant?.StartsWith("VARIANT_", StringComparison.Ordinal) == true) variant = variant["VARIANT_".Length..];
                    var item = new JsonObject { ["accelerator"] = spec?["accelerator"]?.GetValue<string>(), ["variant"] = variant };
                    list.Add(item);
                }
            json["runtimes"] = list;
            Publish(json);
        }
        catch (Exception ex) when (ex is IOException or HttpRequestException or TaskCanceledException or JsonException)
        {
            // a refusal that is not a missing sign-in (Google down, API disabled): try again after a minute
            lock (_gate) _retryAt = Now + 60_000;
            json["connected"] = true;
            json["error"] = ex is IOException { Message: var m } && m.Contains("reconnect") ? "Connect Colab in desktop settings" : "Google did not answer";
            Publish(json);
        }
        return (JsonObject)_snapshot!;
    }

    private void Publish(JsonObject json)
    {
        lock (_gate) { _snapshot = json; _readAt = Now; }
    }

    /// <summary>The access token, refreshed when it has expired; null when no sign-in is saved.</summary>
    private async Task<string?> Access(bool force, CancellationToken ct)
    {
        await _tokenGate.WaitAsync(ct);
        try
        {
            var token = _token ?? Load();
            if (token is null || string.IsNullOrEmpty(token.Refresh)) return null;
            if (!force && token.Expires > Now + 60_000) return token.Access;
            var refreshed = await TokenRequest(new()
            {
                ["client_id"] = token.ClientId,
                ["grant_type"] = "refresh_token",
                ["refresh_token"] = token.Refresh,
            }, ct);
            // This method already holds the gate: SaveAsync would wait on it forever. WriteCredential is the
            // same write without the second acquisition.
            WriteCredential(refreshed);
            return refreshed.Access;
        }
        finally
        {
            _tokenGate.Release();
        }
    }

    private async Task<Token> TokenRequest(Dictionary<string, string> fields, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, TokenEndpoint) { Content = new FormUrlEncodedContent(fields) };
        using var response = await _http.SendAsync(request, ct);
        if (!response.IsSuccessStatusCode)
            throw new IOException("Google refused the token (" + (int)response.StatusCode + "); reconnect from desktop settings");
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
        var root = doc.RootElement;
        var access = root.TryGetProperty("access_token", out var a) && a.ValueKind == JsonValueKind.String ? a.GetString() : null;
        if (string.IsNullOrWhiteSpace(access)) throw new IOException("Google returned no access token");
        var refresh = root.TryGetProperty("refresh_token", out var r) && r.ValueKind == JsonValueKind.String && r.GetString() is { Length: > 0 } next ? next : _token?.Refresh ?? "";
        var seconds = root.TryGetProperty("expires_in", out var e) && e.TryGetInt32(out var value) ? Math.Clamp(value, 30, 86_400) : 3600;
        var client = _config.Get().Controls.ColabClientId ?? "";
        return new Token(client, access!, refresh, Now + seconds * 1000L);
    }

    private async Task<JsonObject?> GetAsync(string url, string access, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", access);
        using var response = await _http.SendAsync(request, ct);
        if (!response.IsSuccessStatusCode) throw new IOException("Colab API answered " + (int)response.StatusCode);
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
        return JsonSerializer.SerializeToNode(doc.RootElement) as JsonObject;
    }

    private Token? Load()
    {
        try
        {
            if (!File.Exists(CredentialPath)) return null;
            var token = JsonSerializer.Deserialize<Token>(File.ReadAllText(CredentialPath));
            _token = token;
            return token;
        }
        catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>Atomic write with user-only permissions, the same the Spotify credential file uses. The
    /// caller guarantees single-flight: SaveAsync holds the gate, Access already holds it.</summary>
    private void WriteCredential(Token token)
    {
        var temporary = CredentialPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        Directory.CreateDirectory(Path.GetDirectoryName(CredentialPath)!);
        var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.None };
        if (!OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
        try
        {
            using (var file = new FileStream(temporary, options)) { JsonSerializer.Serialize(file, token); file.Flush(flushToDisk: true); }
            File.Move(temporary, CredentialPath, overwrite: true);
            _token = token;
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }

    private async Task SaveAsync(Token token, CancellationToken ct)
    {
        await _tokenGate.WaitAsync(ct);
        try { WriteCredential(token); }
        finally { _tokenGate.Release(); }
    }

    public Task Disconnect(CancellationToken ct)
    {
        lock (_gate) { _pending = null; _snapshot = null; _retryAt = 0; _generation++; }
        _token = null;
        // A file that refuses to be deleted must not silently leave a connection behind: the IOException
        // surfaces to the endpoint instead of an empty catch that claims success.
        if (File.Exists(CredentialPath)) File.Delete(CredentialPath);
        return Task.CompletedTask;
    }

    public void Dispose() => _http.Dispose();
}