using System.Text.Json;

namespace PhoneBox.Agent;

internal static class StackWidgets
{
    internal sealed record Child(string Id, string Type, bool Enabled, Dictionary<string, JsonElement>? Options);
    public static IReadOnlyList<Child> Children(WidgetConfig parent)
    {
        if (parent.Type != "stack" || parent.Options is null || !parent.Options.TryGetValue("widgets", out var raw)) return [];
        try
        {
            if (raw.ValueKind == JsonValueKind.String) raw = JsonSerializer.Deserialize<JsonElement>(raw.GetString() ?? "[]");
            if (raw.ValueKind != JsonValueKind.Array) return [];
            return raw.EnumerateArray().Take(12).Where(x => x.ValueKind == JsonValueKind.Object
                && x.TryGetProperty("type", out var type) && type.ValueKind == JsonValueKind.String
                && type.GetString() is not ("stack" or "command")
                && (Catalog.IsWidget(type.GetString()!) || type.GetString() == "ha-voice"))
                .Select((x, index) => new Child(x.TryGetProperty("id", out var id) && id.ValueKind == JsonValueKind.String
                    ? id.GetString()! : "card-" + index, x.GetProperty("type").GetString()!,
                    (!x.TryGetProperty("enabled", out var on) || on.ValueKind != JsonValueKind.False)
                        && (!x.TryGetProperty("active", out var active) || active.ValueKind != JsonValueKind.False),
                    x.TryGetProperty("options", out var options) && options.ValueKind == JsonValueKind.Object
                        ? JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(options) : null
                )).ToList();
        }
        catch (JsonException) { return []; }
    }

    public static Dictionary<string, JsonElement>? PublicOptions(WidgetConfig w)
    {
        if (w.Type == "command") return w.Options?.Where(o => o.Key is "title" or "interval").ToDictionary();
        if (w.Type == "ha-voice") return PublicHaVoiceOptions(w.Options);
        if (w.Type != "stack" || w.Options is null) return PublicGeneralOptions(w.Options);
        var options = w.Options.Where(o => o.Key != "widgets" && !IsSecretOptionKey(o.Key)).ToDictionary();
        if (w.Options.TryGetValue("widgets", out var raw)) options["widgets"] = PublicStackChildren(raw);
        return options;
    }

    private static JsonElement PublicStackChildren(JsonElement raw)
    {
        if (raw.ValueKind == JsonValueKind.String)
        {
            try { raw = JsonSerializer.Deserialize<JsonElement>(raw.GetString() ?? "[]"); }
            catch (JsonException) { raw = JsonSerializer.Deserialize<JsonElement>("[]"); }
        }
        if (raw.ValueKind != JsonValueKind.Array) return JsonSerializer.SerializeToElement(Array.Empty<object>());

        var children = new List<object>();
        var index = 0;
        foreach (var item in raw.EnumerateArray())
        {
            if (index >= 12) break;
            if (item.ValueKind != JsonValueKind.Object
                || !item.TryGetProperty("type", out var type)
                || type.ValueKind != JsonValueKind.String)
                continue;
            var typeName = type.GetString();
            if (typeName is null or "stack" or "command") continue;
            if (!Catalog.IsWidget(typeName) && typeName != "ha-voice") continue;

            var id = item.TryGetProperty("id", out var idElement) && idElement.ValueKind == JsonValueKind.String
                ? idElement.GetString()! : "card-" + index;
            var enabled = (!item.TryGetProperty("enabled", out var enabledElement) || enabledElement.ValueKind != JsonValueKind.False)
                && (!item.TryGetProperty("active", out var activeElement) || activeElement.ValueKind != JsonValueKind.False);
            var childOptions = item.TryGetProperty("options", out var optionsElement) && optionsElement.ValueKind == JsonValueKind.Object
                ? JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(optionsElement) : null;
            children.Add(new
            {
                id,
                type = typeName,
                enabled,
                options = PublicOptions(new WidgetConfig { Type = typeName, Options = childOptions }),
            });
            index++;
        }
        return JsonSerializer.SerializeToElement(children);
    }

