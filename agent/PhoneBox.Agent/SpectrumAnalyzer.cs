// WasapiLoopbackCapture is marked obsolete in NAudio 3 in favour of a builder, but system-wide loopback of the
// default output device is exactly what it does, with the simplest lifecycle.
#pragma warning disable CS0618

namespace PhoneBox.Agent;

/// <summary>
/// Live audio spectrum of what the computer is playing, for the "Spectrum bars" widget. Windows (WASAPI loopback
/// of the default output device) and Linux (parec on the default output's monitor, on PipeWire, with "Show sound levels
/// on Linux" on). Capture runs only while a panel shows the widget: every <see cref="Want"/> keeps it
/// going for a few seconds, and only when an enabled page has the widget. The audio never leaves this class; the phone
/// gets 48 band levels per frame. Elsewhere it stays inactive.
/// </summary>
public sealed class SpectrumAnalyzer(ConfigStore config, ILogger<SpectrumAnalyzer> log) : IDisposable
{
    public const string WidgetType = "spectrum";
    /// <summary>Bands per frame; the widget merges them into its own number of bars.</summary>
    public const int Bands = 48;
    /// <summary>Frames per second sent on the live stream.</summary>
    public const int Fps = 30;
    /// <summary>Samples per analysis (a power of two): about 43 ms at 48 kHz, 23 Hz per bin.</summary>
    public const int FftSize = 2048;
    private const long KeepMs = 5000;
    private const double MinHz = 40, MaxHz = 16000;
    private const double FloorDb = -66, TopDb = -6; // shown range after the slope below
    private const double SlopeDbPerOctave = 3;      // music falls off towards the treble; lift it so the bars look even

    private long _wantedUntil;
    private volatile int[]? _frame;

    private static long Now => Environment.TickCount64;

    /// <summary>True while a panel wants frames and capture is running.</summary>
    public bool Active => Now < Interlocked.Read(ref _wantedUntil) && Running;

    /// <summary>The latest bands, 0–100 each, or null before the first one.</summary>
    public int[]? Frame() => _frame;

    public bool Shown() => config.Get().Widgets(enabledPagesOnly: true).Any(w => w.Type == WidgetType);

    /// <summary>
    /// A panel shows a visualizer: start capture (if needed) and keep it going for a few seconds. Refused (false) when no
    /// enabled page has the widget, so removing or hiding the widget turns capture off.
    /// </summary>
    public bool Want()
    {
        if (!Shown()) return false;
        Interlocked.Exchange(ref _wantedUntil, Now + KeepMs);
        Start();
        return true;
    }

    /// <summary>
    /// The band levels (0–100) of the last <see cref="FftSize"/> mono samples: Hann window, FFT, the loudest bin in each
    /// of <see cref="Bands"/> log-spaced bands from 40 Hz to 16 kHz, in dB with a treble lift, mapped to 0–100.
    /// </summary>
    internal static int[] Analyze(ReadOnlySpan<float> samples, int sampleRate)
    {
        if (samples.Length != FftSize) throw new ArgumentException($"needs {FftSize} samples", nameof(samples));
        var re = new double[FftSize];
        var im = new double[FftSize];
        for (var i = 0; i < FftSize; i++)
        {
            var sample = samples[i];
            re[i] = float.IsFinite(sample) ? sample * Window[i] : 0;
        }
        Fft(re, im);
        var binHz = (double)sampleRate / FftSize;
        var top = Math.Min(MaxHz, sampleRate / 2.0 * 0.95);
        var bands = new int[Bands];
        for (var b = 0; b < Bands; b++)
        {
            var lo = MinHz * Math.Pow(top / MinHz, (double)b / Bands);
            var hi = MinHz * Math.Pow(top / MinHz, (double)(b + 1) / Bands);
            var i0 = Math.Max(1, (int)Math.Floor(lo / binHz));
            var i1 = Math.Max(i0, Math.Min(FftSize / 2 - 1, (int)Math.Ceiling(hi / binHz) - 1));
            double peak = 0;
            for (var i = i0; i <= i1; i++) peak = Math.Max(peak, Math.Sqrt(re[i] * re[i] + im[i] * im[i]));
            // amplitude of a sine in this band: |X| * 2 / sum(window), and sum(Hann) = N / 2
            var amp = peak * 4 / FftSize;
            var db = 20 * Math.Log10(amp + 1e-9) + SlopeDbPerOctave * Math.Log2(Math.Sqrt(lo * hi) / 1000);
            bands[b] = (int)Math.Round(Math.Clamp((db - FloorDb) / (TopDb - FloorDb), 0, 1) * 100);
        }
        return bands;
    }

    private static readonly double[] Window = Hann(FftSize);

