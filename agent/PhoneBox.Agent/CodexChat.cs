using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace PhoneBox.Agent;

/// <summary>
/// Reads recent human-readable messages and tool-call steps from a local Codex rollout file
/// (<c>~/.codex/sessions/.../rollout-*.jsonl</c>), and sends follow-up or new prompts via
/// <c>codex app-server</c> so replies land in the same chat thread.
/// </summary>
public static partial class CodexChat
{
    private static readonly string Home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    private const int TailBytes = 4 * 1024 * 1024;
    private const int MaxMessages = 40;
    private const int MaxSteps = 12;
    internal const int MaxTextChars = 64_000;
    // The app-server expects the first byte of each line to be JSON, including initialize.
    internal static readonly Encoding RpcEncoding = new UTF8Encoding(false);

    private sealed record CacheEntry(long Length, DateTime Written, ConversationView View, DateTime Used);
    private static readonly ConcurrentDictionary<string, CacheEntry> Cache = new();

    [GeneratedRegex(@"^rollout-[\w.-]+\.jsonl$")]
    private static partial Regex RolloutFilePattern();

    [GeneratedRegex(@"[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}", RegexOptions.IgnoreCase)]
    private static partial Regex ThreadIdPattern();

    [GeneratedRegex(
        @"<(?:environment_context|permissions instructions|INSTRUCTIONS|user_instructions|command_sessions|collaboration_mode|skills_instructions|app-context|turn_aborted|SYSTEM_MESSAGE|ADDITIONAL_METADATA|USER_SETTINGS_CHANGE)\b[^>]*>.*?</(?:environment_context|permissions instructions|INSTRUCTIONS|user_instructions|command_sessions|collaboration_mode|skills_instructions|app-context|turn_aborted|SYSTEM_MESSAGE|ADDITIONAL_METADATA|USER_SETTINGS_CHANGE)>",
        RegexOptions.Singleline | RegexOptions.IgnoreCase)]
    private static partial Regex BoilerplateTagPattern();

