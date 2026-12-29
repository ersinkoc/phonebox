using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;

namespace PhoneBox.Agent;

// The key belongs to this installation. It never enters config.json, exported pages or panel responses.
/// <param name="pause">Test seam: the wait before a key file that is held is tried again.</param>
internal sealed class BatteryDeviceIds(string directory, Action? pause = null)
{
    internal const string FileName = "battery-ids.key";
    private const int KeySize = 32;
    private readonly Lazy<byte[]?> _key = new(() => LoadOrCreate(Path.Combine(directory, FileName), pause ?? (() => Thread.Sleep(50))));

    internal sealed record Reading(string Name, int Level, string Kind, bool? Charging, string? Id);

    internal Reading ForPanel(DeviceBattery device)
    {
        string? id = null;
        if (device.SourceKey is { } source && _key.Value is { } key)
            id = Convert.ToHexStringLower(HMACSHA256.HashData(key, Encoding.UTF8.GetBytes(source)))[..32];
        return new(device.Name, device.Level, device.Kind, device.Charging, id);
    }

    private const int Tries = 6;

    private static byte[]? LoadOrCreate(string path, Action pause)
    {
        // The answer is kept for the whole run. On Windows another start that moves the key into place, or a virus scanner,
        // can hold the file for a moment.
        for (var left = Tries - 1; ; left--)
        {
            try { return ReadOrCreate(path); }
            catch (Exception ex) when (left > 0 && ex is IOException or UnauthorizedAccessException) { pause(); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or System.Security.SecurityException)
            {
                // Preserve the list, but never expose a predictable or temporary device ID.
                return null;
            }
        }
    }

    /// <summary>Null for a key file that is there and can't be used: trying again would not change that.</summary>
    private static byte[]? ReadOrCreate(string path)
    {
        if (!File.Exists(path)) CreateKey(path);
        if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0) return null;
        using var file = File.OpenRead(path);
        if (!Private(file) || file.Length != KeySize) return null;
        var key = new byte[KeySize];
        file.ReadExactly(key);
        return key;
    }

    private static void CreateKey(string path)
    {
        // Publish a complete private file. Concurrent starts must use the same winning key.
        var temp = path + "." + Path.GetRandomFileName();
        var file = AppPaths.CreateNewPrivate(temp);
        try
        {
            using (file)
            {
                if (!Private(file)) throw new UnauthorizedAccessException();
                file.Write(RandomNumberGenerator.GetBytes(KeySize));
                file.Flush(flushToDisk: true);
            }
            // On Unix a move looks first and then renames over whatever is there by then: a link fails instead
            if (!OperatingSystem.IsWindows() && (Link(temp, path) == 0 || File.Exists(path))) return;
            try { File.Move(temp, path, overwrite: false); }
            catch (IOException) when (File.Exists(path)) { }
        }
        finally { File.Delete(temp); }
    }

    [DllImport("libc", EntryPoint = "link")]
    private static extern int Link([MarshalAs(UnmanagedType.LPUTF8Str)] string from, [MarshalAs(UnmanagedType.LPUTF8Str)] string to);

    private static bool Private(FileStream file)
    {
        if (!OperatingSystem.IsWindows())
            return File.GetUnixFileMode(file.SafeFileHandle) == (UnixFileMode.UserRead | UnixFileMode.UserWrite);

        using var user = WindowsIdentity.GetCurrent();
        var acl = file.GetAccessControl();
        if (!acl.AreAccessRulesProtected || user.User is not { } owner || !owner.Equals(acl.GetOwner(typeof(SecurityIdentifier))))
            return false;
        foreach (FileSystemAccessRule rule in acl.GetAccessRules(true, true, typeof(SecurityIdentifier)))
            if (rule.AccessControlType == AccessControlType.Allow && !owner.Equals(rule.IdentityReference)) return false;
        return true;
    }
}
