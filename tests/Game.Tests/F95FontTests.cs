using System.Text.Json;
using Game.Application.Mods;
using Game.Content.Loading;
using Game.Content.Themes;
using Game.Presentation.Reading;

namespace Game.Tests;

public sealed partial class ModSystemTests
{
    private static ModContentInput Font95(string id, string body)
    {
        var input = MediaPack(id);
        File.WriteAllText(Path.Combine(input.DataDirectoryPath, "fonts.json"), """{"version":"1.0",""" + body + "}");
        return input with { EnableFonts = true };
    }

    [Fact]
    public void C09_OnlyThePrimaryCanOptInToThePortableDefault()
    {
        var main = new ModContentInput("main", CreateTestPrimaryModDirectory(), true);
        var addon = Font95("addon", """
            "routes":[{"use":"skill","font":"builtin.readable"}]
            """);
        LoadedModContent Load(bool enable) => new JsonContentLoader().LoadModContent([main with { EnableFonts = enable }, addon]);
        Assert.False(Load(false).Fonts.PortableDefault);
        var loaded = Load(true);
        Assert.True(loaded.Fonts.PortableDefault);
        Assert.Same(loaded.Fonts, loaded.BuildMediaIndex(_ => false).Fonts);
        Assert.Equal(FontCatalog.Base, loaded.Fonts.Match("skill", "zh-Hant")?.Font);
        Assert.Null(loaded.Fonts.Match("dialogue", "zh-Hans"));
        Assert.Equal(FontCatalog.Base, Assert.Single(loaded.Fonts.Chain(FontCatalog.Base)));
        Assert.False(new JsonContentLoader().LoadModContent([main]).Fonts.PortableDefault);
    }

    [Fact]
    public void C09_ReadablePreferenceIsOptionalAndPreservedByNormalization()
    {
        Assert.False(JsonSerializer.Deserialize<ReadingPreferences>("{}")!.ReadableFont);
        var authored = ReadingPreferences.Default with { CharactersPerSecond = 18 };
        var easy = authored with { ReadableFont = true };
        Assert.True(JsonSerializer.Deserialize<ReadingPreferences>(JsonSerializer.Serialize(easy))!.Normalize().ReadableFont);
        Assert.Equal(authored, easy.Normalize() with { ReadableFont = false });
        Assert.NotEqual(ClientText.ForSystem("zh-Hant")["reading.readable"], ClientText.ForSystem("zh-Hans")["reading.readable"]);
    }

    [Fact]
    public void C10_AddonNeedsOwnSupportedDisplayCapability()
    {
        var root = CreateTempProjectDataRoot();
        var game = CreateContext(root, "game", ModType.Game);
        var mod = CreateContext(root, "fonts", ModType.Addon, ["game"], SaveImpact.None);
        ModContext Pack(string version) => mod with
        {
            Manifest = mod.Manifest with { Capabilities = [new(ModCapabilities.Fonts, version)] }
        };
        Assert.True(new ModLoadout(game, [Pack("1.0")]).Capabilities.Supports("ui.fonts"));
        Assert.Throws<InvalidOperationException>(() => new ModLoadout(game, [Pack("2.0")]));
        var one = Font95("one", """
            "routes":[{"use":"body","font":"builtin.readable"}]
            """);
        var two = Font95("two", """
            "routes":[{"use":"title","font":"builtin.readable"}]
            """);
        var ex = Assert.Throws<ContentLoadException>(() => MediaContent(one, two with { EnableFonts = false }));
        Assert.Contains("ui.fonts", ex.Message);
    }

