using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace PhoneBox.Agent;

/// <summary>Why a custom theme package was refused: a stable code and an optional detail from inside the package (never a path on this computer).</summary>
public sealed record ThemeProblem(string Code, string? Detail = null)
{
    public override string ToString() => Detail is null ? Code : $"{Code} ({Detail})";
}

public sealed class ThemeException(ThemeProblem problem) : Exception(problem.ToString())
{
    public ThemeProblem Problem { get; } = problem;
    public ThemeException(string code, string? detail = null) : this(new ThemeProblem(code, detail)) { }
}

/// <summary>The names, limits and vocabularies of the custom theme package API, version 1.</summary>
public static partial class ThemeIds
{
    public const int Api = 1;
    public const string Prefix = "custom:";

    public static readonly IReadOnlyList<string> SoundSlots = ["tap", "page", "finish", "approval", "notify"];

    /// <summary>A theme id, which is also its folder name.</summary>
    public static bool ValidId(string? id) => PluginIds.ValidId(id);

    public static string CustomThemeId(string id) => Prefix + id;

    public static bool IsCustomTheme(string? value) => TryParseCustomTheme(value, out _);

    public static bool TryParseCustomTheme(string? value, out string id)
    {
        id = "";
        if (value is null || !value.StartsWith(Prefix, StringComparison.Ordinal)) return false;
        var rest = value[Prefix.Length..];
        if (!ValidId(rest)) return false;
        id = rest;
        return true;
    }

    public static bool ValidSoundSlot(string? slot) =>
        slot is not null && SoundSlots.Contains(slot, StringComparer.Ordinal);
}

public sealed record ThemeFontDecl(string Family, string Src, string? Weight, string? Style);

public sealed record ThemeManifest(
    int Api,
    string Id,
    string Name,
    string Description,
    string Version,
    string Author,
    string License,
    string? Homepage,
    string? MinPhoneBox,
    string? Accent,
    bool LightSide,
    string LightBase,
    int? PagerFadeMs,
    string? Preview,
    IReadOnlyList<string> Css,
    IReadOnlyList<string> LightCss,
    IReadOnlyList<ThemeFontDecl> Fonts,
    IReadOnlyDictionary<string, string> Sounds,
    IReadOnlyList<string> Locales);

/// <summary>A custom theme package that passed every check: its manifest, hash, in-memory files, compiled CSS and warnings.</summary>
public sealed record LoadedTheme(
    ThemeManifest Manifest,
    SortedDictionary<string, byte[]> Files,
    string Hash,
    string Rev,
    IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> Strings,
    IReadOnlyList<string> Warnings,
    string DarkCss,
    string? LightCssCompiled);

/// <summary>Strict parser for <c>theme.json</c> (API version 1).</summary>
public static partial class ThemeManifestParser
{
    public const int MaxBytes = 32 * 1024;
    private const int MaxCssFiles = 8;
    private const int MaxFonts = 12;

    private static readonly HashSet<string> AllowedFields = new(StringComparer.Ordinal)
    {
        "api", "id", "name", "description", "version", "author", "license", "homepage", "minPhoneBox",
        "accent", "lightSide", "lightBase", "pagerFadeMs", "preview",
        "css", "lightCss", "fonts", "sounds", "locales",
    };

    private static readonly HashSet<string> AllowedFontFields = new(StringComparer.Ordinal)
    {
        "family", "src", "weight", "style",
    };

    public static ThemeManifest Parse(byte[] bytes)
    {
        using var doc = ParseStrict(bytes, MaxBytes, "theme.json");
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object) throw new ThemeException("manifest.notObject");
        foreach (var p in root.EnumerateObject())
            if (!AllowedFields.Contains(p.Name))
                throw new ThemeException("manifest.unknownField", Clip(p.Name));

        if (!root.TryGetProperty("api", out var apiEl) || apiEl.ValueKind != JsonValueKind.Number || !apiEl.TryGetInt32(out var api))
            throw new ThemeException("manifest.badField", "api");
        if (api > ThemeIds.Api) throw new ThemeException("theme.needsNewer", "api " + api.ToString(CultureInfo.InvariantCulture));
        if (api != ThemeIds.Api) throw new ThemeException("manifest.badField", "api");

        var id = ReqStr(root, "id", 40);
        if (!ThemeIds.ValidId(id)) throw new ThemeException("manifest.badField", "id");

        var name = ReqStr(root, "name", 40);
        var description = OptStr(root, "description", 200) ?? "";
        var version = ReqStr(root, "version", 64);
        if (!PluginIds.ValidSemVer(version)) throw new ThemeException("manifest.badField", "version");

        var author = ReqStr(root, "author", 80);
        var license = ReqStr(root, "license", 80);
        if (!LicenseRegex().IsMatch(license)) throw new ThemeException("manifest.badField", "license");

