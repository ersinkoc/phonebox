using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using PhoneBox.Agent;
using Xunit;

namespace PhoneBox.Agent.Tests;

public sealed class WallpaperTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("phonebox-wallpaper-").FullName;
    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    private static readonly byte[] Jpeg = [0xFF, 0xD8, 0xFF, 0xE0, 0, 0x10, (byte)'J', (byte)'F', (byte)'I', (byte)'F', 0];
    private static readonly byte[] Png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0, 0, 0x0D];

    [Fact]
    public void APictureIsSavedReadAndGivenARevision()
    {
        var store = new WallpaperStore(_dir);
        Assert.Null(store.Revision());
        Assert.Null(store.Save(Jpeg));
        var (bytes, type) = store.Read()!.Value;
        Assert.Equal(Jpeg, bytes);
        Assert.Equal("image/jpeg", type);
        var first = store.Revision();
        Assert.NotNull(first);
        Assert.Equal(first, new WallpaperStore(_dir).Revision()); // the same after a restart
        // the revision is the hash of the bytes: /api/wallpaper caches what it serves only when ?v= is theirs
        Assert.Equal(first, WallpaperStore.ContentRevision(bytes));

        Assert.Null(store.Save(Png));
        Assert.Equal("image/png", store.Read()!.Value.ContentType);
        Assert.NotEqual(first, store.Revision());
        Assert.False(File.Exists(Path.Combine(_dir, "wallpaper.jpg"))); // the other format went
    }

    [Fact]
    public void RemovingLeavesNoWallpaper()
    {
        var store = new WallpaperStore(_dir);
        Assert.Null(store.Save(Png));
        store.Remove();
        Assert.Null(store.Read());
        Assert.Null(store.Revision());
    }

    [Fact]
    public void TheTypeComesFromTheBytesNotFromTheBrowser()
    {
        var store = new WallpaperStore(_dir);
        // a PNG whatever the request said (browsers may send no type or application/octet-stream)
        Assert.Null(store.Save(Png));
        Assert.Equal("image/png", store.Read()!.Value.ContentType);
        Assert.True(File.Exists(Path.Combine(_dir, "wallpaper.png")));
    }

    [Theory]
    [InlineData(new byte[] { (byte)'G', (byte)'I', (byte)'F', (byte)'8', (byte)'9', (byte)'a' })]                   // GIF
    [InlineData(new byte[] { (byte)'<', (byte)'s', (byte)'v', (byte)'g', (byte)' ', (byte)'/', (byte)'>' })]         // SVG: nothing scriptable
    [InlineData(new byte[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12 })]
    public void OtherFilesAreRefused(byte[] bytes)
    {
        var store = new WallpaperStore(_dir);
        Assert.Contains("Only JPEG, PNG or WEBP", store.Save(bytes));
        Assert.Null(store.Read());
    }

    [Fact]
    public void APictureChangedOrDeletedByHandIsNoticed()
    {
        var store = new WallpaperStore(_dir);
        Assert.Null(store.Save(Jpeg));
        var first = store.Revision();
        var file = Path.Combine(_dir, "wallpaper.jpg");
        File.WriteAllBytes(file, [.. Jpeg, 1, 2, 3]); // replaced by hand
        Assert.NotEqual(first, store.Revision());
        File.Delete(file);                             // deleted by hand
        Assert.Null(store.Revision());
        Assert.Null(store.Remove());                   // nothing left to remove is not an error
    }

    [Fact]
    public void EmptyAndTooLargeUploadsAreRefused()
    {
        var store = new WallpaperStore(_dir);
        Assert.Contains("empty", store.Save([]));
        Assert.Contains("larger than 4 MB", store.Save(null));
    }

    [Fact]
    public async Task ReadBoundedStopsPastTheLimit()
    {
        Assert.Null(await WallpaperStore.ReadBounded(new MemoryStream(new byte[WallpaperStore.MaxBytes + 1])));
        Assert.Equal(WallpaperStore.MaxBytes, (await WallpaperStore.ReadBounded(new MemoryStream(new byte[WallpaperStore.MaxBytes])))!.Length);
    }

    [Fact]
    public void AFolderIsStoredByContentHashAndReplacesTheSinglePicture()
    {
        var store = new WallpaperStore(_dir);
        Assert.Null(store.Save(Jpeg));
        Assert.Null(store.SaveFolder([Png, Jpeg, Png])); // duplicate contents share one id
        var images = store.FolderImages();
        Assert.Equal(2, images.Count);
        Assert.All(images, image => Assert.Equal(image.Id, image.Rev));
        Assert.All(images, image => Assert.Matches("^[0-9a-f]{64}\\.(jpg|png)$", image.Id));
        Assert.False(File.Exists(Path.Combine(_dir, "wallpaper.jpg")));
        foreach (var image in images)
        {
            var read = store.ReadFolderImage(image.Id);
            Assert.NotNull(read);
            Assert.Equal(image.Id, read.Value.Id);
            Assert.Equal(Path.GetExtension(image.Id) == ".png" ? "image/png" : "image/jpeg", read.Value.ContentType);
            Assert.Equal(image.Id.EndsWith(".png", StringComparison.Ordinal) ? Png : Jpeg, read.Value.Bytes);
        }
        Assert.Null(store.ReadFolderImage("../wallpaper.jpg"));
        Assert.Null(store.Save(Png)); // a single-image upload replaces the folder
        Assert.Empty(store.FolderImages());
        Assert.Equal(Png, store.Read()!.Value.Bytes);
    }

    [Fact]
    public void InvalidFolderUploadsLeaveThePreviousFolderUntouched()
    {
        var store = new WallpaperStore(_dir);
        Assert.Null(store.SaveFolder([Png]));
        var previous = store.FolderImages();
        Assert.Contains("no JPEG", store.SaveFolder([]));
        Assert.Contains("no JPEG", store.SaveFolder([[1, 2, 3]]));

        var tooLarge = new byte[WallpaperStore.MaxBytes + 1];
        Array.Copy(Png, tooLarge, Png.Length);
        Assert.Contains("Each picture", store.SaveFolder([tooLarge]));
        var tooMany = Enumerable.Range(0, WallpaperStore.MaxFolderImages + 1)
            .Select(i =>
            {
                byte[] bytes = [.. Png, (byte)(i >> 8), (byte)i];
                return bytes;
            }).ToArray();
        Assert.Contains("no more than", store.SaveFolder(tooMany));
        var tooLargeFolder = new byte[WallpaperStore.MaxBytes];
        Array.Copy(Png, tooLargeFolder, Png.Length);
        Assert.Contains("folder is larger", store.SaveFolder(Enumerable.Repeat(tooLargeFolder, 7).ToArray()));
        Assert.Equal(previous, store.FolderImages());
    }

    [Fact]
    public void FolderSelectionIsStableAndDoesNotRepeatAdjacentHoursWhenPossible()
    {
        const string salt = "folder-snapshot";
        const int count = 7;
        var hour = 5_000_000L;
        var previous = WallpaperStore.FolderIndex(DateTimeOffset.FromUnixTimeSeconds((hour - 1) * 3600), count, salt);
        for (var slot = hour; slot < hour + 10_000; slot++)
        {
            var at = DateTimeOffset.FromUnixTimeSeconds(slot * 3600);
            var selected = WallpaperStore.FolderIndex(at, count, salt);
            Assert.Equal(selected, WallpaperStore.FolderIndex(at, count, salt));
            Assert.NotEqual(previous, selected);
            previous = selected;
        }
    }

    [Fact]
    public void FolderMetadataIsIncludedInThePublicConfig()
    {
        var store = new WallpaperStore(_dir);
        Assert.Null(store.SaveFolder([Png, Jpeg]));
        var cfg = new ConfigStore(Path.Combine(_dir, "config.json")).Get();

        var json = JsonSerializer.Serialize(cfg.ToPublic(wallpaperFolder: store.FolderImages()), ConfigStore.WriteOpts);
        using var doc = JsonDocument.Parse(json);
        var folders = doc.RootElement.GetProperty("wallpaperFolder").EnumerateArray().ToArray();
        Assert.Equal(2, folders.Length);
        Assert.All(folders, image => Assert.Equal(image.GetProperty("id").GetString(), image.GetProperty("rev").GetString()));
    }

    [Fact]
    public async Task FolderUploadAndFileServingUseTheConfigVersionAndContentAddress()
    {
        var configPath = Path.Combine(_dir, "config.json");
        File.WriteAllText(configPath, "{}");
        var cfg = new ConfigStore(configPath);
        var store = new WallpaperStore(_dir);
        var pagePictures = new PagePictures(Path.Combine(_dir, "page-pictures"));
        var before = cfg.Version;
        var upload = await Program.UploadWallpaperFolderAsync(await FolderRequest([Png, Jpeg], before.ToString()), cfg, store);
        Assert.Equal(StatusCodes.Status200OK, Assert.IsAssignableFrom<IStatusCodeHttpResult>(upload).StatusCode);
        Assert.True(cfg.Version > before);
        Assert.Equal(2, store.FolderImages().Count);
        var image = Assert.Single(store.FolderImages(), image => image.Id.EndsWith(".png", StringComparison.Ordinal));
        Assert.Equal(image.Id, image.Rev);

        var response = new DefaultHttpContext().Response;
        var served = Assert.IsType<FileContentHttpResult>(Program.WallpaperFile(store, pagePictures, cfg, response, image.Rev, null, image.Id));
        Assert.Equal("image/png", served.ContentType);
        Assert.Equal(Png, served.FileContents.ToArray());
        Assert.Equal("private, max-age=31536000, immutable", response.Headers.CacheControl.ToString());

        response = new DefaultHttpContext().Response;
        Program.WallpaperFile(store, pagePictures, cfg, response, "wrong-revision", null, image.Id);
        Assert.Equal("no-store", response.Headers.CacheControl.ToString());
        Assert.IsType<NotFound>(Program.WallpaperFile(store, pagePictures, cfg, new DefaultHttpContext().Response, null, null, "../config.json"));
        Assert.IsType<NotFound>(Program.WallpaperFile(store, pagePictures, cfg, new DefaultHttpContext().Response, null, "home", image.Id));

        var stale = await Program.UploadWallpaperFolderAsync(await FolderRequest([Jpeg], before.ToString()), cfg, store);
        Assert.Equal(StatusCodes.Status409Conflict, Assert.IsAssignableFrom<IStatusCodeHttpResult>(stale).StatusCode);
        var invalid = await Program.UploadWallpaperFolderAsync(await FolderRequest([[1, 2, 3]], cfg.VersionText), cfg, store);
        Assert.Equal(StatusCodes.Status400BadRequest, Assert.IsAssignableFrom<IStatusCodeHttpResult>(invalid).StatusCode);
        Assert.Contains(store.FolderImages(), candidate => candidate.Id == image.Id);
    }

    private static async Task<HttpRequest> FolderRequest(IEnumerable<byte[]> files, string version)
    {
        using var content = new MultipartFormDataContent("phonebox-folder");
        var index = 0;
        foreach (var bytes in files) content.Add(new ByteArrayContent(bytes), "files", $"image-{index++}.jpg");
        var body = await content.ReadAsByteArrayAsync();
        var context = new DefaultHttpContext();
        context.Request.ContentType = content.Headers.ContentType!.ToString();
        context.Request.Body = new MemoryStream(body);
        context.Request.Headers["X-Config-Version"] = version;
        return context.Request;
    }

    [Fact]
    public void ThePhoneGetsTheRevisionAndTheLookButNotTheUpload()
    {
        var path = Path.Combine(_dir, "config.json");
        File.WriteAllText(path, """{"display":{"wallpaper":{"dim":200,"blur":-3,"cropX":-1,"cropY":12.5,"cropZoom":9000}}}""");
        var cfg = new ConfigStore(path).Get();
        Assert.Equal(90, cfg.Display.Wallpaper.Dim); // normalized
        Assert.Equal(0, cfg.Display.Wallpaper.Blur);
        Assert.Equal((0, 12.5, 400), (cfg.Display.Wallpaper.CropX, cfg.Display.Wallpaper.CropY, cfg.Display.Wallpaper.CropZoom));

        // a revision past 2^53 as text: as a JavaScript number its last digits would be lost
        var json = JsonSerializer.Serialize(cfg.ToPublic(wallpaperRev: 9019088123725100162), ConfigStore.WriteOpts);
        using var doc = JsonDocument.Parse(json);
        Assert.Equal("9019088123725100162", doc.RootElement.GetProperty("wallpaperRev").GetString());
        Assert.Equal(90, doc.RootElement.GetProperty("display").GetProperty("wallpaper").GetProperty("dim").GetInt32());

        // the picture is served to the phone; uploading and removing it stay on this computer
        Assert.True(Lan.AllowedOverLan(new PathString("/api/wallpaper")));
        Assert.False(Lan.AllowedOverLan(new PathString("/api/settings/wallpaper")));
    }
}
