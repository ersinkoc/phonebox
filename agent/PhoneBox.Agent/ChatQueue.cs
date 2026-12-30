using System.Collections.Concurrent;

namespace PhoneBox.Agent;

/// <summary>
/// Per-session server-side prompt queue so queued replies wait until the current turn finishes
/// (even if the phone screen sleeps) and can also be flushed immediately or cancelled on demand.
/// </summary>
public static class ChatQueue
{
    public sealed record QueuedPrompt(
        string Id,
        string SessionId,
        string Agent,
        string Prompt,
        IReadOnlyList<AntigravityChat.SavedImage> Images,
        long CreatedAt,
        string Status,
        string? Error);

    private sealed class SessionLane
    {
        public readonly object Gate = new();
        public readonly List<QueuedPrompt> Items = [];
        public bool WorkerRunning;
        public long LastDispatchedAt;
    }

    private static readonly ConcurrentDictionary<string, SessionLane> Lanes = new(StringComparer.Ordinal);
    private static SessionMonitor? _sessions;

    public static void Attach(SessionMonitor sessions) => _sessions = sessions;

    public static IReadOnlyList<object> SnapshotForPhone(string sessionId)
    {
        if (!Lanes.TryGetValue(sessionId, out var lane)) return [];
        lock (lane.Gate)
        {
            return lane.Items.Select(x => (object)new
            {
                id = x.Id,
                text = x.Prompt,
                imagesCount = x.Images.Count,
                createdAt = x.CreatedAt,
                status = x.Status,
                error = x.Error,
            }).ToArray();
        }
    }

    public static (int Status, object Body) Enqueue(
        string agent, string sessionId, string prompt, IReadOnlyList<AntigravityChat.SavedImage> images)
    {
        var lane = Lanes.GetOrAdd(sessionId, _ => new SessionLane());
        var item = new QueuedPrompt(
            Guid.NewGuid().ToString("N")[..12],
            sessionId,
            agent,
            prompt,
            images,
            DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
            "queued",
            null);

        int position;
        bool startWorker;
        lock (lane.Gate)
        {
            if (lane.Items.Count >= 12)
                return (429, new { error = "Too many queued messages for this chat." });
            lane.Items.Add(item);
            position = lane.Items.Count;
            startWorker = !lane.WorkerRunning;
            if (startWorker) lane.WorkerRunning = true;
        }

        if (startWorker)
            _ = Task.Run(() => RunLaneAsync(sessionId, lane));

        return (200, new
        {
            ok = true,
            queued = true,
            queueId = item.Id,
            position,
            id = sessionId,
            agent,
        });
    }

    public static async Task<(int Status, object Body)> FlushAsync(string sessionId, string? itemId, CancellationToken ct)
    {
        if (!Lanes.TryGetValue(sessionId, out var lane))
            return (404, new { error = "No queued messages for this chat." });

        QueuedPrompt? target;
        lock (lane.Gate)
        {
            var idx = string.IsNullOrWhiteSpace(itemId)
                ? lane.Items.FindIndex(x => x.Status is "queued" or "failed")
                : lane.Items.FindIndex(x => x.Id == itemId && x.Status is "queued" or "failed");
            if (idx < 0)
                return (404, new { error = "Queued message not found or already sending." });
            target = lane.Items[idx] with { Status = "sending" };
            lane.Items[idx] = target;
        }

        var (status, body) = await DispatchAsync(target, ct);
        lock (lane.Gate)
        {
            if (status is >= 200 and < 300)
            {
                lane.Items.RemoveAll(x => x.Id == target.Id);
                lane.LastDispatchedAt = Environment.TickCount64;
            }
            else
            {
                var idx = lane.Items.FindIndex(x => x.Id == target.Id);
                if (idx >= 0) lane.Items[idx] = target with { Status = "failed", Error = ExtractError(body) };
            }
        }
        return (status, body);
    }

    public static (int Status, object Body) Cancel(string sessionId, string? itemId)
    {
        if (!Lanes.TryGetValue(sessionId, out var lane))
            return (404, new { error = "No queued messages for this chat." });

        lock (lane.Gate)
        {
            var removed = string.IsNullOrWhiteSpace(itemId)
                ? lane.Items.RemoveAll(x => x.Status is "queued" or "failed")
                : lane.Items.RemoveAll(x => x.Id == itemId && x.Status is "queued" or "failed");
            return removed > 0
                ? (200, new { ok = true, removed })
                : (404, new { error = "Queued message not found." });
        }
    }

