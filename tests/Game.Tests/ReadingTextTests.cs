using Game.Application;
using Game.Application.Mods;
using Game.Content.Loading;
using Game.Core.Definitions;
using Game.Core.Story;
using Game.Expressions;

namespace Game.Tests;

public sealed partial class ModSystemTests
{
    private const string Invitation = """
        {"id":"notice","contexts":["title","game"],"fallback":"查看请帖","parts":[
          {"value":"input_text('guest')","style":"emphasis"},{"br":true},
          {"if":"leaf:open","then":[{"term":"leaf:place:pier","text":"渡口","style":"positive"}],
           "else":[{"text":"候船","style":"warning"}]}]},
        {"id":"pierInfo","defines":"place:pier","contexts":["game","title"],"fallback":"渡口","parts":["过河处"]}
        """;

    private static ModContentInput RichPack(string rows, string conditions = """
        {"id":"open","contexts":["title","game"],"when":"state_get('leaf:active')"}
        """, ModManifest? manifest = null)
    {
        manifest ??= ReadingManifest() with
        {
            Capabilities = [new("ui.rich-text", "1.0"), new("ui.conditions", "1.0"), new("state.scoped", "1.0")]
        };
        var pack = ReadPack(conditions, manifest);
        File.WriteAllText(Path.Combine(pack.DataDirectoryPath, "reading-texts.json"), "[" + rows + "]");
        return pack;
    }

    private sealed class ReadingHost : IRuntimeHost
    {
        public List<DialogueContext> Lines { get; } = [];
        public ValueTask DialogueAsync(DialogueContext line, CancellationToken token)
        {
            Lines.Add(line);
            return ValueTask.CompletedTask;
        }
        public ValueTask<BattleOutcome> ResolveBattleAsync(BattleContext battle, CancellationToken token) =>
            throw new NotSupportedException();
        public ValueTask<int> ChooseOptionAsync(ChoiceContext choice, CancellationToken token) =>
            throw new NotSupportedException();
    }

    [Fact]
    public async Task Reading63_StoryAndTitleShareDataWithoutParsingInsertedMarkup()
    {
        var pack = RichPack(Invitation);
        WriteStory(pack.ModDirectoryPath, "invite.story", """
            # invitation
            客：@text(leaf:notice)
            客：[b]$guest$[/b]
            客：$marker$
            """);
        var session = ReadSession(pack);
        var host = new ReadingHost();
        const string name = "[url=bad]甲[/url]\r\n$MALE$[img]x[/img]";
        var values = new Dictionary<string, ExpressionValue>
        {
            ["guest"] = ExpressionValue.FromString(name), ["marker"] = ExpressionValue.FromString("@text(leaf:notice)")
        };
        var title = session.Conditions.Capture(ReadingContext.Title, values).BindText("leaf:notice");
        await new StoryService(session, host).ExecuteAsync("invitation", new StoryExecutionContext(values));
        var first = host.Lines[0];
        Assert.Equal(name.ReplaceLineEndings("\n") + "\n渡口", first.Text);
        Assert.Equal(first.Text, title.Render(ReadingLayout.Hint).PlainText);
        Assert.Equal(first.Text, first.Reading!.Render(ReadingLayout.Body).PlainText);
        var label = title.Render(ReadingLayout.Label);
        Assert.Equal(name.ReplaceLineEndings(" ") + " 渡口", label.PlainText);
        Assert.Null(label.Runs[0].Term);
        Assert.Null(label.Runs[0].Icon);
        Assert.Equal(ReadingStyle.Emphasis, label.Runs[0].Style);
        var term = Assert.IsType<ReadingTerm>(label.Runs[^1].Term);
        Assert.Equal("leaf:pierInfo", session.ContentRepository.ReadingTexts.Terms[term].Key);
        Assert.Equal("[b]" + name + "[/b]", host.Lines[1].Text);
        Assert.Null(host.Lines[1].Reading);
        Assert.Equal("@text(leaf:notice)", host.Lines[2].Text);
        Assert.Null(host.Lines[2].Reading);
    }

