using Game.Application.Formatters;
using Game.Content.Loading;
using Game.Core.Battle;
using Game.Core.Definitions;
using Game.Core.Model;

namespace Game.Tests;

public sealed partial class ModSystemTests
{
    private sealed class Text80Catalog(string english) : ILanguageCatalog
    {
        public LanguageResolution Resolve(string target, string key, string language, string? original = null,
            IReadOnlyDictionary<string, string>? inline = null, LanguageSlot? slot = null,
            Func<string, bool>? accepts = null)
        {
            string? value = language.StartsWith("en", StringComparison.Ordinal) ? english : original;
            var source = value == null ? LanguageValueSource.Unavailable : LanguageValueSource.Translation;
            var attempt = new LanguageAttempt("test", "1", language, source, null, null,
                value == null ? "缺译" : "命中");
            if (value != null && accepts != null && !accepts(value)) value = null;
            return new(target, key, value, value == null ? null : attempt, [attempt]);
        }
    }

    private static ModContentInput Notes(string id, string json)
    {
        var pack = MediaPack(id);
        File.WriteAllText(Path.Combine(pack.DataDirectoryPath, "text-templates.json"), json);
        return pack with { EnableTextTemplates = true };
    }

    private const string Line = """{"slot":"external","id":"basic_attack","text":"{name} {cost}"}""";

    [Fact]
    public void Text53_PerPackPermissionAndWholeReplacementAreIsolated()
    {
        var a = Notes("a", "[" + Line + "]");
        var b = Notes("b", """[{"slot":"external","id":"basic_attack","text":"B"}]""");
        Assert.Contains("text.templates", Assert.Throws<ContentLoadException>(() =>
            MediaContent(a, b with { EnableTextTemplates = false })).Message);
        var loaded = MediaContent(a, b);
        Assert.Single(loaded.Report.Warnings);
        Assert.Equal(["a","b"], loaded.Report.History("text", "external:basic_attack").Select(h => h.ModId));
        Assert.Equal("B", loaded.Repository.Texts.Find(TextSlot.External, "basic_attack")!.Render("", _ => null));
        Assert.Equal("A —", MediaContent(a).Repository.Texts.Find(TextSlot.External, "basic_attack")!
            .Render("", k => k == "name" ? "A" : null));
        Assert.Null(MediaContent().Repository.Texts.Find(TextSlot.External, "basic_attack"));
    }

    [Theory]
    [InlineData(Line + "," + Line)]
    [InlineData("""{"slot":"external","id":"basic_attack","text":"{available}"}""")]
    [InlineData("""{"slot":"external","id":"basic_attack","text":"{stat.0}"}""")]
    [InlineData("""{"slot":"external","id":"basic_attack","text":"{stat.Bili","extra":0}""")]
    [InlineData("""{"slot":"external","id":"basic_attack","text":"{hp}","guard":"x"}""")]
    [InlineData("""{"slot":"talent","id":"basic_attack","text":"a"}""")]
    [InlineData("""{"slot":"external","id":"absent","text":"a"}""")]
    [InlineData("""{"slot":"forecast","id":"basic_attack","text":"{cost}"}""")]
    [InlineData("""{"slot":"external","id":"basic_attack","text":"{name}","text":"X"}""")]
    [InlineData("""{"slot":"external","id":"basic_attack","text":"{available|{hp}|b}"}""")]
    [InlineData("""{"slot":"external","id":"basic_attack","text":"x","locales":{"en":"{loop}"}}""")]
    [InlineData("""{"slot":"external","id":"basic_attack","text":"x","locales":{"en-us":"a","EN_US":"b"}}""")]
    public void Text53_InvalidPackFailsBeforePublish(string body)
    {
        var error = Assert.Throws<ContentLoadException>(() => MediaContent(Notes("a", "[" + body + "]")));
        Assert.Contains("text-templates.json", error.Message);
    }

