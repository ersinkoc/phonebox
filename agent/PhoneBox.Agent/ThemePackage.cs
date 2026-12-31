using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace PhoneBox.Agent;

/// <summary>
/// A custom theme package's files, read once into memory with every cap and format check applied:
/// safe paths, extension allow-list (no JS/HTML/executables), magic-byte validation for images/fonts/audio,
/// SVG sanitization, offline-only CSS URL validation + rewriting, and @font-face generation.
/// </summary>
public static partial class ThemePackage
{
    public const int MaxFiles = 120;
    public const int MaxDepth = 4;
    public const int MaxTotalBytes = 16 * 1024 * 1024;
    public const int MaxZipBytes = 16 * 1024 * 1024;
    public const int MaxZipEntries = 240;

    public const int MaxCssBytes = 512 * 1024;
    public const int MaxFontBytes = 4 * 1024 * 1024;
    public const int MaxImageBytes = 4 * 1024 * 1024;
    public const int MaxPreviewBytes = 256 * 1024;
    public const int MaxSoundBytes = 512 * 1024;
    public const int MaxLocaleBytes = 16 * 1024;

    private static readonly Dictionary<string, string> Types = new(StringComparer.OrdinalIgnoreCase)
    {
        [".json"] = "application/json",
        [".css"] = "text/css; charset=utf-8",
        [".png"] = "image/png",
        [".webp"] = "image/webp",
        [".jpg"] = "image/jpeg",
        [".jpeg"] = "image/jpeg",
        [".svg"] = "image/svg+xml",
        [".woff2"] = "font/woff2",
        [".ttf"] = "font/ttf",
        [".otf"] = "font/otf",
        [".ogg"] = "audio/ogg",
        [".wav"] = "audio/wav",
        [".mp3"] = "audio/mpeg",
        // kept in the folder, never served
        [".md"] = "",
        [".txt"] = "",
    };

    private static readonly HashSet<string> BareNames = new(StringComparer.OrdinalIgnoreCase) { "LICENSE", "COPYING", "NOTICE", "README" };
    private static readonly HashSet<string> ImageExts = new(StringComparer.OrdinalIgnoreCase) { ".png", ".webp", ".jpg", ".jpeg", ".svg" };
    private static readonly HashSet<string> FontExts = new(StringComparer.OrdinalIgnoreCase) { ".woff2", ".ttf", ".otf" };
    private static readonly HashSet<string> SoundExts = new(StringComparer.OrdinalIgnoreCase) { ".ogg", ".wav", ".mp3" };

    public static bool ValidPath(string path)
    {
        if (path.Length is 0 or > 200) return false;
        var parts = path.Split('/');
        if (parts.Length > MaxDepth) return false;
        foreach (var part in parts)
        {
            if (!SegmentRegex().IsMatch(part) || part.EndsWith('.')) return false;
            if (PluginIds.IsReservedName(part.Split('.')[0])) return false;
        }
        var name = parts[^1];
        var ext = Path.GetExtension(name);
        return ext.Length == 0 ? BareNames.Contains(name) : Types.ContainsKey(ext);
    }

    public static bool ValidFolderPath(string path)
    {
        if (path.Length is 0 or > 200) return false;
        var parts = path.Split('/');
        return parts.Length <= MaxDepth && parts.All(part => SegmentRegex().IsMatch(part) && !part.EndsWith('.')
            && !PluginIds.IsReservedName(part.Split('.')[0]));
    }

    /// <summary>The media type a theme asset is served with, or null for files that must never be served.</summary>
    public static string? MediaType(string path)
    {
        if (!ValidPath(path)) return null;
        if (path.Equals("theme.json", StringComparison.OrdinalIgnoreCase) || path.StartsWith("locales/", StringComparison.OrdinalIgnoreCase))
            return null;
        return Types.TryGetValue(Path.GetExtension(path), out var t) && t.Length > 0 ? t : null;
    }

    public static bool IsImagePath(string path) => ImageExts.Contains(Path.GetExtension(path));

