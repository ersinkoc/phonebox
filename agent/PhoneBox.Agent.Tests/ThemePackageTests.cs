using System.IO.Compression;
using System.Text;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;
using PhoneBox.Agent;
using Xunit;

public class ThemePackageTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "pb-theme-tests-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true); } catch { }
    }

    private static byte[] ValidPng() => [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0x00, 0x00, 0x00, 0x0D];
    private static byte[] ValidOgg() => Encoding.ASCII.GetBytes("OggS\x00\x02\x00\x00");
    private static byte[] ValidWav() => Encoding.ASCII.GetBytes("RIFF\x24\x00\x00\x00WAVEfmt ");
    private static byte[] ValidWoff2() => [0x77, 0x4F, 0x46, 0x32, 0x00, 0x01, 0x00, 0x00];

    private static SortedDictionary<string, byte[]> MinimalTheme(string id = "hunters-guild", string css = "html { color: #f2ece1; }", bool lightSide = false)
    {
        var files = new SortedDictionary<string, byte[]>(StringComparer.Ordinal)
        {
            ["theme.css"] = Encoding.UTF8.GetBytes(css),
        };
        var extra = lightSide ? ",\"lightSide\":true,\"lightCss\":[\"theme-light.css\"]" : "";
        if (lightSide) files["theme-light.css"] = Encoding.UTF8.GetBytes("html[data-theme-side=\"light\"] { color: #2c221e; }");
        files["theme.json"] = Encoding.UTF8.GetBytes(
            $$"""{"api":1,"id":"{{id}}","name":"Hunter's Guild","description":"Guild HUD","version":"1.0.0","author":"Tester","license":"MIT","accent":"212, 175, 55","css":["theme.css"]{{extra}}}""");
        return files;
    }

    private static byte[] MakeZip(IReadOnlyDictionary<string, byte[]> files, string prefix = "")
    {
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (name, bytes) in files)
            {
                var entry = zip.CreateEntry(prefix + name);
                using var s = entry.Open();
                s.Write(bytes);
            }
        }
        return ms.ToArray();
    }

    [Fact]
    public void ParsesDarkAndLightManifestWithFontsImagesSoundsAndLocales()
    {
        var files = new SortedDictionary<string, byte[]>(StringComparer.Ordinal)
        {
            ["theme.json"] = Encoding.UTF8.GetBytes("""
                {
                  "api": 1,
                  "id": "hunters-guild",
                  "name": "Hunter's Guild",
                  "description": "Full featured theme",
                  "version": "1.2.3",
                  "author": "Hunter",
                  "license": "MIT",
                  "homepage": "https://example.com/theme",
                  "accent": "212,175,55",
                  "lightSide": true,
                  "lightBase": "white",
                  "pagerFadeMs": 220,
                  "preview": "images/preview.png",
                  "css": ["theme.css"],
                  "lightCss": ["theme-light.css"],
                  "fonts": [{ "family": "Guild Display", "src": "fonts/display.woff2", "weight": "400 700", "style": "normal" }],
                  "sounds": { "tap": "sounds/tap.ogg", "finish": "sounds/finish.wav" },
                  "locales": ["en", "de"]
                }
                """),
            ["theme.css"] = Encoding.UTF8.GetBytes("body { background: url(\"images/bg.png\"); }"),
            ["theme-light.css"] = Encoding.UTF8.GetBytes("body[data-theme-side=\"light\"] { color: #222; }"),
            ["images/preview.png"] = ValidPng(),
            ["images/bg.png"] = ValidPng(),
            ["fonts/display.woff2"] = ValidWoff2(),
            ["sounds/tap.ogg"] = ValidOgg(),
            ["sounds/finish.wav"] = ValidWav(),
            ["locales/en.json"] = Encoding.UTF8.GetBytes("""{"name":"Hunter's Guild"}"""),
            ["locales/de.json"] = Encoding.UTF8.GetBytes("""{"name":"Jägergilde"}"""),
        };

        var loaded = ThemePackage.Load(files);
        Assert.Equal("hunters-guild", loaded.Manifest.Id);
        Assert.Equal("212, 175, 55", loaded.Manifest.Accent);
        Assert.True(loaded.Manifest.LightSide);
        Assert.Equal("white", loaded.Manifest.LightBase);
        Assert.Equal(220, loaded.Manifest.PagerFadeMs);
        Assert.Contains($"@font-face {{ font-family: \"Guild Display\"; src: url(\"/agent/api/theme/hunters-guild/asset/fonts/display.woff2?v={loaded.Rev}\") format(\"woff2\"); font-display: swap; font-weight: 400 700; font-style: normal; }}", loaded.DarkCss);
        Assert.Contains($"url(\"/agent/api/theme/hunters-guild/asset/images/bg.png?v={loaded.Rev}\")", loaded.DarkCss);
        Assert.NotNull(loaded.LightCssCompiled);
        Assert.Contains("data-theme-side=\"light\"", loaded.LightCssCompiled);
        Assert.StartsWith("data:image/png;base64,", ThemePackage.PreviewDataUri(loaded));
        Assert.Empty(loaded.Warnings);
    }

    [Theory]
    [InlineData("""{"api":2,"id":"ok-id","name":"X","version":"1.0.0","author":"A","license":"MIT","css":["theme.css"]}""", "theme.needsNewer")]
    [InlineData("""{"api":1,"id":"ok-id","name":"X","version":"1.0.0","author":"A","license":"MIT","css":["theme.css"],"extra":1}""", "manifest.unknownField")]
    [InlineData("""{"api":1,"id":"Bad_ID","name":"X","version":"1.0.0","author":"A","license":"MIT","css":["theme.css"]}""", "manifest.badField")]
    [InlineData("""{"api":1,"id":"con","name":"X","version":"1.0.0","author":"A","license":"MIT","css":["theme.css"]}""", "manifest.badField")]
    [InlineData("""{"api":1,"id":"ok-id","name":"X","version":"1.0.0","author":"A","license":"MIT","accent":"999,0,0","css":["theme.css"]}""", "manifest.badField")]
    [InlineData("""{"api":1,"id":"ok-id","name":"X","version":"1.0.0","author":"A","license":"MIT","homepage":"http://insecure.example","css":["theme.css"]}""", "manifest.badField")]
    public void RejectsInvalidManifests(string json, string expectedCode)
    {
        var ex = Assert.Throws<ThemeException>(() => ThemeManifestParser.Parse(Encoding.UTF8.GetBytes(json)));
        Assert.Equal(expectedCode, ex.Problem.Code);
    }

    [Theory]
    [InlineData("evil.js")]
    [InlineData("page.html")]
    [InlineData("run.exe")]
    [InlineData("../escape.css")]
    [InlineData("a/b/c/d/deep.png")]
    public void RejectsDisallowedFileNames(string path)
    {
        Assert.False(ThemePackage.ValidPath(path));
    }

    [Fact]
    public void RejectsBadMagicBytesAndUnsafeSvg()
    {
        var badPng = MinimalTheme();
        badPng["images/bad.png"] = Encoding.UTF8.GetBytes("not a png");
        Assert.Equal("package.badAsset", Assert.Throws<ThemeException>(() => ThemePackage.Load(badPng)).Problem.Code);

        var badSvg = MinimalTheme();
        badSvg["images/evil.svg"] = Encoding.UTF8.GetBytes("<svg xmlns='http://www.w3.org/2000/svg'><script>alert(1)</script></svg>");
        Assert.Equal("package.badAsset", Assert.Throws<ThemeException>(() => ThemePackage.Load(badSvg)).Problem.Code);

        var onloadSvg = MinimalTheme();
        onloadSvg["images/evil.svg"] = Encoding.UTF8.GetBytes("<svg xmlns='http://www.w3.org/2000/svg' onload='alert(1)'></svg>");
        Assert.Equal("package.badAsset", Assert.Throws<ThemeException>(() => ThemePackage.Load(onloadSvg)).Problem.Code);
    }

    [Fact]
    public void RejectsCssImportExternalUrlsAndMissingAssets()
    {
        Assert.Equal("theme.cssImport", Assert.Throws<ThemeException>(() =>
            ThemePackage.Load(MinimalTheme(css: "@import url('other.css');"))).Problem.Code);

        Assert.Equal("theme.cssExternalUrl", Assert.Throws<ThemeException>(() =>
            ThemePackage.Load(MinimalTheme(css: "body { background: url(https://evil.example/a.png); }"))).Problem.Code);

        Assert.Equal("theme.missingAsset", Assert.Throws<ThemeException>(() =>
            ThemePackage.Load(MinimalTheme(css: "body { background: url('images/missing.png'); }"))).Problem.Code);
    }

    [Fact]
    public void ReportsNonBlockingChromium80Warnings()
    {
        var loaded = ThemePackage.Load(MinimalTheme(css: ".card:is(.a, .b) { inset: 0; }"));
        Assert.Contains(loaded.Warnings, w => w.Contains(":is("));
        Assert.Contains(loaded.Warnings, w => w.Contains("inset"));
    }

    [Fact]
    public void StoreInstallsFromZipRescansChangesAnnouncesAndRemoves()
    {
        var store = new ThemeStore(_dir, NullLogger<ThemeStore>.Instance, "0.13.11");
        var zip = MakeZip(MinimalTheme(lightSide: true), prefix: "hunters-guild/");
        var installed = store.Install(ThemePackage.FromZip(zip));
        Assert.Equal("hunters-guild", installed.Manifest.Id);

        var cfg = new AgentConfig();
        cfg.Display.Theme = "custom:hunters-guild";
        var ann = store.Announce(cfg);
        Assert.NotNull(ann);
        Assert.Equal(installed.Rev, ann.Rev);
        Assert.True(ann.LightSide);

        // Built-in or missing themes announce null
        cfg.Display.Theme = "default";
        Assert.Null(store.Announce(cfg));
        cfg.Display.Theme = "custom:missing-theme";
        Assert.Null(store.Announce(cfg));

        // Edit file on disk and Rescan -> new revision
        var cssPath = Path.Combine(_dir, "themes", "hunters-guild", "theme.css");
        File.WriteAllText(cssPath, "html { color: #e5c158; }");
        store.Rescan();
        var updated = store.Find("hunters-guild");
        Assert.NotNull(updated);
        Assert.NotEqual(installed.Rev, updated.Rev);

        // Remove cleans up
        store.Remove("hunters-guild");
        Assert.Null(store.Find("hunters-guild"));
    }

    [Fact]
    public void ConfigNormalizeAcceptsValidCustomThemeAndRejectsTraversal()
    {
        var cfg = new AgentConfig();
        cfg.Display.Theme = "custom:hunters-guild";
        ConfigStore.Normalize(cfg);
        Assert.Equal("custom:hunters-guild", cfg.Display.Theme);

        cfg.Display.Theme = "custom:../evil";
        ConfigStore.Normalize(cfg);
        Assert.Equal("default", cfg.Display.Theme);
    }

    [Theory]
    [InlineData("/api/theme/hunters-guild/css", true)]
    [InlineData("/api/theme/hunters-guild/asset/images/bg.webp", true)]
    [InlineData("/api/themes", false)]
    [InlineData("/api/themes/install", false)]
    [InlineData("/api/themes/rescan", false)]
    [InlineData("/api/themes/hunters-guild", false)]
    public void LanAllowsReadOnlyThemeRoutesAndBlocksManagement(string path, bool expected)
    {
        Assert.Equal(expected, Lan.AllowedOverLan(new PathString(path)));
    }

    [Fact]
    public void ReferenceThemePackLoadsCleanlyWithZeroWarnings()
    {
        var cursor = new DirectoryInfo(AppContext.BaseDirectory);
        string? themeDir = null;
        while (cursor is not null)
        {
            var candidate = Path.Combine(cursor.FullName, "docs", "examples", "themes", "atelier");
            if (Directory.Exists(candidate))
            {
                themeDir = candidate;
                break;
            }
            cursor = cursor.Parent;
        }
        Assert.NotNull(themeDir);

        var files = ThemePackage.FromDirectory(themeDir);
        var loaded = ThemePackage.Load(files);
        Assert.Equal("atelier", loaded.Manifest.Id);
        Assert.True(loaded.Manifest.LightSide);
        Assert.Equal("white", loaded.Manifest.LightBase);
        Assert.Equal("217, 138, 64", loaded.Manifest.Accent);
        Assert.Equal(220, loaded.Manifest.PagerFadeMs);
        Assert.Empty(loaded.Warnings);
        Assert.StartsWith("data:image/svg+xml;base64,", ThemePackage.PreviewDataUri(loaded));
        Assert.Contains("@font-face { font-family: \"Atelier Mono\";", loaded.DarkCss);
        Assert.Contains($"url(\"/agent/api/theme/atelier/asset/images/backdrop-dark.svg?v={loaded.Rev}\")", loaded.DarkCss);
        Assert.Contains($"url(\"/agent/api/theme/atelier/asset/images/corner-dark.svg?v={loaded.Rev}\")", loaded.DarkCss);
        Assert.NotNull(loaded.LightCssCompiled);
        Assert.Contains($"url(\"/agent/api/theme/atelier/asset/images/backdrop-light.svg?v={loaded.Rev}\")", loaded.LightCssCompiled);
        Assert.Contains($"url(\"/agent/api/theme/atelier/asset/images/corner-light.svg?v={loaded.Rev}\")", loaded.LightCssCompiled);

        foreach (var slot in new[] { "tap", "page", "finish", "approval", "notify" })
        {
            Assert.True(loaded.Manifest.Sounds.TryGetValue(slot, out var relPath));
            Assert.True(loaded.Files.ContainsKey(relPath));
        }

        Assert.True(loaded.Strings.ContainsKey("en"));
        Assert.True(loaded.Strings.ContainsKey("de"));

        var store = new ThemeStore(_dir, NullLogger<ThemeStore>.Instance, "0.13.11");
        var zip = MakeZip(files, prefix: "atelier/");
        var installed = store.Install(ThemePackage.FromZip(zip));
        var cfg = new AgentConfig();
        cfg.Display.Theme = "custom:atelier";
        var ann = store.Announce(cfg);
        Assert.NotNull(ann);
        Assert.Equal(installed.Rev, ann.Rev);
        Assert.True(ann.LightSide);
        Assert.Equal(5, ann.Sounds.Count);
    }

    [Fact]
    public void StoreHandlesFolderErrorsMinVersionAndPreviousRecovery()
    {
        var themesDir = Path.Combine(_dir, "themes");
        Directory.CreateDirectory(Path.Combine(themesDir, "Bad_Folder"));
        Directory.CreateDirectory(Path.Combine(themesDir, "wrong-name"));
        foreach (var (rel, bytes) in MinimalTheme(id: "actual-name"))
            File.WriteAllBytes(Path.Combine(themesDir, "wrong-name", rel), bytes);

        var futureDir = Path.Combine(themesDir, "future-theme");
        Directory.CreateDirectory(futureDir);
        File.WriteAllBytes(Path.Combine(futureDir, "theme.css"), Encoding.UTF8.GetBytes("html { color: #fff; }"));
        File.WriteAllBytes(Path.Combine(futureDir, "theme.json"), Encoding.UTF8.GetBytes(
            """{"api":1,"id":"future-theme","name":"Future","version":"1.0.0","minPhoneBox":"99.0.0","author":"Tester","license":"MIT","css":["theme.css"]}"""));

        var prevDir = Path.Combine(themesDir, "recovered-theme.previous");
        Directory.CreateDirectory(prevDir);
        foreach (var (rel, bytes) in MinimalTheme(id: "recovered-theme"))
            File.WriteAllBytes(Path.Combine(prevDir, rel), bytes);

        var store = new ThemeStore(_dir, NullLogger<ThemeStore>.Instance, "0.13.11");
        Assert.Equal("theme.badFolderName", store.Entries.Single(e => e.Folder == "Bad_Folder").Problem?.Code);
        Assert.Equal("theme.folderMismatch", store.Entries.Single(e => e.Folder == "wrong-name").Problem?.Code);
        Assert.Equal("theme.needsNewer", store.Entries.Single(e => e.Folder == "future-theme").Problem?.Code);
        Assert.NotNull(store.Find("recovered-theme"));
        Assert.False(Directory.Exists(prevDir));
        Assert.Equal("theme.notFound", Assert.Throws<ThemeException>(() => store.Remove("does-not-exist")).Problem.Code);
    }

    [Fact]
    public void ValidatesFromUploadsAndSvgDataUrisInCss()
    {
        var uploads = MinimalTheme(css: "html { background-image: url(\"data:image/svg+xml;utf8,%3Csvg%20xmlns%3D'http%3A%2F%2Fwww.w3.org%2F2000%2Fsvg'%3E%3C%2Fsvg%3E\"); }")
            .Select(kv => ("hunters-guild/" + kv.Key, (Stream)new MemoryStream(kv.Value)))
            .ToList();
        var loaded = ThemePackage.Load(ThemePackage.FromUploads(uploads));
        Assert.Contains("data:image/svg+xml", loaded.DarkCss);

        Assert.Equal("package.badName", Assert.Throws<ThemeException>(() =>
            ThemePackage.FromUploads([("../evil.css", new MemoryStream([1]))])).Problem.Code);

        var badDataSvg = MinimalTheme(css: "html { background-image: url(\"data:image/svg+xml;base64,"
            + Convert.ToBase64String(Encoding.UTF8.GetBytes("<svg xmlns='http://www.w3.org/2000/svg'><script>alert(1)</script></svg>"))
            + "\"); }");
        Assert.Equal("package.badAsset", Assert.Throws<ThemeException>(() => ThemePackage.Load(badDataSvg)).Problem.Code);

        var badDataType = MinimalTheme(css: "html { background-image: url(\"data:text/html,<h1>x</h1>\"); }");
        Assert.Equal("theme.cssExternalUrl", Assert.Throws<ThemeException>(() => ThemePackage.Load(badDataType)).Problem.Code);
    }

    [Fact]
    public void TokenizedCssScannerBlocksEscapesPreservesStringsAndSvgFragments()
    {
        // Escaped @import and escaped url() must still be rejected.
        Assert.Equal("theme.cssImport", Assert.Throws<ThemeException>(() =>
            ThemePackage.Load(MinimalTheme(css: @"@\69 mport 'https://evil.example/a.css';"))).Problem.Code);
        Assert.Equal("theme.cssExternalUrl", Assert.Throws<ThemeException>(() =>
            ThemePackage.Load(MinimalTheme(css: @"body { background: \75 rl(""https://evil.example/a.png""); }"))).Problem.Code);

        // Quoted strings containing @import / url() / Chromium 80 tokens must be kept verbatim with zero warnings.
        var files = MinimalTheme(css: """
            .note::before { content: "@import url(https://example.com) :is(.a)"; }
            .fx { filter: url("images/filters.svg#blur"); mask: url(#local); }
            """);
        files["images/filters.svg"] = Encoding.UTF8.GetBytes("<svg xmlns=\"http://www.w3.org/2000/svg\"><filter id=\"blur\"/></svg>");
        var loaded = ThemePackage.Load(files);
        Assert.Empty(loaded.Warnings);
        Assert.Contains("content: \"@import url(https://example.com) :is(.a)\";", loaded.DarkCss);
        Assert.Contains($"url(\"/agent/api/theme/hunters-guild/asset/images/filters.svg?v={loaded.Rev}#blur\")", loaded.DarkCss);
        Assert.Contains("url(\"#local\")", loaded.DarkCss);
    }

    [Fact]
    public void TokenizedCssScannerBlocksImageSetCrossFadeAndEscapesUrlOutput()
    {
        var payloads = new[]
        {
            "body { background-image: -webkit-image-set(\"https://attacker.example/a.png\" 1x); }",
            "body { background-image: image-set(\"https://attacker.example/a.png\" 1x); }",
            "body { background-image: cross-fade(\"https://attacker.example/a.png\", \"images/bg.png\"); }",
            "body { background-image: -webkit-cross-fade(\"https://attacker.example/a.png\", \"images/bg.png\"); }",
            @"body { background-image: im\61 ge-set(""https://attacker.example/a.png"" 1x); }",
            "body { background-image: image-set(var(--missing, \"https://attacker.example/a.png\") 1x); }",
            ":root { --u: \"https://attacker.example/a.png\"; } body { background-image: -webkit-image-set(var(--u) 1x); }",
            @":root { --u: ""https://attacker.example/a.png""; } body { background-image: cross-fade(50% v\61 r(--u), ""images/bg.png""); }",
            "body { background-image: -webkit-image-set(env(pb-missing, \"https://attacker.example/a.png\") 1x); }",
            "body { background-image: image-set(attr(data-bg url, \"https://attacker.example/a.png\") 1x); }",
            "body::before { content: \"/*\"; }\nbody { background: url(\"https://attacker.example/a.png\"); }",
            "body::before { content: \"\n} body { background: url(\"https://attacker.example/a.png\"); }",
        };
        foreach (var css in payloads)
        {
            Assert.Equal("theme.cssExternalUrl", Assert.Throws<ThemeException>(() =>
                ThemePackage.Load(MinimalTheme(css: css))).Problem.Code);
        }

        // Valid local asset inside image-set() is rewritten while type(...) and gradients stay intact.
        var imageSetFiles = MinimalTheme(css: """
            body { background-image: image-set("images/filters.svg" 1x type("image/svg+xml")); }
            div { background-image: image-set(linear-gradient(rgb(0, 0, 0), rgb(1, 1, 1)) 1x, "images/filters.svg" 2x type("image/svg+xml")); }
            """);
        imageSetFiles["images/filters.svg"] = Encoding.UTF8.GetBytes("<svg xmlns=\"http://www.w3.org/2000/svg\"><filter id=\"blur\"/></svg>");
        var loadedSet = ThemePackage.Load(imageSetFiles);
        Assert.Contains($"image-set(\"/agent/api/theme/hunters-guild/asset/images/filters.svg?v={loadedSet.Rev}\" 1x type(\"image/svg+xml\"))", loadedSet.DarkCss);
        Assert.Contains($"image-set(linear-gradient(rgb(0, 0, 0), rgb(1, 1, 1)) 1x, \"/agent/api/theme/hunters-guild/asset/images/filters.svg?v={loadedSet.Rev}\" 2x type(\"image/svg+xml\"))", loadedSet.DarkCss);

        // Decoded quotes, backslashes, and parentheses are escaped before emission in url().
        var escapedFiles = MinimalTheme(css: """
            .inj { mask: url("#x\22){}body{background:url(https://attacker.example/a.png)}/*"); }
            .frag { filter: url("images/filters.svg#a\22 b\29 c\\d"); }
            .unq { clip-path: url(#x\29{}body{}); }
            """);
        escapedFiles["images/filters.svg"] = Encoding.UTF8.GetBytes("<svg xmlns=\"http://www.w3.org/2000/svg\"><filter id=\"blur\"/></svg>");
        var loadedEscaped = ThemePackage.Load(escapedFiles);
        Assert.Contains(@".inj { mask: url(""#x\22 \29 {}\28 https://attacker.example/a.png\29""); }".Replace(@"\28 https://attacker.example/a.png\29", @"body{background:url\28 https://attacker.example/a.png\29 }/*"), loadedEscaped.DarkCss);
        Assert.Contains($".frag {{ filter: url(\"/agent/api/theme/hunters-guild/asset/images/filters.svg?v={loadedEscaped.Rev}#a\\22 b\\29 c\\5c d\"); }}", loadedEscaped.DarkCss);
        Assert.Contains(@".unq { clip-path: url(""#x\29 {}" + "body{}\"); }", loadedEscaped.DarkCss);
    }
}
