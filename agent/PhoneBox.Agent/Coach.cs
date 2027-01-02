using System.Threading.Channels;

namespace PhoneBox.Agent;

/// <summary>
/// Call coach: while a call plays on this computer, the phone shows what the others just said and the topics to
/// cover, ticked by hand. It hears only what the computer plays, never a microphone.
/// <list type="bullet">
/// <item>Off unless the widget's "Let this phone start listening" option is on, on an enabled page of this phone. It
/// starts only on a tap, after the phone asked whether everyone in the call knows; nothing starts it by itself.</item>
/// <item>It ends on Stop, when the phone has not asked for <see cref="LeaseMs"/>, when the option, the widget, the server
/// or the phone's access change, and after <see cref="MaxHours"/> hours.</item>
/// <item>The sound goes to the speech server set in Settings, and nowhere else. Sound and text live in memory only and are
/// dropped at the end. Neither is logged.</item>
/// </list>
/// </summary>
public sealed class Coach : IDisposable
{
    public const string WidgetType = "coach";
    internal const int MaxTopics = 8, ShownLines = 6;
    internal const int MaxHours = 4;
    internal int LeaseMs { get; init; } = 45_000;
    internal int CheckMs { get; init; } = 1000;
    /// <summary>The output being heard, where the capture stays on it after the default one changed; null when unknown.</summary>
    internal Func<CancellationToken, Task<string?>> Output { get; init; } = _ => Task.FromResult<string?>(null);

    /// <summary>The output chosen for Listen to PC audio (Windows), or "": another choice ends the session, as it does there.</summary>
    internal Func<string> Chosen { get; init; } = () => "";

    /// <summary>How long a silence lasts before the default output is looked up, and between two looks.</summary>
    private const int SilenceMs = 2000;

    private readonly ConfigStore _config;
    private readonly Func<CancellationToken, IAsyncEnumerable<DeckAudioPacket>> _hear;
    private readonly Func<CancellationToken, Task<string?>> _unavailable;
    private readonly CoachSpeech _speech;
    private readonly ILogger _log;
    private readonly Lock _gate = new();
    private Session? _session;

    public Coach(ConfigStore config, ControlDeck deck, ILogger<Coach> log) : this(config, deck.Hear, deck.HearUnavailable, new CoachSpeech(), log) => (Output, Chosen) = (deck.HearsOutput, deck.HearsChosen);

    internal Coach(ConfigStore config, Func<CancellationToken, IAsyncEnumerable<DeckAudioPacket>> hear, Func<CancellationToken, Task<string?>> unavailable, CoachSpeech speech, ILogger log) =>
        (_config, _hear, _unavailable, _speech, _log) = (config, hear, unavailable, speech, log);

    private sealed record Line(int Id, string Text);

    private sealed class Session(string device, string widget, string setup, List<string> topics, string? language, CoachConfig server, Func<bool> authorized)
    {
        public readonly string Device = device, Widget = widget, Setup = setup;
        public readonly string? Language = language;
        public readonly List<string> Topics = topics;
        public readonly CoachConfig Server = server;
        public readonly Func<bool> Authorized = authorized;
        public readonly CancellationTokenSource End = new();
        public readonly long Started = Environment.TickCount64;
        public long Asked = Environment.TickCount64;
        public readonly List<Line> Said = [];
        public readonly bool[] Done = new bool[topics.Count];
        public int LineId;
        public bool Hearing;
        public string? Error;
    }

    private WidgetConfig? Widget(AgentConfig c, string device, string? widget) => PanelWidgets.Find(c, device, widget, WidgetType);

    private static List<string> TopicsOf(WidgetConfig w) =>
        [.. w.Strings("topics").Select(t => Dictation.Clean(t)).Where(t => t.Length > 0).Select(t => t.Length > 60 ? t[..60] : t).Take(MaxTopics)];