    private static int MaxBytesFor(string path)
    {
        var ext = Path.GetExtension(path).ToLowerInvariant();
        return ext switch
        {
            ".css" => MaxCssBytes,
            ".woff2" or ".ttf" or ".otf" => MaxFontBytes,
            ".png" or ".webp" or ".jpg" or ".jpeg" or ".svg" => MaxImageBytes,
            ".ogg" or ".wav" or ".mp3" => MaxSoundBytes,
            ".json" => path.StartsWith("locales/", StringComparison.OrdinalIgnoreCase) ? MaxLocaleBytes : ThemeManifestParser.MaxBytes,
            _ => 256 * 1024,
        };
    }

    private sealed class Collector
    {
        public readonly SortedDictionary<string, byte[]> Files = new(StringComparer.Ordinal);
        private readonly HashSet<string> _folded = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, string> _folders = new(StringComparer.OrdinalIgnoreCase);
        private long _total;

        public void Add(string path, Stream content)
        {
            if (!ValidPath(path)) throw new ThemeException("package.badName", ThemeManifestParser.Clip(path));
            if (!_folded.Add(path)) throw new ThemeException("package.duplicateName", path);
            for (var slash = path.IndexOf('/'); slash > 0; slash = path.IndexOf('/', slash + 1))
            {
                var folder = path[..slash];
                if (_folders.TryGetValue(folder, out var spelled) && spelled != folder) throw new ThemeException("package.duplicateName", folder);
                if (_folded.Contains(folder)) throw new ThemeException("package.duplicateName", folder);
                _folders[folder] = folder;
            }
            if (_folders.ContainsKey(path)) throw new ThemeException("package.duplicateName", path);
            if (Files.Count >= MaxFiles) throw new ThemeException("package.tooManyFiles");

            var cap = MaxBytesFor(path);
            using var buffer = new MemoryStream();
            var chunk = new byte[16 * 1024];
            int n;
            while ((n = content.Read(chunk, 0, chunk.Length)) > 0)
            {
                if (buffer.Length + n > cap) throw new ThemeException("package.fileTooLarge", path);
                _total += n;
                if (_total > MaxTotalBytes) throw new ThemeException("package.tooLarge");
                buffer.Write(chunk, 0, n);
            }
            Files[path] = buffer.ToArray();
        }
    }

    public static SortedDictionary<string, byte[]> FromZip(byte[] zip)
    {
        if (zip.Length > MaxZipBytes) throw new ThemeException("package.zipTooLarge");
        ZipArchive archive;
        try { archive = new ZipArchive(new MemoryStream(zip, writable: false), ZipArchiveMode.Read); }
        catch (InvalidDataException) { throw new ThemeException("package.badZip"); }
        using (archive)
        {
            if (archive.Entries.Count > MaxZipEntries) throw new ThemeException("package.tooManyFiles");
            var collector = new Collector();
            var named = new List<(string Name, ZipArchiveEntry Entry)>();
            foreach (var entry in archive.Entries)
            {
                var name = entry.FullName;
                if (name.Length == 0 || name.Length > 260 || name.Contains('\\') || name.Contains(':') || name.StartsWith('/')
                    || name.Any(char.IsControl))
                    throw new ThemeException("package.badName", ThemeManifestParser.Clip(name));
                var mode = (entry.ExternalAttributes >> 16) & 0xF000;
                if (mode == 0xA000) throw new ThemeException("package.link", ThemeManifestParser.Clip(name));
                if (name.EndsWith('/'))
                {
                    if (!ValidFolderPath(name.TrimEnd('/'))) throw new ThemeException("package.badName", ThemeManifestParser.Clip(name));
                    continue;
                }
                named.Add((name, entry));
            }
            var prefix = CommonTopFolder(named.Select(x => x.Name));
            foreach (var (name, entry) in named)
            {
                using var stream = OpenEntry(entry);
                collector.Add(name[prefix.Length..], stream);
            }
            return collector.Files;
        }
    }