    [Fact]
    public void Reading63_RefreshReplacesOnlyConditionalSuffixAndExpiredFramesDropAllValues()
    {
        var session = ReadSession(RichPack(Invitation));
        session.ModState.BindPreferences(null, _ => { });
        var values = new Dictionary<string, ExpressionValue> { ["guest"] = ExpressionValue.FromString("南星") };
        IReadingText Current() => session.Conditions.Capture(ReadingContext.Title, values).BindText("leaf:notice");
        var before = Current();
        session.ModState.SetRule("leaf:active", ExpressionValue.FromBoolean(false));
        var after = Current().Render(ReadingLayout.Label);
        Assert.Equal("南星 渡口", before.Render(ReadingLayout.Label).PlainText);
        Assert.Equal("南星 候船", after.PlainText);
        Assert.Equal(ReadingStyle.Warning, after.Runs[^1].Style);
        Assert.Null(after.Runs[^1].Term);
        values.Clear();
        var missing = Current().Render(ReadingLayout.Label);
        Assert.Equal("查看请帖", missing.PlainText);
        Assert.Contains("guest", missing.Diagnostic);
        session.Retire();
        Assert.Equal("查看请帖", before.Render(ReadingLayout.Label).PlainText);
    }

    [Fact]
    public void Reading63_ConditionFailureNeverSelectsElseOrPublishesPartialLine()
    {
        var session = ReadSession(RichPack("""
            {"id":"line","contexts":["title"],"fallback":"静态","parts":["前文",
             {"if":"leaf:ready","then":["甲"],"else":["乙"]}]}
            """, """{"id":"ready","contexts":["title"],"when":"input_bool('ready')"}"""));
        var line = session.Conditions.Capture(ReadingContext.Title).BindText("leaf:line").Render(ReadingLayout.Body);
        Assert.Equal("静态", line.PlainText);
        Assert.Contains("ready", line.Diagnostic);
    }

    [Fact]
    public void Reading63_RegionalLanguageGlyphFallbackAndOptionalReferences()
    {
        var session = ReadSession(RichPack("""
            {"id":"line","contexts":["title"],"fallback":"Home","parts":[
             {"icon":"missing/art","optional":true,"text":"舟"},
             {"term":"leaf:place:unknown","optional":true,"text":"渡口"}],
             "locales":{"zh_Hant":["繁"],"zh":["简"],"en":["Boat"]}}
            """));
        var line = session.Conditions.Capture(ReadingContext.Title).BindText("leaf:line");
        Assert.Equal("繁", line.Render(ReadingLayout.Hint, "zh-HANT-TW").PlainText);
        Assert.Equal("简", line.Render(ReadingLayout.Hint, "zh_Hant", c => c != '繁').PlainText);
        Assert.Equal("Boat", line.Render(ReadingLayout.Body, "en_US").PlainText);
        var fallback = line.Render(ReadingLayout.Body, "es");
        Assert.Equal("舟渡口", fallback.PlainText);
        Assert.Null(fallback.Runs[0].Icon);
        Assert.Null(fallback.Runs[1].Term);
        Assert.Equal("Home", line.Render(ReadingLayout.Body, "zh", c => c < 128).PlainText);
    }

    [Fact]
    public void Reading63_HistoryUsesRecordedNumbersAndSkipsMissingInactiveValues()
    {
        var session = ReadSession(RichPack("""
            {"id":"balance","contexts":["history"],"fallback":"账目","parts":[
             {"if":"leaf:ok","then":[{"value":"input_number('rate')","format":"percent"},"/",
             {"value":"input_number('delta')","format":"signed"}],"else":[{"value":"input_text('other')"}]}]}
            """, """{"id":"ok","contexts":["history"],"when":"has_input('rate')"}"""));
        var args = new Dictionary<string, ExpressionValue>
        {
            ["rate"] = ExpressionValue.FromNumber(0.1234), ["delta"] = ExpressionValue.FromNumber(8.5)
        };
        var line = session.Conditions.Capture(ReadingContext.History, args).BindText("leaf:balance");
        args.Clear();
        Assert.Equal("12.34%/+8.5", line.Render(ReadingLayout.Body).PlainText);
        Assert.Equal("账目", session.Conditions.Capture(ReadingContext.Game).BindText("leaf:balance")
            .Render(ReadingLayout.Body).PlainText);
    }