    /// <summary>What must stay as it was at the start: a changed option or server ends the session.</summary>
    private string SetupOf(CoachConfig c, WidgetConfig w) => string.Join('\n', [Chosen(), c.SpeechUrl, c.SpeechModel, c.SpeechKey, c.AllowOnline.ToString(),
        w.Str("language"), .. TopicsOf(w)]);

    /// <summary>Why it cannot start: "off" (the widget's option), "setup" (no speech server) or "online" (a server on the
    /// internet without the switch for it); null when it can.</summary>
    private static string? Blocked(CoachConfig c, WidgetConfig w) => w.Bool("control") != true ? "off" : c.SpeechUrl.Length == 0 ? "setup"
        : !c.AllowOnline && CoachConfig.IsOnline(c.SpeechUrl) ? "online" : null;

    /// <summary>Where the sound goes, named on the phone before the start: a host on the internet, or null.</summary>
    private static string? OnlineHost(CoachConfig c) => c.SpeechUrl.Length > 0 && CoachConfig.IsOnline(c.SpeechUrl) ? new Uri(c.SpeechUrl).Host : null;

    public async Task<(int Status, string? Error)> Start(string device, string? widget, bool told, Func<bool> authorized, CancellationToken ct)
    {
        var c = _config.Get();
        if (Widget(c, device, widget) is not { } w || Blocked(c.Coach, w) is not null) return (403, "the call coach is off or not set up");
        if (!told) return (400, "everyone in the call must know first");
        if (await _unavailable(ct) is { } reason) return (503, reason);
        // looked at again: the option, the server or the phone's access can have changed during that wait
        c = _config.Get();
        w = Widget(c, device, widget);
        if (w is null || Blocked(c.Coach, w) is not null || !authorized()) return (403, "the call coach is off or not set up");
        var s = new Session(device, widget!, SetupOf(c.Coach, w), TopicsOf(w), w.Str("language"), c.Coach, authorized);
        lock (_gate)
        {
            if (_session is not null) return (409, "the call coach is already listening");
            _session = s;
        }
        _ = Task.Run(() => Run(s), CancellationToken.None);
        return (200, null);
    }

    public bool Stop(string device, string? widget)
    {
        lock (_gate) return Mine(device, widget) is { } s && Finish(s);
    }

    public bool Tick(string device, string? widget, int topic, bool on)
    {
        lock (_gate)
        {
            if (Mine(device, widget) is not { } s || topic < 0 || topic >= s.Topics.Count) return false;
            s.Done[topic] = on;
            return true;
        }
    }

    private Session? Mine(string device, string? widget) => _session is { } s && s.Device == device && s.Widget == widget ? s : null;

    private bool Finish(Session s)
    {
        if (_session == s) _session = null;
        try { s.End.Cancel(); } catch (ObjectDisposedException) { }
        return true;
    }

    /// <summary>What the phone draws. Asking keeps the session alive, so a phone that leaves ends it.</summary>
    public object? State(string device, string? widget)
    {
        var c = _config.Get();
        if (Widget(c, device, widget) is not { } w) return null;
        lock (_gate)
        {
            if (Mine(device, widget) is { } s)
            {
                s.Asked = Environment.TickCount64;
                return new
                {
                    state = s.Hearing ? "listening" : "starting",
                    seconds = (s.Asked - s.Started) / 1000,
                    online = OnlineHost(s.Server),
                    said = s.Said.Select(l => new { id = l.Id, text = l.Text }).ToList(),
                    topics = s.Topics.Select((t, i) => new { text = t, done = s.Done[i] }).ToList(),
                    error = s.Error,
                };
            }
            return new
            {
                state = _session is not null ? "busy" : Blocked(c.Coach, w) ?? "ready",
                online = OnlineHost(c.Coach),
                topics = TopicsOf(w).Select(t => new { text = t, done = false }).ToList(),
            };
        }
    }