    public static string? FindRollout(string id, IReadOnlyList<ClaudeCredentialDir>? extraHomes = null, string? defaultCodexRoot = null)
    {
        if (!id.StartsWith("codex:", StringComparison.Ordinal)) return null;
        var key = id["codex:".Length..];
        if (string.IsNullOrWhiteSpace(key)) return null;

        var roots = new List<string>
        {
            defaultCodexRoot ?? Environment.GetEnvironmentVariable("CODEX_HOME") ?? Path.Combine(Home, ".codex")
        };
        if (extraHomes is not null)
        {
            foreach (var extra in extraHomes)
                if (!string.IsNullOrWhiteSpace(extra.Dir)) roots.Add(extra.Dir);
        }

        if (RolloutFilePattern().IsMatch(key) && Path.GetFileName(key) == key)
        {
            foreach (var root in roots.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                var sessions = Path.Combine(root, "sessions");
                if (!Directory.Exists(sessions)) continue;
                try
                {
                    var match = Directory.EnumerateFiles(sessions, key, SearchOption.AllDirectories).FirstOrDefault();
                    if (match is not null) return match;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
            return null;
        }

        var uuid = ThreadIdPattern().Match(key);
        if (!uuid.Success) return null;
        var pattern = $"rollout-*-{uuid.Value}.jsonl";
        foreach (var root in roots.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var sessions = Path.Combine(root, "sessions");
            if (!Directory.Exists(sessions)) continue;
            try
            {
                var match = Directory.EnumerateFiles(sessions, pattern, SearchOption.AllDirectories).FirstOrDefault();
                if (match is not null) return match;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        return null;
    }

    public static object ForPhone(string id, IReadOnlyList<ClaudeCredentialDir>? extraHomes = null, string? defaultCodexRoot = null)
    {
        if (!id.StartsWith("codex:", StringComparison.Ordinal))
            return new { enabled = true, messages = Array.Empty<ConversationMessage>(), steps = Array.Empty<ConversationStep>() };
        var file = FindRollout(id, extraHomes, defaultCodexRoot);
        var view = file is null ? new ConversationView([], []) : ReadRollout(file);
        return new { enabled = true, messages = view.Messages, steps = view.Steps };
    }

    public static ConversationView ReadRollout(string path)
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
            var view = ParseRollout(start > 0 ? lines.Skip(1) : lines);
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

    internal static ConversationView ParseRollout(IEnumerable<string> lines)
    {
        var messages = new List<ConversationMessage>();
        var steps = new List<ConversationStep>();
        var turnActive = false;
        var activeTurnStartStepIdx = 0;

        foreach (var raw in lines)
        {
            var line = raw.Trim();
            if (line.Length == 0 || line[0] != '{') continue;
            try
            {
                using var doc = JsonDocument.Parse(line);
                var root = doc.RootElement;
                var type = Str(root, "type");
                if (!root.TryGetProperty("payload", out var payload) || payload.ValueKind != JsonValueKind.Object)
                    continue;
                var at = ParseTimeMs(Str(root, "timestamp"));

                if (type == "event_msg")
                {
                    var evType = Str(payload, "type");
                    if (evType == "task_started")
                    {
                        turnActive = true;
                        activeTurnStartStepIdx = steps.Count;
                    }
                    else if (evType is "task_complete" or "turn_aborted")
                    {
                        turnActive = false;
                        for (var i = 0; i < steps.Count; i++)
                            if (steps[i].Running)
                                steps[i] = steps[i] with { Running = false };
                    }
                    continue;
                }

                if (type != "response_item") continue;
                var itemType = Str(payload, "type");

                if (itemType == "message")
                {
                    var role = Str(payload, "role");
                    if (role is not ("user" or "assistant")) continue;
                    if (Str(payload, "phase") == "analysis") continue;

                    var text = ExtractContentText(payload);
                    text = CleanHumanText(role, text);
                    if (string.IsNullOrWhiteSpace(text)) continue;

                    if (messages.Count > 0 && messages[^1].Role == role && messages[^1].Text == text)
                        continue;

                    messages.Add(new ConversationMessage(role, Clip(text, MaxTextChars), at));
                }
                else if (itemType is "function_call" or "custom_tool_call")
                {
                    var rawName = Str(payload, "name");
                    if (string.IsNullOrWhiteSpace(rawName)) continue;
                    var detail = ExtractStepDetail(rawName, payload);
                    steps.Add(new ConversationStep(HumanToolName(rawName), detail, at, turnActive));
                }
            }
            catch (JsonException) { }
        }

        if (turnActive && steps.Count > activeTurnStartStepIdx)
        {
            for (var i = activeTurnStartStepIdx; i < steps.Count - 1; i++)
                if (steps[i].Running) steps[i] = steps[i] with { Running = false };
        }
        else
        {
            for (var i = 0; i < steps.Count; i++)
                if (steps[i].Running) steps[i] = steps[i] with { Running = false };
        }

        if (messages.Count > MaxMessages) messages.RemoveRange(0, messages.Count - MaxMessages);
        if (steps.Count > MaxSteps) steps.RemoveRange(0, steps.Count - MaxSteps);
        return new ConversationView(messages, steps);
    }

    private static string ExtractContentText(JsonElement payload)
    {
        if (!payload.TryGetProperty("content", out var content) || content.ValueKind != JsonValueKind.Array)
            return "";
        var parts = new List<string>();
        foreach (var part in content.EnumerateArray())
        {
            if (part.ValueKind != JsonValueKind.Object) continue;
            var partType = Str(part, "type");
            if (partType is "input_image" or "local_image" or "image")
            {
                parts.Add("[Photo attached]");
                continue;
            }
            if (partType is not ("input_text" or "output_text" or "text")) continue;
            var txt = Str(part, "text");
            if (!string.IsNullOrWhiteSpace(txt)) parts.Add(txt);
        }
        return string.Join("\n", parts);
    }

    internal static string CleanHumanText(string role, string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return "";
        var cleaned = BoilerplateTagPattern().Replace(text, "");
        if (role == "user")
        {
            if (cleaned.TrimStart().StartsWith("<send_user_message_question_reply>", StringComparison.Ordinal))
            {
                var json = cleaned.Trim().Replace("<send_user_message_question_reply>", "")
                    .Replace("</send_user_message_question_reply>", "");
                try
                {
                    using var doc = JsonDocument.Parse(json);
                    if (doc.RootElement.ValueKind == JsonValueKind.Array)
                        return string.Join("\n", doc.RootElement.EnumerateArray()
                            .Where(x => x.ValueKind == JsonValueKind.Object)
                            .Select(x => Str(x, "answer")).Where(x => !string.IsNullOrWhiteSpace(x)));
                }
                catch (JsonException) { }
            }
            foreach (var marker in new[] { "## My request for Codex:", "## My request:" })
            {
                var idx = cleaned.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
                if (idx < 0 || (idx > 0 && !cleaned[..idx].Contains("# Files mentioned by the user:", StringComparison.OrdinalIgnoreCase)
                    && marker == "## My request:")) continue;
                cleaned = cleaned[(idx + marker.Length)..];
                break;
            }
        }
        return cleaned.Trim();
    }

    internal static string HumanToolName(string name) => name switch
    {
        "exec" or "exec_command" or "shell" or "shell_command" => "Run command",
        "write_stdin" => "Terminal input",
        "apply_patch" => "Edit file",
        "read_file" or "view_file" => "Read file",
        "write_file" => "Write file",
        "list_dir" => "List folder",
        "grep_search" or "search_files" => "Search code",
        "web_search" or "search_web" => "Web search",
        _ => CultureInfo.InvariantCulture.TextInfo.ToTitleCase(name.Replace('_', ' ').Replace('-', ' '))
    };

    private static string? ExtractStepDetail(string name, JsonElement payload)
    {
        var raw = Str(payload, "arguments") ?? Str(payload, "input");
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var trimmed = raw.Trim();

        if (trimmed.StartsWith('{'))
        {
            try
            {
                using var doc = JsonDocument.Parse(trimmed);
                var obj = doc.RootElement;
                foreach (var key in new[] { "toolSummary", "description", "path", "file_path", "query", "pattern", "q", "url" })
                {
                    if (!obj.TryGetProperty(key, out var val) || val.ValueKind != JsonValueKind.String) continue;
                    var s = val.GetString()?.Trim();
                    if (string.IsNullOrWhiteSpace(s)) continue;
                    if (key is "path" or "file_path")
                    {
                        var file = Path.GetFileName(s);
                        return string.IsNullOrWhiteSpace(file) ? Clip(s, 80) : Clip(file, 80);
                    }
                    return Clip(s.ReplaceLineEndings(" "), 80);
                }
            }
            catch (JsonException) { }
        }

        if (name == "exec")
        {
            var bgIdx = trimmed.IndexOf(",\"", StringComparison.Ordinal);
            if (trimmed.Contains("eval(load(", StringComparison.Ordinal) && bgIdx > 0)
            {
                var tail = trimmed[(bgIdx + 2)..].TrimEnd(')', '"', '`', ' ');
                if (!string.IsNullOrWhiteSpace(tail)) return Clip(tail, 80);
            }
            if (trimmed.StartsWith("text(await tools.", StringComparison.Ordinal))
                return "Wait for command";
            return "Workspace command";
        }

        if (name is "exec_command" or "shell" or "shell_command") return "Workspace command";

        if (name == "apply_patch")
        {
            foreach (var line in trimmed.Split('\n'))
            {
                var t = line.Trim();
                if (t.StartsWith("*** Update File: ", StringComparison.Ordinal)
                    || t.StartsWith("*** Add File: ", StringComparison.Ordinal)
                    || t.StartsWith("*** Delete File: ", StringComparison.Ordinal))
                {
                    var p = t[(t.IndexOf(':') + 1)..].Trim();
                    var file = Path.GetFileName(p);
                    return string.IsNullOrWhiteSpace(file) ? Clip(p, 80) : Clip(file, 80);
                }
            }
        }

        return Clip(trimmed.ReplaceLineEndings(" "), 80);
    }

    public static async Task<bool> IsThreadBusyAsync(string sessionId, CancellationToken ct)
    {
        var codexExe = CodexQuota.Find();
        if (codexExe is null) return false;
        var match = ThreadIdPattern().Match(sessionId);
        if (!match.Success) return false;
        var threadId = match.Value.ToLowerInvariant();
        try
        {
            var start = CodexQuota.StartInfo(codexExe, "app-server", "--listen", "stdio://");
            start.WorkingDirectory = Path.GetTempPath();
            start.UseShellExecute = false;
            start.CreateNoWindow = true;
            start.RedirectStandardInput = true;
            start.RedirectStandardOutput = true;
            start.RedirectStandardError = true;
            start.StandardInputEncoding = RpcEncoding;
            start.StandardOutputEncoding = Encoding.UTF8;
            using var rpc = new CodexRpcSession(start);
            rpc.Start();
            await rpc.CallAsync("initialize", new { clientInfo = new { name = "phonebox", version = "1.0.0" } }, TimeSpan.FromSeconds(10), ct);
            await rpc.NotifyAsync("initialized", new { }, ct);
            using var readDoc = await rpc.CallAsync("thread/read", new { threadId, includeTurns = false }, TimeSpan.FromSeconds(10), ct);
            return readDoc.RootElement.TryGetProperty("thread", out var thread)
                && thread.TryGetProperty("status", out var statusObj)
                && Str(statusObj, "type") == "active";
        }
        catch { return false; }
    }

    public static Task<(int Status, object Body)> SendPromptAsync(string prompt, string? sessionId, CancellationToken ct) =>
        SendPromptAsync(prompt, sessionId, [], ct);

    public static async Task<(int Status, object Body)> SendPromptAsync(
        string prompt, string? sessionId, IReadOnlyList<AntigravityChat.SavedImage> images, CancellationToken ct)
    {
        var codexExe = CodexQuota.Find();
        if (codexExe is null)
            return (503, new { error = "Codex CLI was not found on this PC." });

        string? threadId = null;
        if (!string.IsNullOrWhiteSpace(sessionId))
        {
            var match = ThreadIdPattern().Match(sessionId);
            if (!match.Success)
                return (400, new { error = "This Codex chat has no thread ID." });
            threadId = match.Value.ToLowerInvariant();
        }

        ProcessStartInfo start;
        try
        {
            start = CodexQuota.StartInfo(codexExe, "app-server", "--listen", "stdio://");
            start.WorkingDirectory = Path.GetTempPath();
            start.UseShellExecute = false;
            start.CreateNoWindow = true;
            start.RedirectStandardInput = true;
            start.RedirectStandardOutput = true;
            start.RedirectStandardError = true;
            start.StandardInputEncoding = RpcEncoding;
            start.StandardOutputEncoding = Encoding.UTF8;
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException)
        {
            return (503, new { error = "Could not start Codex CLI: " + ex.Message });
        }

        var rpc = new CodexRpcSession(start);
        var handedOff = false;
        try
        {
            rpc.Start();
            await rpc.CallAsync("initialize", new { clientInfo = new { name = "phonebox", version = "1.0.0" } }, TimeSpan.FromSeconds(15), ct);
            await rpc.NotifyAsync("initialized", new { }, ct);

            string? rolloutPath = null;
            if (threadId is not null)
            {
                using var readDoc = await rpc.CallAsync("thread/read", new { threadId, includeTurns = false }, TimeSpan.FromSeconds(15), ct);
                if (!readDoc.RootElement.TryGetProperty("thread", out var thread)
                    || !string.Equals(Str(thread, "id"), threadId, StringComparison.OrdinalIgnoreCase))
                {
                    return (404, new { error = "This Codex chat is no longer available." });
                }

                if (thread.TryGetProperty("status", out var statusObj) && Str(statusObj, "type") == "active")
                    return (409, new { error = "Codex is still working on this chat. Wait for the current turn to finish." });

                if (thread.TryGetProperty("source", out var sourceObj) && sourceObj.ValueKind == JsonValueKind.Object
                    && sourceObj.TryGetProperty("subAgent", out _))
                {
                    return (400, new { error = "This is a Codex subagent. Reply to its parent chat instead." });
                }

                rolloutPath = Str(thread, "path");
                var resumeArgs = new Dictionary<string, object?> { ["threadId"] = threadId, ["excludeTurns"] = true };
                var cwd = Str(thread, "cwd");
                if (!string.IsNullOrWhiteSpace(cwd) && !cwd.StartsWith("\\\\", StringComparison.Ordinal)
                    && !cwd.StartsWith("//", StringComparison.Ordinal) && Directory.Exists(cwd))
                {
                    resumeArgs["cwd"] = cwd;
                }

                using var resumeDoc = await rpc.CallAsync("thread/resume", resumeArgs, TimeSpan.FromSeconds(20), ct);
                if (!resumeDoc.RootElement.TryGetProperty("thread", out var resumed)
                    || !string.Equals(Str(resumed, "id"), threadId, StringComparison.OrdinalIgnoreCase))
                {
                    return (502, new { error = "Codex could not resume this chat." });
                }
            }
            else
            {
                using var startDoc = await rpc.CallAsync("thread/start", new { cwd = Home }, TimeSpan.FromSeconds(20), ct);
                if (!startDoc.RootElement.TryGetProperty("thread", out var started)
                    || Str(started, "id") is not { Length: > 0 } createdId)
                {
                    return (502, new { error = "Codex could not start a new chat." });
                }
                threadId = createdId.ToLowerInvariant();
                rolloutPath = Str(started, "path");
            }

            var inputItems = new List<object> { new { type = "text", text = prompt } };
            foreach (var img in images)
                inputItems.Add(new { type = "localImage", path = img.FilePath });

            using var turnDoc = await rpc.CallAsync("turn/start", new
            {
                threadId,
                input = inputItems
            }, TimeSpan.FromSeconds(25), ct);

            var turnId = turnDoc.RootElement.TryGetProperty("turn", out var turnObj) ? Str(turnObj, "id") : null;
            if (string.IsNullOrWhiteSpace(turnId))
                return (502, new { error = "Codex did not start the turn." });

            handedOff = true;
            _ = Task.Run(() => rpc.WaitForTurnAndDisposeAsync(turnId, TimeSpan.FromMinutes(15)), CancellationToken.None);

            var returnedId = sessionId;
            if (string.IsNullOrWhiteSpace(returnedId))
            {
                var fileName = !string.IsNullOrWhiteSpace(rolloutPath) ? Path.GetFileName(rolloutPath) : null;
                returnedId = !string.IsNullOrWhiteSpace(fileName) ? "codex:" + fileName : "codex:" + threadId;
            }

            return (200, new
            {
                ok = true,
                agent = "codex",
                id = returnedId,
                threadId,
                sameChat = !string.IsNullOrWhiteSpace(sessionId),
            });
        }
        catch (CodexRpcException ex)
        {
            return (ex.StatusCode, new { error = ex.Message });
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return (504, new { error = "Codex took too long to accept the prompt." });
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or JsonException)
        {
            return (502, new { error = "Codex connection failed: " + ex.Message });
        }
        finally
        {
            if (!handedOff) rpc.Dispose();
        }
    }

    private sealed class CodexRpcException(int statusCode, string message) : Exception(message)
    {
        public int StatusCode { get; } = statusCode;
    }

    private sealed class CodexRpcSession(ProcessStartInfo start) : IDisposable
    {
        private Process? _process;
        private int _seq;
        private bool _disposed;
        private readonly ConcurrentDictionary<int, TaskCompletionSource<JsonDocument>> _pending = new();
        private readonly ConcurrentDictionary<string, bool> _completedTurns = new();
        private readonly SemaphoreSlim _writeLock = new(1, 1);

        public void Start()
        {
            _process = Process.Start(start) ?? throw new IOException("Could not start codex app-server.");
            _ = Task.Run(ReadLoopAsync);
        }

        public async Task NotifyAsync(string method, object @params, CancellationToken ct)
        {
            var line = JsonSerializer.Serialize(new { jsonrpc = "2.0", method, @params });
            await WriteLineAsync(line, ct);
        }

        public async Task<JsonDocument> CallAsync(string method, object @params, TimeSpan timeout, CancellationToken ct)
        {
            var id = Interlocked.Increment(ref _seq);
            var tcs = new TaskCompletionSource<JsonDocument>(TaskCreationOptions.RunContinuationsAsynchronously);
            _pending[id] = tcs;
            try
            {
                var line = JsonSerializer.Serialize(new { jsonrpc = "2.0", id, method, @params });
                await WriteLineAsync(line, ct);
                using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                cts.CancelAfter(timeout);
                using var reg = cts.Token.Register(() => tcs.TrySetCanceled(cts.Token));
                return await tcs.Task;
            }
            finally
            {
                _pending.TryRemove(id, out _);
            }
        }

        public async Task WaitForTurnAndDisposeAsync(string turnId, TimeSpan maxWait)
        {
            try
            {
                var deadline = Environment.TickCount64 + (long)maxWait.TotalMilliseconds;
                while (!_disposed && Environment.TickCount64 < deadline)
                {
                    if (_completedTurns.ContainsKey(turnId) || _process?.HasExited == true)
                        break;
                    await Task.Delay(500);
                }
            }
            catch { }
            finally
            {
                Dispose();
            }
        }

        private async Task WriteLineAsync(string line, CancellationToken ct)
        {
            if (_process is null) throw new IOException("Codex process not started.");
            await _writeLock.WaitAsync(ct);
            try
            {
                await _process.StandardInput.WriteLineAsync(line.AsMemory(), ct);
                await _process.StandardInput.FlushAsync(ct);
            }
            finally
            {
                _writeLock.Release();
            }
        }

        private async Task ReadLoopAsync()
        {
            if (_process is null) return;
            try
            {
                while (await _process.StandardOutput.ReadLineAsync() is { } line)
                {
                    if (string.IsNullOrWhiteSpace(line)) continue;
                    JsonDocument? doc = null;
                    try
                    {
                        doc = JsonDocument.Parse(line);
                        var root = doc.RootElement;

                        if (root.TryGetProperty("id", out var idEl) && idEl.ValueKind == JsonValueKind.Number
                            && !root.TryGetProperty("method", out _))
                        {
                            var id = idEl.GetInt32();
                            if (_pending.TryRemove(id, out var tcs))
                            {
                                if (root.TryGetProperty("error", out var err))
                                {
                                    tcs.TrySetException(MapRpcError(err));
                                    doc.Dispose();
                                }
                                else if (root.TryGetProperty("result", out var res))
                                {
                                    var resDoc = JsonDocument.Parse(res.GetRawText());
                                    doc.Dispose();
                                    tcs.TrySetResult(resDoc);
                                }
                                else
                                {
                                    doc.Dispose();
                                    tcs.TrySetResult(JsonDocument.Parse("{}"));
                                }
                                continue;
                            }
                        }

                        if (root.TryGetProperty("method", out var methodEl) && methodEl.GetString() is { } method)
                        {
                            if (method == "turn/completed"
                                && root.TryGetProperty("params", out var p)
                                && p.TryGetProperty("turn", out var t)
                                && Str(t, "id") is { Length: > 0 } doneId)
                            {
                                _completedTurns[doneId] = true;
                            }
                            else if (root.TryGetProperty("id", out var reqId) && reqId.ValueKind == JsonValueKind.Number)
                            {
                                object reply = method is "item/commandExecution/requestApproval" or "item/fileChange/requestApproval"
                                    ? new { jsonrpc = "2.0", id = reqId.GetInt32(), result = new { decision = "decline" } }
                                    : new { jsonrpc = "2.0", id = reqId.GetInt32(), error = new { code = -32601, message = "Use the desktop app for interactive approvals." } };
                                _ = WriteLineAsync(JsonSerializer.Serialize(reply), CancellationToken.None);
                            }
                        }
                        doc.Dispose();
                    }
                    catch
                    {
                        doc?.Dispose();
                    }
                }
            }
            catch { }
            finally
            {
                foreach (var kv in _pending)
                    kv.Value.TrySetException(new CodexRpcException(502, "Codex closed the local connection."));
            }
        }

        private static CodexRpcException MapRpcError(JsonElement err)
        {
            var raw = err.GetRawText().ToLowerInvariant();
            if (raw.Contains("active writer", StringComparison.Ordinal))
                return new CodexRpcException(409, "This chat is open in another Codex window. Reply there or wait for it to finish.");
            if (raw.Contains("authentication", StringComparison.Ordinal) || raw.Contains("sign in", StringComparison.Ordinal) || raw.Contains("login", StringComparison.Ordinal))
                return new CodexRpcException(401, "Sign in to Codex on this PC, then try again.");
            var msg = err.ValueKind == JsonValueKind.Object && err.TryGetProperty("message", out var m) && m.ValueKind == JsonValueKind.String ? m.GetString() : null;
            return new CodexRpcException(502, string.IsNullOrWhiteSpace(msg) ? "Codex declined the request." : msg);
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            try
            {
                if (_process is { HasExited: false }) _process.Kill(entireProcessTree: true);
            }
            catch { }
            try { _process?.Dispose(); } catch { }
            _writeLock.Dispose();
        }
    }

    private static string? Str(JsonElement obj, string key) =>
        obj.TryGetProperty(key, out var val) && val.ValueKind == JsonValueKind.String ? val.GetString() : null;

    private static long ParseTimeMs(string? iso) =>
        DateTimeOffset.TryParse(iso, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var dto)
            ? dto.ToUnixTimeMilliseconds()
            : 0;

    private static string Clip(string text, int max) => text.Length <= max ? text : text[..max] + "…";
}