    [Fact]
    public void Reading63_LayoutLimitsFallBackWithoutSplittingNames()
    {
        var session = ReadSession(RichPack(Invitation));
        ReadingLine Show(string name, ReadingLayout layout) => session.Conditions.Capture(ReadingContext.Title,
            new Dictionary<string, ExpressionValue> { ["guest"] = ExpressionValue.FromString(name) })
            .BindText("leaf:notice").Render(layout);
        var longName = new string('甲', 124) + "🌿";
        Assert.Equal("查看请帖", Show(longName, ReadingLayout.Label).PlainText);
        Assert.Equal(longName + "\n渡口", Show(longName, ReadingLayout.Body).PlainText);
        Assert.Equal("查看请帖", Show(new string('\n', 11), ReadingLayout.Hint).PlainText);
        Assert.Equal("查看请帖", Show(new string('雪', 16382), ReadingLayout.Body).PlainText);
    }

    [Theory]
    [InlineData("""{"term":"leaf:place:absent","text":"地名"}""")]
    [InlineData("""{"icon":"head/boat","text":"行舟"}""")]
    [InlineData("""{"value":"silver"}""")]
    [InlineData("""{"value":"input_text('who')","format":"percent"}""")]
    [InlineData("""{"value":"chance(1)"}""")]
    [InlineData("""{"text":"字","url":"go"}""")]
    [InlineData("""{"if":"leaf:open","then":["有"]}""")]
    [InlineData("""{"text":"字","style":"unknown"}""")]
    public void Reading63_ValidatesUnselectedTranslationAndSkippedBranch(string fragment)
    {
        var pack = RichPack($$$"""
            {"id":"bad","contexts":["title"],"fallback":"静态","parts":["正文"],
            "locales":{"en":[{"if":"leaf:open","then":["ok"],"else":[{{{fragment}}}]}]}}
            """);
        var failure = Assert.Throws<ContentLoadException>(() => MediaContent(pack));
        Assert.Contains("leaf/data/reading-texts.json[0]", failure.Message);
        Assert.Contains("leaf:bad", failure.Message);
        Assert.Contains("locales.en", failure.Message);
    }

    [Fact]
    public void Reading63_RequiredTextureChecksThePublishedIndexAndActualSource()
    {
        var pack = RichPack("""
            {"id":"boat","contexts":["title"],"fallback":"船","parts":[{"icon":"head/boat","text":"舟"}]}
            """) with { EnableMediaIndex = true };
        var path = Path.Combine(pack.DataDirectoryPath, "media-index.json");
        File.WriteAllText(path, """[{"kind":"texture","key":"head/boat","required":false}]""");
        Assert.Contains("head/boat", Assert.Throws<ContentLoadException>(() => MediaContent(pack)).Message);
        File.WriteAllText(path, """[{"kind":"texture","key":"head/boat","required":true}]""");
        var content = MediaContent(pack);
        var ex = Assert.Throws<ContentLoadException>(() => content.BuildMediaIndex(_ => false));
        Assert.Contains("head/boat", ex.Message);
        Assert.Contains("media-index.json", ex.Message);
        var image = content.BuildMediaIndex(p => p.EndsWith("/head/boat.png", StringComparison.Ordinal));
        Assert.NotNull(image.Resolve(MediaAssetKind.Texture, "head/boat").Source);
    }

    [Fact]
    public async Task Reading63_UnmarkedPackagesKeepLiteralDialogueAndCannotBorrowTheFeature()
    {
        var plain = ReadPack("");
        WriteStory(plain.ModDirectoryPath, "legacy.story", "# pass_through\n旁白：@text(leaf:missing)");
        var host = new ReadingHost();
        await new StoryService(ReadSession(plain), host).ExecuteAsync("pass_through");
        var only = Assert.Single(host.Lines);
        Assert.Equal("@text(leaf:missing)", only.Text);
        Assert.Null(only.Reading);
        var dynamicPack = RichPack(Invitation);
        File.Delete(Path.Combine(dynamicPack.DataDirectoryPath, "conditions.json"));
        var gated = dynamicPack with { ConditionSource = dynamicPack.ConditionSource! with { Required = false } };
        Assert.Contains("ui.conditions", Assert.Throws<ContentLoadException>(() => MediaContent(gated)).Message);
    }