    private static Stream OpenEntry(ZipArchiveEntry entry)
    {
        try { return entry.Open(); }
        catch (InvalidDataException) { throw new ThemeException("package.badZip"); }
    }

    public static SortedDictionary<string, byte[]> FromUploads(IReadOnlyList<(string Name, Stream Content)> files)
    {
        if (files.Count > MaxZipEntries) throw new ThemeException("package.tooManyFiles");
        foreach (var (name, _) in files)
            if (name.Length == 0 || name.Length > 260 || name.Contains('\\') || name.Contains(':') || name.StartsWith('/') || name.Any(char.IsControl))
                throw new ThemeException("package.badName", ThemeManifestParser.Clip(name));
        var prefix = CommonTopFolder(files.Select(f => f.Name));
        var collector = new Collector();
        foreach (var (name, content) in files) collector.Add(name[prefix.Length..], content);
        return collector.Files;
    }

    public static SortedDictionary<string, byte[]> FromDirectory(string dir)
    {
        var root = new DirectoryInfo(dir);
        if (PluginPackage.IsLink(root)) throw new ThemeException("package.link", root.Name);
        var collector = new Collector();
        Walk(root, "", 1, collector);
        return collector.Files;
    }

    private static void Walk(DirectoryInfo dir, string prefix, int depth, Collector collector)
    {
        var options = new EnumerationOptions { RecurseSubdirectories = false, AttributesToSkip = 0, IgnoreInaccessible = false };
        foreach (var item in dir.EnumerateFileSystemInfos("*", options).OrderBy(i => i.Name, StringComparer.Ordinal))
        {
            var rel = prefix + item.Name;
            if (PluginPackage.IsLink(item)) throw new ThemeException("package.link", ThemeManifestParser.Clip(rel));
            if (item is DirectoryInfo sub)
            {
                if (depth >= MaxDepth) throw new ThemeException("package.badName", ThemeManifestParser.Clip(rel));
                Walk(sub, rel + "/", depth + 1, collector);
                continue;
            }
            var file = (FileInfo)item;
            if (!ValidPath(rel)) throw new ThemeException("package.badName", ThemeManifestParser.Clip(rel));
            if (file.Length > MaxBytesFor(rel)) throw new ThemeException("package.fileTooLarge", rel);
            using var stream = new FileStream(file.FullName, FileMode.Open, FileAccess.Read, FileShare.Read);
            collector.Add(rel, stream);
        }
    }

    private static string CommonTopFolder(IEnumerable<string> names)
    {
        var list = names.ToList();
        if (list.Count == 0 || list.Contains("theme.json")) return "";
        var slash = list[0].IndexOf('/');
        if (slash <= 0) return "";
        var top = list[0][..(slash + 1)];
        var folder = top[..^1];
        if (!SegmentRegex().IsMatch(folder) || folder.EndsWith('.')) return "";
        return list.All(n => n.StartsWith(top, StringComparison.Ordinal) && n.Length > top.Length) ? top : "";
    }