    private static double[] Hann(int n)
    {
        var w = new double[n];
        for (var i = 0; i < n; i++) w[i] = 0.5 * (1 - Math.Cos(2 * Math.PI * i / (n - 1)));
        return w;
    }

    /// <summary>In-place radix-2 FFT; the length must be a power of two.</summary>
    private static void Fft(double[] re, double[] im)
    {
        var n = re.Length;
        for (int i = 1, j = 0; i < n; i++)
        {
            var bit = n >> 1;
            for (; (j & bit) != 0; bit >>= 1) j ^= bit;
            j ^= bit;
            if (i < j) { (re[i], re[j]) = (re[j], re[i]); (im[i], im[j]) = (im[j], im[i]); }
        }
        for (var len = 2; len <= n; len <<= 1)
        {
            var ang = -2 * Math.PI / len;
            double wr = Math.Cos(ang), wi = Math.Sin(ang);
            for (var i = 0; i < n; i += len)
            {
                double cr = 1, ci = 0;
                for (var k = 0; k < len / 2; k++)
                {
                    int a = i + k, b = a + len / 2;
                    var tr = re[b] * cr - im[b] * ci;
                    var ti = re[b] * ci + im[b] * cr;
                    re[b] = re[a] - tr; im[b] = im[a] - ti;
                    re[a] += tr; im[a] += ti;
                    var ncr = cr * wr - ci * wi;
                    ci = cr * wi + ci * wr;
                    cr = ncr;
                }
            }
        }
    }

    /// <summary>Most boost <see cref="LoopbackGain"/> gives, so a nearly silent slider does not turn noise into bars.</summary>
    internal const double MaxBoostDb = 40;

    /// <summary>
    /// The gain that brings loopback back to the level of what is playing. Loopback captures after the Windows volume on
    /// outputs that apply it in software (HDMI and DisplayPort monitors, S/PDIF…), so at a low slider the bars would sit
    /// near the floor; outputs with a hardware volume (most USB and Bluetooth headsets) capture at full level already.
    /// </summary>
    internal static float LoopbackGain(bool hardwareVolume, float volumeDb) =>
        hardwareVolume || !float.IsFinite(volumeDb) ? 1 : (float)Math.Pow(10, Math.Clamp(-volumeDb, 0, MaxBoostDb) / 20);

    /// <summary>
    /// Writes interleaved frames (32-bit float, or 16/32-bit PCM) to <paramref name="ring"/> as mono from
    /// <paramref name="pos"/>, times <paramref name="gain"/>, and returns the next position. The gain belongs to the
    /// samples as they are captured: a later volume change does not rescale what is already in the ring.
    /// </summary>
    internal static int Downmix(ReadOnlySpan<byte> buf, int channels, int bits, bool isFloat, int frameBytes, float gain, float[] ring, int pos)
    {
        var ch = Math.Max(1, channels);
        var sampleBytes = bits / 8;
        // stereo sound on a surround output (a 4-channel controller, 5.1 / 7.1) fills only the front pair: dividing by
        // every channel would lower it 6–12 dB, so the sum is scaled like stereo
        var scale = gain / Math.Min(ch, 2);
        for (var off = 0; off + frameBytes <= buf.Length; off += frameBytes)
        {
            double sum = 0;
            for (var c = 0; c < ch; c++)
            {
                var s = buf[(off + c * sampleBytes)..];
                sum += isFloat ? BitConverter.ToSingle(s)
                    : bits == 32 ? BitConverter.ToInt32(s) / 2147483648.0
                    : BitConverter.ToInt16(s) / 32768.0;
            }
            ring[pos] = (float)(sum * scale);
            pos = (pos + 1) % ring.Length;
        }
        return pos;
    }

    // Linux: the default output's monitor through parec, with "Show sound levels on Linux" on and on PipeWire only, under
    // the same rules as the level meters (#792): the monitor is the source listed as "Monitor of Sink" of the default
    // output (never guessed from a name), and the capture carries node.dont-reconnect and node.dont-fallback, so it is
    // never moved or first linked to a microphone. KDE Plasma's tray shows it as microphone use, as it does the meters.
    internal const int LinuxRate = 48000;
    private readonly Lock _gate = new();
    private readonly float[] _ring = new float[FftSize * 2];
    private readonly float[] _last = new float[FftSize];
    private int _ringPos, _ticking, _tickCount;
    private long _lastAudio;
    private System.Diagnostics.Process? _parec;
    private string? _sink;
    private System.Threading.Timer? _timer;
    private bool _failing;
    private bool _disposed; // under _gate: a tick still running when the agent stops must not start a new capture
    private bool _starting; // under _gate: one ask looks the monitor up (outside the lock), the others wait for its result
    private long _startedAt, _retryAt; // under _gate: as the level meters (PulseMeters), a capture that can't start or ends
                                       // within QuickEndMs is not tried again for RetryMs
    /// <summary>How often the default output is checked while capturing.</summary>
    internal const int SinkCheckSeconds = 3;