    [Fact]
    public void Reading63_RejectsCollidingLanguagesTermsAndUnsafeFallback()
    {
        foreach (var rows in new[]
        {
            """{"id":"a","contexts":["title"],"fallback":"短","parts":["甲"],"locales":{"zh_CN":["甲"],"ZH-cn":["乙"]}}""",
            """{"id":"a","contexts":["title"],"fallback":"短\n行","parts":["甲"]}""",
            Invitation + """,{"id":"clash","defines":"place:pier","contexts":["game"],"fallback":"甲","parts":["乙"]}"""
        })
            Assert.Throws<ContentLoadException>(() => MediaContent(RichPack(rows)));
    }

    private static ModContentInput LanguageRichPack(string rows, string languageFile, string translatedFile = "")
    {
        var manifest = ReadingManifest() with
        {
            Capabilities = [new("ui.rich-text", "1.0"), new("ui.conditions", "1.0"),
                new("text.templates", "1.0"), new("state.scoped", "1.0"), new("text.languages", "1.0")]
        };
        var pack = RichPack(rows, """{"id":"open","contexts":["title","game"],"when":"state_get('leaf:active')"}""", manifest)
            with { EnableLanguages = true, EnableTextTemplates = true, ModVersion = "1" };
        var language = Path.Combine(pack.ModDirectoryPath, "language");
        Directory.CreateDirectory(Path.Combine(language, "zh-Hans"));
        var files = new List<string> { "zh-Hans/reading.yml" };
        if (!string.IsNullOrEmpty(translatedFile))
        {
            files.Add("en/reading.yml");
            Directory.CreateDirectory(Path.Combine(language, "en"));
            File.WriteAllText(Path.Combine(language, "en", "reading.yml"), translatedFile);
        }
        File.WriteAllText(Path.Combine(language, "manifest.json"),
            System.Text.Json.JsonSerializer.Serialize(new
            {
                format = 1, target = "leaf", version = "1", defaultLanguage = "zh-Hans", files
            }));
        File.WriteAllText(Path.Combine(language, "zh-Hans", "reading.yml"), languageFile);
        return pack;
    }

    [Fact]
    public void Reading80_ExternalAndInlineLanguagesTranslateOnlyTextKeepRichStructure()
    {
        var pack = LanguageRichPack("""
            {"id":"safe","contexts":["title"],"fallback":"查看请帖","parts":[
             {"text":"人物：","style":"emphasis","languageKey":"notice.person","locales":{"fr":"Personne: "}},
             {"if":"leaf:open","then":[{"term":"leaf:place:pier","text":"渡口","style":"positive","languageKey":"notice.place"}],
              "else":[{"text":"候船","style":"warning"}]}]},
            {"id":"pierInfo","defines":"place:pier","contexts":["title"],"fallback":"渡口","parts":["过河处"]}
            """, "notice.person: \"人物：\"\nnotice.place: \"渡口\"",
            "notice.person: \"Person: \"\nnotice.place: \"Riverside\"");
        var session = ReadSession(pack);
        var line = session.Conditions.Capture(ReadingContext.Title)
            .BindText("leaf:safe").Render(ReadingLayout.Body, "en");
        Assert.Equal("Person: Riverside", line.PlainText);
        Assert.Equal(ReadingStyle.Emphasis, line.Runs[0].Style);
        Assert.Equal("leaf:pierInfo", session.ContentRepository.ReadingTexts.Terms[line.Runs[^1].Term!].Key);
        Assert.Equal("Personne: 渡口", session.Conditions.Capture(ReadingContext.Title)
            .BindText("leaf:safe").Render(ReadingLayout.Body, "fr-FR").PlainText);
    }