    [Fact]
    public void Text53_AdjacentNamesStayLiteralAndFallbackChecksUnicodeScalars()
    {
        var text = new RuleText(TextSlot.Talent, "x", "{name}{owner} {hp}", new Dictionary<string, string>
        {
            ["fr"] = "base {name}{owner} {hp}",
            ["en_US"] = "𠀀{hp}"
        });
        object? Read(string key) => key switch { "name" => "[b]{hp}", "owner" => "{owner}", _ => 9 };
        Assert.Equal("𠀀9", text.Render("en-US", Read, c => c == 0x20000 || c < 128));
        Assert.Equal("[b]{hp}{owner} 9", text.Render("en_US", Read, c => c < 128));
        Assert.Equal("[b]{hp}{owner} 9", text.Render("en-US", Read, c => c != 'a' && c < 128));
        Assert.Null(text.Render("zh", Read, _ => false));
        Assert.Equal("[b]{hp}{owner} 9", text.Render("en", Read, c => c != ' '));
        Assert.Throws<FormatException>(() => new RuleText(TextSlot.External, "x", new string('x', 1025)));
        Assert.Throws<FormatException>(() => new RuleText(TextSlot.External, "x", string.Concat(Enumerable.Repeat("{hp}",49))));
        Assert.Throws<FormatException>(() => new RuleText(TextSlot.External, "x", "{hp"));
    }

    [Fact]
    public void Text80_TranslationsCanReorderTypedArgumentsAndChooseQuantityForms()
    {
        var text = new RuleText(TextSlot.External, "basic_attack",
            "{name} 使用 {quantity:plural|=0=无招|=1=一招|other=# 招}",
            new Dictionary<string, string>
            {
                ["en"] = "{quantity:plural|=0=No attacks|one=One attack|other=# attacks} by {name}"
            });
        object? Read(string key) => key switch { "name" => "[b]$MALE${cost}", "quantity" => 1, _ => null };
        Assert.Equal("One attack by [b]$MALE${cost}", text.Render("en", Read));
        Assert.Equal("[b]$MALE${cost} 使用 一招", text.Render("zh-Hans", Read));
        Assert.Equal("[b]$MALE${cost} 使用 一招", text.Render("", Read));
    }

    [Fact]
    public void Text80_TranslationCanAddOrSimplifyPluralGrammarWithoutChangingValueIdentity()
    {
        var translatedPlural = new RuleText(TextSlot.External, "basic_attack", "{quantity} 次攻击",
            binding: new(new Text80Catalog("{quantity:plural|one=One attack|other=# attacks}"), new("text", "external:basic_attack"), "test", "basic_attack", "{quantity} 次攻击", null,
                ["{quantity:plural|one=One attack|other=# attacks}"]));
        Assert.Equal("One attack", translatedPlural.Render("en", key => key == "quantity" ? 1 : null));
        Assert.Equal("2 attacks", translatedPlural.Render("en", key => key == "quantity" ? 2 : null));

        var simplified = new RuleText(TextSlot.External, "basic_attack",
            "{quantity:plural|one=一招|other=# 招}",
            binding: new(new Text80Catalog("{quantity} attacks"), new("text", "external:basic_attack"), "test", "basic_attack",
                "{quantity:plural|one=一招|other=# 招}", null, ["{quantity} attacks"]));
        Assert.Equal("2 attacks", simplified.Render("en", key => key == "quantity" ? 2 : null));
    }

    [Theory]
    [InlineData("male", "He studies.")]
    [InlineData("female", "She studies.")]
    [InlineData("neutral", "They study.")]
    [InlineData("eunuch", "They study.")]
    [InlineData(null, "They study.")]
    public void Text80_GenderFormsUseKnownPronounsAndNeutralFallback(string? gender, string expected)
    {
        var text = new RuleText(TextSlot.External, "basic_attack", "{owner} 修習",
            binding: new(new Text80Catalog("{gender:select|male=He studies.|female=She studies.|neutral=They study.|eunuch=They study.|other=They study.}"),
                new("text", "external:basic_attack"), "test", "basic_attack", "{owner} 修習", null,
                ["{gender:select|male=He studies.|female=She studies.|neutral=They study.|eunuch=They study.|other=They study.}"]));
        Assert.Equal(expected, text.Render("en", key => key == "gender" ? gender : "name"));
    }