    private bool Running { get { lock (_gate) return _parec is not null; } }

    /// <summary>For tests: pactl's answers instead of running it (LC_ALL=C).</summary>
    internal Func<IReadOnlyList<string>, string?> Pactl { get; init; } = RunPactl;
    /// <summary>For tests: starts the capture and returns its process, or null when it can't.</summary>
    internal Func<IReadOnlyList<string>, System.Diagnostics.Process?> StartParec { get => _startParec; init => _startParec = value ?? RunParec; }
    private readonly Func<IReadOnlyList<string>, System.Diagnostics.Process?> _startParec = RunParec;

    private static string? RunPactl(IReadOnlyList<string> args)
    {
        if (Sh.Which("pactl") is not { } pactl) return null;
        var psi = new System.Diagnostics.ProcessStartInfo(pactl);
        foreach (var a in args) psi.ArgumentList.Add(a);
        psi.Environment["LC_ALL"] = "C";
        try
        {
            var r = Task.Run(() => ToolProcess.RunAsync(psi, TimeSpan.FromSeconds(2), CancellationToken.None)).GetAwaiter().GetResult();
            return r.ExitCode == 0 ? r.Output : null;
        }
        catch { return null; }
    }

    internal static System.Diagnostics.Process? StartParecFor(IReadOnlyList<string> args) => RunParec(args);

    private static System.Diagnostics.Process? RunParec(IReadOnlyList<string> args)
    {
        if (Sh.Which("parec") is not { } parec) return null;
        var psi = new System.Diagnostics.ProcessStartInfo(parec)
        {
            UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, WorkingDirectory = AppPaths.NeutralCwd,
        };
        foreach (var a in args) psi.ArgumentList.Add(a);
        return System.Diagnostics.Process.Start(psi);
    }

    /// <summary>The default output and its monitor source on PipeWire, or null (another server, no default, no monitor).</summary>
    internal static (string Sink, string Monitor)? DefaultMonitor(Func<IReadOnlyList<string>, string?> pactl)
    {
        var info = pactl(["info"]);
        if (!PulseDeckAudio.OnPipeWire(info) || PulseDeckAudio.Defaults(info).Sink is not { Length: > 0 } sink) return null;
        if (pactl(["list", "sources"]) is not { } sources) return null;
        foreach (var source in PulseDeckAudio.Parse(sources))
            if (source.Field("Monitor of Sink") == sink && source.Field("Name") is { Length: > 0 } name) return (sink, name);
        return null;
    }

    internal static IReadOnlyList<string> ParecArgs(string monitor) =>
    [
        "--raw", "--format=s16le", $"--rate={LinuxRate}", "--channels=2", "--latency-msec=20",
        "--client-name=PhoneBox", "--stream-name=PhoneBox spectrum",
        "--property=node.dont-reconnect=true", "--property=node.dont-fallback=true", $"--device={monitor}",
    ];

    private bool LinuxAllowed() => OperatingSystem.IsLinux() && config.Get().Controls.LinuxLevels;

    private void Start()
    {
        lock (_gate)
        {
            if (_parec is not null || _disposed || _starting || Now < _retryAt) return;
            if (!LinuxAllowed()) { log.LogDebug("spectrum: on Linux it needs Show sound levels on Linux"); return; }
            _starting = true;
        }
        // pactl can take up to 2 s: looked up outside _gate, which every live stream takes (Running) on each frame
        (string Sink, string Monitor)? target = null;
        Exception? failed = null;
        try { target = DefaultMonitor(Pactl); }
        catch (Exception ex) { failed = ex; }
        lock (_gate)
        {
            _starting = false;
            try
            {
                if (failed is not null) throw failed;
                if (target is null)
                {
                    if (!_failing) log.LogInformation("spectrum: no output to read (it needs PipeWire and a default output with a monitor)");
                    _failing = true;
                    _retryAt = Now + PulseMeters.RetryMs;
                    return;
                }
                // checked again: the switch or the widget may have gone, the lease run out, or the agent stopped, while pactl
                // answered; a stream asking again before this point renews the lease and the capture still starts
                if (_parec is not null || _disposed || Now >= Interlocked.Read(ref _wantedUntil) || !LinuxAllowed() || !Shown()) return;
                var process = StartParec(ParecArgs(target.Value.Monitor));
                if (process is null)
                {
                    if (!_failing) log.LogWarning("spectrum: parec could not start");
                    _failing = true;
                    _retryAt = Now + PulseMeters.RetryMs;
                    return;
                }
                _parec = process;
                _sink = target.Value.Sink;
                _startedAt = Now;
                _ = process.StandardError.ReadToEndAsync();
                try
                {
                    StartReader(() => Read(process));
                    _timer = new System.Threading.Timer(_ => Tick(), null, 0, 1000 / Fps);
                }
                catch { StopLocked(); throw; } // no reader or no timer: parec is not left running unread
                _failing = false;
                log.LogInformation("spectrum: capture started ({Rate} Hz, the default output's monitor)", LinuxRate);
            }
            catch (Exception ex)
            {
                if (!_failing) log.LogWarning("spectrum: cannot capture the output: {Msg}", ex.Message);
                _failing = true;
                _retryAt = Now + PulseMeters.RetryMs;
            }
        }
    }

