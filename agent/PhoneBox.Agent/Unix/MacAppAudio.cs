using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;

namespace PhoneBox.Agent;

/// <summary>An application playing audio, as macOS lists it: its volume and mute as PhoneDeck set them.</summary>
public sealed record AppAudioEntry(int Pid, int Volume, bool Muted, bool Active, double Peak, string Name, string BundleId);

/// <summary>Per-application volume: list what plays and set one application's level.</summary>
internal interface IAppAudio
{
    IReadOnlyList<AppAudioEntry> List();
    /// <summary>Null on success, otherwise why it failed.</summary>
    string? Set(int pid, int volume, bool muted);
    /// <summary>Puts every application back on its normal path.</summary>
    void Reset();
}

/// <summary>
/// Per-application volume through Core Audio process taps (Unix/MacAppAudio.m, linked into libPhoneBoxPasteboard): no
/// virtual driver. Needs macOS 14.2 and the "System Audio Recording" permission.
/// </summary>
internal sealed class MacAppAudio : IAppAudio
{
    private const string Native = "PhoneBoxPasteboard";
    private const int Permission = 0x7065726d; // 'perm'
    private const int NoProcess = 0x6e70726f;  // 'npro'
    private const int NoOutput = 0x6e6f7574;   // 'nout'

    [DllImport(Native, EntryPoint = "pb_app_audio_list")] private static extern int NativeList(byte[]? buffer, int size);
    [DllImport(Native, EntryPoint = "pb_app_audio_set")] private static extern int NativeSet(int pid, int volume, int muted);
    [DllImport(Native, EntryPoint = "pb_app_audio_reset")] private static extern void NativeReset();
    [DllImport(Native, EntryPoint = "pb_app_audio_request_permission")] private static extern void NativeRequestPermission();

    /// <summary>Process taps exist from macOS 14.2.</summary>
    public static bool Supported => OperatingSystem.IsMacOSVersionAtLeast(14, 2);

    public IReadOnlyList<AppAudioEntry> List()
    {
        var size = 4096;
        for (var attempt = 0; attempt < 4; attempt++)
        {
            var buffer = new byte[size];
            var need = NativeList(buffer, size);
            if (need < 0) return [];
            if (need < size) return Parse(Encoding.UTF8.GetString(buffer, 0, need));
            size = need + 1024; // more applications started between the two calls: try again with room to spare
        }
        return [];
    }

    public string? Set(int pid, int volume, bool muted) => NativeSet(pid, Math.Clamp(volume, 0, 100), muted ? 1 : 0) switch
    {
        0 => null,
        // macOS shows its prompt once; after a "Don't Allow" only System Settings can grant it
        Permission => RequestPermission("Allow PhoneDeck under System Settings > Privacy & Security > Screen & System Audio Recording (System Audio Recording Only)"),
        NoProcess => "Application audio session ended",
        NoOutput => "No audio output",
        var status => $"Core Audio error {status}",
    };

    public void Reset() => NativeReset();

    private static string RequestPermission(string message)
    {
        NativeRequestPermission();
        return message;
    }

    /// <summary>The native listing: one "pid, volume, muted, active, peak, name, bundle id" line per application, tab-separated.</summary>
    internal static IReadOnlyList<AppAudioEntry> Parse(string text)
    {
        var entries = new List<AppAudioEntry>();
        foreach (var line in text.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var f = line.Split('\t');
            if (f.Length < 7
                || !int.TryParse(f[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var pid) || pid <= 0
                || !int.TryParse(f[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var volume)
                || !double.TryParse(f[4], NumberStyles.Float, CultureInfo.InvariantCulture, out var peak))
                continue;
            var name = f[5].Trim();
            entries.Add(new(pid, Math.Clamp(volume, 0, 100), f[2] == "1", f[3] == "1", Math.Clamp(peak, 0, 1),
                name.Length > 0 ? name : f[6].Trim(), f[6].Trim()));
        }
        return entries;
    }
}
