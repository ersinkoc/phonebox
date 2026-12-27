#pragma warning disable CS0618
using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Threading.Channels;
#if WINDOWS
using NAudio.CoreAudioApi;
using NAudio.Wave;
#endif

namespace PhoneBox.Agent;

/// <summary>
/// Streams Windows desktop playback audio (WASAPI loopback) to any number of connected Android phones and browser PWAs
/// simultaneously, with independent Left / Right / Stereo channel routing, volume, mute, and sync delay per device.
/// Capture runs only while enabled and at least one client is streaming.
/// </summary>
public sealed class PhoneSpeaker(ConfigStore config, PushStore push, ILogger<PhoneSpeaker> log) : IDisposable
{
    public const int TargetSampleRate = 48_000;
    public const int ChunkFrames = 960; // 20 ms at 48 kHz
    public const int MaxDelayMs = 300;
    public const int HeaderBytes = 8;
    public const int PcmBytes = ChunkFrames * 2 * sizeof(short); // 3840 bytes stereo Int16LE
    public const byte FlagSilent = 0x01;
    public const byte FlagLeft = 0x02;
    public const byte FlagRight = 0x04;

    private static readonly JsonSerializerOptions JsonOpts = new(JsonSerializerDefaults.Web);

    private readonly ConcurrentDictionary<string, ClientConn> _clients = new(StringComparer.Ordinal);
    private readonly Lock _gate = new();
    private volatile int _levelLeft;
    private volatile int _levelRight;
    private volatile string _outputDevice = "";
    private volatile string? _error;
    private uint _seq;
    private int _silentChunks;
    private bool _disposed;

    // Resampling & chunk assembly buffers (accessed only on capture callback thread)
    private readonly float[] _chunkL = new float[ChunkFrames];
    private readonly float[] _chunkR = new float[ChunkFrames];
    private int _chunkPos;
    private double _resamplePhase;
    private float _prevL, _prevR;
    private bool _hasPrev;

#if WINDOWS
    private WasapiLoopbackCapture? _capture;
    private Action? _release;
    private string? _deviceId;
    private System.Threading.Timer? _watchTimer;
#endif

    public bool Supported => OperatingSystem.IsWindows();

    public bool Active
    {
        get
        {
#if WINDOWS
            lock (_gate) return _capture is not null;
#else
            return false;
#endif
        }
    }

    public sealed record DeviceSnapshot(
        string Id,
        string Name,
        string Kind,
        string Channel,
        int Volume,
        bool Muted,
        int DelayMs,
        bool Connected,
        bool AutoListen);

    public sealed record SpeakerSnapshot(
        bool Supported,
        bool Enabled,
        bool Active,
        string OutputDevice,
        int LevelLeft,
        int LevelRight,
        int ConnectedCount,
        string? Error,
        DeviceSnapshot[] Devices);

    public SpeakerSnapshot Snapshot()
    {
        var sc = config.Get().Speaker;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        var list = new List<DeviceSnapshot>();

        foreach (var kv in _clients)
        {
            var c = kv.Value;
            seen.Add(c.Id);
            var saved = sc.Devices.GetValueOrDefault(c.Id);
            list.Add(new DeviceSnapshot(
                c.Id,
                saved?.Name ?? c.Name,
                c.Kind,
                NormalizeChannel(saved?.Channel ?? c.Channel),
                ClampVolume(saved?.Volume ?? c.Volume),
                saved?.Muted ?? c.Muted,
                ClampDelay(saved?.DelayMs ?? c.DelayMs),
                true,
                saved?.AutoListen ?? false));
        }

        foreach (var kv in sc.Devices)
        {
            if (seen.Contains(kv.Key)) continue;
            var d = kv.Value;
            list.Add(new DeviceSnapshot(
                kv.Key,
                string.IsNullOrWhiteSpace(d.Name) ? kv.Key : d.Name,
                d.Kind is "android" or "pwa" ? d.Kind : "pwa",
                NormalizeChannel(d.Channel),
                ClampVolume(d.Volume),
                d.Muted,
                ClampDelay(d.DelayMs),
                false,
                d.AutoListen));
        }

        list.Sort((a, b) =>
        {
            var c = b.Connected.CompareTo(a.Connected);
            if (c != 0) return c;
            var k = string.Compare(a.Kind, b.Kind, StringComparison.Ordinal);
            return k != 0 ? k : string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
        });

        return new SpeakerSnapshot(
            Supported,
            sc.Enabled,
            Active,
            _outputDevice,
            Active ? _levelLeft : 0,
            Active ? _levelRight : 0,
            _clients.Count,
            _error,
            list.ToArray());
    }

