using System.Security.Cryptography;
using System.Text;

namespace PhoneBox.Agent;

/// <summary>
/// The panel's wallpaper: one picture or a folder of JPEG, PNG or WEBP images uploaded in settings and kept in the config
/// folder. The panel asks for a picture with its revision in the URL, so the phone may keep it as long as it likes.
/// <see cref="PagePictures"/> keeps one picture per page the same way, under another folder and named after the page.
/// </summary>
public sealed class WallpaperStore(string? dir = null, string name = "wallpaper", string noun = "wallpaper")
{
    /// <summary>4 MB: a phone decodes the whole picture into memory, and the app fetches it again on each panel
    /// reload, so a smaller picture (a phone screen needs no more than about 2400 px) is kinder to both.</summary>
    public const int MaxBytes = 4 * 1024 * 1024;
    public const int MaxFolderImages = 100;
    public const int MaxFolderBytes = 24 * 1024 * 1024;

    private static readonly Dictionary<string, string> ExtensionByContentType = new(StringComparer.OrdinalIgnoreCase)
    {
        ["image/jpeg"] = ".jpg",
        ["image/png"] = ".png",
        ["image/webp"] = ".webp",
    };

    private readonly string _dir = dir ?? AppPaths.ConfigDir;
    private readonly Lock _gate = new();
    private string FolderPath => Path.Combine(_dir, name + "-folder");
    // the content revision of the file it was computed from: a file replaced or deleted by hand gets a new one
    private (string Path, long Length, DateTime Written, long Revision)? _revision;

    public sealed record FolderImage(string Id, string Rev);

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
    private string? Current() => SelectedFolderFile() ?? StaticCurrent();
    private string? StaticCurrent() => ExtensionByContentType.Values.Select(PathFor).FirstOrDefault(File.Exists);

    private string? SelectedFolderFile()
    {
        var files = FolderFiles();
        return files.Count == 0 ? null : files[FolderIndex(DateTimeOffset.UtcNow, files.Count, string.Join("\n", files.Select(path => Path.GetFileName(path))))];
    }

    private List<string> FolderFiles()
    {
        if (!Directory.Exists(FolderPath)) return [];
        try
        {
            return Directory.EnumerateFiles(FolderPath).Where(path => IsFolderImageId(Path.GetFileName(path)))
                .Order(StringComparer.Ordinal).ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return []; }
    }

    private static bool IsFolderImageId(string id)
    {
        var ext = Path.GetExtension(id);
        var hash = Path.GetFileNameWithoutExtension(id);
        return ExtensionByContentType.Values.Contains(ext, StringComparer.OrdinalIgnoreCase)
            && hash.Length == 64 && hash.All(char.IsAsciiHexDigit);
    }

