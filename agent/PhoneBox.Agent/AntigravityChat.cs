using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace PhoneBox.Agent;

/// <summary>
/// Reads recent messages and live tool-call progress from an Antigravity conversation's transcript.jsonl,
/// and sends new prompts from the phone/PWA to Antigravity (via ConversationService) or Claude Code CLI.
/// </summary>
public static partial class AntigravityChat
{
    private static readonly string Home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    private const int TailBytes = 4 * 1024 * 1024;
    private const int MaxMessages = 30;
    private const int MaxSteps = 12;
    private const int MaxTextChars = 4000;

    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(12) };
    private static readonly HttpClient LoopbackTlsHttp = new(new HttpClientHandler
    {
        AllowAutoRedirect = false,
        ServerCertificateCustomValidationCallback = static (msg, _, _, _) =>
            msg.RequestUri?.Host is "127.0.0.1" or "localhost" or "::1"
    })
    { Timeout = TimeSpan.FromSeconds(12) };

    private sealed record CacheEntry(long Length, DateTime Written, ConversationView View, DateTime Used);
    private static readonly ConcurrentDictionary<string, CacheEntry> Cache = new();

    [GeneratedRegex("^[A-Za-z0-9-]{8,64}$")]
    private static partial Regex ConvIdPattern();

    [GeneratedRegex("<USER_REQUEST>\\s*(.*?)\\s*</USER_REQUEST>", RegexOptions.Singleline)]
    private static partial Regex UserRequestTag();

    public static string? FindTranscript(string convId, string? homeDir = null)
    {
        if (!ConvIdPattern().IsMatch(convId)) return null;
        var root = homeDir ?? Home;
        string[] candidates =
        [
            Path.Combine(root, ".gemini", "antigravity", "brain", convId, ".system_generated", "logs", "transcript.jsonl"),
            Path.Combine(root, ".gemini", "antigravity-cli", "brain", convId, ".system_generated", "logs", "transcript.jsonl"),
        ];
        foreach (var path in candidates)
            if (File.Exists(path)) return path;
        return null;
    }

    public static object ForPhone(bool enabled, string id, string? homeDir = null)
    {
        if (!enabled) return new { enabled = false };
        if (!id.StartsWith("antigravity:", StringComparison.Ordinal))
            return new { enabled = true, messages = Array.Empty<ConversationMessage>(), steps = Array.Empty<ConversationStep>() };
        var convId = id["antigravity:".Length..];
        var file = FindTranscript(convId, homeDir);
        var view = file is null ? new ConversationView([], []) : ReadTranscript(file);
        return new { enabled = true, messages = view.Messages, steps = view.Steps };
    }

    public static ConversationView ReadTranscript(string path)
    {
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists) return new([], []);
            if (Cache.TryGetValue(path, out var hit) && hit.Length == info.Length && hit.Written == info.LastWriteTimeUtc)
            {
                Cache[path] = hit with { Used = DateTime.UtcNow };
                return hit.View;
            }
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var length = fs.Length;
            var start = Math.Max(0, length - TailBytes);
            fs.Seek(start, SeekOrigin.Begin);
            var buf = new byte[length - start];
            var read = 0;
            while (read < buf.Length)
            {
                var n = fs.Read(buf, read, buf.Length - read);
                if (n <= 0) break;
                read += n;
            }
            var lines = Encoding.UTF8.GetString(buf, 0, read).Split('\n');
            var view = ParseTranscript(start > 0 ? lines.Skip(1) : lines);
            Cache[path] = new CacheEntry(length, info.LastWriteTimeUtc, view, DateTime.UtcNow);
            if (Cache.Count > 10)
            {
                foreach (var old in Cache.OrderBy(k => k.Value.Used).Take(Cache.Count - 8).Select(k => k.Key).ToArray())
                    Cache.TryRemove(old, out _);
            }
            return view;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new([], []);
        }
    }

    internal static ConversationView ParseTranscript(IEnumerable<string> lines)
    {
        var messages = new List<ConversationMessage>();
        var steps = new List<ConversationStep>();

        foreach (var raw in lines)
        {
            var line = raw.Trim();
            if (line.Length == 0 || line[0] != '{') continue;
            try
            {
                using var doc = JsonDocument.Parse(line);
                var root = doc.RootElement;
                var type = root.TryGetProperty("type", out var t) ? t.GetString() : null;
                var status = root.TryGetProperty("status", out var st) ? st.GetString() : null;
                var at = ParseTimeMs(root.TryGetProperty("created_at", out var ca) ? ca.GetString() : null);

                if (type == "USER_INPUT")
                {
                    var source = root.TryGetProperty("source", out var src) ? src.GetString() : null;
                    if (source is not (null or "USER_EXPLICIT")) continue;
                    var content = root.TryGetProperty("content", out var c) ? c.GetString() : null;
                    var text = ExtractUserPrompt(content);
                    if (!string.IsNullOrWhiteSpace(text))
                        messages.Add(new ConversationMessage("user", Clip(text, MaxTextChars), at));
                }
                else if (type == "PLANNER_RESPONSE")
                {
                    var content = root.TryGetProperty("content", out var c) ? c.GetString()?.Trim() : null;
                    if (!string.IsNullOrWhiteSpace(content))
                        messages.Add(new ConversationMessage("assistant", Clip(content, MaxTextChars), at));

                    if (root.TryGetProperty("tool_calls", out var tcs) && tcs.ValueKind == JsonValueKind.Array)
                    {
                        var running = !string.Equals(status, "DONE", StringComparison.OrdinalIgnoreCase);
                        foreach (var tc in tcs.EnumerateArray())
                        {
                            var name = tc.TryGetProperty("name", out var nm) ? nm.GetString() : null;
                            if (string.IsNullOrWhiteSpace(name)) continue;
                            var detail = ExtractToolDetail(tc);
                            steps.Add(new ConversationStep(name, detail, at, running));
                        }
                    }
                }
            }
            catch (JsonException) { }
        }

        if (messages.Count > MaxMessages) messages.RemoveRange(0, messages.Count - MaxMessages);
        if (steps.Count > MaxSteps) steps.RemoveRange(0, steps.Count - MaxSteps);
        return new ConversationView(messages, steps);
    }

    private static string ExtractUserPrompt(string? content)
    {
        if (string.IsNullOrWhiteSpace(content)) return "";
        var match = UserRequestTag().Match(content);
        if (match.Success) return match.Groups[1].Value.Trim();
        if (content.Contains("<SYSTEM_MESSAGE>", StringComparison.Ordinal)) return "";
        var cleaned = Regex.Replace(content, @"<(?:ADDITIONAL_METADATA|USER_SETTINGS_CHANGE)>.*?</(?:ADDITIONAL_METADATA|USER_SETTINGS_CHANGE)>", "", RegexOptions.Singleline);
        return cleaned.Trim();
    }

    private static string? ExtractToolDetail(JsonElement tc)
    {
        if (!tc.TryGetProperty("args", out var args) || args.ValueKind != JsonValueKind.Object) return null;
        foreach (var key in new[] { "toolSummary", "focus", "Description", "query", "Path", "Url" })
        {
            if (args.TryGetProperty(key, out var val) && val.ValueKind == JsonValueKind.String)
            {
                var s = Unquote(val.GetString());
                if (string.IsNullOrWhiteSpace(s)) continue;
                if (key == "Path")
                {
                    var name = Path.GetFileName(s);
                    return string.IsNullOrWhiteSpace(name) ? Clip(s, 80) : Clip(name, 80);
                }
                return Clip(s, 90);
            }
        }
        return null;
    }

    private static string Unquote(string? s)
    {
        if (string.IsNullOrEmpty(s)) return "";
        s = s.Trim();
        if (s.Length >= 2 && s[0] == '"' && s[^1] == '"')
        {
            try { return JsonSerializer.Deserialize<string>(s) ?? s[1..^1]; }
            catch (JsonException) { return s[1..^1]; }
        }
        return s;
    }

    private static long ParseTimeMs(string? iso) =>
        DateTimeOffset.TryParse(iso, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var dto)
            ? dto.ToUnixTimeMilliseconds()
            : 0;

    private static string Clip(string text, int max) => text.Length <= max ? text : text[..max] + "…";

    public sealed record PromptImage(string? MimeType, string? Data, string? Name);
    public sealed record PromptRequest(
        string? Agent,
        string? Prompt,
        string? SessionId,
        string? Title,
        string? Model,
        string? Mode = null,
        List<PromptImage>? Images = null);

    public sealed record SavedImage(string MimeType, string Base64, string FilePath);

    private static readonly HashSet<string> AllowedImageMimes = new(StringComparer.OrdinalIgnoreCase)
    {
        "image/jpeg", "image/png", "image/webp", "image/gif"
    };

    internal static (List<SavedImage> Images, string? Error) SaveUploadedImages(IReadOnlyList<PromptImage>? raw)
    {
        var list = new List<SavedImage>();
        if (raw is null || raw.Count == 0) return (list, null);
        if (raw.Count > 4) return (list, "You can attach up to 4 photos at a time.");

        var uploadDir = Path.Combine(Path.GetTempPath(), "phonebox-uploads");
        Directory.CreateDirectory(uploadDir);

        foreach (var item in raw)
        {
            var mime = item.MimeType?.Trim().ToLowerInvariant() ?? "";
            if (!AllowedImageMimes.Contains(mime))
                return (list, "Only JPEG, PNG, WebP, or GIF photos are supported.");
            var b64 = item.Data?.Trim() ?? "";
            var comma = b64.IndexOf(',');
            if (b64.StartsWith("data:", StringComparison.OrdinalIgnoreCase) && comma > 0)
                b64 = b64[(comma + 1)..];
            if (b64.Length == 0)
                return (list, "An attached photo was empty.");
            byte[] bytes;
            try { bytes = Convert.FromBase64String(b64); }
            catch (FormatException) { return (list, "Invalid image encoding."); }
            if (bytes.Length == 0 || bytes.Length > 4 * 1024 * 1024)
                return (list, "Each photo must be under 4 MB.");

            var ext = mime switch
            {
                "image/png" => ".png",
                "image/webp" => ".webp",
                "image/gif" => ".gif",
                _ => ".jpg",
            };
            var fileName = $"{DateTime.UtcNow:yyyyMMdd-HHmmss}-{Guid.NewGuid().ToString("N")[..8]}{ext}";
            var fullPath = Path.Combine(uploadDir, fileName);
            File.WriteAllBytes(fullPath, bytes);
            list.Add(new SavedImage(mime, Convert.ToBase64String(bytes), fullPath));
        }

        return (list, null);
    }

    public static async Task<(int Status, object Body)> SendPromptAsync(PromptRequest req, CancellationToken ct)
    {
        var (images, imgError) = SaveUploadedImages(req.Images);
        if (imgError is not null) return (400, new { error = imgError });

        var prompt = req.Prompt?.Trim() ?? "";
        if (prompt.Length == 0 && images.Count == 0) return (400, new { error = "Enter a message or attach a photo first." });
        if (prompt.Length == 0) prompt = "See attached photo.";

        var agent = (req.Agent ?? "antigravity").Trim().ToLowerInvariant();
        var limit = agent == "codex" ? CodexChat.MaxTextChars : 8000;
        if (prompt.Length > limit) return (400, new { error = $"Prompt is too long (max {limit} characters)." });
        if (agent is not ("antigravity" or "codex" or "claude"))
            return (400, new { error = "Unsupported agent. Choose Antigravity, Codex, or Claude." });

        var mode = (req.Mode ?? "now").Trim().ToLowerInvariant();
        if (mode == "queue" && !string.IsNullOrWhiteSpace(req.SessionId))
        {
            // Codex may report idle while its desktop window still owns the writer.
            if (agent == "codex" || await IsChatBusyAsync(agent, req.SessionId, ct) || ChatQueue.SnapshotForPhone(req.SessionId).Count > 0)
                return ChatQueue.Enqueue(agent, req.SessionId, prompt, images);
        }

        return await DispatchPromptAsync(agent, prompt, req.SessionId, req.Title, req.Model, images, ct);
    }

    private static async Task<bool> IsChatBusyAsync(string agent, string sessionId, CancellationToken ct)
    {
        if (agent == "antigravity") return await IsConversationBusyAsync(sessionId, ct);
        if (agent == "codex") return await CodexChat.IsThreadBusyAsync(sessionId, ct);
        return false;
    }

    internal static async Task<(int Status, object Body)> DispatchPromptAsync(
        string agent, string prompt, string? sessionId, string? title, string? model, IReadOnlyList<SavedImage> images, CancellationToken ct)
    {
        if (agent == "antigravity")
            return await SendToAntigravityAsync(prompt, sessionId, title, model, images, ct);
        if (agent == "codex")
            return await CodexChat.SendPromptAsync(prompt, sessionId, images, ct);
        if (agent == "claude")
            return SendToClaude(prompt, sessionId, images);
        return (400, new { error = "Unsupported agent." });
    }

    private static readonly TimeSpan ProbeTimeout = TimeSpan.FromMilliseconds(2500);

    internal static async Task<bool> IsConversationBusyAsync(string sessionId, CancellationToken ct)
    {
        var convId = sessionId.StartsWith("antigravity:", StringComparison.Ordinal)
            ? sessionId["antigravity:".Length..]
            : sessionId;
        if (!ConvIdPattern().IsMatch(convId)) return false;
        var endpoints = QuotaMonitor.FindAntigravityEndpoints().Distinct().Take(12).ToArray();
        if (endpoints.Length == 0) return false;

        var pending = endpoints.Select(async ep =>
        {
            using var probeCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            probeCts.CancelAfter(ProbeTimeout);
            using var conv = await CallConversationServiceAsync(ep, "GetConversation", new { conversationId = convId }, probeCts.Token);
            if (conv is null) return (bool?)null;
            return conv.RootElement.TryGetProperty("state", out var st)
                && st.TryGetProperty("runState", out var rs)
                && rs.GetString() == "RUN_STATE_RUNNING";
        }).ToList();

        while (pending.Count > 0)
        {
            var done = await Task.WhenAny(pending);
            pending.Remove(done);
            var res = await done;
            if (res is { } busy) return busy;
        }
        return false;
    }

    private static async Task<(int Status, object Body)> SendToAntigravityAsync(
        string prompt, string? sessionId, string? title, string? model, IReadOnlyList<SavedImage> images, CancellationToken ct)
    {
        var endpoints = QuotaMonitor.FindAntigravityEndpoints().Distinct().Take(16).ToArray();
        if (endpoints.Length == 0)
            return (503, new { error = "Antigravity is not running on this PC." });

        if (!string.IsNullOrWhiteSpace(sessionId))
        {
            var convId = sessionId.StartsWith("antigravity:", StringComparison.Ordinal)
                ? sessionId["antigravity:".Length..]
                : sessionId;
            if (!ConvIdPattern().IsMatch(convId))
                return (400, new { error = "Invalid Antigravity conversation ID." });
            return await SendToExistingAntigravityAsync(endpoints, convId, prompt, images, ct);
        }

        QuotaMonitor.AntigravityEndpoint? active = null;
        string? projectId = null;

        var probes = endpoints.Select(async ep =>
        {
            using var probeCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            probeCts.CancelAfter(ProbeTimeout);
            var listDoc = await CallConversationServiceAsync(ep, "ListConversations", new { pageSize = 5 }, probeCts.Token);
            if (listDoc is null) return ((QuotaMonitor.AntigravityEndpoint Ep, string? ProjectId)?)null;
            using (listDoc)
            {
                string? pidFound = null;
                if (listDoc.RootElement.TryGetProperty("conversations", out var convs) && convs.ValueKind == JsonValueKind.Array)
                {
                    foreach (var c in convs.EnumerateArray())
                    {
                        if (c.TryGetProperty("metadata", out var md) && md.TryGetProperty("projectId", out var pid) && pid.GetString() is { Length: > 0 } found)
                        {
                            pidFound = found;
                            break;
                        }
                    }
                }
                return (ep, pidFound);
            }
        }).ToList();

        while (probes.Count > 0)
        {
            var done = await Task.WhenAny(probes);
            probes.Remove(done);
            var hit = await done;
            if (hit is { } found)
            {
                active = found.Ep;
                projectId = found.ProjectId;
                break;
            }
        }

        if (active is null)
            return (503, new { error = "Could not connect to Antigravity on this PC." });

        var safeModel = model?.Trim().ToLowerInvariant() is "flash_lite" or "flash" or "pro" ? model.Trim().ToLowerInvariant() : "flash";
        var fullPrompt = images.Count == 0
            ? prompt
            : prompt + "\n\n[Attached photo(s): " + string.Join(", ", images.Select(i => i.FilePath)) + "]";
        var payload = new Dictionary<string, object?>
        {
            ["model"] = safeModel,
            ["prompt"] = new[] { new { text = fullPrompt } },
        };
        if (!string.IsNullOrWhiteSpace(projectId)) payload["projectId"] = projectId;
        if (!string.IsNullOrWhiteSpace(title)) payload["title"] = Clip(title.Trim(), 80);

        using var created = await CallConversationServiceAsync(active.Value, "CreateConversation", payload, ct);
        if (created is null)
            return (502, new { error = "Antigravity did not accept the prompt." });

        var convIdCreated = created.RootElement.TryGetProperty("conversation", out var conv) && conv.TryGetProperty("id", out var idEl)
            ? idEl.GetString()
            : null;
        if (string.IsNullOrWhiteSpace(convIdCreated))
            return (502, new { error = "Antigravity created no conversation id." });

        return (200, new
        {
            ok = true,
            agent = "antigravity",
            id = "antigravity:" + convIdCreated,
            conversationId = convIdCreated,
            sameChat = false,
        });
    }

    private static async Task<(int Status, object Body)> SendToExistingAntigravityAsync(
        QuotaMonitor.AntigravityEndpoint[] endpoints, string convId, string prompt, IReadOnlyList<SavedImage> images, CancellationToken ct)
    {
        var probeTasks = endpoints.Select(async ep =>
        {
            using var probeCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            probeCts.CancelAfter(ProbeTimeout);
            var trajTask = CallLanguageServerAsync(ep, "GetCascadeTrajectory", new { cascadeId = convId }, probeCts.Token);
            var convTask = CallConversationServiceAsync(ep, "GetConversation", new { conversationId = convId }, probeCts.Token);
            using var traj = await trajTask;
            using var conv = await convTask;
            var rank = traj is not null ? 0 : conv is not null ? 1 : 2;
            return (Ep: ep, Rank: rank);
        });
        var probed = await Task.WhenAll(probeTasks);
        var targets = probed.OrderBy(x => x.Rank).Select(x => x.Ep).ToArray();
        string? lastError = null;
        foreach (var ep in targets)
        {
            var (ok, error) = await SendCascadeMessageAsync(ep, convId, prompt, images, ct);
            if (ok)
            {
                return (200, new
                {
                    ok = true,
                    agent = "antigravity",
                    id = "antigravity:" + convId,
                    conversationId = convId,
                    sameChat = true,
                });
            }
            if (!string.IsNullOrWhiteSpace(error)) lastError = error;
        }

        return (502, new { error = lastError ?? "Antigravity could not continue this chat. Make sure it is open on the PC." });
    }

    private static async Task<JsonDocument?> CallLanguageServerAsync(QuotaMonitor.AntigravityEndpoint ep, string method, object body, CancellationToken ct)
    {
        var host = ep.Host.Contains(':') && !ep.Host.StartsWith('[') ? $"[{ep.Host}]" : ep.Host;
        var url = $"{ep.Scheme}://{host}:{ep.Port}/exa.language_server_pb.LanguageServerService/{method}";
        var client = string.Equals(ep.Scheme, "https", StringComparison.OrdinalIgnoreCase) ? LoopbackTlsHttp : Http;
        try
        {
            using var msg = new HttpRequestMessage(HttpMethod.Post, url)
            {
                Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json")
            };
            msg.Headers.TryAddWithoutValidation("Connect-Protocol-Version", "1");
            if (!string.IsNullOrEmpty(ep.CsrfToken))
            {
                msg.Headers.TryAddWithoutValidation("X-Codeium-Csrf-Token", ep.CsrfToken);
                msg.Headers.TryAddWithoutValidation("x-antigravity-csrf-token", ep.CsrfToken);
            }
            using var resp = await client.SendAsync(msg, ct);
            if (!resp.IsSuccessStatusCode) return null;
            var text = await resp.Content.ReadAsStringAsync(ct);
            return JsonDocument.Parse(text);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
        {
            return null;
        }
    }

    private static async Task<(bool Ok, string? Error)> SendCascadeMessageAsync(
        QuotaMonitor.AntigravityEndpoint ep, string convId, string prompt, IReadOnlyList<SavedImage> images, CancellationToken ct)
    {
        var (ok, error, httpError) = await PostCascadeMessageOnceAsync(ep, convId, prompt, images, includeInlineMedia: images.Count > 0, ct);
        if (ok) return (true, null);
        if (images.Count > 0 && httpError)
        {
            var fallbackPrompt = prompt + "\n\n[Attached photo(s): " + string.Join(", ", images.Select(i => i.FilePath)) + "]";
            var retry = await PostCascadeMessageOnceAsync(ep, convId, fallbackPrompt, [], includeInlineMedia: false, ct);
            if (retry.Ok) return (true, null);
            return (false, retry.Error ?? error);
        }
        return (false, error);
    }

    private static async Task<(bool Ok, string? Error, bool HttpError)> PostCascadeMessageOnceAsync(
        QuotaMonitor.AntigravityEndpoint ep, string convId, string prompt, IReadOnlyList<SavedImage> images, bool includeInlineMedia, CancellationToken ct)
    {
        var host = ep.Host.Contains(':') && !ep.Host.StartsWith('[') ? $"[{ep.Host}]" : ep.Host;
        var url = $"{ep.Scheme}://{host}:{ep.Port}/exa.language_server_pb.LanguageServerService/SendUserCascadeMessage";
        var client = string.Equals(ep.Scheme, "https", StringComparison.OrdinalIgnoreCase) ? LoopbackTlsHttp : Http;
        try
        {
            var payload = new Dictionary<string, object?>
            {
                ["cascadeId"] = convId,
                ["items"] = new[] { new { text = prompt } },
            };
            if (includeInlineMedia && images.Count > 0)
            {
                payload["media"] = images.Select(img => new
                {
                    mimeType = img.MimeType,
                    inlineData = img.Base64,
                }).ToArray();
            }
            using var msg = new HttpRequestMessage(HttpMethod.Post, url)
            {
                Content = new StringContent(JsonSerializer.Serialize(payload), Encoding.UTF8, "application/json")
            };
            msg.Headers.TryAddWithoutValidation("Connect-Protocol-Version", "1");
            if (!string.IsNullOrEmpty(ep.CsrfToken))
            {
                msg.Headers.TryAddWithoutValidation("X-Codeium-Csrf-Token", ep.CsrfToken);
                msg.Headers.TryAddWithoutValidation("x-antigravity-csrf-token", ep.CsrfToken);
            }
            using var resp = await client.SendAsync(msg, ct);
            if (resp.IsSuccessStatusCode) return (true, null, false);
            var body = await resp.Content.ReadAsStringAsync(ct);
            try
            {
                using var doc = JsonDocument.Parse(body);
                if (doc.RootElement.TryGetProperty("message", out var m) && m.ValueKind == JsonValueKind.String)
                    return (false, m.GetString(), true);
            }
            catch (JsonException) { }
            return (false, $"Antigravity returned HTTP {(int)resp.StatusCode}.", true);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            return (false, null, false);
        }
    }

    private static async Task<JsonDocument?> CallConversationServiceAsync(QuotaMonitor.AntigravityEndpoint ep, string method, object body, CancellationToken ct)
    {
        var host = ep.Host.Contains(':') && !ep.Host.StartsWith('[') ? $"[{ep.Host}]" : ep.Host;
        var url = $"{ep.Scheme}://{host}:{ep.Port}/product.v1.ConversationService/{method}";
        var client = string.Equals(ep.Scheme, "https", StringComparison.OrdinalIgnoreCase) ? LoopbackTlsHttp : Http;
        try
        {
            using var msg = new HttpRequestMessage(HttpMethod.Post, url)
            {
                Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json")
            };
            msg.Headers.TryAddWithoutValidation("Connect-Protocol-Version", "1");
            if (!string.IsNullOrEmpty(ep.CsrfToken))
                msg.Headers.TryAddWithoutValidation("x-antigravity-csrf-token", ep.CsrfToken);
            using var resp = await client.SendAsync(msg, ct);
            if (!resp.IsSuccessStatusCode) return null;
            var text = await resp.Content.ReadAsStringAsync(ct);
            return JsonDocument.Parse(text);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
        {
            return null;
        }
    }

    private static (int Status, object Body) SendToClaude(string prompt, string? sessionId, IReadOnlyList<SavedImage> images)
    {
        var exe = FindClaudeCli();
        if (exe is null)
            return (503, new { error = "Claude Code CLI was not found on this PC." });

        var fullPrompt = images.Count == 0
            ? prompt
            : prompt + "\n\n[Attached photo(s): " + string.Join(", ", images.Select(i => i.FilePath)) + " — inspect with Read]";

        var psi = new ProcessStartInfo(exe)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = Home,
        };
        psi.ArgumentList.Add("-p");
        psi.ArgumentList.Add(fullPrompt);
        if (!string.IsNullOrWhiteSpace(sessionId))
        {
            var bare = sessionId.StartsWith("claude:", StringComparison.Ordinal) ? sessionId["claude:".Length..] : sessionId;
            if (ConvIdPattern().IsMatch(bare))
            {
                psi.ArgumentList.Add("--resume");
                psi.ArgumentList.Add(bare);
            }
        }
        try
        {
            var proc = Process.Start(psi);
            if (proc is null) return (500, new { error = "Could not start Claude Code." });
            _ = Task.Run(async () =>
            {
                try { await proc.WaitForExitAsync(); } catch { }
                finally { proc.Dispose(); }
            });
            return (200, new { ok = true, agent = "claude", started = true, sessionId });
        }
        catch (Exception ex)
        {
            return (500, new { error = "Could not start Claude Code: " + ex.Message });
        }
    }

    private static string? FindClaudeCli()
    {
        string[] candidates =
        [
            Path.Combine(Home, ".local", "bin", "claude.exe"),
            Path.Combine(Home, ".local", "bin", "claude"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "npm", "claude.cmd"),
        ];
        foreach (var c in candidates)
            if (File.Exists(c)) return c;
        return null;
    }
}