    public sealed record ActionRequest(
        string? Op,
        string? Id,
        string? Name,
        string? Kind,
        string? Channel,
        int? Volume,
        bool? Muted,
        int? DelayMs,
        bool? Enabled,
        bool? Listen);

    public SpeakerSnapshot ApplyAction(ActionRequest req)
    {
        var op = (req.Op ?? "").Trim().ToLowerInvariant();
        string? remoteTargetId = null;
        bool? remoteListen = null;

        config.SetSpeaker(sc =>
        {
            switch (op)
            {
                case "enable":
                    sc.Enabled = true;
                    break;
                case "disable":
                    sc.Enabled = false;
                    break;
                case "toggle":
                    sc.Enabled = req.Enabled ?? !sc.Enabled;
                    break;
                case "set":
                {
                    var id = SanitizeId(req.Id);
                    if (id is null) break;
                    var d = GetOrCreateSaved(sc, id, req.Name, req.Kind);
                    if (!string.IsNullOrWhiteSpace(req.Name)) d.Name = SanitizeName(req.Name, d.Name);
                    if (req.Kind is "android" or "pwa") d.Kind = req.Kind;
                    if (req.Channel is not null) d.Channel = NormalizeChannel(req.Channel);
                    if (req.Volume.HasValue) d.Volume = ClampVolume(req.Volume.Value);
                    if (req.Muted.HasValue) d.Muted = req.Muted.Value;
                    if (req.DelayMs.HasValue) d.DelayMs = ClampDelay(req.DelayMs.Value);
                    if (req.Listen.HasValue)
                    {
                        d.AutoListen = req.Listen.Value;
                        remoteTargetId = id;
                        remoteListen = req.Listen.Value;
                        if (req.Listen.Value) sc.Enabled = true;
                    }
                    if (_clients.TryGetValue(id, out var live)) live.SyncFrom(d);
                    break;
                }
                case "remote-listen":
                {
                    var id = SanitizeId(req.Id);
                    var listen = req.Listen ?? true;
                    if (listen) sc.Enabled = true;
                    if (id is not null)
                    {
                        var d = GetOrCreateSaved(sc, id, req.Name, req.Kind ?? "android");
                        d.AutoListen = listen;
                        remoteTargetId = id;
                        remoteListen = listen;
                    }
                    else
                    {
                        remoteTargetId = "*";
                        remoteListen = listen;
                    }
                    break;
                }
                case "split-lr":
                {
                    var ordered = OrderedIdsForPreset(sc);
                    for (var i = 0; i < ordered.Count; i++)
                    {
                        var id = ordered[i];
                        var d = GetOrCreateSaved(sc, id, null, null);
                        d.Channel = i == 0 ? "left" : i == 1 ? "right" : "stereo";
                        if (_clients.TryGetValue(id, out var live)) live.SyncFrom(d);
                    }
                    break;
                }
                case "swap-lr":
                {
                    var ids = new HashSet<string>(sc.Devices.Keys, StringComparer.Ordinal);
                    foreach (var k in _clients.Keys) ids.Add(k);
                    foreach (var id in ids)
                    {
                        var d = GetOrCreateSaved(sc, id, null, null);
                        d.Channel = d.Channel switch { "left" => "right", "right" => "left", _ => d.Channel };
                        if (_clients.TryGetValue(id, out var live)) live.SyncFrom(d);
                    }
                    break;
                }
                case "all-stereo":
                {
                    var ids = new HashSet<string>(sc.Devices.Keys, StringComparer.Ordinal);
                    foreach (var k in _clients.Keys) ids.Add(k);
                    foreach (var id in ids)
                    {
                        var d = GetOrCreateSaved(sc, id, null, null);
                        d.Channel = "stereo";
                        if (_clients.TryGetValue(id, out var live)) live.SyncFrom(d);
                    }
                    break;
                }
                case "remove":
                {
                    var id = SanitizeId(req.Id);
                    if (id is not null && !_clients.ContainsKey(id))
                        sc.Devices.Remove(id);
                    break;
                }
            }
        });

        ReconcileCapture();
        BroadcastStateToWebSockets();

        if (remoteTargetId is not null && remoteListen.HasValue)
        {
            push.Emit("speaker", JsonSerializer.SerializeToElement(new
            {
                id = remoteTargetId,
                listen = remoteListen.Value,
            }));
        }

        return Snapshot();
    }