    /// <summary>For tests: starts the capture's reader (Thread.Start can fail when resources run out).</summary>
    internal Action<ThreadStart> StartReader { get; init; } = read => new Thread(read) { IsBackground = true, Name = "PhoneBox spectrum" }.Start();

    private void Read(System.Diagnostics.Process process)
    {
        try { ReadFrames(process.StandardOutput.BaseStream); }
        catch { }
        // ended by itself (the output went away): stopped, and started again by the next ask
        lock (_gate)
            if (ReferenceEquals(_parec, process))
            {
                // a parec that ends at once (the monitor went away, the server refused it) is not restarted on every ask
                if (Now - _startedAt < PulseMeters.QuickEndMs) _retryAt = Now + PulseMeters.RetryMs;
                StopLocked();
            }
    }

    /// <summary>
    /// Downmixes 16-bit stereo frames into the ring as they arrive. A read may end inside a frame (5 bytes, then 3): the
    /// bytes of an unfinished frame are kept for the next read, so no frame is lost or misaligned.
    /// </summary>
    internal void ReadFrames(Stream stream)
    {
        var buffer = new byte[LinuxRate / 50 * 4]; // 20 ms of 16-bit stereo
        var kept = 0;
        int n;
        while ((n = stream.Read(buffer, kept, buffer.Length - kept)) > 0)
        {
            var have = kept + n;
            var whole = have - have % 4;
            if (whole > 0)
            {
                lock (_ring) _ringPos = Downmix(buffer.AsSpan(0, whole), 2, 16, false, 4, 1f, _ring, _ringPos);
                Interlocked.Exchange(ref _lastAudio, Now);
            }
            kept = have - whole;
            if (kept > 0) buffer.AsSpan(whole, kept).CopyTo(buffer); // the start of the next frame
        }
    }

    /// <summary>For tests: the samples in the ring, oldest first.</summary>
    internal float[] RingSnapshot(int count)
    {
        lock (_ring)
        {
            var start = (_ringPos - count + _ring.Length) % _ring.Length;
            return [.. Enumerable.Range(0, count).Select(i => _ring[(start + i) % _ring.Length])];
        }
    }

    private void Tick()
    {
        if (Interlocked.Exchange(ref _ticking, 1) == 1) return;
        try
        {
            var tick = ++_tickCount;
            var everySecond = tick % Fps == 0;
            if (Now >= Interlocked.Read(ref _wantedUntil) || (everySecond && (!Shown() || !LinuxAllowed()))) { Stop(); return; }
            // follow a new default output (speakers to headphones), as Windows does
            if (tick % (Fps * SinkCheckSeconds) == 0 && Pactl(["get-default-sink"])?.Trim() is { Length: > 0 } sink && sink != _sink) { Stop("default output changed"); Start(); return; }
            if (Now - Interlocked.Read(ref _lastAudio) > 250) { _frame = new int[Bands]; return; }
            lock (_ring)
            {
                var start = (_ringPos - FftSize + _ring.Length) % _ring.Length;
                for (var i = 0; i < FftSize; i++) _last[i] = _ring[(start + i) % _ring.Length];
            }
            _frame = Analyze(_last, LinuxRate);
        }
        catch (Exception ex) { log.LogDebug("spectrum: {Msg}", ex.Message); }
        finally { Interlocked.Exchange(ref _ticking, 0); }
    }

    private void Stop(string why = "no visualizer on screen")
    {
        bool was;
        lock (_gate) { was = _parec is not null; StopLocked(); }
        if (was) log.LogInformation("spectrum: capture stopped ({Why})", why);
    }

    private void StopLocked()
    {
        var process = _parec;
        _parec = null;
        _timer?.Dispose();
        _timer = null;
        _frame = null;
        if (process is null) return;
        try { if (!process.HasExited) process.Kill(); } catch { }
        process.Dispose();
    }

    public void Dispose()
    {
        lock (_gate) _disposed = true;
        Stop("the agent is stopping");
    }
}
