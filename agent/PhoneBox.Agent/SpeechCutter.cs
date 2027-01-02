using System.Buffers.Binary;

namespace PhoneBox.Agent;

/// <summary>
/// Cuts captured sound into spoken pieces for a speech-to-text server: 16 kHz mono, ended by a pause or, in a long
/// speech, at the quietest moment near the limit, so a word is rarely cut in two. Sound without speech is dropped here
/// and never leaves the computer. Nothing is written to disk.
/// </summary>
internal sealed class SpeechCutter
{
    internal const int Rate = 16000;
    private const int Frame = Rate / 50; // 20 ms
    private const double Loud = 0.008; // a quiet voice in a call is well above this, line noise well below
    private const int PauseFrames = 30, MinVoiced = 12, LeadFrames = 10, MaxFrames = 500, SearchFrames = 100; // 600 ms, 240 ms, 200 ms, 10 s, 2 s

    private readonly List<short[]> _frames = [];
    private readonly List<double> _level = [];
    private short[] _frame = new short[Frame];
    private int _filled, _voiced, _quiet;
    private double _sum, _taken, _phase, _before;

    /// <summary>How long nobody has spoken, in milliseconds of sound: silence or line noise.</summary>
    public int SilentMs { get; private set; }

    /// <summary>The pieces that ended with this packet, as WAV files. A packet without data is half a second of silence.</summary>
    public IEnumerable<byte[]> Feed(DeckAudioPacket packet)
    {
        if (packet.Data is null) { SilentMs += 500; if (End() is { } last) yield return last; yield break; }
        var bytes = Convert.FromBase64String(packet.Data);
        var size = packet.Bits / 8;
        if (packet.Rate < 1 || packet.Channels < 1 || size < 2) yield break;
        var step = packet.Rate / (double)Rate;
        for (var at = 0; at + size * packet.Channels <= bytes.Length; at += size * packet.Channels)
        {
            double mono = 0;
            for (var c = 0; c < packet.Channels; c++) mono += Sample(bytes.AsSpan(at + c * size, size), packet.Encoding);
            mono /= packet.Channels;
            if (step < 1)
            {
                // a headset in call mode can play at 8 kHz: the samples in between are drawn on a line
                for (; _phase < 1; _phase += step) if (Put(_before + (mono - _before) * _phase) is { } found) yield return found;
                _phase--;
                _before = mono;
                continue;
            }
            // the mean of the samples each new one stands for: enough of a low-pass for speech
            _sum += mono;
            _taken++;
            if (++_phase < step) continue;
            _phase -= step;
            var mean = _sum / _taken;
            _sum = _taken = 0;
            if (Put(mean) is { } piece) yield return piece;
        }
    }

    private byte[]? Put(double sample)
    {
        _frame[_filled++] = (short)(Math.Clamp(sample, -1, 1) * short.MaxValue);
        return _filled == Frame ? Add() : null;
    }

    private static double Sample(ReadOnlySpan<byte> s, string encoding) => s.Length switch
    {
        2 => BinaryPrimitives.ReadInt16LittleEndian(s) / 32768.0,
        3 => ((s[0] << 8 | s[1] << 16 | s[2] << 24) >> 8) / 8388608.0,
        4 when encoding == "IeeeFloat" => BinaryPrimitives.ReadSingleLittleEndian(s) is var f && float.IsFinite(f) ? f : 0,
        4 => BinaryPrimitives.ReadInt32LittleEndian(s) / 2147483648.0,
        _ => 0,
    };

    private byte[]? Add()
    {
        double power = 0;
        foreach (var s in _frame) power += s / 32768.0 * (s / 32768.0);
        var level = Math.Sqrt(power / Frame);
        _frames.Add(_frame);
        _level.Add(level);
        (_frame, _filled) = (new short[Frame], 0);
        if (level > Loud) { _voiced++; _quiet = SilentMs = 0; } else { _quiet++; SilentMs += 20; }
        if (_voiced == 0) { if (_frames.Count > LeadFrames) Drop(1); return null; }
        if (_quiet >= PauseFrames) return End();
        if (_frames.Count < MaxFrames) return null;
        var cut = _frames.Count - SearchFrames;
        for (var i = cut; i < _frames.Count; i++) if (_level[i] < _level[cut]) cut = i;
        var piece = Wav(_frames.Take(cut + 1));
        Drop(cut + 1);
        _voiced = _level.Count(l => l > Loud);
        return piece;
    }

    private byte[]? End()
    {
        // a click or a notification sound is shorter than a word
        var piece = _voiced >= MinVoiced ? Wav(_frames) : null;
        Drop(_frames.Count);
        _voiced = _quiet = 0;
        return piece;
    }

    private void Drop(int n) { _frames.RemoveRange(0, n); _level.RemoveRange(0, n); }

    internal static byte[] Wav(IEnumerable<short[]> frames)
    {
        var samples = frames.SelectMany(f => f).ToArray();
        var wav = new byte[44 + samples.Length * 2];
        "RIFF"u8.CopyTo(wav);
        "WAVEfmt "u8.CopyTo(wav.AsSpan(8));
        "data"u8.CopyTo(wav.AsSpan(36));
        BinaryPrimitives.WriteInt32LittleEndian(wav.AsSpan(4), wav.Length - 8);
        BinaryPrimitives.WriteInt32LittleEndian(wav.AsSpan(16), 16);
        BinaryPrimitives.WriteInt16LittleEndian(wav.AsSpan(20), 1);
        BinaryPrimitives.WriteInt16LittleEndian(wav.AsSpan(22), 1);
        BinaryPrimitives.WriteInt32LittleEndian(wav.AsSpan(24), Rate);
        BinaryPrimitives.WriteInt32LittleEndian(wav.AsSpan(28), Rate * 2);
        BinaryPrimitives.WriteInt16LittleEndian(wav.AsSpan(32), 2);
        BinaryPrimitives.WriteInt16LittleEndian(wav.AsSpan(34), 16);
        BinaryPrimitives.WriteInt32LittleEndian(wav.AsSpan(40), samples.Length * 2);
        for (var i = 0; i < samples.Length; i++) BinaryPrimitives.WriteInt16LittleEndian(wav.AsSpan(44 + i * 2), samples[i]);
        return wav;
    }
}
