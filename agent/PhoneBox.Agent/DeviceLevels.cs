using System.Security.Cryptography;

namespace PhoneBox.Agent;

internal static class DeviceLevels
{
    private static readonly Lazy<string> Key = new(() =>
    {
        Directory.CreateDirectory(AppPaths.LocalDir);
        var path = Path.Combine(AppPaths.LocalDir, "iphone-level.key");
        if (!File.Exists(path)) File.WriteAllText(path, Convert.ToHexString(RandomNumberGenerator.GetBytes(24)));
        return File.ReadAllText(path).Trim();
    });

    public static string SetupKey => Key.Value;
    public static bool Allowed(string? header) => SetupKey.Length == 48 && Lan.Matches(header, SetupKey);
    private sealed record Report(int Level, long Time);
    private static volatile Report? iphone;
    public static void Update(int level) => iphone = new(level, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());

    public static object Snapshot()
    {
        var now = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var mi = ChargeGuard.LastReport;
        var ios = iphone;
        return new
        {
            pc = OperatingSystem.IsWindows() ? SystemMonitor.ReadWindowsPcBattery()?.Percent : null,
            mi = mi != null && now - mi.At < 120000 ? (int?)mi.Level : null,
            iphone = ios != null && now - ios.Time < 3600000 ? (int?)ios.Level : null,
            iphoneAt = ios?.Time
        };
    }
}
