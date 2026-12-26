using Game.Application;
using Game.Application.Mods;
using Game.Content.Loading;
using Game.Core.Definitions;
using Game.Expressions;
using Game.Presentation.Reading;

namespace Game.Tests;

public sealed partial class ModSystemTests
{
    private static ModManifest InkManifest(string version = "1.2") => ReadingManifest() with
    {
        Capabilities = [new("ui.rich-text", version), new("ui.conditions", "1.0"), new("ui.fonts", "1.0"),
            new("state.scoped", "1.0"), new("ui.inspection", "1.0"), new("ui.text-motion", "1.0")]
    };

    private static ModContentInput InkPack(string parts, string version = "1.2") =>
        RichPack("""{"id":"line","contexts":["game"],"fallback":"?","parts":[""" + parts + "]}",
            manifest: InkManifest(version)) with { EnableFonts = true };

    private static IReadingText InkBinding(ModContentInput pack) =>
        ReadSession(pack).Conditions.Capture(ReadingContext.Game).BindText("leaf:line");

    [Theory]
    [InlineData("1.0")]
    [InlineData("1.1")]
    public void C11_EarlierPackagesKeepPlainTextButCannotAssumeTypography(string version)
    {
        Assert.Equal("旧文", InkBinding(InkPack("\"旧文\"", version)).Render(ReadingLayout.Body).PlainText);
        var error = Assert.Throws<ContentLoadException>(() => MediaContent(InkPack(
            """{"text":"印","typography":{"size":18}}""", version)));
        Assert.Contains("1.2", error.Message);
    }

    [Theory]
    [InlineData("null")]
    [InlineData("{}")]
    [InlineData("""{"font":null}""")]
    [InlineData("""{"font":"../font.ttf"}""")]
    [InlineData("""{"size":11}""")]
    [InlineData("""{"size":97}""")]
    [InlineData("""{"size":20,"scale":1.5}""")]
    [InlineData("""{"scale":0.49}""")]
    [InlineData("""{"scale":2.01}""")]
    [InlineData("""{"spacing":-1}""")]
    [InlineData("""{"spacing":13}""")]
    [InlineData("""{"color":"#ffaa0g"}""")]
    [InlineData("""{"gradient":"#123456"}""")]
    [InlineData("""{"color":"#AABBCC","gradient":"#1234"}""")]
    [InlineData("""{"outline":{"color":"#123456","width":0}}""")]
    [InlineData("""{"outline":{"color":"#123456","width":7}}""")]
    [InlineData("""{"outline":{"color":"#123456","width":2,"blur":1}}""")]
    [InlineData("""{"shadow":{"color":"#123456","x":0,"y":0}}""")]
    [InlineData("""{"shadow":{"color":"#123456","x":-7,"y":1}}""")]
    [InlineData("""{"shadow":{"color":"#123456","y":1}}""")]
    [InlineData("""{"script":"test"}""")]
    public void C11_BadStylesFailAtAssembly(string style)
    {
        var pack = InkPack("""{"text":"序","typography":""" + style + "}");
        var error = Assert.Throws<ContentLoadException>(() => MediaContent(pack));
        Assert.Contains("typography", error.Message);
    }

    [Fact]
    public void C11_DuplicateSizeIsRejectedBeforePartCompilation()
    {
        var pack = InkPack("""{"text":"印","typography":{"size":20,"size":32}}""");
        var error = Assert.Throws<ContentLoadException>(() => MediaContent(pack));
        Assert.IsType<System.Text.Json.JsonException>(error.InnerException);
        Assert.Contains("parts", error.Message);
        Assert.Contains("size", error.Message);
    }

    [Fact]
    public void C11_FontReferencesCheckTheDeclaringPackageAndDirectDependencies()
    {
        var fonts = Font95("brush", """
            "faces":[{"id":"pen","file":"pen.otf"}]
            """);
        var pack = InkPack("""{"text":"行","typography":{"font":"pen"}}""");
        Assert.Throws<ContentLoadException>(() => MediaContent(fonts, pack));
        pack = pack with { ConditionSource = pack.ConditionSource! with { Dependencies = ["brush"] } };
        var content = MediaContent(fonts, pack);
        Assert.Equal("pen", content.Repository.ReadingTexts.Entries["leaf:line"].Lines[""][0].Typography!.Font);
        var builtin = InkPack("""{"text":"行","typography":{"font":"builtin.readable"}}""");
        Assert.Throws<ContentLoadException>(() => MediaContent(builtin with { EnableFonts = false }));
    }