        var homepage = OptStr(root, "homepage", 300);
        if (homepage is not null && !HomepageRegex().IsMatch(homepage))
            throw new ThemeException("manifest.badField", "homepage");

        var minPhoneBox = OptStr(root, "minPhoneBox", 64);
        if (minPhoneBox is not null && !PluginIds.ValidSemVer(minPhoneBox))
            throw new ThemeException("manifest.badField", "minPhoneBox");

        string? accent = null;
        if (OptStr(root, "accent", 32) is { } rawAccent)
        {
            var m = AccentRegex().Match(rawAccent);
            if (!m.Success) throw new ThemeException("manifest.badField", "accent");
            var r = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
            var g = int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture);
            var b = int.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture);
            if (r > 255 || g > 255 || b > 255) throw new ThemeException("manifest.badField", "accent");
            accent = $"{r}, {g}, {b}";
        }

        var lightSide = OptBool(root, "lightSide") ?? false;
        var lightBase = OptStr(root, "lightBase", 16) ?? (lightSide ? "white" : "none");
        if (lightBase is not ("white" or "none")) throw new ThemeException("manifest.badField", "lightBase");

        int? pagerFadeMs = null;
        if (root.TryGetProperty("pagerFadeMs", out var fadeEl))
        {
            if (fadeEl.ValueKind != JsonValueKind.Number || !fadeEl.TryGetInt32(out var ms) || ms < 0 || ms > 1000)
                throw new ThemeException("manifest.badField", "pagerFadeMs");
            pagerFadeMs = ms;
        }

        var preview = OptStr(root, "preview", 200);
        var css = StrList(root, "css", "css", MaxCssFiles, 200);
        if (css.Count == 0) throw new ThemeException("manifest.badField", "css");
        var lightCss = StrList(root, "lightCss", "lightCss", MaxCssFiles, 200);

        var fonts = ParseFonts(root);
        var sounds = ParseSounds(root);
        var locales = StrList(root, "locales", "locales", PluginIds.Languages.Count, 16);
        foreach (var code in locales)
            if (!PluginIds.Languages.Contains(code))
                throw new ThemeException("manifest.badField", "locales." + Clip(code));

        return new ThemeManifest(api, id, name, description, version, author, license, homepage, minPhoneBox,
            accent, lightSide, lightBase, pagerFadeMs, preview, css, lightCss, fonts, sounds, locales);
    }

    private static List<ThemeFontDecl> ParseFonts(JsonElement root)
    {
        var list = new List<ThemeFontDecl>();
        if (!root.TryGetProperty("fonts", out var v)) return list;
        if (v.ValueKind != JsonValueKind.Array || v.GetArrayLength() > MaxFonts)
            throw new ThemeException("manifest.badField", "fonts");
        var idx = 0;
        foreach (var el in v.EnumerateArray())
        {
            var at = "fonts[" + idx++ + "]";
            if (el.ValueKind != JsonValueKind.Object) throw new ThemeException("manifest.badField", at);
            foreach (var p in el.EnumerateObject())
                if (!AllowedFontFields.Contains(p.Name))
                    throw new ThemeException("manifest.unknownField", at + "." + Clip(p.Name));
            var family = ReqStr(el, "family", 80, at + ".family");
            if (!FontFamilyRegex().IsMatch(family)) throw new ThemeException("manifest.badField", at + ".family");
            var src = ReqStr(el, "src", 200, at + ".src");
            var weight = OptStr(el, "weight", 32, at + ".weight");
            if (weight is not null && !FontWeightRegex().IsMatch(weight))
                throw new ThemeException("manifest.badField", at + ".weight");
            var style = OptStr(el, "style", 16, at + ".style");
            if (style is not null && style is not ("normal" or "italic" or "oblique"))
                throw new ThemeException("manifest.badField", at + ".style");
            list.Add(new ThemeFontDecl(family, src, weight, style));
        }
        return list;
    }

    private static Dictionary<string, string> ParseSounds(JsonElement root)
    {
        var map = new Dictionary<string, string>(StringComparer.Ordinal);
        if (!root.TryGetProperty("sounds", out var v)) return map;
        if (v.ValueKind != JsonValueKind.Object) throw new ThemeException("manifest.badField", "sounds");
        foreach (var p in v.EnumerateObject())
        {
            if (!ThemeIds.ValidSoundSlot(p.Name))
                throw new ThemeException("manifest.badField", "sounds." + Clip(p.Name));
            if (p.Value.ValueKind != JsonValueKind.String)
                throw new ThemeException("manifest.badField", "sounds." + p.Name);
            var s = p.Value.GetString()!;
            if (s.Trim().Length == 0 || s.Length > 200 || s.Any(char.IsControl))
                throw new ThemeException("manifest.badField", "sounds." + p.Name);
            map[p.Name] = s;
        }
        return map;
    }

    internal static JsonDocument ParseStrict(byte[] bytes, int maxBytes, string where)
    {
        if (bytes.Length == 0) throw new ThemeException("manifest.empty", where);
        if (bytes.Length > maxBytes) throw new ThemeException("package.fileTooLarge", where);
        try
        {
            var text = new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(bytes);
            if (text.Length > 0 && text[0] == '\uFEFF') text = text[1..];
            var doc = JsonDocument.Parse(text, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Disallow, AllowTrailingCommas = false, MaxDepth = 16 });
            CheckDuplicateKeys(doc.RootElement, where);
            return doc;
        }
        catch (Exception ex) when (ex is DecoderFallbackException or JsonException)
        {
            throw new ThemeException("manifest.badJson", where);
        }
    }

    private static void CheckDuplicateKeys(JsonElement el, string where)
    {
        switch (el.ValueKind)
        {
            case JsonValueKind.Object:
                var seen = new HashSet<string>(StringComparer.Ordinal);
                foreach (var p in el.EnumerateObject())
                {
                    if (!seen.Add(p.Name)) throw new ThemeException("manifest.duplicateKey", where + ": " + Clip(p.Name));
                    CheckDuplicateKeys(p.Value, where);
                }
                break;
            case JsonValueKind.Array:
                foreach (var item in el.EnumerateArray()) CheckDuplicateKeys(item, where);
                break;
        }
    }

    private static string ReqStr(JsonElement e, string name, int max, string? where = null)
    {
        where ??= name;
        if (!e.TryGetProperty(name, out var v) || v.ValueKind != JsonValueKind.String)
            throw new ThemeException("manifest.badField", where);
        var s = v.GetString()!;
        if (s.Trim().Length == 0 || s.Length > max || s.Any(char.IsControl))
            throw new ThemeException("manifest.badField", where);
        return s;
    }

    private static string? OptStr(JsonElement e, string name, int max, string? where = null)
    {
        where ??= name;
        if (!e.TryGetProperty(name, out var v) || v.ValueKind == JsonValueKind.Null) return null;
        if (v.ValueKind != JsonValueKind.String) throw new ThemeException("manifest.badField", where);
        var s = v.GetString()!;
        if (s.Length > max || s.Any(char.IsControl)) throw new ThemeException("manifest.badField", where);
        return s.Trim().Length == 0 ? null : s;
    }

    private static bool? OptBool(JsonElement e, string name)
    {
        if (!e.TryGetProperty(name, out var v) || v.ValueKind == JsonValueKind.Null) return null;
        if (v.ValueKind is JsonValueKind.True) return true;
        if (v.ValueKind is JsonValueKind.False) return false;
        throw new ThemeException("manifest.badField", name);
    }

    private static List<string> StrList(JsonElement e, string name, string where, int maxCount, int maxLength)
    {
        if (!e.TryGetProperty(name, out var v)) return [];
        if (v.ValueKind != JsonValueKind.Array || v.GetArrayLength() > maxCount)
            throw new ThemeException("manifest.badField", where);
        var list = new List<string>();
        foreach (var x in v.EnumerateArray())
        {
            if (x.ValueKind != JsonValueKind.String) throw new ThemeException("manifest.badField", where);
            var s = x.GetString()!;
            if (s.Length is 0 || s.Length > maxLength || s.Any(char.IsControl) || list.Contains(s))
                throw new ThemeException("manifest.badField", where);
            list.Add(s);
        }
        return list;
    }

    internal static string Clip(string s)
    {
        var clean = new string(s.Where(c => !char.IsControl(c)).Take(64).ToArray());
        return clean.Length == 0 ? "?" : clean;
    }

    [GeneratedRegex(@"^\s*(\d{1,3})\s*,\s*(\d{1,3})\s*,\s*(\d{1,3})\s*\z")] private static partial Regex AccentRegex();
    [GeneratedRegex(@"^[A-Za-z0-9][A-Za-z0-9 _\-]{0,79}\z")] private static partial Regex FontFamilyRegex();
    [GeneratedRegex(@"^[0-9]{1,3}(?:\s+[0-9]{1,3})?\z")] private static partial Regex FontWeightRegex();
    [GeneratedRegex(@"^(?:SEE LICENSE|[A-Za-z0-9.+\-]+(?: (?:AND|OR|WITH) [A-Za-z0-9.+\-]+)*)\z")] private static partial Regex LicenseRegex();
    [GeneratedRegex(@"^https://[A-Za-z0-9.\-]+(?::[0-9]{1,5})?(?:/[^\s<>""']*)?\z")] private static partial Regex HomepageRegex();
}