    [Fact]
    public void Text80_LanguagePackAcceptsOwnerToGenderChoiceAndRejectsExtraReads()
    {
        string root = Path.Combine(Path.GetTempPath(), "jyxr-language-text80-" + Guid.NewGuid().ToString("N"));
        string language = Path.Combine(root, "language");
        Directory.CreateDirectory(Path.Combine(language, "zh-Hans"));
        Directory.CreateDirectory(Path.Combine(language, "en"));
        try
        {
            File.WriteAllText(Path.Combine(language, "manifest.json"),
                """{"format":1,"target":"sample","version":"1","defaultLanguage":"zh-Hans","files":["zh-Hans/text.yml","en/text.yml"]}""");
            File.WriteAllText(Path.Combine(language, "zh-Hans", "text.yml"), "greeting: \"{owner} 修习\"\n");
            File.WriteAllText(Path.Combine(language, "en", "text.yml"),
                "greeting: \"{gender:select|male=He studies.|female=She studies.|neutral=They study.|other=They study.}\"\n");

            var pack = LanguagePackLoader.Read("sample", root);
            Assert.Equal("{gender:select|male=He studies.|female=She studies.|neutral=They study.|other=They study.}",
                pack.Entries[("en", "greeting")].Value);

            File.WriteAllText(Path.Combine(language, "en", "text.yml"),
                "greeting: \"{name} {gender:select|male=he|other=they}\"\n");
            var error = Assert.Throws<ContentLoadException>(() => LanguagePackLoader.Read("sample", root));
            Assert.Contains("变量、标签或引用与默认文案不符", error.Message);

            File.WriteAllText(Path.Combine(language, "zh-Hans", "text.yml"), "greeting: \"{name} 修习\"\n");
            File.WriteAllText(Path.Combine(language, "en", "text.yml"),
                "greeting: \"{gender:select|male=He studies.|female=She studies.|neutral=They study.|other=They study.}\"\n");
            Assert.Throws<ContentLoadException>(() => LanguagePackLoader.Read("sample", root));

            File.WriteAllText(Path.Combine(language, "zh-Hans", "text.yml"), "greeting: \"{quantity:percent}\"\n");
            File.WriteAllText(Path.Combine(language, "en", "text.yml"), "greeting: \"{quantity:plural|one=One|other=#}\"\n");
            Assert.Throws<ContentLoadException>(() => LanguagePackLoader.Read("sample", root));
            File.WriteAllText(Path.Combine(language, "en", "text.yml"), "greeting: \"{quantity:signed}\"\n");
            Assert.Throws<ContentLoadException>(() => LanguagePackLoader.Read("sample", root));
            File.WriteAllText(Path.Combine(language, "en", "text.yml"), "greeting: \"{quantity:percent}\"\n");
            Assert.Equal("{quantity:percent}", LanguagePackLoader.Read("sample", root).Entries[("en", "greeting")].Value);

            File.WriteAllText(Path.Combine(language, "zh-Hans", "text.yml"), "greeting: \"{quantity}\"\n");
            File.WriteAllText(Path.Combine(language, "en", "text.yml"),
                "greeting: \"{quantity:plural|one=One item|other=# items}\"\n");
            Assert.Equal("{quantity:plural|one=One item|other=# items}",
                LanguagePackLoader.Read("sample", root).Entries[("en", "greeting")].Value);
        }
        finally
        {
            if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void Text80_AssembledRuleTextUsesLocalizedOwnerChoice()
    {
        var pack = MediaPack("localized") with
        {
            EnableLanguages = true,
            EnableTextTemplates = true,
            ModVersion = "1"
        };
        File.WriteAllText(Path.Combine(pack.DataDirectoryPath, "text-templates.json"),
            """[{"slot":"external","id":"basic_attack","text":"{owner} 修习","languageKey":"greeting"}]""");
        var language = Path.Combine(pack.ModDirectoryPath, "language");
        Directory.CreateDirectory(Path.Combine(language, "zh-Hans"));
        Directory.CreateDirectory(Path.Combine(language, "en"));
        File.WriteAllText(Path.Combine(language, "manifest.json"),
            """{"format":1,"target":"localized","version":"1","defaultLanguage":"zh-Hans","files":["zh-Hans/text.yml","en/text.yml"]}""");
        File.WriteAllText(Path.Combine(language, "zh-Hans", "text.yml"), "greeting: \"{owner} 修习\"\n");
        File.WriteAllText(Path.Combine(language, "en", "text.yml"),
            "greeting: \"{gender:select|male=He studies.|female=She studies.|neutral=They study.|other=They study.}\"\n");

        var text = MediaContent(pack).Repository.Texts.Find(TextSlot.External, "basic_attack");
        Assert.NotNull(text);
        Assert.Equal("She studies.", text.Render("en", key => key == "gender" ? "female" : null));
    }

    [Theory]
    [InlineData("en", 0, "No attacks by name")]
    [InlineData("en", 1, "One attack by name")]
    [InlineData("en", 2, "2 attacks by name")]
    [InlineData("en", 1.5, "1.5 attacks by name")]
    public void Text80_QuantityFormsHandleZeroOneManyAndFractions(string locale, double quantity, string expected)
    {
        var locales = locale.StartsWith("en", StringComparison.Ordinal)
            ? new Dictionary<string, string> { ["en"] = "{quantity:plural|=0=No attacks|one=One attack|other=# attacks} by {name}" }
            : new Dictionary<string, string>();
        var text = new RuleText(TextSlot.External, "basic_attack",
            "{name} 使用 {quantity:plural|=0=无招|=1=一招|other=# 招}",
            locales);
        Assert.Equal(expected, text.Render(locale, key => key == "name" ? "name" : quantity));
    }

    [Fact]
    public void Text80_RegionalNumbersAndMissingValuesStayPresentationOnly()
    {
        var text = new RuleText(TextSlot.External, "basic_attack",
            "{name}: {quantity:locale0} / {quantity:localePercent}",
            new Dictionary<string, string>
            {
                ["de"] = "{quantity:localePercent} – {name} – {quantity:locale0}"
            });
        object? Read(string key) => key switch { "name" => "$MALE${silver}", "quantity" => 1234.25m, _ => null };
        Assert.Equal("123.425,000 % – $MALE${silver} – 1.234", text.Render("de-DE", Read));
        Assert.Equal("$MALE${silver}: 1,234 / 123,425.00 %", text.Render("", Read));
    }

    [Theory]
    [InlineData("{name} {cost}", "{name}")]
    [InlineData("{name}", "{name} {cost}")]
    [InlineData("{name} {cost:percent}", "{cost:0.00} {name}")]
    [InlineData("{available|Yes|No}", "{cost} {available|Yes|No}")]
    [InlineData("{quantity:plural|one=one|other=other}", "{quantity:0.00}")]
    [InlineData("{quantity:plural|one=one|other=other}", "{quantity:plural|unknown=x|other=other}")]
    [InlineData("[url=skill.wave]wave[/url]", "[url=skill.other]wave[/url]")]
    [InlineData("{below|[url=skill.wave]yes[/url]|no}", "{below|[url=skill.wave]yes[/url]|[url=skill.other]no[/url]}")]
    [InlineData("{quantity:plural|one=[url=skill.wave]one[/url]|other=# attacks}",
        "{quantity:plural|one=[url=skill.other]one[/url]|other=# attacks}")]
    public void Text80_RejectsTranslationThatChangesBindingsOrProtectedMarkup(string source, string translated)
    {
        var binding = new RuleTextBinding(new Text80Catalog(translated), new("text", "external:basic_attack"), "test", "basic_attack",
            source, null, [translated]);
        Assert.Throws<FormatException>(() => new RuleText(TextSlot.External, "basic_attack", source,
            binding: binding));
    }

    [Fact]
    public void Text80_GenderChoiceCannotReplaceMultipleOwnersOrGenericName()
    {
        const string choice = "{gender:select|male=He|female=She|neutral=They|other=They}";
        foreach (string source in new[] { "{owner} and {owner} study", "{name} studies" })
        {
            var binding = new RuleTextBinding(new Text80Catalog(choice), new("text", "external:basic_attack"),
                "test", "basic_attack", source, null, [choice]);
            Assert.Throws<FormatException>(() => new RuleText(TextSlot.External, "basic_attack", source,
                binding: binding));
        }
    }

    [Fact]
    public void Text80_PercentCannotChangeToPluralGrammar()
    {
        const string source = "{quantity:percent}";
        const string translated = "{quantity:plural|one=One|other=#}";
        var binding = new RuleTextBinding(new Text80Catalog(translated), new("text", "external:basic_attack"),
            "test", "basic_attack", source, null, [translated]);
        Assert.Throws<FormatException>(() => new RuleText(TextSlot.External, "basic_attack", source,
            binding: binding));
    }
}

public sealed partial class BattleEngineTests
{
    [Theory]
    [InlineData(30, "否", 0)]
    [InlineData(29, "是", 1)]
    public void Text53_ThresholdAndRemainingUsesFollowCommittedFacts(int hp, string below, int left)
    {
        var hook = ReedGuard();
        var talent = new TalentDefinition { Name = "守", Id = "save", Affixes = [hook] };
        var actor = StageCaster([Direct(35)], Fee(SkillChargePoint.Success));
        var target = LifeTarget(hp, 20, hook);
        var field = ReedField(actor, target);
        var engine = new BattleEngine();
        var skill = Ready(engine, field);
        var formatter = new RuleTextFormatter(new([
            new(TextSlot.Talent, talent.Id, "{hp}<{threshold} {below|是|否} {uses}/{limit} {keepHp} {turns}", hook: hook),
            new(TextSlot.Forecast, skill.Id, "{targetHp}>{targetAfterHp}")
        ]), "zh");
        string? Now() => formatter.Talent(talent, true, target.Character, target);
        Assert.Equal($"{hp}<30% {below} 1/1 1 2", Now());
        Assert.Contains("—/1", formatter.Talent(talent, false, target.Character, null));
        Assert.Null(formatter.Talent(talent, true, actor.Character, target));
        Assert.Equal($"预计：{hp}>{left}", formatter.Forecast(engine, field, skill, target.Position));
        Assert.Equal($"{hp}<30% {below} 1/1 1 2", Now());
        Assert.True(engine.CastSkill(field, actor.Id, skill, target.Position).Success);
        Assert.Equal(left, target.Hp);
        Assert.Contains($" {1-left}/1 ", Now());
    }

    [Fact]
    public void Text53_UncertainDoesNotSpendTheDraw()
    {
        var draws = new HookDraws(0.4);
        var engine = new BattleEngine(random: draws);
        var actor = StageCaster([Direct(35)], Fee(SkillChargePoint.Cast));
        var target = LifeTarget(29, 20, ReedGuard(chance: .5));
        var field = ReedField(actor, target);
        var skill = Ready(engine, field);
        var formatter = new RuleTextFormatter(new([new(TextSlot.Forecast, skill.Id, "{targetAfterHp}")]), "zh");
        Assert.Equal("预计：结果未定", formatter.Forecast(engine, field, skill, target.Position));
        Assert.Equal((0, 40, 29), (draws.Count, actor.Mp, target.Hp));
    }

    [Fact]
    public void Text53_ZeroCostAndUnlimitedAreNeitherUnknownNorExhausted()
    {
        var unit = FeeActor(Fee(SkillChargePoint.Hit) with { Limit = null }, price: 0);
        var art = unit.Character.ExternalSkills.Single();
        var state = new BattleState(new BattleGrid(6, 6), [unit, CreateUnit("e", 2, new(1, 1), maxHp: 100)]);
        var quote = FeeEngine().EvaluateSkillAvailability(state, unit.Id, art);
        var reader = new RuleTextFormatter(new([new(TextSlot.External, art.Id,
            "{cost} {limited|限|不限} {uses} {chargeAt}")]), "zh");
        Assert.Equal("0 不限 — 首次命中", reader.Skill(art, unit, quote));
        Assert.Equal("— 不限 — 首次命中", reader.Skill(art, unit, quote with { HasPrice = false }));
        Assert.Equal("不可用", RuleTextFormatter.PriceFallback(quote with { HasPrice = false }));
    }

    [Fact]
    public void Text53_QuoteAndSettlementAgreeEvenWithPowerPricing()
    {
        var actor = FeeActor(Fee(SkillChargePoint.Cast, 1) with { PowerCost = new(14.4, .99, false, 10) }, 200);
        var target = CreateUnit("e", 2, new(1, 1), maxHp: 10000);
        var engine = FeeEngine();
        var skill = actor.Character.ExternalSkills.Single();
        var state = new BattleState(new BattleGrid(6, 6), [actor, target]);
        Assert.True(engine.BeginAction(state, actor.Id).Success);
        var formatter = new RuleTextFormatter(new([new(TextSlot.External, skill.Id,
            "{cost}/{baseMp} {available|可用|禁用} {limited|限|无限} {uses} {stat.Bili}")]), "zh");
        string? Quote() => formatter.Skill(skill, actor, engine.EvaluateSkillAvailability(state, actor.Id, skill));
        Assert.Equal("140/3 可用 限 1 120", Quote());
        Assert.True(engine.CastSkill(state, actor.Id, skill, target.Position).Success);
        Assert.Equal(60, actor.Mp);
        Assert.Contains("禁用 限 0", Quote());
        Assert.Contains("—/3 — — —", formatter.Skill(skill, null, null));
    }
}