    [Fact]
    public void C11_ConditionsValuesAndTermsKeepTheirOwnStyles()
    {
        var pack = RichPack("""
            {"id":"line","contexts":["game"],"fallback":"问路","parts":[
              {"value":"input_text('who')","typography":{"spacing":12,"color":"#12aFc9"}},
              {"if":"leaf:open","then":[{"term":"leaf:place:pier","text":"渡口","motion":"fade",
               "typography":{"scale":1.4,"color":"#FFCE72","gradient":"#EECC68",
                "outline":{"color":"#000000","width":6},"shadow":{"color":"#774422","x":-6,"y":6}}}],"else":["归"]},
              "。"]},
            {"id":"info","defines":"place:pier","contexts":["game"],"fallback":"舟","parts":["江边"]}
            """, manifest: InkManifest());
        var session = ReadSession(pack);
        var inputs = new Dictionary<string, ExpressionValue> { ["who"] = ExpressionValue.FromString("[b]舟[/b]") };
        ReadingLine Read() => session.Conditions.Capture(ReadingContext.Game, inputs)
            .BindText("leaf:line").Render(ReadingLayout.Body);
        var line = Read();
        Assert.Equal("[b]舟[/b]渡口。", line.PlainText);
        Assert.Equal(12, line.Runs[0].Typography!.Spacing);
        var term = line.Runs[1];
        Assert.Equal("pier", term.Term!.Key);
        Assert.NotNull(term.Inspection);
        Assert.Equal(GlyphMotion.Fade, term.Motion);
        Assert.Equal(new ReadingType(Scale: 1.4, Color: "#FFCE72", Gradient: "#EECC68",
            Outline: new("#000000", 6), Shadow: new("#774422", -6, 6)), term.Typography);
        Assert.Null(line.Runs[2].Typography);
        session.ModState.BindPreferences(null, _ => { });
        session.ModState.SetRule("leaf:active", ExpressionValue.FromBoolean(false));
        Assert.Null(Read().Runs[1].Typography);
    }

    [Fact]
    public void C11_OnlyTheRequestedFaceDecidesIfItsFragmentCanBeRead()
    {
        var text = InkBinding(InkPack("""
            {"text":"啟","typography":{"font":"builtin.readable"}},"程"
            """));
        var good = text.Render(ReadingLayout.Body, "zh-Hant", c => c == '程',
            (face, c) => face == "builtin.readable" && c == '啟');
        Assert.Equal("啟程", good.PlainText);
        var missing = text.Render(ReadingLayout.Body, "zh-Hant", _ => true, (_, _) => false);
        Assert.Equal("?", missing.PlainText);
        Assert.NotNull(missing.Diagnostic);
        Assert.Equal("啟程", text.Render(ReadingLayout.Body, "zh-Hant", _ => true).PlainText);
    }

    [Fact]
    public void C11_IconHasABoxOrSizedAlternativeButNoFontOverride()
    {
        var line = InkBinding(InkPack("""
            {"icon":"art/missing","optional":true,"text":"印","typography":{"size":37}}
            """)).Render(ReadingLayout.Label);
        Assert.Equal("印", line.PlainText);
        Assert.Null(line.Runs[0].Icon);
        Assert.Equal(37, line.Runs[0].Typography!.Size);
        Assert.Throws<ContentLoadException>(() => MediaContent(InkPack("""
            {"icon":"art/missing","optional":true,"text":"印","typography":{"spacing":1}}
            """)));
    }