    [Fact]
    public void Reading80_ExternalCandidatesWithNewReadsOrChangedMarkupAreRejectedAndLiteralInputStaysLiteral()
    {
        var pack = LanguageRichPack("""
            {"id":"safe","contexts":["title"],"fallback":"静态","parts":[
             {"value":"input_text('guest')"},{"text":" 固定","languageKey":"notice.fixed"}]}
            """, "notice.fixed: \" 固定\"", "notice.fixed: \" Changed\"");
        var line = ReadSession(pack).Conditions.Capture(ReadingContext.Title,
            new Dictionary<string, ExpressionValue> { ["guest"] = ExpressionValue.FromString("@text(leaf:evil) {silver}") })
            .BindText("leaf:safe").Render(ReadingLayout.Body, "en");
        Assert.Equal("@text(leaf:evil) {silver} Changed", line.PlainText);

        var badRead = LanguageRichPack("""
            {"id":"bad","contexts":["title"],"fallback":"静态","parts":[{"text":"原文","languageKey":"notice.fixed"}]}
            """, "notice.fixed: \"原文\"", "notice.fixed: \"{value:input_text('secret')}\"");
        Assert.Throws<ContentLoadException>(() => MediaContent(badRead));

        var changedTerm = LanguageRichPack("""
            {"id":"safe","contexts":["title"],"fallback":"静态","parts":[
             {"term":"leaf:place:pier","text":"渡口","languageKey":"notice.place"}]},
            {"id":"pierInfo","defines":"place:pier","contexts":["title"],"fallback":"渡口","parts":["安全"]}
            """, "notice.place: \"渡口\"", "notice.place: \"Riverside\"");
        File.WriteAllText(Path.Combine(changedTerm.DataDirectoryPath, "reading-texts.json"), "[" +
            File.ReadAllText(Path.Combine(changedTerm.DataDirectoryPath, "reading-texts.json"))
                .Replace("leaf:place:pier", "leaf:place:evil", StringComparison.Ordinal) + "]");
        Assert.Throws<ContentLoadException>(() => MediaContent(changedTerm));

        var changedCondition = LanguageRichPack("""
            {"id":"conditional","contexts":["title"],"fallback":"静态","parts":[
             {"if":"leaf:open","then":["开"],"else":["闭"]}]}
            """, "condition: \"原文\"", "condition: \"{if:leaf:hidden}\"");
        File.WriteAllText(Path.Combine(changedCondition.DataDirectoryPath, "reading-texts.json"), "[" +
            File.ReadAllText(Path.Combine(changedCondition.DataDirectoryPath, "reading-texts.json"))
                .Replace("\"parts\":[{\"if\":\"leaf:open\",\"then\":[\"开\"],\"else\":[\"闭\"]}]",
                    "\"parts\":[\"原文\"],\"locales\":{\"en\":[{\"if\":\"leaf:hidden\",\"then\":[\"open\"],\"else\":[\"closed\"]}]}", StringComparison.Ordinal) + "]");
        Assert.Throws<ContentLoadException>(() => MediaContent(changedCondition));
    }

