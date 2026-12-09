using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using PhoneBox.Agent;
using Xunit;

namespace PhoneBox.Agent.Tests;

public sealed class FontStoreTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("phonebox-font-").FullName;
    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    private static byte[] Tag(string tag) => Encoding.ASCII.GetBytes(tag);

    /// <summary>A TrueType or OpenType file as far as its table directory, which is all the store reads.</summary>
    private static byte[] Sfnt(byte[] signature, params string[] tables)
    {
        var b = new List<byte>(signature) { 0, (byte)tables.Length, 0, 0, 0, 0, 0, 0 };
        foreach (var t in tables) { b.AddRange(Tag(t)); b.AddRange(new byte[12]); }
        return [.. b];
    }
    private static byte[] Ttf(params string[] tables) => Sfnt([0, 1, 0, 0], tables);
    private static byte[] Otf(params string[] tables) => Sfnt(Tag("OTTO"), tables);

    /// <summary>A WOFF2 header and directory: a transformed glyf (two lengths), an arbitrary tag, then the known
    /// tags given by index (47 is fvar).</summary>
    private static byte[] Woff2(params byte[] knownTagIndexes)
    {
        var b = new List<byte>(Tag("wOF2")) { 0, 1, 0, 0 };
        b.AddRange(new byte[4]);
        b.AddRange([0, (byte)(knownTagIndexes.Length + 2)]);
        b.AddRange(new byte[48 - b.Count]);
        b.AddRange([10, 0x81, 0x00, 0x05]);            // glyf, transformed: origLength (two bytes), transformLength
        b.Add(63); b.AddRange(Tag("zzzz")); b.Add(9);   // a tag outside the known list
        foreach (var index in knownTagIndexes) b.AddRange([index, 7]);
        return [.. b];
    }

    [Fact]
    public void AFontIsSavedReadAndGivenARevision()
    {
        var store = new FontStore(_dir);
        Assert.Null(store.Info());
        Assert.Null(store.Save(Ttf("cmap", "glyf")));
        var (bytes, type) = store.Read()!.Value;
        Assert.Equal("font/ttf", type);
        var first = store.Info()!.Value;
        Assert.Equal(WallpaperStore.ContentRevision(bytes), first.Revision); // /api/font caches only its own ?v=
        Assert.False(first.Variable);
        Assert.Equal(first, new FontStore(_dir).Info()); // the same after a restart

        Assert.Null(store.Save(Otf("CFF ", "fvar")));
        Assert.Equal("font/otf", store.Read()!.Value.ContentType);
        Assert.True(store.Info()!.Value.Variable);
        Assert.NotEqual(first.Revision, store.Info()!.Value.Revision);
        Assert.False(File.Exists(Path.Combine(_dir, "custom-font.ttf"))); // the other format went

        Assert.Null(store.Remove());
        Assert.Null(store.Read());
        Assert.Null(store.Info());
    }

    [Fact]
    public void AVariableFontIsRecognisedInEveryFormat()
    {
        Assert.True(FontStore.IsVariable(Ttf("cmap", "fvar", "glyf")));
        Assert.False(FontStore.IsVariable(Ttf("cmap", "glyf")));
        Assert.True(FontStore.IsVariable(Woff2(0, 47)));
        Assert.False(FontStore.IsVariable(Woff2(0, 48)));
        // a directory cut short is not variable, and never read past its end
        Assert.False(FontStore.IsVariable(Ttf("cmap", "fvar").AsSpan(0, 20)));
        Assert.False(FontStore.IsVariable(Woff2(0, 47).AsSpan(0, 50)));
    }

    private static byte[] Fixed(float value)
    {
        var b = new byte[4];
        BinaryPrimitives.WriteInt32BigEndian(b, (int)MathF.Round(value * 65536));
        return b;
    }

    /// <summary>An fvar table: its header, then one 20-byte record per axis.</summary>
    private static byte[] Fvar(params (string Tag, float Min, float Default, float Max)[] axes)
    {
        var b = new List<byte> { 0, 1, 0, 0, 0, 16, 0, 2, 0, (byte)axes.Length, 0, 20, 0, 0, 0, 0 };
        foreach (var (tag, min, normal, max) in axes)
        {
            b.AddRange(Tag(tag)); b.AddRange(Fixed(min)); b.AddRange(Fixed(normal)); b.AddRange(Fixed(max));
            b.AddRange(new byte[4]); // flags, name id
        }
        return [.. b];
    }

    private static byte[] U32(int value)
    {
        var b = new byte[4];
        BinaryPrimitives.WriteInt32BigEndian(b, value);
        return b;
    }

    /// <summary>A TrueType file with real table records: a filler table, then fvar.</summary>
    private static byte[] TtfWith(byte[] fvar)
    {
        var filler = new byte[40];
        var b = new List<byte> { 0, 1, 0, 0, 0, 2, 0, 0, 0, 0, 0, 0 };
        const int data = 12 + 2 * 16;
        b.AddRange(Tag("cmap")); b.AddRange(new byte[4]); b.AddRange(U32(data)); b.AddRange(U32(filler.Length));
        b.AddRange(Tag("fvar")); b.AddRange(new byte[4]); b.AddRange(U32(data + filler.Length)); b.AddRange(U32(fvar.Length));
        b.AddRange(filler); b.AddRange(fvar);
        return [.. b];
    }

    /// <summary>A WOFF2 whose packed data is a filler table (under an arbitrary tag) followed by fvar.</summary>
    private static byte[] Woff2With(byte[] fvar, int fillerLength = 300)
    {
        var filler = new byte[fillerLength];
        Random.Shared.NextBytes(filler);
        using var ms = new MemoryStream();
        using (var brotli = new BrotliStream(ms, CompressionLevel.Optimal, leaveOpen: true)) { brotli.Write(filler); brotli.Write(fvar); }
        var b = new List<byte>(Tag("wOF2")) { 0, 1, 0, 0 };
        b.AddRange(new byte[4]);
        b.AddRange([0, 2]);
        b.AddRange(new byte[48 - b.Count]);
        b.Add(63); b.AddRange(Tag("zzzz"));
        b.AddRange([(byte)(0x80 | (fillerLength >> 14)), (byte)(0x80 | ((fillerLength >> 7) & 0x7F)), (byte)(fillerLength & 0x7F)]);
        b.AddRange([47, (byte)fvar.Length]);
        b.AddRange(ms.ToArray());
        return [.. b];
    }

    [Fact]
    public void TheWeightAxisIsReadInEveryFormat()
    {
        var fvar = Fvar(("wdth", 75, 100, 125), ("wght", 300, 400, 900), ("slnt", -10, 0, 0), ("opsz", 8, 14, 96));
        var axis = new FontWeightAxis(300, 400, 900);
        Assert.Equal(axis, FontStore.WeightAxis(TtfWith(fvar)));
        Assert.Equal(axis, FontStore.WeightAxis(Woff2With(fvar)));
        // past the first block the decoder hands back
        Assert.Equal(axis, FontStore.WeightAxis(Woff2With(fvar, fillerLength: 200_000)));
        Assert.Equal(new FontWeightAxis(62.5f, 400, 700), FontStore.WeightAxis(TtfWith(Fvar(("wght", 62.5f, 400, 700)))));
    }

    [Fact]
    public void AFontWithoutAUsableWeightAxisHasNone()
    {
        Assert.Null(FontStore.WeightAxis(Ttf("cmap", "glyf")));                                  // not variable
        Assert.Null(FontStore.WeightAxis(TtfWith(Fvar(("wdth", 75, 100, 125)))));               // varies in width only
        Assert.Null(FontStore.WeightAxis(TtfWith(Fvar(("wght", 400, 400, 400)))));              // an axis that does not move
        Assert.Null(FontStore.WeightAxis(TtfWith(Fvar(("wght", 700, 400, 300)))));              // out of order
        Assert.Null(FontStore.WeightAxis(TtfWith(Fvar(("wght", 0, 400, 2000)))));               // not CSS weights
        // damaged files are simply without one, and never read past their end
        var whole = TtfWith(Fvar(("wght", 300, 400, 900)));
        for (var cut = 0; cut < whole.Length; cut++) Assert.Null(FontStore.WeightAxis(whole.AsSpan(0, cut)));
        var woff2 = Woff2With(Fvar(("wght", 300, 400, 900)));
        for (var cut = 0; cut < woff2.Length - 1; cut++) Assert.Null(FontStore.WeightAxis(woff2.AsSpan(0, cut)));
        Assert.True(FontStore.IsVariable(woff2));
        Array.Fill(woff2, (byte)0xFF, 48 + 10, woff2.Length - 48 - 10); // not Brotli
        Assert.Null(FontStore.WeightAxis(woff2));
    }

    [Fact]
    public void TheWeightAxisIsPublishedWithTheFont()
    {
        var store = new FontStore(_dir);
        Assert.Null(store.Save(TtfWith(Fvar(("wght", 300, 400, 900)))));
        var info = store.Info()!.Value;
        Assert.True(info.Variable);
        Assert.Equal(new FontWeightAxis(300, 400, 900), info.Weight);
        var weight = JsonSerializer.SerializeToElement(new AgentConfig().ToPublic(customFont: info), ConfigStore.WriteOpts)
            .GetProperty("customFont").GetProperty("weight");
        Assert.Equal(300, weight.GetProperty("min").GetDouble());
        Assert.Equal(400, weight.GetProperty("default").GetDouble());
        Assert.Equal(900, weight.GetProperty("max").GetDouble());

        Assert.Null(store.Save(Ttf("cmap")));
        var plain = JsonSerializer.SerializeToElement(new AgentConfig().ToPublic(customFont: store.Info()), ConfigStore.WriteOpts)
            .GetProperty("customFont");
        Assert.False(plain.TryGetProperty("weight", out var none) && none.ValueKind != JsonValueKind.Null);
    }

    [Fact]
    public void TheFormatComesFromTheBytes()
    {
        Assert.Equal(".ttf", FontStore.Format(Ttf("cmap")));
        Assert.Equal(".ttf", FontStore.Format(Sfnt(Tag("true"), "cmap")));
        Assert.Equal(".otf", FontStore.Format(Otf("CFF ")));
        Assert.Equal(".woff2", FontStore.Format(Woff2(0)));
    }

    [Theory]
    [InlineData("ttcf")]            // a collection: which of its fonts would be meant?
    [InlineData("<svg")]
    [InlineData("\u0089PNG")]
    public void OtherFilesAreRefused(string start)
    {
        var store = new FontStore(_dir);
        byte[] bytes = [.. Encoding.Latin1.GetBytes(start), .. new byte[16]];
        Assert.Contains("Only TTF, OTF or WOFF2", store.Save(bytes));
        Assert.Contains("larger than", store.Save(null));
        Assert.Contains("empty", store.Save([]));
        Assert.Null(store.Read());
        // so are a WOFF2 wrapping a collection and a WOFF (1.0) file
        var collection = Woff2(0);
        Tag("ttcf").CopyTo(collection, 4);
        Assert.NotNull(store.Save(collection));
        var woff = Woff2(0);
        Tag("wOFF").CopyTo(woff, 0);
        Assert.NotNull(store.Save(woff));
    }

    [Fact]
    public void OnlyTheRevisionAskedForIsServed()
    {
        var store = new FontStore(_dir);
        Assert.Null(store.Save(Ttf("cmap")));
        var first = store.Info()!.Value.Revision.ToString(System.Globalization.CultureInfo.InvariantCulture);
        Assert.NotNull(store.Read(first));
        Assert.NotNull(store.Read(null));
        // replaced: a panel still asking for the old one gets nothing, not the new font under the old description
        Assert.Null(store.Save(Otf("CFF ", "fvar")));
        Assert.Null(store.Read(first));
        Assert.Equal("font/otf", store.Read(store.Info()!.Value.Revision.ToString(System.Globalization.CultureInfo.InvariantCulture))!.Value.ContentType);
        Assert.Null(store.Read("not a revision"));
    }

    [Fact]
    public void AFontChangedOrDeletedByHandIsNoticed()
    {
        var store = new FontStore(_dir);
        Assert.Null(store.Save(Ttf("cmap")));
        var first = store.Info();
        var file = Path.Combine(_dir, "custom-font.ttf");
        File.WriteAllBytes(file, Ttf("cmap", "fvar"));
        Assert.NotEqual(first, store.Info());
        Assert.True(store.Info()!.Value.Variable);
        File.Delete(file);
        Assert.Null(store.Info());
    }

    [Fact]
    public void ThePhoneGetsTheFontWithItsSettingsAndMayAskForItOverWifi()
    {
        var config = new AgentConfig();
        var without = JsonSerializer.SerializeToElement(config.ToPublic(), ConfigStore.WriteOpts);
        Assert.False(without.TryGetProperty("customFont", out var none) && none.ValueKind != JsonValueKind.Null);

        var with = JsonSerializer.SerializeToElement(config.ToPublic(customFont: new FontInfo(long.MinValue + 1, true)), ConfigStore.WriteOpts)
            .GetProperty("customFont");
        Assert.Equal((long.MinValue + 1).ToString(), with.GetProperty("rev").GetString()); // text: a 64-bit value
        Assert.True(with.GetProperty("variable").GetBoolean());

        Assert.True(Lan.AllowedOverLan(new PathString("/api/font")));
        Assert.False(Lan.AllowedOverLan(new PathString("/api/settings/font"))); // uploading stays on this computer
    }

    [Fact]
    public void CustomIsAFontChoice()
    {
        var appearance = new AppearanceConfig { Font = "custom" };
        appearance.Normalize();
        Assert.Equal("custom", appearance.Font);
    }
}
