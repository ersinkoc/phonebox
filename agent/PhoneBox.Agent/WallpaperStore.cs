using System.Security.Cryptography;

namespace PhoneBox.Agent;

/// <summary>
/// The panel's wallpaper, uploaded in settings and kept in the config folder by orientation.
/// The panel asks for it with its revision in the URL, so
/// the phone may keep it as long as it likes and loads it again only when it changes. <see cref="PagePictures"/> keeps
/// one per page the same way, under another folder and named after the page.
/// </summary>
public sealed class WallpaperStore(string? dir = null, string name = "wallpaper", string noun = "wallpaper")
{
    /// <summary>4 MB: a phone decodes the whole picture into memory, and the app fetches it again on each panel
    /// reload, so a smaller picture (a phone screen needs no more than about 2400 px) is kinder to both.</summary>
    public const int MaxBytes = 4 * 1024 * 1024;
    public const int MaxWallpaperBytes = 32 * 1024 * 1024;

    private static readonly Dictionary<string, string> ExtensionByContentType = new(StringComparer.OrdinalIgnoreCase)
    {
        ["image/jpeg"] = ".jpg",
        ["image/png"] = ".png",
        ["image/webp"] = ".webp",
        ["image/gif"] = ".gif",
        ["video/mp4"] = ".mp4",
        ["video/webm"] = ".webm",
    };

    private readonly string _dir = dir ?? AppPaths.ConfigDir;
    private readonly Lock _gate = new();
    // the content revision of the file it was computed from: a file replaced or deleted by hand gets a new one
    private (string Path, long Length, DateTime Written, long Revision)? _revision;
    public WallpaperStore? Portrait { get; } = name == "wallpaper"
        ? new WallpaperStore(dir, "wallpaper-portrait") : null;
    private bool IsGlobal => name is "wallpaper" or "wallpaper-portrait";
    private IEnumerable<KeyValuePair<string, string>> Formats =>
        ExtensionByContentType.Where(entry => IsGlobal || entry.Value is ".jpg" or ".png" or ".webp");

    private string PathFor(string ext) => Path.Combine(_dir, name + ext);

    /// <summary>A value that changes with the picture, or null when there is none. Hashed again only when the file
    /// changed (size or time); a file deleted by hand is noticed at once, and a failed read is not remembered.</summary>
    public long? Revision()
    {
        lock (_gate)
        {
            if (Current() is not { } file) { _revision = null; return null; }
            try
            {
                var info = new FileInfo(file);
                if (_revision is { } r && r.Path == file && r.Length == info.Length && r.Written == info.LastWriteTimeUtc)
                    return r.Revision;
                var rev = ContentRevision(File.ReadAllBytes(file));
                _revision = (file, info.Length, info.LastWriteTimeUtc, rev);
                return rev;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
        }
    }

    /// <summary>The wallpaper file, in the order Read looks for it, or null.</summary>
    private string? Current() => Formats.Select(entry => PathFor(entry.Value)).FirstOrDefault(File.Exists);

    internal static long ContentRevision(byte[] bytes) => BitConverter.ToInt64(SHA256.HashData(bytes));

    /// <summary>Whether there is a picture, also one that can't be read now (held open by another program).</summary>
    public bool Exists() { lock (_gate) return Current() is not null; }

    /// <summary>The picture and its content type, or null when none was uploaded or it can't be read.</summary>
    public (byte[] Bytes, string ContentType)? Read()
    {
        lock (_gate)
        {
            foreach (var (contentType, ext) in Formats)
            {
                var path = PathFor(ext);
                if (!File.Exists(path)) continue;
                try { return (File.ReadAllBytes(path), contentType); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
            }
            return null;
        }
    }

    /// <summary>Reads a request body up to the applicable upload limit; null means it is larger.</summary>
    public static async Task<byte[]?> ReadBounded(Stream body, int maxBytes = MaxBytes)
    {
        using var ms = new MemoryStream();
        var buf = new byte[81920];
        int read;
        while ((read = await body.ReadAsync(buf)) > 0)
        {
            if (ms.Length + read > maxBytes) return null;
            ms.Write(buf, 0, read);
        }
        return ms.ToArray();
    }

    /// <returns>An error message, or null on success.</returns>
    /// <remarks>The type comes from the file's own bytes, not from what the browser reports: some send an empty type
    /// or application/octet-stream for a valid picture.</remarks>
    public string? Save(byte[]? bytes)
    {
        var limit = IsGlobal ? MaxWallpaperBytes : MaxBytes;
        if (bytes is null || bytes.Length > limit) return $"The file is larger than {limit / (1024 * 1024)} MB";
        if (bytes.Length == 0) return "The file is empty";
        if (Formats.Select(entry => entry.Value).FirstOrDefault(e => LooksValid(e, bytes)) is not { } ext)
            return IsGlobal ? "Use JPEG, PNG, WebP, GIF, MP4 or WebM" : "Only JPEG, PNG or WEBP pictures are supported";

        Directory.CreateDirectory(_dir);
        var target = PathFor(ext);
        var tmp = target + ".tmp";
        lock (_gate)
        {
            // the new picture is in place before the other formats go, so a failed write keeps the old one
            try
            {
                File.WriteAllBytes(tmp, bytes);
                File.Move(tmp, target, overwrite: true);
            }
            finally
            {
                try { File.Delete(tmp); } catch { }
            }
            RemoveLocked(exceptExtension: ext);
            _revision = null; // hashed again: a same-sized picture can land on the same file time on Windows
            if (Formats.Any(entry => entry.Value != ext && File.Exists(PathFor(entry.Value))))
            {
                // Read looks in a fixed order: an old file that could not be deleted would still be served
                try { File.Delete(target); } catch { }
                return $"The previous {noun} is in use and could not be replaced. Try again in a moment.";
            }
        }
        return null;
    }

    /// <summary>Deletes the wallpaper, whichever format it was saved in.</summary>
    /// <returns>An error message when a file could not be deleted (it would still be served), or null.</returns>
    public string? Remove()
    {
        lock (_gate)
        {
            RemoveLocked();
            return Current() is null ? null : $"The {noun} is in use and could not be removed. Try again in a moment.";
        }
    }

    private void RemoveLocked(string? exceptExtension = null)
    {
        foreach (var (_, ext) in Formats)
        {
            if (ext == exceptExtension) continue;
            try { File.Delete(PathFor(ext)); } catch { }
        }
    }

    internal static bool LooksValid(string ext, byte[] b) => ext switch
    {
        ".jpg" => b.Length >= 3 && b[0] == 0xFF && b[1] == 0xD8 && b[2] == 0xFF,
        ".png" => b.Length >= 8 && b[0] == 0x89 && b[1] == 0x50 && b[2] == 0x4E && b[3] == 0x47 && b[4] == 0x0D && b[5] == 0x0A && b[6] == 0x1A && b[7] == 0x0A,
        ".webp" => b.Length >= 12 && b[0] == 'R' && b[1] == 'I' && b[2] == 'F' && b[3] == 'F' && b[8] == 'W' && b[9] == 'E' && b[10] == 'B' && b[11] == 'P',
        ".gif" => b.Length >= 13 && (b.AsSpan().StartsWith("GIF87a"u8) || b.AsSpan().StartsWith("GIF89a"u8)),
        ".mp4" => b.Length >= 12 && b.AsSpan(4, 4).SequenceEqual("ftyp"u8),
        ".webm" => b.AsSpan().StartsWith(new byte[] { 0x1a, 0x45, 0xdf, 0xa3 }),
        _ => false,
    };
}