    [Fact]
    public void C12_ClustersFollowFirstFaceMotionAndTermWithoutChangingTheSource()
    {
        var word = new ReadingRun("e", Term: new("leaf", "place", "pier"), Motion: GlyphMotion.Fade)
            { Typography = new("pen") };
        ReadingRun[] runs = [word, new("\u0301"), new("𠮷👩"), new("\u200D"), new("🔬!"), new("印章", Icon: "stamp"), new("终")];
        var whole = ReadingLine.WholeClusters(runs);
        Assert.Equal(word with { Text = "e\u0301" }, whole[0]);
        Assert.Equal("𠮷👩‍🔬", whole[1].Text);
        Assert.Equal("!", whole[2].Text);
        Assert.Equal("e", word.Text);
        var line = new ReadingLine(ReadingLayout.Body, whole, "");
        var pos = new ReadingPositions(line);
        Assert.Equal(9, pos.Length);
        Assert.Equal(6, pos.Count(0, pos.Length));
        Assert.Equal(0, pos.Boundary(1));
        Assert.Equal(3, pos.Boundary(5));
        Assert.Equal(6, pos.Reveal(0, 3));
        Assert.Equal(pos.Progress(3), pos.Progress(5));
        Assert.Equal(1, pos.Progress(8));
        Assert.Equal("e\u0301𠮷👩‍🔬!印章", ReadingPositions.ReadPrefix(line, 8));
        var rhythm = new DialogueRhythm(pos, false);
        rhythm.Begin(0, pos.Length, 10, true);
        rhythm.Advance(.01);
        Assert.Equal(2, rhythm.Visible);
        rhythm.Advance(.30);
        Assert.Equal(6, rhythm.Visible);
        rhythm.Finish();
        Assert.Equal(pos.Length, rhythm.Visible);
    }

    [Fact]
    public void C12_SizesRespectInheritanceRoundingAndBounds()
    {
        Assert.Equal(35, ReadingPositions.PointSize(new(Spacing: 2), 35));
        Assert.Equal(37, ReadingPositions.PointSize(new(Size: 37), 60));
        Assert.Equal(49, ReadingPositions.PointSize(new(Scale: 1.4), 35));
        Assert.Equal(13, ReadingPositions.PointSize(new(Scale: .5), 25));
        Assert.Equal(12, ReadingPositions.PointSize(new(Scale: .5), 20));
        Assert.Equal(96, ReadingPositions.PointSize(new(Scale: 2), 60));
    }

    [Fact]
    public void C12_InlineTranslationsCannotSwapAdjacentFontsOrSizes()
    {
        var pack = LanguageRichPack("""
            {"id":"line","contexts":["game"],"fallback":"?","parts":[
              {"text":"甲","typography":{"size":24}},{"text":"乙","typography":{"size":36}}],
              "locales":{"en":[{"text":"A","typography":{"size":36}},{"text":"B","typography":{"size":24}}]}}
            """, "unused: \"备用\"");
        pack = pack with { ConditionSource = pack.ConditionSource! with { Typography = true } };
        var error = Assert.Throws<ContentLoadException>(() => MediaContent(pack));
        Assert.Contains("片段排版样式", error.Message);
    }

    [Fact]
    public void C12_TranslationsChangeWordsAndPreserveTypography()
    {
        const string source = """
            {"id":"line","contexts":["game"],"fallback":"?","parts":[
            {"translate":"获得 {n} 件","values":{"n":"input_number('n')"},"languageKey":"gain.count",
             "typography":{"size":25,"color":"#FF0000"}},
            {"term":"leaf:place:unknown","text":"渡口","optional":true,"languageKey":"label.name",
             "typography":{"size":20}}]}
            """;
        var pack = LanguageRichPack(source, "gain.count: \"获得 {n} 件\"\nlabel.name: \"渡口\"",
            "gain.count: \"{n} items\"\nlabel.name: \"Pier\"");
        pack = pack with { ConditionSource = pack.ConditionSource! with { Typography = true } };
        var bound = ReadSession(pack).Conditions.Capture(ReadingContext.Game,
            new Dictionary<string, ExpressionValue> { ["n"] = ExpressionValue.FromNumber(3) }).BindText("leaf:line");
        var line = bound.Render(ReadingLayout.Body, "en");
        Assert.Equal("3 itemsPier", line.PlainText);
        Assert.Equal(25, line.Runs[0].Typography!.Size);
        Assert.Equal(20, line.Runs[1].Typography!.Size);
        Assert.Null(line.Runs[1].Term);
        File.WriteAllText(Path.Combine(pack.DataDirectoryPath, "reading-texts.json"), """
            [{"id":"line","contexts":["game"],"fallback":"?","parts":[{"text":"甲","typography":{"size":25}}],
              "locales":{"en":[{"text":"A","typography":{"size":60}}]}}]
            """);
        var error = Assert.Throws<ContentLoadException>(() => MediaContent(pack));
        Assert.Contains("样式", error.Message);
    }
}