    private List<string> OrderedIdsForPreset(SpeakerConfig sc)
    {
        var connected = _clients.Values
            .OrderBy(c => c.Kind == "android" ? 0 : 1)
            .ThenBy(c => c.ConnectedAt)
            .Select(c => c.Id)
            .ToList();
        if (connected.Count >= 2) return connected;
        foreach (var id in sc.Devices.Keys)
            if (!connected.Contains(id)) connected.Add(id);
        return connected;
    }

    private SpeakerDeviceConfig GetOrCreateSaved(SpeakerConfig sc, string id, string? name, string? kind)
    {
        if (!sc.Devices.TryGetValue(id, out var d))
        {
            var live = _clients.GetValueOrDefault(id);
            d = new SpeakerDeviceConfig
            {
                Name = SanitizeName(name ?? live?.Name, id),
                Kind = kind is "android" or "pwa" ? kind : (live?.Kind ?? "pwa"),
                Channel = live?.Channel ?? "stereo",
                Volume = live?.Volume ?? 100,
                Muted = live?.Muted ?? false,
                DelayMs = live?.DelayMs ?? 0,
            };
            sc.Devices[id] = d;
        }
        return d;
    }

    /// <summary>Streams length-prefixed binary PCM packets over HTTP for Android native AudioTrack clients.</summary>
    public async Task ServeHttpStreamAsync(HttpContext ctx, string? rawId, string? rawName, string? rawKind, CancellationToken ct)
    {
        var client = RegisterClient(rawId, rawName, rawKind is "pwa" ? "pwa" : "android", ws: null);
        try
        {
            ctx.Response.StatusCode = StatusCodes.Status200OK;
            ctx.Response.ContentType = "application/octet-stream";
            ctx.Response.Headers.CacheControl = "no-store";
            ctx.Response.Headers["X-Accel-Buffering"] = "no";
            await ctx.Response.StartAsync(ct);

            var lenBuf = new byte[4];
            var reader = client.Frames.Reader;
            while (!ct.IsCancellationRequested)
            {
                using var waitCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                waitCts.CancelAfter(500);
                byte[]? packet = null;
                try
                {
                    if (await reader.WaitToReadAsync(waitCts.Token) && reader.TryRead(out var p))
                        packet = p;
                }
                catch (OperationCanceledException) when (!ct.IsCancellationRequested)
                {
                    // Send a 0-length keepalive ping so Android's socket read never times out while silent
                    BinaryPrimitives.WriteInt32LittleEndian(lenBuf, 0);
                    await ctx.Response.Body.WriteAsync(lenBuf, ct);
                    await ctx.Response.Body.FlushAsync(ct);
                    continue;
                }

                if (packet is null) continue;
                BinaryPrimitives.WriteInt32LittleEndian(lenBuf, packet.Length);
                await ctx.Response.Body.WriteAsync(lenBuf, ct);
                await ctx.Response.Body.WriteAsync(packet, ct);
                await ctx.Response.Body.FlushAsync(ct);
            }
        }
        catch (OperationCanceledException) { }
        catch (IOException) { }
        finally
        {
            UnregisterClient(client);
        }
    }