    internal static bool RetryCodexConflict(string agent, int status, long elapsedMs) =>
        agent == "codex" && status == 409 && elapsedMs < 600_000;

    private static async Task RunLaneAsync(string sessionId, SessionLane lane)
    {
        try
        {
            while (true)
            {
                QueuedPrompt? next = null;
                long sinceLast;
                lock (lane.Gate)
                {
                    // Allow time to review a Codex failure even after the ten-minute wait.
                    var cutoff = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - 60_000;
                    lane.Items.RemoveAll(x => x.Status == "failed" && x.CreatedAt < cutoff - (x.Agent == "codex" ? 840_000 : 0));
                    next = lane.Items.FirstOrDefault(x => x.Status == "queued");
                    if (next is null)
                    {
                        lane.WorkerRunning = false;
                        return;
                    }
                    sinceLast = Environment.TickCount64 - lane.LastDispatchedAt;
                }

                // Wait briefly after a previous dispatch so the agent transitions to busy before we check idle
                if (sinceLast < 2000)
                    await Task.Delay((int)(2000 - sinceLast));

                while (await IsSessionBusyAsync(next.Agent, sessionId))
                {
                    if (next.Agent == "codex" && DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - next.CreatedAt >= 600_000) break;
                    bool stillQueued;
                    lock (lane.Gate)
                        stillQueued = lane.Items.Any(x => x.Id == next.Id && x.Status == "queued");
                    if (!stillQueued) break;
                    await Task.Delay(1500);
                }

                lock (lane.Gate)
                {
                    var idx = lane.Items.FindIndex(x => x.Id == next.Id && x.Status == "queued");
                    if (idx < 0) continue;
                    if (next.Agent == "codex" && DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - next.CreatedAt >= 600_000)
                    {
                        lane.Items[idx] = next with { Status = "failed", Error = "Not sent after 10 minutes. Close the chat in desktop Codex, then tap Send now." };
                        continue;
                    }
                    next = lane.Items[idx] with { Status = "sending" };
                    lane.Items[idx] = next;
                }

                var (status, body) = await DispatchAsync(next, CancellationToken.None);
                // Only explicit writer/busy conflicts are safe to retry. A timeout may have started a turn.
                var retry = RetryCodexConflict(next.Agent, status, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() - next.CreatedAt);
                lock (lane.Gate)
                {
                    if (status is >= 200 and < 300)
                    {
                        lane.Items.RemoveAll(x => x.Id == next.Id);
                        lane.LastDispatchedAt = Environment.TickCount64;
                    }
                    else
                    {
                        var idx = lane.Items.FindIndex(x => x.Id == next.Id);
                        if (idx >= 0) lane.Items[idx] = next with {
                            Status = retry ? "queued" : "failed",
                            Error = retry ? "Waiting for desktop Codex to release this chat. Close the chat on your PC. Retrying for up to 10 minutes." : ExtractError(body)
                        };
                    }
                }
                if (retry) await Task.Delay(15_000);
            }
        }
        catch
        {
            lock (lane.Gate) lane.WorkerRunning = false;
        }
    }

    private static async Task<bool> IsSessionBusyAsync(string agent, string sessionId)
    {
        try
        {
            if (_sessions is not null)
            {
                var row = _sessions.Snapshot().FirstOrDefault(s => string.Equals(s.Id, sessionId, StringComparison.Ordinal));
                if (row is not null && row.Status == "busy") return true;
            }
            if (agent == "antigravity")
                return await AntigravityChat.IsConversationBusyAsync(sessionId, CancellationToken.None);
            if (agent == "codex")
                return await CodexChat.IsThreadBusyAsync(sessionId, CancellationToken.None);
        }
        catch { }
        return false;
    }

    private static Task<(int Status, object Body)> DispatchAsync(QueuedPrompt item, CancellationToken ct) =>
        AntigravityChat.DispatchPromptAsync(item.Agent, item.Prompt, item.SessionId, null, null, item.Images, ct);

    private static string ExtractError(object body)
    {
        var prop = body.GetType().GetProperty("error");
        return prop?.GetValue(body) as string ?? "Could not send queued message.";
    }
}
