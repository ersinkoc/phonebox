using System.Security.Cryptography;
using System.Text.Json;

namespace PhoneBox.Agent;

/// <summary>
/// App icons sent with a notification (POST /api/notify with "icon": a base64 PNG / JPEG / WebP, or a data: URL), for the
/// Notifications widget. Kept in memory only, by content (the same icon sent with every WhatsApp message is stored once),
/// at most <see cref="MaxIcons"/> of them and <see cref="MaxBytes"/> each. The event carries only the icon's id; the
/// panel loads the picture from GET /api/notify/icon?id=.
/// </summary>
public sealed class NotifyIcons
{
    internal const int MaxBytes = 64 * 1024;
    internal const int MaxIcons = 100;
    private readonly object _gate = new();
    private readonly Dictionary<string, (byte[] Bytes, string Type, long At)> _icons = [];

    /// <summary>The picture's type from its first bytes: only PNG, JPEG and WebP are kept.</summary>
    internal static string? ImageType(ReadOnlySpan<byte> b)
    {
        if (b.Length >= 8 && b[0] == 0x89 && b[1] == 0x50 && b[2] == 0x4E && b[3] == 0x47) return "image/png";
        if (b.Length >= 3 && b[0] == 0xFF && b[1] == 0xD8 && b[2] == 0xFF) return "image/jpeg";
        if (b.Length >= 12 && b[0] == 'R' && b[1] == 'I' && b[2] == 'F' && b[3] == 'F' && b[8] == 'W' && b[9] == 'E' && b[10] == 'B' && b[11] == 'P') return "image/webp";
        return null;
    }

    /// <summary>The bytes of "data:image/png;base64,…" or plain base64; null when it is not a small picture.</summary>
    internal static (byte[] Bytes, string Type)? Decode(string? icon)
    {
        if (string.IsNullOrWhiteSpace(icon)) return null;
        var text = icon.Trim();
        if (text.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
        {
            var comma = text.IndexOf(',');
            if (comma < 0 || !text[..comma].Contains(";base64", StringComparison.OrdinalIgnoreCase)) return null;
            text = text[(comma + 1)..];
        }
        if (text.Length > MaxBytes * 4 / 3 + 8) return null;
        byte[] bytes;
        try { bytes = Convert.FromBase64String(text); } catch (FormatException) { return null; }
        if (bytes.Length is 0 or > MaxBytes || ImageType(bytes) is not { } type) return null;
        return (bytes, type);
    }

    /// <summary>Keeps the picture and returns its id, or null when it is not a usable picture.</summary>
    public string? Put(string? icon)
    {
        if (Decode(icon) is not { } image) return null;
        var id = Convert.ToHexString(SHA256.HashData(image.Bytes))[..16].ToLowerInvariant();
        lock (_gate)
        {
            _icons[id] = (image.Bytes, image.Type, Environment.TickCount64);
            while (_icons.Count > MaxIcons) _icons.Remove(_icons.MinBy(kv => kv.Value.At).Key);
        }
        return id;
    }

    public (byte[] Bytes, string Type)? Get(string? id)
    {
        if (string.IsNullOrEmpty(id)) return null;
        lock (_gate) return _icons.TryGetValue(id, out var icon) ? (icon.Bytes, icon.Type) : null;
    }

    /// <summary>
    /// The notification as the panel gets it: every field as sent, except a picture in "icon", which is kept here and
    /// replaced by "iconId" (an unusable one is dropped). "app" and "package" pass through for the widget.
    /// </summary>
    public JsonElement Strip(JsonElement payload)
    {
        if (payload.ValueKind != JsonValueKind.Object || !payload.TryGetProperty("icon", out var icon)) return payload;
        var id = icon.ValueKind == JsonValueKind.String ? Put(icon.GetString()) : null;
        var fields = new Dictionary<string, JsonElement>();
        foreach (var p in payload.EnumerateObject())
            if (p.Name is not ("icon" or "iconId")) fields[p.Name] = p.Value.Clone();
        if (id is not null) fields["iconId"] = JsonSerializer.SerializeToElement(id);
        return JsonSerializer.SerializeToElement(fields);
    }
}