    public static string Hash(IReadOnlyDictionary<string, byte[]> files)
    {
        var sb = new StringBuilder();
        foreach (var (path, bytes) in files.OrderBy(f => f.Key, StringComparer.Ordinal))
            sb.Append(path).Append('\n').Append(Convert.ToHexStringLower(SHA256.HashData(bytes))).Append('\n');
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString())));
    }

    public static LoadedTheme Load(SortedDictionary<string, byte[]> files)
    {
        if (!files.TryGetValue("theme.json", out var manifestBytes))
            throw new ThemeException("package.noManifest");
        var m = ThemeManifestParser.Parse(manifestBytes);
        if (m.License == "SEE LICENSE" && !files.Keys.Any(k => !k.Contains('/') && Path.GetFileNameWithoutExtension(k).Equals("LICENSE", StringComparison.OrdinalIgnoreCase)))
            throw new ThemeException("package.missingFile", "LICENSE");

        if (m.Preview is not null)
        {
            Require(files, m.Preview, ImageExts, "preview");
            if (files[m.Preview].Length > MaxPreviewBytes) throw new ThemeException("package.fileTooLarge", m.Preview);
        }

        foreach (var css in m.Css) Require(files, css, [".css"], "css");
        foreach (var css in m.LightCss) Require(files, css, [".css"], "lightCss");
        foreach (var font in m.Fonts) Require(files, font.Src, FontExts, "fonts." + font.Family);
        foreach (var (slot, sound) in m.Sounds) Require(files, sound, SoundExts, "sounds." + slot);

        // Validate every binary asset in the package (magic bytes & SVG safety).
        foreach (var (path, bytes) in files)
        {
            var ext = Path.GetExtension(path).ToLowerInvariant();
            if (ImageExts.Contains(ext)) ValidateImage(path, ext, bytes);
            else if (FontExts.Contains(ext)) ValidateFont(path, ext, bytes);
            else if (SoundExts.Contains(ext)) ValidateSound(path, ext, bytes);
        }

        // Locales
        var strings = new Dictionary<string, IReadOnlyDictionary<string, string>>(StringComparer.Ordinal);
        foreach (var code in m.Locales)
        {
            var path = "locales/" + code + ".json";
            if (!files.TryGetValue(path, out var bytes)) throw new ThemeException("package.missingFile", path);
            strings[code] = ReadLocale(bytes, path);
        }
        if (files.Keys.FirstOrDefault(k => k.StartsWith("locales/", StringComparison.OrdinalIgnoreCase)
                && !m.Locales.Any(code => k == "locales/" + code + ".json")) is { } stray)
            throw new ThemeException("package.unlistedLocale", stray);

        var hash = Hash(files);
        var rev = hash[..16];
        var warnings = new List<string>();
        var darkCss = CompileCss(m, files, rev, includeLight: false, warnings);
        string? lightCss = m.LightCss.Count > 0 ? CompileCss(m, files, rev, includeLight: true, warnings) : null;

        return new LoadedTheme(m, files, hash, rev, strings, warnings.Distinct(StringComparer.Ordinal).ToList(), darkCss, lightCss);
    }

    public static string? PreviewDataUri(LoadedTheme theme)
    {
        var path = theme.Manifest.Preview;
        if (path is null || !theme.Files.TryGetValue(path, out var bytes)) return null;
        var mime = MediaType(path);
        if (mime is null) return null;
        return $"data:{mime};base64,{Convert.ToBase64String(bytes)}";
    }

    private static void Require(IReadOnlyDictionary<string, byte[]> files, string path, IEnumerable<string> extensions, string field)
    {
        if (!ValidPath(path) || !extensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase))
            throw new ThemeException("manifest.badFile", field);
        if (!files.ContainsKey(path)) throw new ThemeException("package.missingFile", path);
    }

    private static void ValidateImage(string path, string ext, byte[] bytes)
    {
        var ok = ext switch
        {
            ".png" => bytes.Length >= 8 && bytes.AsSpan(0, 8).SequenceEqual(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }),
            ".jpg" or ".jpeg" => bytes.Length >= 3 && bytes[0] == 0xFF && bytes[1] == 0xD8 && bytes[2] == 0xFF,
            ".webp" => bytes.Length >= 12 && Encoding.ASCII.GetString(bytes, 0, 4) == "RIFF" && Encoding.ASCII.GetString(bytes, 8, 4) == "WEBP",
            ".svg" => ValidateSvg(bytes),
            _ => false,
        };
        if (!ok) throw new ThemeException("package.badAsset", path);
    }

    private static bool ValidateSvg(byte[] bytes)
    {
        string text;
        try { text = new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(bytes); }
        catch (DecoderFallbackException) { return false; }
        if (!SvgRootRegex().IsMatch(text)) return false;
        if (UnsafeSvgRegex().IsMatch(text)) return false;
        return true;
    }

    private static void ValidateFont(string path, string ext, byte[] bytes)
    {
        var ok = ext switch
        {
            ".ttf" => bytes.Length >= 4 && ((bytes[0] == 0x00 && bytes[1] == 0x01 && bytes[2] == 0x00 && bytes[3] == 0x00)
                || Encoding.ASCII.GetString(bytes, 0, 4) == "true"),
            ".otf" => bytes.Length >= 4 && Encoding.ASCII.GetString(bytes, 0, 4) == "OTTO",
            ".woff2" => bytes.Length >= 4 && Encoding.ASCII.GetString(bytes, 0, 4) == "wOF2",
            _ => false,
        };
        if (!ok) throw new ThemeException("package.badAsset", path);
    }

    private static void ValidateSound(string path, string ext, byte[] bytes)
    {
        var ok = ext switch
        {
            ".ogg" => bytes.Length >= 4 && Encoding.ASCII.GetString(bytes, 0, 4) == "OggS",
            ".wav" => bytes.Length >= 12 && Encoding.ASCII.GetString(bytes, 0, 4) == "RIFF" && Encoding.ASCII.GetString(bytes, 8, 4) == "WAVE",
            ".mp3" => bytes.Length >= 3 && (Encoding.ASCII.GetString(bytes, 0, 3) == "ID3" || (bytes[0] == 0xFF && (bytes[1] & 0xE0) == 0xE0)),
            _ => false,
        };
        if (!ok) throw new ThemeException("package.badAsset", path);
    }

    private static IReadOnlyDictionary<string, string> ReadLocale(byte[] bytes, string path)
    {
        using var doc = ThemeManifestParser.ParseStrict(bytes, MaxLocaleBytes, path);
        if (doc.RootElement.ValueKind != JsonValueKind.Object) throw new ThemeException("locale.notObject", path);
        var result = new SortedDictionary<string, string>(StringComparer.Ordinal);
        foreach (var p in doc.RootElement.EnumerateObject())
        {
            if (!LocaleKeyRegex().IsMatch(p.Name)) throw new ThemeException("locale.badKey", path + ": " + ThemeManifestParser.Clip(p.Name));
            if (p.Value.ValueKind != JsonValueKind.String || p.Value.GetString()!.Length > 2000)
                throw new ThemeException("locale.badValue", path + ": " + p.Name);
            result[p.Name] = p.Value.GetString()!;
        }
        return result;
    }

    internal static string CompileCss(ThemeManifest m, SortedDictionary<string, byte[]> files, string rev, bool includeLight, List<string> warnings)
    {
        var sb = new StringBuilder();
        foreach (var font in m.Fonts)
        {
            var format = Path.GetExtension(font.Src).ToLowerInvariant() switch
            {
                ".woff2" => "woff2",
                ".otf" => "opentype",
                _ => "truetype",
            };
            var url = AssetUrl(m.Id, font.Src, rev);
            sb.Append("@font-face { font-family: \"").Append(font.Family).Append("\"; src: url(\"").Append(url).Append("\") format(\"").Append(format).Append("\"); font-display: swap;");
            if (font.Weight is not null) sb.Append(" font-weight: ").Append(font.Weight).Append(';');
            if (font.Style is not null) sb.Append(" font-style: ").Append(font.Style).Append(';');
            sb.Append(" }\n");
        }

        var list = includeLight ? m.Css.Concat(m.LightCss) : m.Css;
        foreach (var cssPath in list)
        {
            var raw = ReadUtf8(files[cssPath], cssPath);
            var rewritten = RewriteCss(m.Id, cssPath, raw, files, rev, warnings);
            sb.Append("\n/* ").Append(cssPath).Append(" */\n").Append(rewritten).Append('\n');
        }
        return sb.ToString();
    }

    private static string ReadUtf8(byte[] bytes, string path)
    {
        try
        {
            var text = new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(bytes);
            return text.Length > 0 && text[0] == '\uFEFF' ? text[1..] : text;
        }
        catch (DecoderFallbackException)
        {
            throw new ThemeException("package.badAsset", path);
        }
    }

    private static string RewriteCss(string themeId, string cssPath, string css, IReadOnlyDictionary<string, byte[]> files, string rev, List<string> warnings)
    {
        var withoutComments = CssCommentRegex().Replace(css, m => new string('\n', m.Value.Count(c => c == '\n')));
        if (CssImportRegex().IsMatch(withoutComments))
            throw new ThemeException("theme.cssImport", cssPath);

        if (withoutComments.Contains(":is(", StringComparison.Ordinal)) warnings.Add("Chromium 80: avoid :is() in " + cssPath);
        if (withoutComments.Contains(":where(", StringComparison.Ordinal)) warnings.Add("Chromium 80: avoid :where() in " + cssPath);
        if (withoutComments.Contains(":has(", StringComparison.Ordinal)) warnings.Add("Chromium 80: avoid :has() in " + cssPath);
        if (InsetWarningRegex().IsMatch(withoutComments)) warnings.Add("Chromium 80: avoid inset shorthand in " + cssPath);

        var baseDir = Path.GetDirectoryName(cssPath.Replace('/', Path.DirectorySeparatorChar))?.Replace('\\', '/') ?? "";
        var sb = new StringBuilder(css.Length + 64);
        var pos = 0;
        var inComment = false;
        while (pos < css.Length)
        {
            if (inComment)
            {
                var end = css.IndexOf("*/", pos, StringComparison.Ordinal);
                if (end < 0) { sb.Append(css, pos, css.Length - pos); break; }
                sb.Append(css, pos, end + 2 - pos);
                pos = end + 2;
                inComment = false;
                continue;
            }
            var cStart = css.IndexOf("/*", pos, StringComparison.Ordinal);
            var urlMatch = CssUrlRegex().Match(css, pos);
            if (cStart >= 0 && (!urlMatch.Success || cStart < urlMatch.Index))
            {
                sb.Append(css, pos, cStart + 2 - pos);
                pos = cStart + 2;
                inComment = true;
                continue;
            }
            if (!urlMatch.Success)
            {
                sb.Append(css, pos, css.Length - pos);
                break;
            }
            sb.Append(css, pos, urlMatch.Index - pos);
            var rawArg = urlMatch.Groups[1].Value.Trim();
            var quote = rawArg.Length >= 2 && ((rawArg[0] == '"' && rawArg[^1] == '"') || (rawArg[0] == '\'' && rawArg[^1] == '\'')) ? rawArg[0] : '\0';
            var inner = quote != '\0' ? rawArg[1..^1].Trim() : rawArg;
            var replaced = RewriteUrl(themeId, cssPath, baseDir, inner, files, rev);
            sb.Append(quote != '\0' ? $"url({quote}{replaced}{quote})" : $"url(\"{replaced}\")");
            pos = urlMatch.Index + urlMatch.Length;
        }
        return sb.ToString();
    }

    private static string RewriteUrl(string themeId, string cssPath, string baseDir, string target, IReadOnlyDictionary<string, byte[]> files, string rev)
    {
        if (target.Length == 0 || target.StartsWith('#')) return target;
        if (target.StartsWith("data:", StringComparison.OrdinalIgnoreCase))
        {
            ValidateDataUri(target, cssPath);
            return target;
        }
        if (target.StartsWith("//", StringComparison.Ordinal) || ExternalSchemeRegex().IsMatch(target))
            throw new ThemeException("theme.cssExternalUrl", ThemeManifestParser.Clip(target));

        var clean = target.Split('?', '#')[0];
        var resolved = ResolveRelative(baseDir, clean)
            ?? throw new ThemeException("theme.missingAsset", ThemeManifestParser.Clip(target));
        if (!files.ContainsKey(resolved) || MediaType(resolved) is null)
            throw new ThemeException("theme.missingAsset", resolved);
        return AssetUrl(themeId, resolved, rev);
    }

    private static void ValidateDataUri(string uri, string cssPath)
    {
        var lower = uri.ToLowerInvariant();
        var allowed = lower.StartsWith("data:image/png;", StringComparison.Ordinal)
            || lower.StartsWith("data:image/webp;", StringComparison.Ordinal)
            || lower.StartsWith("data:image/jpeg;", StringComparison.Ordinal)
            || lower.StartsWith("data:image/svg+xml", StringComparison.Ordinal);
        if (!allowed) throw new ThemeException("theme.cssExternalUrl", cssPath);
        if (lower.StartsWith("data:image/svg+xml", StringComparison.Ordinal))
        {
            var comma = uri.IndexOf(',');
            if (comma < 0) throw new ThemeException("package.badAsset", cssPath);
            var payload = uri[(comma + 1)..];
            string decoded;
            if (lower[..comma].Contains(";base64", StringComparison.Ordinal))
            {
                try { decoded = Encoding.UTF8.GetString(Convert.FromBase64String(payload)); }
                catch (FormatException) { throw new ThemeException("package.badAsset", cssPath); }
            }
            else
            {
                decoded = Uri.UnescapeDataString(payload);
            }
            if (UnsafeSvgRegex().IsMatch(decoded)) throw new ThemeException("package.badAsset", cssPath);
        }
    }

    private static string? ResolveRelative(string baseDir, string target)
    {
        if (target.StartsWith('/') || target.Contains('\\') || target.Contains(':')) return null;
        var parts = new List<string>();
        if (baseDir.Length > 0) parts.AddRange(baseDir.Split('/', StringSplitOptions.RemoveEmptyEntries));
        foreach (var seg in target.Split('/'))
        {
            if (seg.Length == 0 || seg == ".") continue;
            if (seg == "..")
            {
                if (parts.Count == 0) return null;
                parts.RemoveAt(parts.Count - 1);
            }
            else parts.Add(seg);
        }
        return parts.Count == 0 ? null : string.Join('/', parts);
    }

    public static string AssetUrl(string themeId, string relPath, string rev) =>
        $"/agent/api/theme/{Uri.EscapeDataString(themeId)}/asset/{string.Join('/', relPath.Split('/').Select(Uri.EscapeDataString))}?v={Uri.EscapeDataString(rev)}";

    [GeneratedRegex(@"^[A-Za-z0-9_][A-Za-z0-9_.\-]{0,63}\z")] private static partial Regex SegmentRegex();
    [GeneratedRegex(@"^[A-Za-z0-9_][A-Za-z0-9_.\-]{0,127}\z")] private static partial Regex LocaleKeyRegex();
    [GeneratedRegex(@"^\s*(?:<\?xml[^>]*>\s*)?(?:<!--[\s\S]*?-->\s*)*<svg[\s>]", RegexOptions.IgnoreCase)] private static partial Regex SvgRootRegex();
    [GeneratedRegex(@"<script\b|<foreignObject\b|\bon[a-z]+\s*=|javascript:|(?:href|xlink:href)\s*=\s*['""]?\s*(?:https?:|//|file:|javascript:)", RegexOptions.IgnoreCase)] private static partial Regex UnsafeSvgRegex();
    [GeneratedRegex(@"/\*[\s\S]*?\*/")] private static partial Regex CssCommentRegex();
    [GeneratedRegex(@"@import\b", RegexOptions.IgnoreCase)] private static partial Regex CssImportRegex();
    [GeneratedRegex(@"url\(\s*([^)]*)\)", RegexOptions.IgnoreCase)] private static partial Regex CssUrlRegex();
    [GeneratedRegex(@"^[A-Za-z][A-Za-z0-9+.\-]*:")] private static partial Regex ExternalSchemeRegex();
    [GeneratedRegex(@"(?:^|[\s;{])inset(?:-(?:inline|block))?(?:-(?:start|end))?\s*:", RegexOptions.IgnoreCase)] private static partial Regex InsetWarningRegex();
}