    private async Task Run(Session s)
    {
        var ct = s.End.Token;
        // a server slower than the talk: the oldest waiting piece is dropped, so the screen stays with the call
        var pieces = Channel.CreateBounded<byte[]>(new BoundedChannelOptions(6) { FullMode = BoundedChannelFullMode.DropOldest, SingleReader = true });
        _log.LogInformation("call coach: listening started");
        try { await await Task.WhenAny(Watch(s, ct), Hear(s, pieces.Writer, ct), Write(s, pieces.Reader, ct)); }
        catch (OperationCanceledException) { }
        catch (Exception e) { _log.LogWarning("call coach: ended by an error ({Type})", e.GetType().Name); } // never what was said
        finally
        {
            lock (_gate) { Finish(s); s.Said.Clear(); }
            _log.LogInformation("call coach: listening ended");
        }
    }

    private async Task Watch(Session s, CancellationToken ct)
    {
        while (true)
        {
            await Task.Delay(CheckMs, ct);
            var c = _config.Get();
            var now = Environment.TickCount64;
            long asked;
            lock (_gate) asked = s.Asked;
            if (now - asked > LeaseMs || now - s.Started > MaxHours * 3600_000L || !s.Authorized()) return;
            if (Widget(c, s.Device, s.Widget) is not { } w || Blocked(c.Coach, w) is not null || SetupOf(c.Coach, w) != s.Setup) return;
        }
    }

    private async Task Hear(Session s, ChannelWriter<byte[]> pieces, CancellationToken ct)
    {
        // headphones plugged in during a call: on Windows the capture ends when the default output changes, on Linux it goes
        // on, silent, on the old one: so in a silence the default output is looked up, and followed when it is another one.
        // Opening the capture again for no reason can disturb what the call itself plays
        for (var failed = 0; ; failed++)
        {
            var cutter = new SpeechCutter();
            var looked = 0;
            var moved = false;
            var output = await Output(ct);
            ct.ThrowIfCancellationRequested(); // a Stop right after Start: the output is not opened any more
            try
            {
                await foreach (var packet in _hear(ct).WithCancellation(ct))
                {
                    failed = 0;
                    if (!s.Hearing) lock (_gate) { s.Hearing = true; if (s.Error == "sound") s.Error = null; }
                    foreach (var piece in cutter.Feed(packet)) pieces.TryWrite(piece);
                    // line noise is a silence too, so the cutter says what is silent and not the packet
                    if (cutter.SilentMs < looked) looked = 0;
                    if (cutter.SilentMs - looked < SilenceMs) continue;
                    looked = cutter.SilentMs;
                    var now = await Output(ct);
                    output ??= now;
                    if (moved = now is not null && now != output) break;
                }
            }
            catch (ListenDeviceUnavailableException) { }
            if (moved) { failed = -1; continue; }
            lock (_gate) { s.Hearing = false; if (failed > 0) s.Error = "sound"; }
            await Task.Delay(Math.Min(1000 * (failed + 1), 5000), ct);
        }
    }

    private async Task Write(Session s, ChannelReader<byte[]> pieces, CancellationToken ct)
    {
        await foreach (var wav in pieces.ReadAllAsync(ct))
        {
            string text;
            try { text = await _speech.Transcribe(s.Server, s.Language, wav, ct); }
            catch (CoachException e) { Failed(s, e.Kind); continue; }
            lock (_gate)
            {
                if (s.Error != "sound") s.Error = null;
                if (text.Length == 0) continue;
                s.Said.Add(new(++s.LineId, text));
                if (s.Said.Count > ShownLines) s.Said.RemoveAt(0);
            }
        }
    }

    private void Failed(Session s, string kind)
    {
        lock (_gate)
        {
            // the phone names what the user can act on: the key, the limit, or the server itself
            var error = kind is "key" or "limit" ? kind : "speech";
            if (s.Error != error) _log.LogWarning("call coach: the speech server: {Kind}", kind);
            s.Error = error;
        }
    }

    public void Dispose()
    {
        lock (_gate) if (_session is { } s) Finish(s);
        _speech.Dispose();
    }
}
