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
            return raw.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.Object
                && x.TryGetProperty("type", out var type) && type.ValueKind == JsonValueKind.String
                && type.GetString() is not ("stack" or "command")
                && (Catalog.IsWidget(type.GetString()!) || type.GetString() == "ha-voice"))
                .Take(12)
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
        if (w.Type != "stack" || w.Options is null) return PublicGeneralOptions(w.Type, w.Options);
        var options = w.Options.Where(o => o.Key != "widgets" && !IsSecretOptionKey(w.Type, o.Key)).ToDictionary();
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

    private static Dictionary<string, JsonElement>? PublicGeneralOptions(string widgetType, Dictionary<string, JsonElement>? options)
    {
        if (options is null) return null;
        return options.Where(o => o.Key is not ("commandIds" or "commands") && !IsSecretOptionKey(widgetType, o.Key)).ToDictionary();
    }

    private static Dictionary<string, JsonElement>? PublicHaVoiceOptions(Dictionary<string, JsonElement>? options)
    {
        if (options is null) return null;
        return options.Where(o => o.Key is "title" or "control" or "language" or "offline" or "tts").ToDictionary();
    }

    private static bool IsSecretOptionKey(string widgetType, string key)
    {
        var compact = new string(key.Where(char.IsLetterOrDigit).ToArray()).ToLowerInvariant();
        if (compact == "key" && widgetType is "push" or "onair") return false;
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