    private static Dictionary<string, JsonElement>? PublicGeneralOptions(Dictionary<string, JsonElement>? options)
    {
        if (options is null) return null;
        return options.Where(o => o.Key is not ("commandIds" or "commands") && !IsSecretOptionKey(o.Key)).ToDictionary();
    }

    private static Dictionary<string, JsonElement>? PublicHaVoiceOptions(Dictionary<string, JsonElement>? options)
    {
        if (options is null) return null;
        var publicOptions = options.Where(o => o.Key is "language" or "offline" or "tts").ToDictionary();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var key in new[] { "commandIds", "commands" })
        {
            if (!options.TryGetValue(key, out var raw)) continue;
            var ids = OpaqueIds(raw);
            var publicIds = new List<string>();
            foreach (var id in ids)
            {
                if (seen.Count >= 64) break;
                if (seen.Add(id)) publicIds.Add(id);
            }
            if (publicIds.Count > 0)
                publicOptions[key] = JsonSerializer.SerializeToElement(publicIds);
            if (seen.Count >= 64) break;
        }
        return publicOptions;
    }

    private static List<string> OpaqueIds(JsonElement raw)
    {
        var ids = new List<string>();
        if (raw.ValueKind == JsonValueKind.String)
        {
            foreach (var value in raw.GetString()?.Split([',', '\n', ';'],
                StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) ?? [])
                if (PublicId(value) is { } id) ids.Add(id);
        }
        else if (raw.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in raw.EnumerateArray())
            {
                if (item.ValueKind == JsonValueKind.String)
                {
                    if (PublicId(item.GetString()) is { } id) ids.Add(id);
                }
                else if (item.ValueKind == JsonValueKind.Object)
                {
                    if (ExtractCommandId(item) is { } id && PublicId(id) is { } publicId)
                        ids.Add(publicId);
                }
            }
        }
        else if (raw.ValueKind == JsonValueKind.Object)
        {
            foreach (var property in raw.EnumerateObject())
                if (PublicId(property.Name) is { } id) ids.Add(id);
        }
        return ids.Select(PublicId)
            .Where(id => id is not null)
            .Select(id => id!)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(64)
            .ToList();
    }

    internal static string? ExtractCommandId(JsonElement item)
    {
        foreach (var name in new[] { "id", "commandId", "command_id", "value", "key" })
        {
            if (item.TryGetProperty(name, out var id) && id.ValueKind == JsonValueKind.String)
            {
                var publicId = PublicId(id.GetString());
                if (publicId is not null) return publicId;
            }
        }
        return null;
    }

    internal static string? PublicId(string? id)
    {
        if (string.IsNullOrWhiteSpace(id)) return null;
        var trim = id.Trim();
        return trim.Length <= 128 && trim.All(ch => !char.IsControl(ch)) ? trim : null;
    }

    private static bool IsSecretOptionKey(string key)
    {
        var compact = new string(key.Where(char.IsLetterOrDigit).ToArray()).ToLowerInvariant();
        return compact is "key" or "token" or "secret" or "password" or "passwd" or "pass" or "passphrase"
            or "apikey" or "accesskey" or "accesscode" or "clientsecret" or "authorization" or "auth"
            or "credential" or "credentials" or "privatekey" or "cookie" or "session"
            or "script" or "command" or "commandunix"
            || compact.Contains("password") || compact.Contains("passphrase") || compact.Contains("apikey")
            || compact.Contains("accesskey") || compact.Contains("accesscode") || compact.Contains("clientsecret")
            || compact.Contains("credential") || compact.Contains("privatekey") || compact.Contains("authorization")
            || compact.Contains("cookie") || compact.Contains("secret") || compact.Contains("token");
    }
}