    /// <summary>Streams WebSocket binary PCM packets + JSON state updates for browser PWA clients.</summary>
    public async Task ServeWebSocketAsync(WebSocket ws, string? rawId, string? rawName, string? rawKind, CancellationToken ct)
    {
        var client = RegisterClient(rawId, rawName, rawKind is "android" ? "android" : "pwa", ws);
        try
        {
            await SendStateJsonAsync(ws, ct);

            using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct);
            var sendTask = Task.Run(async () =>
            {
                var reader = client.Frames.Reader;
                try
                {
                    while (!linked.IsCancellationRequested && ws.State == WebSocketState.Open)
                    {
                        var packet = await reader.ReadAsync(linked.Token);
                        if (ws.State != WebSocketState.Open) break;
                        await client.SendLock.WaitAsync(linked.Token);
                        try
                        {
                            if (ws.State == WebSocketState.Open)
                                await ws.SendAsync(packet, WebSocketMessageType.Binary, true, linked.Token);
                        }
                        finally { client.SendLock.Release(); }
                    }
                }
                catch (OperationCanceledException) { }
                catch (WebSocketException) { }
            }, linked.Token);

            var rxBuf = new byte[4096];
            while (!linked.IsCancellationRequested && ws.State == WebSocketState.Open)
            {
                var res = await ws.ReceiveAsync(rxBuf, linked.Token);
                if (res.MessageType == WebSocketMessageType.Close)
                {
                    if (ws.State == WebSocketState.CloseReceived)
                        await ws.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "Closing", linked.Token);
                    break;
                }
                if (res.MessageType == WebSocketMessageType.Text && res.Count > 0)
                {
                    try
                    {
                        using var doc = JsonDocument.Parse(rxBuf.AsMemory(0, res.Count));
                        var root = doc.RootElement;
                        var type = root.TryGetProperty("type", out var tp) ? tp.GetString() : null;
                        if (type == "ping")
                        {
                            var t = root.TryGetProperty("t", out var tv) ? tv.GetDouble() : 0;
                            await SendTextAsync(client, JsonSerializer.Serialize(new { type = "pong", t }, JsonOpts), linked.Token);
                        }
                        else if (type == "hello")
                        {
                            var newName = root.TryGetProperty("name", out var np) ? np.GetString() : null;
                            if (!string.IsNullOrWhiteSpace(newName))
                                ApplyAction(new ActionRequest("set", client.Id, newName, client.Kind, null, null, null, null, null, null));
                        }
                        else if (type == "action")
                        {
                            var act = root.Deserialize<ActionRequest>(JsonOpts);
                            if (act is not null) ApplyAction(act);
                        }
                    }
                    catch (JsonException) { }
                }
            }