    private static string FolderImageId(string ext, byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant() + ext;

    internal static int FolderIndex(DateTimeOffset at, int count, string salt = "")
    {
        if (count < 2) return 0;
        // Seed a stable pseudo-random order, then walk it by UTC hour so adjacent hours cannot repeat an image.
        uint state = 2166136261;
        foreach (var character in salt) state = unchecked((state ^ character) * 16777619);
        if (state == 0) state = 0x9E3779B9;
        uint Next()
        {
            state ^= state << 13;
            state ^= state >> 17;
            state ^= state << 5;
            return state;
        }
        var order = Enumerable.Range(0, count).ToArray();
        for (var i = count - 1; i > 0; i--)
        {
            var j = (int)(Next() % (uint)(i + 1));
            (order[i], order[j]) = (order[j], order[i]);
        }
        var hour = at.ToUnixTimeSeconds() / 3600;
        var index = (int)(hour % count);
        if (index < 0) index += count;
        return order[index];
    }

    internal static long ContentRevision(byte[] bytes) => BitConverter.ToInt64(SHA256.HashData(bytes));

    /// <summary>Whether there is a picture, also one that can't be read now (held open by another program).</summary>
    public bool Exists() { lock (_gate) return Current() is not null; }

    /// <summary>The picture and its content type, or null when none was uploaded or it can't be read.</summary>
    public (byte[] Bytes, string ContentType)? Read()
    {
        lock (_gate)
        {
            if (Current() is not { } path) return null;
            try { return (File.ReadAllBytes(path), ExtensionByContentType.Single(pair => pair.Value == Path.GetExtension(path)).Key); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
        }
    }

    /// <summary>Reads a request body up to <see cref="MaxBytes"/>; null means it is larger.</summary>
    public static async Task<byte[]?> ReadBounded(Stream body)
    {
        using var ms = new MemoryStream();
        var buf = new byte[81920];
        int read;
        while ((read = await body.ReadAsync(buf)) > 0)
        {
            if (ms.Length + read > MaxBytes) return null;
            ms.Write(buf, 0, read);
        }
        return ms.ToArray();
    }

    /// <returns>An error message, or null on success.</returns>
    /// <remarks>The type comes from the file's own bytes, not from what the browser reports: some send an empty type
    /// or application/octet-stream for a valid picture.</remarks>
    public string? Save(byte[]? bytes)
    {
        if (bytes is null) return $"The picture is larger than {MaxBytes / (1024 * 1024)} MB";
        if (bytes.Length == 0) return "The file is empty";
        if (ExtensionByContentType.Values.FirstOrDefault(e => LooksValid(e, bytes)) is not { } ext)
            return "Only JPEG, PNG or WEBP pictures are supported";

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
            RemoveFolderLocked();
            _revision = null; // hashed again: a same-sized picture can land on the same file time on Windows
            if (ExtensionByContentType.Values.Any(other => other != ext && File.Exists(PathFor(other))))
            {
                // Read looks in a fixed order: an old file that could not be deleted would still be served
                try { File.Delete(target); } catch { }
                return $"The previous {noun} is in use and could not be replaced. Try again in a moment.";
            }
        }
        return null;
    }

    /// <summary>Replaces the wallpaper with a folder of JPEG, PNG or WEBP images.</summary>
    public string? SaveFolder(IReadOnlyCollection<byte[]> pictures)
    {
        var files = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        long total = 0;
        foreach (var bytes in pictures)
        {
            if (bytes.Length == 0) continue;
            if (bytes.Length > MaxBytes) return $"Each picture must be no larger than {MaxBytes / (1024 * 1024)} MB";
            var ext = ExtensionByContentType.Values.FirstOrDefault(e => LooksValid(e, bytes));
            if (ext is null) continue; // directories can contain non-image files too
            total += bytes.Length;
            if (total > MaxFolderBytes) return $"The folder is larger than {MaxFolderBytes / (1024 * 1024)} MB";
            files.TryAdd(FolderImageId(ext, bytes), bytes);
            if (files.Count > MaxFolderImages) return $"Choose no more than {MaxFolderImages} pictures";
        }
        if (files.Count == 0) return "The folder has no JPEG, PNG or WEBP pictures";

        Directory.CreateDirectory(_dir);
        var staging = FolderPath + ".tmp-" + Guid.NewGuid().ToString("N");
        var backup = FolderPath + ".old-" + Guid.NewGuid().ToString("N");
        try
        {
            Directory.CreateDirectory(staging);
            foreach (var (id, bytes) in files) File.WriteAllBytes(Path.Combine(staging, id), bytes);
            lock (_gate)
            {
                var movedOld = false;
                try
                {
                    if (Directory.Exists(FolderPath)) { Directory.Move(FolderPath, backup); movedOld = true; }
                    Directory.Move(staging, FolderPath);
                    RemoveLocked();
                    _revision = null;
                    if (movedOld) Directory.Delete(backup, recursive: true);
                }
                catch
                {
                    if (Directory.Exists(FolderPath)) Directory.Delete(FolderPath, recursive: true);
                    if (movedOld && Directory.Exists(backup)) Directory.Move(backup, FolderPath);
                    throw;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return "The wallpaper folder could not be saved. Check that the config folder is writable and try again.";
        }
        finally
        {
            try { if (Directory.Exists(staging)) Directory.Delete(staging, recursive: true); } catch { }
            try { if (Directory.Exists(backup) && Directory.Exists(FolderPath)) Directory.Delete(backup, recursive: true); } catch { }
        }
        return null;
    }

    /// <summary>The images in the selected folder, identified by a hash of their bytes for safe immutable URLs.</summary>
    public IReadOnlyList<FolderImage> FolderImages()
    {
        lock (_gate) return FolderFiles().Select(path => Path.GetFileName(path)).Select(id => new FolderImage(id, id)).ToArray();
    }

    /// <summary>Reads one content-addressed image in the selected folder.</summary>
    public (byte[] Bytes, string ContentType, string Id)? ReadFolderImage(string? id)
    {
        if (id is null || !IsFolderImageId(id)) return null;
        lock (_gate)
        {
            try
            {
                var bytes = File.ReadAllBytes(Path.Combine(FolderPath, id));
                var ext = Path.GetExtension(id).ToLowerInvariant();
                if (!LooksValid(ext, bytes) || FolderImageId(ext, bytes) != id) return null;
                return (bytes, ExtensionByContentType.Single(pair => pair.Value == ext).Key, id);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
        }
    }

    /// <summary>Deletes the wallpaper, whichever format it was saved in.</summary>
    /// <returns>An error message when a file could not be deleted (it would still be served), or null.</returns>
    public string? Remove()
    {
        lock (_gate)
        {
            RemoveLocked();
            RemoveFolderLocked();
            return Current() is null ? null : $"The {noun} is in use and could not be removed. Try again in a moment.";
        }
    }

    private void RemoveLocked(string? exceptExtension = null)
    {
        foreach (var ext in ExtensionByContentType.Values)
        {
            if (ext == exceptExtension) continue;
            try { File.Delete(PathFor(ext)); } catch { }
        }
    }

    private void RemoveFolderLocked()
    {
        try { if (Directory.Exists(FolderPath)) Directory.Delete(FolderPath, recursive: true); } catch { }
    }

    internal static bool LooksValid(string ext, byte[] b) => ext switch
    {
        ".jpg" => b.Length >= 3 && b[0] == 0xFF && b[1] == 0xD8 && b[2] == 0xFF,
        ".png" => b.Length >= 8 && b[0] == 0x89 && b[1] == 0x50 && b[2] == 0x4E && b[3] == 0x47 && b[4] == 0x0D && b[5] == 0x0A && b[6] == 0x1A && b[7] == 0x0A,
        ".webp" => b.Length >= 12 && b[0] == 'R' && b[1] == 'I' && b[2] == 'F' && b[3] == 'F' && b[8] == 'W' && b[9] == 'E' && b[10] == 'B' && b[11] == 'P',
        _ => false,
    };

    /// <summary>
    /// Syncs valid JPEG/PNG/WEBP images from a local directory into this store's folder, updating disk only when
    /// the set of content hashes changed.
    /// </summary>
    public (bool Changed, int Count, string? Error) SyncFromDirectory(string? directoryPath)
    {
        if (string.IsNullOrWhiteSpace(directoryPath))
        {
            var hadAny = FolderImages().Count > 0;
            if (hadAny) Remove();
            return (hadAny, 0, null);
        }
        var full = directoryPath.Trim();
        if (full.StartsWith('~'))
            full = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), full[1..].TrimStart('/', '\\'));
        if (!Directory.Exists(full))
            return (false, FolderImages().Count, "Folder does not exist.");

        var files = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        long total = 0;
        try
        {
            foreach (var path in Directory.EnumerateFiles(full).Order(StringComparer.OrdinalIgnoreCase))
            {
                var ext = Path.GetExtension(path);
                if (!ext.Equals(".jpg", StringComparison.OrdinalIgnoreCase)
                    && !ext.Equals(".jpeg", StringComparison.OrdinalIgnoreCase)
                    && !ext.Equals(".png", StringComparison.OrdinalIgnoreCase)
                    && !ext.Equals(".webp", StringComparison.OrdinalIgnoreCase))
                    continue;
                byte[] bytes;
                try
                {
                    var info = new FileInfo(path);
                    if (info.Length == 0 || info.Length > MaxBytes) continue;
                    bytes = File.ReadAllBytes(path);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { continue; }
                var validExt = ExtensionByContentType.Values.FirstOrDefault(e => LooksValid(e, bytes));
                if (validExt is null) continue;
                if (total + bytes.Length > MaxFolderBytes) break;
                var id = FolderImageId(validExt, bytes);
                if (files.TryAdd(id, bytes))
                {
                    total += bytes.Length;
                    if (files.Count >= MaxFolderImages) break;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return (false, FolderImages().Count, "Could not read folder: " + ex.Message);
        }

        var existing = FolderImages().Select(i => i.Id).ToHashSet(StringComparer.Ordinal);
        if (files.Count == 0)
        {
            if (existing.Count == 0) return (false, 0, null);
            Remove();
            return (true, 0, null);
        }
        if (existing.Count == files.Count && files.Keys.All(existing.Contains))
            return (false, files.Count, null);

        var err = SaveFolder(files.Values.ToArray());
        return (err is null, err is null ? files.Count : existing.Count, err);
    }
}

/// <summary>Dedicated store for portrait / vertical-only wallpapers (synced from a watched folder).</summary>
public sealed class VerticalWallpaperStore(string? dir = null)
{
    public WallpaperStore Store { get; } = new(dir, name: "wallpaper-vertical", noun: "vertical wallpaper");
}

/// <summary>
/// Watches <see cref="WallpaperConfig.VerticalFolderPath"/> with FileSystemWatcher (plus a periodic fallback)
/// and syncs newly added, changed, or deleted photos automatically to connected phones and the iPhone PWA.
/// </summary>
public sealed class VerticalWallpaperSyncService(ConfigStore config, VerticalWallpaperStore vertical, ILogger<VerticalWallpaperSyncService> log) : BackgroundService
{
    private FileSystemWatcher? _watcher;
    private string? _watchedPath;
    private volatile bool _dirty = true;
    private long _lastEventMs;

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        var lastFallback = 0L;
        while (!ct.IsCancellationRequested)
        {
            try
            {
                var path = ExpandPath(config.Get().Display.Wallpaper.VerticalFolderPath);
                EnsureWatcher(path);
                var now = Environment.TickCount64;
                var dueFromEvent = _dirty && (now - Volatile.Read(ref _lastEventMs) >= 800);
                var dueFallback = now - lastFallback >= 20_000;
                if (dueFromEvent || dueFallback)
                {
                    _dirty = false;
                    lastFallback = now;
                    var (changed, count, err) = vertical.Store.SyncFromDirectory(path);
                    if (err is not null) log.LogDebug("Vertical wallpaper sync ({Path}): {Error}", path, err);
                    else if (changed)
                    {
                        log.LogInformation("Vertical wallpaper folder synced ({Count} image(s))", count);
                        config.Touch();
                    }
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                log.LogDebug("Vertical wallpaper watcher: {Message}", ex.Message);
            }
            try { await Task.Delay(500, ct); } catch (OperationCanceledException) { break; }
        }
        DisposeWatcher();
    }

    private static string? ExpandPath(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        var trimmed = raw.Trim();
        return trimmed.StartsWith('~')
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), trimmed[1..].TrimStart('/', '\\'))
            : trimmed;
    }

    private void EnsureWatcher(string? path)
    {
        if (string.Equals(_watchedPath, path, StringComparison.OrdinalIgnoreCase) && _watcher is not null)
            return;
        DisposeWatcher();
        _watchedPath = path;
        _dirty = true;
        if (string.IsNullOrWhiteSpace(path) || !Directory.Exists(path)) return;
        try
        {
            var w = new FileSystemWatcher(path)
            {
                IncludeSubdirectories = false,
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.LastWrite | NotifyFilters.Size,
                EnableRaisingEvents = true,
            };
            FileSystemEventHandler onChange = (_, _) => { Volatile.Write(ref _lastEventMs, Environment.TickCount64); _dirty = true; };
            RenamedEventHandler onRename = (_, _) => { Volatile.Write(ref _lastEventMs, Environment.TickCount64); _dirty = true; };
            w.Created += onChange;
            w.Changed += onChange;
            w.Deleted += onChange;
            w.Renamed += onRename;
            w.Error += (_, _) => { _dirty = true; };
            _watcher = w;
        }
        catch (Exception ex)
        {
            log.LogDebug("Could not watch vertical wallpaper folder {Path}: {Message}", path, ex.Message);
        }
    }

    private void DisposeWatcher()
    {
        try { _watcher?.Dispose(); } catch { }
        _watcher = null;
    }

    public override void Dispose()
    {
        DisposeWatcher();
        base.Dispose();
    }
}
