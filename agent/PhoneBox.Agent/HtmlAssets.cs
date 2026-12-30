using System.Security.Cryptography;
using System.Text.Json;

namespace PhoneBox.Agent;

// Settings keeps only name -> content hash in the widget. Never use a user-supplied filename on disk.
internal sealed class HtmlAssets(string directory)
{
    private readonly ShortcutIconUploads _files = new(directory);

    public string? Save(string? contentType, byte[]? bytes, out string id)
    {
        id = "";
        var type = contentType?.Split(';')[0].Trim().ToLowerInvariant();
        if (type is not ("image/png" or "image/webp")) return "Only PNG and WebP images are supported";
        if (bytes is null || bytes.Length > ShortcutIconUploads.MaxBytes) return "Image exceeds 512 KB";
        id = Convert.ToHexStringLower(SHA256.HashData(bytes));
        return _files.Save(id, type, bytes);
    }

    private static IEnumerable<string> Images(Dictionary<string, JsonElement>? options)
    {
        if (options is null || !options.TryGetValue("assets", out var assets) || assets.ValueKind != JsonValueKind.Object)
            yield break;
        foreach (var entry in assets.EnumerateObject())
            if (entry.Value.ValueKind == JsonValueKind.String && entry.Value.GetString() is { Length: 64 } id
                && id.All(char.IsAsciiHexDigitLower)) yield return id;
    }

    private static IEnumerable<string> References(AgentConfig config) => config.Widgets(includeDisabledCards: true)
        .Where(w => w.Type == "html").SelectMany(w => Images(w.Options));

    public void Cleanup(AgentConfig config) => _files.Cleanup(() => References(config));

    public (byte[] Bytes, string ContentType)? Preview(AgentConfig config, string id) =>
        References(config).Contains(id) ? _files.Read(id) : null;

    public (byte[] Bytes, string ContentType)? Read(AgentConfig config, string? device, string page, string widget, string id)
    {
        var widgets = config.PagesFor(device).FirstOrDefault(p => p.Enabled && p.Id == page)?.Widgets;
        if (widgets is null) return null;
        foreach (var w in widgets)
        {
            if (w.Type == "html" && w.Id == widget && Images(w.Options).Contains(id)) return _files.Read(id);
            if (w.Type != "stack") continue;
            foreach (var card in StackWidgets.Children(w))
                if (card.Enabled && card.Type == "html" && $"{w.Id}:{card.Id}" == widget && Images(card.Options).Contains(id))
                    return _files.Read(id);
        }
        return null;
    }
}