            linked.Cancel();
            try { await sendTask; } catch { }
        }
        catch (OperationCanceledException) { }
        catch (WebSocketException) { }
        finally
        {
            UnregisterClient(client);
        }
    }

    private ClientConn RegisterClient(string? rawId, string? rawName, string kind, WebSocket? ws)
    {
        var id = SanitizeId(rawId) ?? $"{kind}-{Guid.NewGuid():N}"[..16];
        var fallbackName = kind == "android" ? "Android Phone" : "Web PWA";
        var name = SanitizeName(rawName, fallbackName);

        SpeakerDeviceConfig? saved = null;
        config.SetSpeaker(sc =>
        {
            if (!sc.Devices.TryGetValue(id, out saved))
            {
                saved = new SpeakerDeviceConfig
                {
                    Name = name,
                    Kind = kind,
                    Channel = "stereo",
                    Volume = 100,
                    Muted = false,
                    DelayMs = 0,
                };
                sc.Devices[id] = saved;
            }
            else
            {
                if (string.IsNullOrWhiteSpace(saved.Name) && !string.IsNullOrWhiteSpace(name))
                    saved.Name = name;
                saved.Kind = kind;
            }
        });

        saved ??= new SpeakerDeviceConfig { Name = name, Kind = kind, Channel = "stereo", Volume = 100 };
        var client = new ClientConn(id, saved.Name, kind, ws);
        client.SyncFrom(saved);

        if (_clients.TryGetValue(id, out var existing))
        {
            existing.Frames.Writer.TryComplete();
        }
        _clients[id] = client;
        log.LogInformation("phone speaker connected: {Id} ({Name}, {Kind}, ch={Channel})", id, client.Name, kind, client.Channel);

        ReconcileCapture();
        BroadcastStateToWebSockets();
        return client;
    }

    private void UnregisterClient(ClientConn client)
    {
        if (_clients.TryGetValue(client.Id, out var current) && ReferenceEquals(current, client))
            _clients.TryRemove(client.Id, out _);
        client.Frames.Writer.TryComplete();
        client.Dispose();
        log.LogInformation("phone speaker disconnected: {Id} ({Name})", client.Id, client.Name);

        ReconcileCapture();
        BroadcastStateToWebSockets();
    }

    private async Task SendStateJsonAsync(WebSocket ws, CancellationToken ct)
    {
        var payload = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new { type = "state", state = Snapshot() }, JsonOpts));
        if (ws.State == WebSocketState.Open)
            await ws.SendAsync(payload, WebSocketMessageType.Text, true, ct);
    }

    private static async Task SendTextAsync(ClientConn client, string text, CancellationToken ct)
    {
        if (client.Ws is not { State: WebSocketState.Open } ws) return;
        var bytes = Encoding.UTF8.GetBytes(text);
        await client.SendLock.WaitAsync(ct);
        try
        {
            if (ws.State == WebSocketState.Open)
                await ws.SendAsync(bytes, WebSocketMessageType.Text, true, ct);
        }
        finally { client.SendLock.Release(); }
    }

    private void BroadcastStateToWebSockets()
    {
        var json = JsonSerializer.Serialize(new { type = "state", state = Snapshot() }, JsonOpts);
        foreach (var client in _clients.Values)
        {
            if (client.Ws is { State: WebSocketState.Open })
                _ = Task.Run(async () =>
                {
                    try { await SendTextAsync(client, json, CancellationToken.None); }
                    catch { }
                });
        }
    }

    private void ReconcileCapture()
    {
#if WINDOWS
        var want = !_disposed && config.Get().Speaker.Enabled && !_clients.IsEmpty;
        if (want) StartCapture();
        else StopCapture();
#endif
    }

