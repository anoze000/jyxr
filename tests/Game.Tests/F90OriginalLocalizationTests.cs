using System.Text.Json.Nodes;
using Game.Application.Mods;
using Game.Content.Loading;
using Game.Core.Battle;
using Game.Core.Definitions;
using Game.Core.Definitions.Skills;
using Game.Core.Model;
using Game.Core.Model.Character;
using Game.Core.Model.Skills;

namespace Game.Tests;

public sealed partial class ModSystemTests
{
    private static ModManifest Listing90 => new("test-base", "风桥", "1", ModType.Game,
        SaveImpact.Structural, Description: "渡船记录", Dependencies: [])
    {
        NameKey = "listing.name", DescriptionKey = "listing.summary",
        Capabilities = [new(ModCapabilities.Languages, "1.1")],
    };

    // Both books cover the listing, a story line, a training tier and two effect parameters.
    internal static ModContentInput Bilingual90()
    {
        var manifest = Listing90;
        manifest.Validate();
        var input = Language85(native: true) with
        {
            ListingName = (manifest.NameKey!, manifest.Name),
            ListingDescription = (manifest.DescriptionKey!, manifest.Description!),
            ConditionSource = new ReadingConditionSource(false, [], new Dictionary<string, ReadingStateField>())
                { Languages = true, StoryLanguages = true }
        };
        void Book(string tag, string lines) =>
            File.WriteAllText(Path.Combine(input.ModDirectoryPath, "language", tag, "menu.yml"), lines);
        Book("zh-Hans", """
            listing.name: "风桥"
            listing.summary: "渡船记录"
            ferry: "船已靠岸。"
            rush: "向桥头进发！"
            heal: "回暖术"
            steps: "步子越来越稳了。"
            """);
        Book("zh-Hant", """
            listing.name: "風橋"
            listing.summary: "渡船記錄"
            ferry: "船已靠岸。"
            rush: "向橋頭進發！"
            heal: "回暖術"
            steps: "步子越來越穩了。"
            """);
        WriteStory(input.ModDirectoryPath, "test.story", "# test_story\n客：@loc(ferry)\n");
        var configPath = Path.Combine(input.DataDirectoryPath, "game-config.json");
        var config = JsonNode.Parse(File.ReadAllText(configPath))!.AsObject();
        config["lightnessTrainingRewards"] = JsonNode.Parse("""
            [{"minSeconds":5,"itemIds":["healing_potion"],
              "dialogue":{"$loc":"steps","source":"步子越来越稳了。"}}]
            """);
        File.WriteAllText(configPath, config.ToJsonString());
        var path = Path.Combine(input.DataDirectoryPath, "talents.json");
        var talents = JsonNode.Parse(File.ReadAllText(path))!.AsArray();
        talents.Add(JsonNode.Parse("""
            {"id":"rush","name":"rush","affixes":[
              {"type":"hook","timing":"BeforeDamageCalculation","effects":[
                {"type":"custom","effectId":"cloud_climbing_dragon","parameters":{
                  "chance":1,"minimumShenfaFactor":1,"maximumShenfaFactor":2,"speechChance":1,
                  "speechLines":[{"$loc":"rush","source":"向桥头进发！"}]}}
              ]}
            ]}
            """));
        talents.Add(JsonNode.Parse("""
            {"id":"warmth","name":"warmth","affixes":[
              {"type":"hook","timing":"BeforeDamageApplied","effects":[
                {"type":"custom","effectId":"eternal_spring","parameters":{
                  "enhancedTalentId":"rush","chance":1,"enhancedChance":1,"recoveryFactor":0.5,
                  "floatText":{"$loc":"heal","source":"回暖术"}}}
              ]}
            ]}
            """));
        File.WriteAllText(path, talents.ToJsonString());
        return input;
    }

    [Fact]
    public void EverySampleSlotHasBothChineseBooksAndNoImplicitEnglish()
    {
        var loaded = new JsonContentLoader().LoadModContent([Bilingual90()]);
        var repo = loaded.Repository;
        var tier = Assert.Single(loaded.Config.LightnessTrainingRewards);
        Assert.Equal("步子越來越穩了。", repo.DataTexts.For("zh-Hant").Read(tier, "dialogue", tier.Dialogue));
        var m = Listing90;
        var book = Assert.Single(repo.LanguagePacks);
        Assert.Equal("zh-Hans", book.DefaultLanguage);
        var keys = repo.DataTexts.Bindings.Select(b => b.Key)
            .Concat(repo.StorySegments.Values.Where(s => s.Language != null)
                .SelectMany(s => s.Language!.Bindings.Values.Select(b => b.Key)))
            .Append(m.NameKey!).Append(m.DescriptionKey!).ToArray();
        Assert.Equal(6, keys.Length);
        Assert.Equal(keys.Length, keys.Distinct().Count());
        Assert.Equal(2 * keys.Length, book.Entries.Count);
        foreach (var key in keys)
        {
            Assert.NotNull(book.Exact("zh-Hans", key));
            Assert.NotNull(book.Exact("zh-Hant", key));
        }
    }

