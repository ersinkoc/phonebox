using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace PhoneBox.Agent;

/// <summary>
/// One Wi-Fi key per phone, instead of one key shared by every paired phone. A phone gets its key when it pairs (over
/// USB through <c>GET /api/pair</c>, or over Wi-Fi by trading a one-time code), and every request it makes over Wi-Fi
/// is tied to that phone: the device id the agent uses comes from the key, never from a header the phone could choose.
/// One phone can be unpaired without touching the others (Settings › Phones), and "New key" unpairs them all.
/// <para>The keys are kept in <c>phone-keys.json</c> next to the settings, readable only by its owner.</para>
/// </summary>
public sealed class PhoneKeys
{
    public sealed record Entry(string Device, string Key, string Model, long Created);

    /// <summary>What Settings may know about a paired phone: never its key.</summary>
    public sealed record Listed(string Device, string Model, long Created, long? LastUsed);

    private readonly string? _path;
    private readonly Lock _lock = new();
    private readonly Dictionary<string, Entry> _byDevice = new(StringComparer.Ordinal);
    private readonly Dictionary<string, long> _lastUsed = new(StringComparer.Ordinal);

    /// <param name="path">The file the keys are kept in, or null to keep them in memory only (tests).</param>
    public PhoneKeys(string? path)
    {
        _path = path;
        if (path is null || !File.Exists(path)) return;
        try
        {
            AppPaths.RestrictToOwner(path);
            var entries = JsonSerializer.Deserialize<List<Entry>>(File.ReadAllText(path)) ?? [];
            foreach (var e in entries)
                if (ValidDevice(e.Device) && !string.IsNullOrEmpty(e.Key) && e.Key.Length >= 32) _byDevice[e.Device] = e;
        }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { /* unreadable: phones pair again */ }
    }

    /// <summary>A device id as the app sends it: a short hex hash of its app-scoped Android id (or another plain id).</summary>
    internal static bool ValidDevice(string? device) =>
        !string.IsNullOrEmpty(device) && device.Length <= 32 && device.All(char.IsAsciiLetterOrDigit);

    /// <summary>
    /// The key of <paramref name="device"/>, made now if it has none. A phone without a usable id (an old app) gets an id
    /// of its own, which is what the agent knows it by from then on.
    /// </summary>
    /// <param name="fresh">Make a new key even when the phone has one (pairing with a code: the code says nothing about
    /// which phone it is, so a device id it names must not hand out that phone's current key).</param>
    public (string Device, string Key) KeyFor(string? device, string? model, bool fresh = false)
    {
        lock (_lock)
        {
            if (!ValidDevice(device)) device = "p" + Convert.ToHexString(RandomNumberGenerator.GetBytes(6)).ToLowerInvariant();
            var cleanModel = new string((model ?? "").Where(c => c >= ' ' && c <= '~').Take(40).ToArray()).Trim();
            if (fresh && _byDevice.Remove(device!)) _lastUsed.Remove(device!);
            if (_byDevice.TryGetValue(device!, out var existing))
            {
                if (cleanModel.Length > 0 && cleanModel != existing.Model)
                {
                    _byDevice[device!] = existing with { Model = cleanModel };
                    Persist();
                }
                return (device!, existing.Key);
            }
            var key = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
            _byDevice[device!] = new Entry(device!, key, cleanModel.Length > 0 ? cleanModel : "Phone", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
            Persist();
            return (device!, key);
        }
    }

    /// <summary>
    /// The device whose key an <c>Authorization: Bearer</c> header carries, or null. Every key is compared, in constant
    /// time each, so the time taken says nothing about which (or whether one) matched.
    /// </summary>
    public string? Match(string? authorization)
    {
        if (authorization is null) return null;
        lock (_lock)
        {
            string? found = null;
            foreach (var e in _byDevice.Values)
                if (Lan.Matches(authorization, e.Key)) found = e.Device;
            if (found is not null) _lastUsed[found] = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            return found;
        }
    }

    public IReadOnlyList<Listed> List()
    {
        lock (_lock)
            return _byDevice.Values
                .Select(e => new Listed(e.Device, e.Model, e.Created, _lastUsed.TryGetValue(e.Device, out var t) ? t : null))
                .OrderByDescending(e => e.LastUsed ?? e.Created).ToList();
    }

    /// <summary>Unpairs one phone: its key stops working at once, streams included (they ask again).</summary>
    public bool Revoke(string device)
    {
        lock (_lock)
        {
            if (!_byDevice.Remove(device)) return false;
            _lastUsed.Remove(device);
            Persist();
            return true;
        }
    }

    /// <summary>Unpairs every phone.</summary>
    public void RevokeAll()
    {
        lock (_lock)
        {
            _byDevice.Clear();
            _lastUsed.Clear();
            Persist();
        }
    }

    private void Persist()
    {
        if (_path is null) return;
        var dir = Path.GetDirectoryName(_path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        var tmp = _path + ".tmp";
        AppPaths.WriteAllTextPrivate(tmp, JsonSerializer.Serialize(_byDevice.Values.ToList()));
        File.Move(tmp, _path, overwrite: true);
    }
}