    [Fact]
    public void C10_SelectionUsesNormalizedLanguageInsideLocalControlThenPageThenUse()
    {
        var source = Font95("gameart", """
            "faces":[{"id":"a","file":"a.otf"},{"id":"b","file":"b.ttf"}],
            "routes":[{"use":"dialogue","font":"a"},
                      {"use":"dialogue","font":"b","locale":"zh-Hant"},
                      {"use":"dialogue","font":"a","locale":"zh-Hant-HK"},
                      {"use":"dialogue","font":"a","target":"dialogue"},
                      {"use":"dialogue","font":"b","target":"dialogue.body"},
                      {"use":"dialogue","font":"builtin.readable","target":"dialogue.body","locale":"ja"},
                      {"use":"number","font":"b","target":"battle"}]
            """);
        var fonts = MediaContent(source).Fonts;
        string? Pick(string locale, string? control = null) => fonts.Match("dialogue", locale, control)?.Font;
        Assert.Equal("b", Pick("zh_HANT_TW"));
        Assert.Equal("b", Pick("zh_TW"));
        Assert.Equal("a", Pick("zh-Hant-HK"));
        Assert.Equal("a", Pick("en"));
        Assert.Equal("b", Pick("traditional_chinese"));
        Assert.Equal("a", Pick("zh-Hant", "dialogue.speaker"));
        Assert.Equal("b", Pick("zh-Hans", "dialogue.body"));
        Assert.Equal(FontCatalog.Base, Pick("ja-JP", "dialogue.body"));
        Assert.Equal("b", fonts.Match("number", null, "battle:feedback")?.Font);
        Assert.Null(fonts.Match("skill", "en"));
    }

    [Fact]
    public void C10_OnlyTheWinningFaceAndRouteParticipateButHistoryIsRetained()
    {
        var a = Font95("jade", """
            "faces":[{"id":"ink","file":"a.ttf","fallbacks":["small"]},{"id":"small","file":"b.otf"}],
            "routes":[{"use":"title","font":"ink"},{"use":"body","font":"small"}]
            """) with { IsOfficialAddon = true };
        var b = Font95("seal", """
            "faces":[{"id":"ink","file":"c.otf","fallbacks":["builtin.readable"]}],
            "routes":[{"use":"body","font":"ink"}]
            """);
        var all = MediaContent(a, b);
        Assert.Equal(["jade", "seal"], all.Report.History("font", "ink").Select(o => o.ModId));
        Assert.Equal(["jade", "seal"], all.Report.History("fontRoute", "/body/").Select(o => o.ModId));
        Assert.Equal("seal", all.Fonts.Find("ink")!.Owner);
        Assert.Equal("jade", all.Fonts.Match("title", "zh-Hans")!.Owner);
        Assert.Equal("ink", all.Fonts.Match("body", "zh-Hans")!.Font);
        Assert.Equal(["ink", FontCatalog.Base], all.Fonts.Chain("ink"));
        Assert.Equal("jade", MediaContent(b, a).Fonts.Find("ink")!.Owner);
        Assert.Equal(["ink", "small"], MediaContent(a).Fonts.Chain("ink"));
        Assert.Empty(MediaContent().Fonts.Faces);
    }

    [Fact]
    public void C10_OrderedDiamondDeduplicatesAndBadBytesAreDiagnosed()
    {
        var mod = Font95("face", """
            "faces":[{"id":"first","file":"first.otf","fallbacks":["next","last"]},
                     {"id":"next","file":"next.ttf","fallbacks":["more"]},
                     {"id":"last","file":"last.otf","fallbacks":["more"]},
                     {"id":"more","file":"more.ttf"}]
            """);
        var dir = Directory.CreateDirectory(Path.Combine(mod.ModDirectoryPath, "assets", "fonts"));
        File.WriteAllText(Path.Combine(dir.FullName, "first.otf"), "broken font data");
        var c = MediaContent(mod);
        Assert.Equal(["first","next","more","last"], c.Fonts.Chain("first"));
        Assert.Contains("TTF", c.Fonts.Find("first")!.Problem);
        Assert.All(c.Fonts.Faces, f => Assert.Null(f.CopyBytes()));
        Assert.Contains(c.Report.Warnings, w => w.Target == "first" && w.CurrentModId == "face");
    }

