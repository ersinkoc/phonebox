using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.Logging.Abstractions;
using PhoneBox.Agent;
using Xunit;

/// <summary>
/// The voice channel list is read a few servers at a time: every server Discord reports is read eventually, however many
/// there are, without one long pass holding up the connection's loop.
/// </summary>
public sealed class DiscordBatchTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("phonebox-discord-batch-").FullName;

    public void Dispose() { try { Directory.Delete(_dir, recursive: true); } catch { } }

    private static string[] Ids(int n) => [.. Enumerable.Range(1, n).Select(i => i.ToString())];

    // ---- picking the batch ----

    [Fact]
    public void Servers_never_read_come_first_in_the_order_Discord_listed_them()
    {
        var readAt = new Dictionary<string, long> { ["1"] = 100, ["2"] = 50 };
        Assert.Equal(["3", "4", "2"], DiscordMonitor.NextGuildBatch(["1", "2", "3", "4"], readAt, 3));
    }

    [Fact]
    public void Once_all_are_read_the_ones_read_longest_ago_come_next()
    {
        var readAt = new Dictionary<string, long> { ["a"] = 30, ["b"] = 10, ["c"] = 20 };
        Assert.Equal(["b", "c"], DiscordMonitor.NextGuildBatch(["a", "b", "c"], readAt, 2));
    }

    [Fact]
    public void A_server_listed_twice_is_read_once()
    {
        Assert.Equal(["1", "2"], DiscordMonitor.NextGuildBatch(["1", "1", "2"], new Dictionary<string, long>(), 5));
    }

    [Fact]
    public void Batches_cover_every_server_without_repeats_until_all_are_read()
    {
        var ids = Ids(150);
        var readAt = new Dictionary<string, long>();
        var picked = new List<string>();
        for (long pass = 1; readAt.Count < ids.Length; pass++)
        {
            var batch = DiscordMonitor.NextGuildBatch(ids, readAt, DiscordMonitor.GuildBatch);
            Assert.Equal(DiscordMonitor.GuildBatch, batch.Count);
            picked.AddRange(batch);
            foreach (var id in batch) readAt[id] = pass;
        }
        Assert.Equal(ids, picked.Take(ids.Length)); // each once, in Discord's order
        // the last batch is filled up with the servers read longest ago
        Assert.Equal(ids.Take(picked.Count - ids.Length), picked.Skip(ids.Length));
    }

    // ---- over a pipe that stands in for Discord ----

    private DiscordMonitor Monitor()
    {
        var path = Path.Combine(_dir, "config.json");
        File.WriteAllText(path, JsonSerializer.Serialize(new { discord = new { enabled = true, clientId = "1", clientSecret = "s" } }));
        return new(new ConfigStore(path), NullLogger<DiscordMonitor>.Instance);
    }

    /// <summary>Answers GET_GUILDS with <paramref name="guilds"/> servers, each with one voice channel; GET_CHANNELS of the <paramref name="refuse"/> servers answers with an error.</summary>
    private static async Task Serve(Stream s, int guilds, ISet<string> refuse, List<string> asked, CancellationToken ct)
    {
        var head = new byte[8];
        while (!ct.IsCancellationRequested)
        {
            await s.ReadExactlyAsync(head, ct);
            var body = new byte[BitConverter.ToInt32(head, 4)];
            await s.ReadExactlyAsync(body, ct);
            var r = JsonNode.Parse(Encoding.UTF8.GetString(body))!.AsObject();
            var cmd = (string)r["cmd"]!;
            var gid = (string?)r["args"]?["guild_id"];
            if (cmd == "GET_CHANNELS") lock (asked) asked.Add(gid!);
            JsonNode data = cmd switch
            {
                "GET_GUILDS" => new JsonObject { ["guilds"] = new JsonArray([.. Ids(guilds).Select(i => (JsonNode)new JsonObject { ["id"] = i, ["name"] = "Server " + i })]) },
                "GET_GUILD" => new JsonObject { ["id"] = gid },
                "GET_CHANNELS" => new JsonObject { ["channels"] = new JsonArray(new JsonObject { ["id"] = "v" + gid, ["name"] = "Voice", ["type"] = 2 }) },
                _ => new JsonObject(),
            };
            var error = cmd == "GET_CHANNELS" && refuse.Contains(gid!);
            var answer = new JsonObject { ["cmd"] = cmd, ["evt"] = error ? "ERROR" : null, ["nonce"] = (string?)r["nonce"], ["data"] = error ? new JsonObject { ["message"] = "no" } : data };
            var bytes = Encoding.UTF8.GetBytes(answer.ToJsonString());
            var frame = new byte[8 + bytes.Length];
            BitConverter.TryWriteBytes(frame.AsSpan(0, 4), 1);
            BitConverter.TryWriteBytes(frame.AsSpan(4, 4), bytes.Length);
            bytes.CopyTo(frame, 8);
            await s.WriteAsync(frame, ct);
        }
    }

    private static async Task WithDiscord(DiscordMonitor monitor, int guilds, ISet<string> refuse, List<string> asked, Func<CancellationToken, Task> test)
    {
        var name = "pbb-" + Guid.NewGuid().ToString("N")[..12]; // short: macOS puts the socket under $TMPDIR
        await using var server = new NamedPipeServerStream(name, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
        await using var client = new NamedPipeClientStream(".", name, PipeDirection.InOut, PipeOptions.Asynchronous);
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        await Task.WhenAll(server.WaitForConnectionAsync(cts.Token), client.ConnectAsync(cts.Token));
        monitor._io = client;
        var loop = monitor.ReadLoop(client, cts.Token);
        var discord = Serve(server, guilds, refuse, asked, cts.Token);
        await test(cts.Token);
        cts.Cancel();
        try { await loop; } catch (OperationCanceledException) { }
        try { await discord; } catch (Exception ex) when (ex is OperationCanceledException or IOException) { }
    }

    [Fact]
    public Task More_than_sixty_servers_are_all_read_in_quick_batches_then_the_pace_slows()
    {
        var monitor = Monitor();
        var asked = new List<string>();
        return WithDiscord(monitor, 75, new HashSet<string>(), asked, async ct =>
        {
            var waits = new List<TimeSpan>();
            for (var i = 0; i < 4; i++) waits.Add(await monitor.RefreshVoiceChannels(ct));
            Assert.Equal(75, monitor.LoadedGuilds.Count);
            Assert.Equal(4 * DiscordMonitor.GuildBatch, asked.Count); // never more than a batch per pass
            Assert.Equal(Ids(75), asked.Take(75));                     // each server once before any is read again
            Assert.Equal([TimeSpan.Zero, TimeSpan.Zero, TimeSpan.Zero, DiscordMonitor.GuildBatchEvery], waits);
        });
    }

    [Fact]
    public Task A_server_that_does_not_answer_is_asked_again_first_without_holding_the_quick_pass_open()
    {
        var monitor = Monitor();
        var asked = new List<string>();
        return WithDiscord(monitor, 25, new HashSet<string> { "3" }, asked, async ct =>
        {
            Assert.Equal(TimeSpan.Zero, await monitor.RefreshVoiceChannels(ct));          // servers 1-20
            Assert.Equal(DiscordMonitor.GuildBatchEvery, await monitor.RefreshVoiceChannels(ct)); // 21-25 and the refused 3: every server asked
            Assert.DoesNotContain("3", monitor.LoadedGuilds);
            Assert.Equal(24, monitor.LoadedGuilds.Count);
            asked.Clear();
            await monitor.RefreshVoiceChannels(ct);
            Assert.Equal("3", asked[0]);
        });
    }
}