#if WINDOWS
    private static (string? Id, string Name) DefaultOutputInfo()
    {
        try
        {
            using var enumerator = new MMDeviceEnumerator();
            using var device = enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            return (device.ID, device.FriendlyName ?? "Default output");
        }
        catch { return (null, ""); }
    }

    private void StartCapture()
    {
        lock (_gate)
        {
            if (_disposed || _capture is not null) return;
            try
            {
                using var enumerator = new MMDeviceEnumerator();
                var device = enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
                var capture = new WasapiLoopbackCapture(device);
                var fmt = capture.WaveFormat;
                var deviceId = device.ID;
                _outputDevice = device.FriendlyName ?? "Default output";
                _deviceId = deviceId;
                _error = null;
                _chunkPos = 0;
                _resamplePhase = 0;
                _hasPrev = false;
                _silentChunks = 0;

                var disposed = 0;
                Action release = () =>
                {
                    if (Interlocked.Exchange(ref disposed, 1) != 0) return;
                    try { capture.Dispose(); } catch { }
                    try { device.Dispose(); } catch { }
                };

                capture.DataAvailable += (_, e) =>
                {
                    if (e.BytesRecorded <= 0) return;
                    ProcessCapturedBytes(e.Buffer.AsSpan(0, e.BytesRecorded), fmt);
                };
                capture.RecordingStopped += (_, e) =>
                {
                    release();
                    if (e.Exception is not null)
                    {
                        _error = e.Exception.Message;
                        log.LogWarning("phone speaker capture stopped: {Msg}", e.Exception.Message);
                    }
                    lock (_gate)
                    {
                        if (ReferenceEquals(_capture, capture))
                        {
                            _capture = null;
                            _release = null;
                        }
                    }
                };

                capture.StartRecording();
                _capture = capture;
                _release = release;
                _watchTimer ??= new System.Threading.Timer(_ => WatchOutputDevice(), null, 2000, 2000);
                log.LogInformation("phone speaker capture started on {Device} ({Rate} Hz, {Ch} ch, {Bits} bit)",
                    _outputDevice, fmt.SampleRate, fmt.Channels, fmt.BitsPerSample);
            }
            catch (Exception ex)
            {
                _error = ex.Message;
                log.LogWarning("phone speaker capture failed: {Msg}", ex.Message);
            }
        }
    }

    private void StopCapture()
    {
        WasapiLoopbackCapture? cap;
        Action? rel;
        System.Threading.Timer? timer;
        lock (_gate)
        {
            cap = _capture;
            rel = _release;
            timer = _watchTimer;
            _capture = null;
            _release = null;
            _watchTimer = null;
            _deviceId = null;
        }
        timer?.Dispose();
        if (cap is not null)
        {
            try { cap.StopRecording(); }
            catch { rel?.Invoke(); }
        }
        _levelLeft = 0;
        _levelRight = 0;
    }

    private void WatchOutputDevice()
    {
        if (_disposed || _clients.IsEmpty || !config.Get().Speaker.Enabled)
        {
            StopCapture();
            return;
        }
        var (id, _) = DefaultOutputInfo();
        string? cur;
        bool running;
        lock (_gate) { cur = _deviceId; running = _capture is not null; }
        if (!running)
        {
            StartCapture();
            return;
        }
        if (id is not null && cur is not null && !string.Equals(id, cur, StringComparison.Ordinal))
        {
            log.LogInformation("phone speaker output device changed, restarting capture");
            StopCapture();
            StartCapture();
        }
    }

    private void ProcessCapturedBytes(ReadOnlySpan<byte> buf, WaveFormat fmt)
    {
        var ch = Math.Max(1, fmt.Channels);
        var bits = fmt.BitsPerSample;
        var sampleBytes = bits / 8;
        var frameBytes = fmt.BlockAlign > 0 ? fmt.BlockAlign : ch * sampleBytes;
        if (frameBytes <= 0 || sampleBytes <= 0) return;
        var isFloat = fmt.Encoding == WaveFormatEncoding.IeeeFloat || (fmt.Encoding == WaveFormatEncoding.Extensible && bits == 32);
        var srcRate = Math.Max(8000, fmt.SampleRate);
        var srcFrames = buf.Length / frameBytes;
        if (srcFrames <= 0) return;

        if (srcRate == TargetSampleRate)
        {
            for (var i = 0; i < srcFrames; i++)
            {
                ReadStereoSample(buf, i * frameBytes, ch, bits, sampleBytes, isFloat, out var l, out var r);
                PushStereoSample(l, r);
            }
            return;
        }

        // Linear interpolation resampler to 48 kHz
        var step = (double)srcRate / TargetSampleRate;
        var i0 = 0;
        if (!_hasPrev)
        {
            ReadStereoSample(buf, 0, ch, bits, sampleBytes, isFloat, out _prevL, out _prevR);
            _hasPrev = true;
            _resamplePhase = 0;
            i0 = 1;
        }
        for (var i = i0; i < srcFrames; i++)
        {
            ReadStereoSample(buf, i * frameBytes, ch, bits, sampleBytes, isFloat, out var curL, out var curR);
            while (_resamplePhase < 1.0)
            {
                var t = (float)_resamplePhase;
                PushStereoSample(_prevL + (curL - _prevL) * t, _prevR + (curR - _prevR) * t);
                _resamplePhase += step;
            }
            _resamplePhase -= 1.0;
            _prevL = curL;
            _prevR = curR;
        }
    }

    private static void ReadStereoSample(ReadOnlySpan<byte> buf, int off, int ch, int bits, int sampleBytes, bool isFloat, out float l, out float r)
    {
        l = ReadOne(buf, off, bits, isFloat);
        r = ch >= 2 ? ReadOne(buf, off + sampleBytes, bits, isFloat) : l;
    }

    private static float ReadOne(ReadOnlySpan<byte> buf, int off, int bits, bool isFloat)
    {
        var s = buf[off..];
        var v = isFloat ? BitConverter.ToSingle(s)
            : bits == 32 ? BitConverter.ToInt32(s) / 2147483648f
            : bits == 16 ? BitConverter.ToInt16(s) / 32768f
            : 0f;
        return float.IsFinite(v) ? Math.Clamp(v, -2f, 2f) : 0f;
    }
