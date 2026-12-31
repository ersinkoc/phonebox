using System.Security.Cryptography;

namespace PhoneBox.Agent;

/// <summary>One folder under <c>&lt;config dir&gt;/themes</c>: the loaded theme or why it was refused.</summary>
public sealed record ThemeEntry(string Folder, LoadedTheme? Theme, ThemeProblem? Problem)
{
    public string Id => Theme?.Manifest.Id ?? Folder;
}

/// <summary>Public metadata sent in <c>/api/config</c> when a custom theme is active.</summary>
public sealed record ThemeAnnouncement(
    string Id,
    string Rev,
    string? Accent,
    bool LightSide,
    string LightBase,
    int? PagerFadeMs,
    IReadOnlyDictionary<string, string> Sounds);

/// <summary>
/// Installed custom theme packages stored under <c>&lt;config dir&gt;/themes/&lt;id&gt;/</c>.
/// Declarative only: validated CSS, fonts, images and audio served from memory snapshots with SHA-256 revisions.
/// </summary>
public sealed class ThemeStore
{
    public const int MaxThemes = 30;
    public const string StagingFolder = ".staging";
    private const string PreviousSuffix = ".previous";

    private readonly string _dir;
    private readonly ILogger _log;
    private readonly string _agentVersion;
    private readonly Lock _gate = new();
    private volatile IReadOnlyList<ThemeEntry> _entries = [];

    public ThemeStore(string configDir, ILogger<ThemeStore> log, string? agentVersion = null)
    {
        _dir = Path.Combine(configDir, "themes");
        _log = log;
        _agentVersion = agentVersion ?? AppPaths.Version;
        try
        {
            var staging = Path.Combine(_dir, StagingFolder);
            if (Directory.Exists(staging)) DeleteTree(staging);
            RecoverPrevious();
            Rescan();
        }
        catch (Exception ex) { _log.LogError("themes: could not be read: {Error}", ex.Message); }
    }

    public IReadOnlyList<ThemeEntry> Entries => _entries;

    public LoadedTheme? Find(string id) =>
        ThemeIds.ValidId(id) ? _entries.FirstOrDefault(e => e.Problem is null && e.Theme is not null && e.Id == id)?.Theme : null;

    public ThemeAnnouncement? Announce(AgentConfig config)
    {
        if (!ThemeIds.TryParseCustomTheme(config.Display?.Theme, out var id)) return null;
        if (Find(id) is not { } theme) return null;
        var m = theme.Manifest;
        return new ThemeAnnouncement(m.Id, theme.Rev, m.Accent, m.LightSide, m.LightBase, m.PagerFadeMs, m.Sounds);
    }

    private void RecoverPrevious()
    {
        if (!Directory.Exists(_dir)) return;
        foreach (var previous in new DirectoryInfo(_dir).EnumerateDirectories("*" + PreviousSuffix, new EnumerationOptions { AttributesToSkip = 0 }))
        {
            var id = previous.Name[..^PreviousSuffix.Length];
            try
            {
                var target = Path.Combine(_dir, id);
                if (ThemeIds.ValidId(id) && !PluginPackage.IsLink(previous) && !Directory.Exists(target) && !PluginPackage.IsLink(new DirectoryInfo(target)))
                    Directory.Move(previous.FullName, target);
                else DeleteTree(previous.FullName);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _log.LogWarning("themes: could not tidy {Folder}: {Error}", previous.Name, ex.Message);
            }
        }
    }

    public void Rescan()
    {
        lock (_gate)
        {
            var entries = new List<ThemeEntry>();
            if (Directory.Exists(_dir))
            {
                var folders = new DirectoryInfo(_dir).EnumerateDirectories("*", new EnumerationOptions { AttributesToSkip = 0, IgnoreInaccessible = true })
                    .Where(d => d.Name != StagingFolder && !d.Name.EndsWith(PreviousSuffix, StringComparison.Ordinal))
                    .OrderBy(d => d.Name, StringComparer.Ordinal);
                foreach (var folder in folders)
                {
                    var entry = Read(folder);
                    if (entry.Problem is null && entries.Count(x => x.Problem is null) >= MaxThemes)
                        entry = entry with { Theme = null, Problem = new ThemeProblem("theme.tooMany") };
                    if (entry.Problem is { } problem)
                        _log.LogWarning("themes: {Folder} not loaded: {Problem}", ThemeManifestParser.Clip(folder.Name), problem);
                    entries.Add(entry);
                }
            }
            _entries = entries;
        }
    }

    private ThemeEntry Read(DirectoryInfo folder)
    {
        if (!ThemeIds.ValidId(folder.Name)) return new ThemeEntry(folder.Name, null, new ThemeProblem("theme.badFolderName"));
        if (PluginPackage.IsLink(folder)) return new ThemeEntry(folder.Name, null, new ThemeProblem("package.link", folder.Name));
        try
        {
            var files = ThemePackage.FromDirectory(folder.FullName);
            var theme = ThemePackage.Load(files);
            if (theme.Manifest.Id != folder.Name)
                return new ThemeEntry(folder.Name, null, new ThemeProblem("theme.folderMismatch", theme.Manifest.Id));
            if (TooNew(theme.Manifest) is { } problem)
                return new ThemeEntry(folder.Name, theme, problem);
            return new ThemeEntry(folder.Name, theme, null);
        }
        catch (ThemeException ex) { return new ThemeEntry(folder.Name, null, ex.Problem); }
        catch (Exception ex)
        {
            _log.LogWarning("themes: {Folder} could not be read: {Error}", folder.Name, ex.Message);
            return new ThemeEntry(folder.Name, null, new ThemeProblem("theme.unreadable"));
        }
    }

