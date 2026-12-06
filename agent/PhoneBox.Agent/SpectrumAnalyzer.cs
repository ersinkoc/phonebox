namespace PhoneBox.Agent;

/// <summary>
/// Live audio spectrum of what the computer is playing, for the "Spectrum bars" widget: 48 band levels per frame.
/// Capture would run only while a panel shows the widget (every <see cref="Want"/> keeps it going for a few seconds).
/// macOS has no capture backend yet, so it stays inactive.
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

    // No capture backend on macOS yet: the analysis above stays for one (a system-audio tap), and until then the
    // visualizer gets no frames.
    private static bool Running => false;

    private void Start() { }

    public void Dispose() { }
}