#endif

    private void PushStereoSample(float l, float r)
    {
        _chunkL[_chunkPos] = l;
        _chunkR[_chunkPos] = r;
        _chunkPos++;
        if (_chunkPos >= ChunkFrames)
        {
            _chunkPos = 0;
            DispatchChunk(_chunkL, _chunkR);
        }
    }

    internal void DispatchChunk(ReadOnlySpan<float> srcL, ReadOnlySpan<float> srcR)
    {
        float peakL = 0, peakR = 0;
        for (var i = 0; i < ChunkFrames; i++)
        {
            var al = MathF.Abs(srcL[i]);
            var ar = MathF.Abs(srcR[i]);
            if (al > peakL) peakL = al;
            if (ar > peakR) peakR = ar;
        }
        _levelLeft = (int)MathF.Round(Math.Clamp(peakL, 0f, 1f) * 100f);
        _levelRight = (int)MathF.Round(Math.Clamp(peakR, 0f, 1f) * 100f);

        var quiet = peakL < 0.0004f && peakR < 0.0004f;
        if (quiet) _silentChunks++;
        else _silentChunks = 0;
        var sendSilent = _silentChunks > 12; // ~240ms of silence before dropping audio payload

        var seq = ++_seq;
        foreach (var client in _clients.Values)
        {
            var packet = client.BuildPacket(seq, srcL, srcR, sendSilent);
            client.Frames.Writer.TryWrite(packet);
        }
    }

    public static string NormalizeChannel(string? channel) => channel?.Trim().ToLowerInvariant() switch
    {
        "left" or "l" => "left",
        "right" or "r" => "right",
        _ => "stereo",
    };

    public static int ClampVolume(int vol) => Math.Clamp(vol, 0, 150);
    public static int ClampDelay(int ms) => Math.Clamp(ms, 0, MaxDelayMs);

    private static string? SanitizeId(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var sb = new StringBuilder(Math.Min(raw.Length, 48));
        foreach (var c in raw.Trim())
        {
            if (char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.')
            {
                sb.Append(c);
                if (sb.Length >= 48) break;
            }
        }
        return sb.Length > 0 ? sb.ToString() : null;
    }

    private static string SanitizeName(string? raw, string fallback)
    {
        var s = (raw ?? "").Trim();
        if (s.Length == 0) return fallback;
        return s.Length > 40 ? s[..40] : s;
    }

    public void Dispose()
    {
        _disposed = true;
#if WINDOWS
        StopCapture();
#endif
        foreach (var c in _clients.Values)
        {
            c.Frames.Writer.TryComplete();
            c.Dispose();
        }
        _clients.Clear();
    }

    private sealed class ClientConn(string id, string name, string kind, WebSocket? ws) : IDisposable
    {
        public string Id { get; } = id;
        public volatile string Name = name;
        public string Kind { get; } = kind;
        public WebSocket? Ws { get; } = ws;
        public long ConnectedAt { get; } = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        public SemaphoreSlim SendLock { get; } = new(1, 1);

        public volatile string Channel = "stereo";
        public volatile int Volume = 100;
        public volatile bool Muted;
        public volatile int DelayMs;

        public Channel<byte[]> Frames { get; } = System.Threading.Channels.Channel.CreateBounded<byte[]>(
            new BoundedChannelOptions(4)
            {
                SingleReader = true,
                SingleWriter = false,
                FullMode = BoundedChannelFullMode.DropOldest,
            });

        // Per-client stereo delay ring buffer (only allocated if DelayMs > 0)
        private float[]? _delayL;
        private float[]? _delayR;
        private int _delayWrite;
        private const int DelayRingLen = (TargetSampleRate * MaxDelayMs / 1000) + ChunkFrames;

        public void SyncFrom(SpeakerDeviceConfig d)
        {
            Name = d.Name;
            Channel = NormalizeChannel(d.Channel);
            Volume = ClampVolume(d.Volume);
            Muted = d.Muted;
            DelayMs = ClampDelay(d.DelayMs);
        }

        public byte[] BuildPacket(uint seq, ReadOnlySpan<float> srcL, ReadOnlySpan<float> srcR, bool sourceSilent)
        {
            var chMode = Channel;
            var muted = Muted || Volume <= 0;
            var delayMs = DelayMs;
            byte flags = 0;
            if (chMode == "left") flags |= FlagLeft;
            else if (chMode == "right") flags |= FlagRight;

            // Keep feeding delay ring even during brief silence so delayed tail plays cleanly
            float[]? dL = null, dR = null;
            var delaySamples = delayMs * (TargetSampleRate / 1000);
            if (delaySamples > 0)
            {
                _delayL ??= new float[DelayRingLen];
                _delayR ??= new float[DelayRingLen];
                dL = _delayL;
                dR = _delayR;
            }

            if (muted || (sourceSilent && delaySamples == 0))
            {
                flags |= FlagSilent;
                var tiny = new byte[HeaderBytes];
                WriteHeader(tiny, seq, flags);
                return tiny;
            }

            var gain = Volume / 100f;
            var pkt = new byte[HeaderBytes + PcmBytes];
            WriteHeader(pkt, seq, flags);
            var pcm = pkt.AsSpan(HeaderBytes);

            for (var i = 0; i < ChunkFrames; i++)
            {
                float l = srcL[i], r = srcR[i];
                if (dL is not null && dR is not null)
                {
                    dL[_delayWrite] = l;
                    dR[_delayWrite] = r;
                    var readIdx = _delayWrite - delaySamples;
                    if (readIdx < 0) readIdx += DelayRingLen;
                    l = dL[readIdx];
                    r = dR[readIdx];
                    _delayWrite++;
                    if (_delayWrite >= DelayRingLen) _delayWrite = 0;
                }

                float outL, outR;
                if (chMode == "left")
                {
                    outL = outR = l * gain;
                }
                else if (chMode == "right")
                {
                    outL = outR = r * gain;
                }
                else
                {
                    outL = l * gain;
                    outR = r * gain;
                }

                var sL = (short)Math.Clamp(MathF.Round(outL * 32767f), -32768f, 32767f);
                var sR = (short)Math.Clamp(MathF.Round(outR * 32767f), -32768f, 32767f);
                var off = i * 4;
                BinaryPrimitives.WriteInt16LittleEndian(pcm[off..], sL);
                BinaryPrimitives.WriteInt16LittleEndian(pcm[(off + 2)..], sR);
            }
            return pkt;
        }

        private static void WriteHeader(Span<byte> buf, uint seq, byte flags)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(buf, seq);
            BinaryPrimitives.WriteUInt16LittleEndian(buf[4..], TargetSampleRate);
            buf[6] = 2;
            buf[7] = flags;
        }

        public void Dispose() => SendLock.Dispose();
    }
}