    private ThemeProblem? TooNew(ThemeManifest m) =>
        m.MinPhoneBox is { } min && PluginIds.ValidSemVer(_agentVersion) && PluginIds.CompareSemVer(min, _agentVersion) > 0
            ? new ThemeProblem("theme.needsNewer", min) : null;

    public LoadedTheme Install(SortedDictionary<string, byte[]> files)
    {
        lock (_gate)
        {
            var theme = ThemePackage.Load(files);
            if (TooNew(theme.Manifest) is { } problem) throw new ThemeException(problem);
            var id = theme.Manifest.Id;
            if (Find(id) is null && _entries.Count(x => x.Problem is null) >= MaxThemes)
                throw new ThemeException("theme.tooMany");

            var token = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(8));
            var stagingRoot = Path.Combine(_dir, StagingFolder);
            var staging = Path.Combine(stagingRoot, token);
            var target = Path.Combine(_dir, id);
            var previous = Path.Combine(_dir, id + PreviousSuffix);

            try
            {
                Directory.CreateDirectory(_dir);
                if (Directory.Exists(previous) && !PluginPackage.IsLink(new DirectoryInfo(previous)))
                {
                    if (Directory.Exists(target) || File.Exists(target)) throw new IOException("both the theme and its previous version exist");
                    Directory.Move(previous, target);
                }
                else if (PluginPackage.IsLink(new DirectoryInfo(previous))) DeleteTree(previous);

                Directory.CreateDirectory(staging);
                WriteFiles(staging, theme.Files);

                var hadOld = false;
                if (PluginPackage.IsLink(new DirectoryInfo(target))) DeleteTree(target);
                else if (Directory.Exists(target)) { Directory.Move(target, previous); hadOld = true; }

                for (var retry = 0; ; retry++)
                {
                    try { Directory.Move(staging, target); break; }
                    catch (IOException) when (retry < 2) { Thread.Sleep(200); }
                    catch when (hadOld) { Directory.Move(previous, target); throw; }
                }
                if (hadOld) DeleteTree(previous);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _log.LogError("themes: installing {Id} failed: {Error}", id, ex.Message);
                try { if (Directory.Exists(staging)) DeleteTree(staging); } catch { }
                Rescan();
                throw new ThemeException("install.writeFailed");
            }

            Rescan();
            return Find(id) ?? theme;
        }
    }

    public void Remove(string id)
    {
        lock (_gate)
        {
            if (!ThemeIds.ValidId(id)) throw new ThemeException("theme.notFound");
            var path = Path.Combine(_dir, id);
            if (!Directory.Exists(path) && !PluginPackage.IsLink(new DirectoryInfo(path)))
                throw new ThemeException("theme.notFound");
            try { DeleteTree(path); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _log.LogError("themes: removing {Id} failed: {Error}", id, ex.Message);
                throw new ThemeException("theme.removeFailed");
            }
            finally { Rescan(); }
        }
    }

    private static void WriteFiles(string root, IReadOnlyDictionary<string, byte[]> files)
    {
        if (Directory.Exists(root)) DeleteTree(root);
        CreatePrivateDirectory(root);
        var full = Path.GetFullPath(root) + Path.DirectorySeparatorChar;
        foreach (var (rel, bytes) in files)
        {
            var path = Path.GetFullPath(Path.Combine(root, rel.Replace('/', Path.DirectorySeparatorChar)));
            if (!path.StartsWith(full, StringComparison.Ordinal)) throw new ThemeException("package.badName", rel);
            var parent = Path.GetDirectoryName(path)!;
            if (!Directory.Exists(parent)) CreatePrivateDirectory(parent);
            using var stream = AppPaths.CreatePrivate(path);
            stream.Write(bytes);
        }
    }

    private static void CreatePrivateDirectory(string path)
    {
        if (OperatingSystem.IsWindows()) Directory.CreateDirectory(path);
        else Directory.CreateDirectory(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
    }

    private static void DeleteTree(string path)
    {
        var info = new DirectoryInfo(path);
        if (PluginPackage.IsLink(info))
        {
            try { Directory.Delete(path); }
            catch (IOException) { File.Delete(path); }
            return;
        }
        if (!info.Exists) return;
        foreach (var item in info.EnumerateFileSystemInfos("*", new EnumerationOptions { RecurseSubdirectories = false, AttributesToSkip = 0 }))
        {
            if (item is DirectoryInfo sub) DeleteTree(sub.FullName);
            else
            {
                if (!PluginPackage.IsLink(item) && item.Attributes.HasFlag(FileAttributes.ReadOnly)) item.Attributes &= ~FileAttributes.ReadOnly;
                item.Delete();
            }
        }
        info.Delete();
    }
}
