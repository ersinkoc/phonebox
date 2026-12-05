using System.Security.Cryptography;

namespace PhoneBox.Agent;

/// <summary>
/// The key for the local port (127.0.0.1:8765). Only programs that can read the owner's settings folder know it, so another
/// user of this computer, a sandboxed app with network access or a container on the host network cannot change the
/// settings, run command widgets or answer permission prompts. The settings page gets it from the address the tray, the
/// menu bar or a second start of the agent opens (<c>/?key=…</c>), which turns it into an HttpOnly, SameSite=Strict cookie.
/// </summary>
public static class LocalKey
{
    public const string FileName = "local-key";
    public const string Cookie = "phonedeck_local";

    /// <summary>The key kept in <paramref name="configDir"/>, made on first use (owner-only file).</summary>
    public static string LoadOrCreate(string configDir)
    {
        if (Read(configDir) is { } existing) return existing;
        Directory.CreateDirectory(configDir);
        var key = Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant();
        var path = Path.Combine(configDir, FileName);
        AppPaths.WriteAllTextPrivate(path + ".tmp", key);
        File.Move(path + ".tmp", path, overwrite: true);
        return key;
    }

    /// <summary>The stored key, or null when there is none (or it cannot be read).</summary>
    public static string? Read(string configDir)
    {
        try
        {
            var path = Path.Combine(configDir, FileName);
            if (!File.Exists(path)) return null;
            AppPaths.RestrictToOwner(path);
            var key = File.ReadAllText(path).Trim();
            return key.Length == 64 && key.All(char.IsAsciiHexDigitLower) ? key : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>Constant-time comparison of a presented value with the key.</summary>
    public static bool Equal(string? given, string key) =>
        !string.IsNullOrEmpty(given) && CryptographicOperations.FixedTimeEquals(
            System.Text.Encoding.UTF8.GetBytes(given), System.Text.Encoding.UTF8.GetBytes(key));

    /// <summary>
    /// The Unix socket the coding-agent hooks talk to on macOS and Linux, inside the owner-only settings folder: no other
    /// user can connect to it, nor create it in the agent's place while the agent is not running. Null on Windows.
    /// </summary>
    public static string? SocketPath(string configDir) => OperatingSystem.IsWindows() ? null : Path.Combine(configDir, "agent.sock");

    /// <summary>Makes the settings folder owner-only (0700) on macOS and Linux.</summary>
    public static void RestrictFolder(string configDir)
    {
        if (OperatingSystem.IsWindows()) return;
        try { Directory.CreateDirectory(configDir); File.SetUnixFileMode(configDir, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