    [Fact]
    public void C10_SnapshotAndPublicAliasesAreBoundToPublication()
    {
        var mod = Font95("publicink", """
            "faces":[{"id":"ink","file":"ink.ttf","expose":true}]
            """);
        var source = Path.Combine(TestProjectPaths.Host, "Resources/Fonts/Bundled/NotoSansCJKsc-Regular.otf");
        var dir = Directory.CreateDirectory(Path.Combine(mod.ModDirectoryPath, "assets", "fonts"));
        var path = Path.Combine(dir.FullName, "ink.ttf");
        File.Copy(source, path);
        var current = MediaContent(mod).BuildMediaIndex(_ => false);
        var face = current.Fonts.Find("ink")!;
        Assert.NotNull(face.Digest);
        var bytes = face.CopyBytes()!;
        bytes[0] = 0;
        File.WriteAllText(path, "damaged");
        Assert.Equal((byte)'O', face.CopyBytes()![0]);
        Assert.True(current.Fonts.IsPublic("font:ink"));
        var document = """
            {"kind":"simple","version":"1.0","scope":"game","id":"sample",
             "styles":{"title.start":{"normal":{"font":"font:ink"}}}}
            """u8.ToArray();
        new SimpleThemeImporter(ThemeScope.Game, current).Import(document, "ok");
        foreach (var other in new MediaIndex?[] { null, MediaContent().BuildMediaIndex(_ => false),
                     MediaContent(mod).BuildMediaIndex(_ => false) })
            Assert.Throws<InvalidDataException>(() => new SimpleThemeImporter(ThemeScope.Game, other).Import(document, "inactive"));
    }

    [Theory]
    [InlineData("a.ttc")]
    [InlineData("a.woff2")]
    [InlineData("../a.otf")]
    [InlineData("a/b.ttf")]
    [InlineData("C:/a.ttf")]
    [InlineData("a\\b.ttf")]
    [InlineData("res://a.otf")]
    [InlineData("a.ttF ")]
    public void C10_OnlyLeafFontFiles(string file)
    {
        var book = Font95("bad", "\"faces\":" + JsonSerializer.Serialize(new[] { new { id = "a", file } }));
        var ex = Assert.Throws<ContentLoadException>(() => MediaContent(book));
        Assert.Contains("assets/fonts", ex.Message);
    }

    [Theory]
    [InlineData("""{"faces":[]}""")]
    [InlineData("""{"actions":["start"]}""")]
    [InlineData("""{"faces":[null]}""")]
    [InlineData("""{"faces":[{"id":"a","file":"a.ttf","fallbacks":[null]}]}""")]
    [InlineData("""{"faces":[{"id":"a","file":"a.ttf","fallbacks":["a"]}]}""")]
    [InlineData("""{"faces":[{"id":"a","file":"a.ttf","fallbacks":["missing"]}]}""")]
    [InlineData("""{"faces":[{"id":"a","file":"a.ttf","fallbacks":["b","b"]}]}""")]
    [InlineData("""{"faces":[{"id":"a","file":"a.ttf"},{"id":"a","file":"b.otf"}]}""")]
    [InlineData("""{"faces":[{"id":"builtin.readable","file":"a.ttf"}]}""")]
    [InlineData("""{"faces":[{"id":"ink","file":"a.ttf","file":"b.otf"}]}""")]
    [InlineData("""{"routes":[{"use":"title","font":"absent"}]}""")]
    [InlineData("""{"routes":[{"use":"unknown","font":"builtin.readable"}]}""")]
    [InlineData("""{"routes":[{"use":"number","locale":"xxx!","font":"builtin.readable"}]}""")]
    [InlineData("""{"routes":[{"use":"skill","target":"launcher","font":"builtin.readable"}]}""")]
    [InlineData("""{"routes":[{"use":"body","locale":"zh-Hant","font":"builtin.readable"},{"use":"body","locale":"zh_HANT","font":"builtin.readable"}]}""")]
    public void C10_InvalidMetadataStopsTheCandidate(string json)
    {
        var pack = Font95("bad", json[1..^1]);
        Assert.Throws<ContentLoadException>(() => MediaContent(pack));
    }

    [Fact]
    public void C10_CrossPackOverrideCannotIntroduceALoop()
    {
        var original = Font95("first", """
            "faces":[{"id":"a","file":"a.ttf","fallbacks":["b"]},{"id":"b","file":"b.otf"}]
            """);
        var patch = Font95("later", """
            "faces":[{"id":"b","file":"c.ttf","fallbacks":["a"]}]
            """);
        var first = MediaContent(original);
        var ex = Assert.Throws<ContentLoadException>(() => MediaContent(original, patch));
        Assert.Contains("a → b → a", ex.Message);
        Assert.Equal(["a", "b"], first.Fonts.Chain("a"));
    }
}