    [Fact]
    public void Reading80_TranslatedRichTextReordersAndFormatsOnlyDeclaredTypedReads()
    {
        var pack = LanguageRichPack("""
            {"id":"typed","contexts":["title"],"fallback":"数量","parts":[
             {"translate":"获得 {quantity} 件","languageKey":"typed.count","values":{"quantity":"input_number('count')"},"style":"emphasis"}]}
            """, "typed.count: \"获得 {quantity} 件\"", "typed.count: \"{quantity} items earned\"");
        var frame = ReadSession(pack).Conditions.Capture(ReadingContext.Title,
            new Dictionary<string, ExpressionValue> { ["count"] = ExpressionValue.FromNumber(2) });
        Assert.Equal("2 items earned", frame.BindText("leaf:typed").Render(ReadingLayout.Body, "en").PlainText);

        var changed = LanguageRichPack("""
            {"id":"typed","contexts":["title"],"fallback":"数量","parts":[
             {"translate":"获得 {quantity} 件","languageKey":"typed.count","values":{"quantity":"input_number('count')"},"style":"emphasis"}]}
            """, "typed.count: \"获得 {quantity} 件\"", "typed.count: \"{quantity:plural|one=One item|other=# items}\"");
        frame = ReadSession(changed).Conditions.Capture(ReadingContext.Title,
            new Dictionary<string, ExpressionValue> { ["count"] = ExpressionValue.FromNumber(2) });
        Assert.Equal("2 items", frame.BindText("leaf:typed").Render(ReadingLayout.Body, "en").PlainText);

        var inline = LanguageRichPack("""
            {"id":"typed","contexts":["title"],"fallback":"数量","parts":[
             {"translate":"获得 {quantity} 件","languageKey":"typed.count","locales":{"fr":"{quantity} objets reçus"},"values":{"quantity":"input_number('count')"}}]}
            """, "typed.count: \"获得 {quantity} 件\"");
        frame = ReadSession(inline).Conditions.Capture(ReadingContext.Title,
            new Dictionary<string, ExpressionValue> { ["count"] = ExpressionValue.FromNumber(2) });
        Assert.Equal("2 objets reçus", frame.BindText("leaf:typed").Render(ReadingLayout.Body, "fr").PlainText);
    }

    [Fact]
    public void Reading80_RejectsUnauthorizedReadsAndPreservesStyleAndMotion()
    {
        var pack = LanguageRichPack("""
            {"id":"typed","contexts":["title"],"fallback":"数量","parts":[
             {"translate":"获得 {quantity} 件","languageKey":"typed.count","values":{"quantity":"input_number('count')"},"style":"emphasis","motion":"fade"}]}
            """, "typed.count: \"获得 {quantity} 件\"", "typed.count: \"获得 {secret} 件\"");
        Assert.Throws<ContentLoadException>(() => MediaContent(pack));

        var changedMarkup = LanguageRichPack("""
            {"id":"typed","contexts":["title"],"fallback":"数量","parts":[
             {"translate":"获得 {quantity} 件","languageKey":"typed.count","values":{"quantity":"input_number('count')"},"style":"emphasis","motion":"fade"}]}
            """, "typed.count: \"获得 {quantity} 件\"", "typed.count: \"获得 {quantity} 件\"");
        File.WriteAllText(Path.Combine(changedMarkup.DataDirectoryPath, "reading-texts.json"), "[" +
            File.ReadAllText(Path.Combine(changedMarkup.DataDirectoryPath, "reading-texts.json"))
                .Replace("\"style\":\"emphasis\"", "\"style\":\"warning\"", StringComparison.Ordinal) + "]");
        Assert.Throws<ContentLoadException>(() => MediaContent(changedMarkup));
    }

    [Fact]
    public void Reading63_CapabilityDependencyAndContextGateForeignTermsAndDialogue()
    {
        var own = RichPack(Invitation);
        var other = ReadingManifest() with { Id = "ink", States = [], Capabilities = [new("ui.rich-text", "1.0")] };
        var reader = RichPack("""
            {"id":"notice","contexts":["game"],"fallback":"地名","parts":[{"term":"leaf:place:pier","text":"渡口"}]}
            """, "", other);
        File.Delete(Path.Combine(reader.DataDirectoryPath, "conditions.json"));
        Assert.Throws<ContentLoadException>(() => MediaContent(own, reader));
        WriteStory(reader.ModDirectoryPath, "guest.story", "# visit\n旁白：@text(leaf:notice)");
        var valid = reader with { ConditionSource = ModStateDeclaration.ReadingSource(other with { Dependencies = ["leaf"] }) };
        Assert.Equal(3, MediaContent(own, valid).Repository.ReadingTexts.Entries.Count);
        var optional = other with { Capabilities = [new("ui.rich-text", "1.0", true)] };
        Assert.Throws<ContentLoadException>(() => MediaContent(own,
            valid with { ConditionSource = ModStateDeclaration.ReadingSource(optional) }));
        WriteStory(reader.ModDirectoryPath, "guest.story", "# visit\n旁白：@text(leaf:unknown)");
        Assert.Contains("leaf:unknown", Assert.Throws<ContentLoadException>(() => MediaContent(own, valid)).Message);
    }
}