    [Fact]
    public void DiscoveryUsesParentLanguageAndKeepsOriginalWhenBindingIsUnavailable()
    {
        var m = Listing90;
        var book = Assert.Single(new JsonContentLoader().LoadFromMods([Bilingual90()]).LanguagePacks);
        Assert.Equal("風橋", book.Listing("zh-Hant-TW", m.NameKey, m.Name));
        Assert.Equal("渡船記錄", book.Listing("zh-Hant-TW", m.DescriptionKey, m.Description!));
        Assert.Equal(m.Name, book.Listing("en", m.NameKey, m.Name));
        Assert.Equal(m.Name, book.Listing("zh-Hant", m.DescriptionKey, m.Name));
        Assert.Equal(m.Name, book.Listing("zh-Hant", null, m.Name));
    }

    [Fact]
    public void InvalidListingDeclarationsAreRejectedBeforeLaunch()
    {
        var m = Listing90;
        m.Validate();
        Assert.Throws<InvalidOperationException>(() => (m with { NameKey = "bad!key" }).Validate());
        Assert.Throws<InvalidOperationException>(() => (m with { Description = null }).Validate());
        Assert.Throws<InvalidOperationException>(() => (m with { Capabilities = [] }).Validate());
    }

    [Fact]
    public void ListingCannotBorrowAKeyWithADifferentOriginal()
    {
        var input = Bilingual90() with
        {
            ListingName = (Listing90.DescriptionKey!, Listing90.Name)
        };
        Assert.Contains("清单显示键", Assert.Throws<ContentLoadException>(
            () => LanguagePackLoader.ReadPackage(input)).ToString());
    }

    [Fact]
    public void GameLanguageFollowsLauncherWhenSupportedAndUsesSimplifiedOtherwise()
    {
        var set = LanguageAvailability.Inspect([Bilingual90()]);
        Assert.Equal("zh-Hans", set.Primary.Resolve("en"));
        Assert.Equal("zh-Hant", set.Primary.Resolve("zh-Hant"));
        Assert.Equal(0, Assert.Single(set.For("zh-Hant")).Missing);
    }
}

public sealed partial class BattleEngineTests
{
    [Fact]
    public void BilingualBattleMessagesCanBeReadTwiceWithoutRollingOrChangingAmounts()
    {
        var repo = new JsonContentLoader().LoadFromMods([ModSystemTests.Bilingual90()]);
        var skill = TestContentFactory.CreateExternalSkill("strike", powerBase: 10,
            impactType: SkillImpactType.SingleTarget, impactSize: 0, castSize: 3);
        var source = CreateUnit("source", 1, new GridPosition(0, 0),
            stats: new Dictionary<StatType, int> { [StatType.Quanzhang] = 100, [StatType.Bili] = 120 },
            talents: [repo.GetTalent("rush")],
            externalSkills: [new InitialExternalSkillEntryDefinition(skill, 1)]);
        var target = CreateUnit("target", 2, new GridPosition(1, 0), maxHp: 500,
            talents: [repo.GetTalent("warmth")]);
        source.ActionGauge = 100;
        var state = new BattleState(new BattleGrid(4, 4), [source, target]);
        var engine = new BattleEngine(new BattleDamageCalculator(new FixedRandomService(0.5d)),
            random: new FixedRandomService(0d));
        engine.BeginAction(state, source.Id);
        var result = engine.CastSkill(state, source.Id, source.Character.GetExternalSkills().Single(), target.Position);
        Assert.True(result.Success);
        var cues = result.Messages.OfType<BattleCue>().ToArray();
        var speech = Assert.Single(cues, x => x.Speech != null);
        var healing = Assert.Single(cues, x => x.FloatText?.Text.StartsWith("回暖术", StringComparison.Ordinal) == true);
        var cn = repo.DataTexts.For("zh-Hans");
        var tw = repo.DataTexts.For("zh-Hant");
        var line = speech.Speech!.Text;
        var number = healing.FloatText!.Text;
        Assert.Equal("向橋頭進發！", speech.DisplayText(tw, line));
        Assert.Equal(line, speech.DisplayText(cn, line));
        Assert.Equal(number.Replace("回暖术", "回暖術", StringComparison.Ordinal), healing.DisplayText(tw, number));
        Assert.Equal(number, healing.DisplayText(cn, number));
        Assert.Equal(500, target.Hp);
    }
}
