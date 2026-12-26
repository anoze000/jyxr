using Game.Application;
using Game.Content.Loading;
using Game.Core.Battle;
using Game.Core.Model;
using Game.Core.Model.Skills;

namespace Game.Tests;

public sealed partial class ModSystemTests
{
    private static ModContentInput BoundInput(string bindings, string tables = "[]")
    {
        var input = TableInput(tables) with { EnableFoundation = true };
        File.WriteAllText(Path.Combine(input.DataDirectoryPath, "rule-bindings.json"), bindings);
        return input;
    }

    private const string StatRules = """
        {"stats":[
          {"id":"cap","stat":"maxhp","source":{"kind":"equipment","id":"iron_blade"},"table":"limit","order":10},
          {"id":"triple","stat":"maxhp","source":{"kind":"equipment","id":"iron_blade"},"table":"times","order":20},
          {"id":"arena","stat":"maxhp","source":{"kind":"battle"},"table":"arena","order":30,"battleOnly":true,"scaleCurrent":true}
        ]}
        """;
    private const string StatTables = """
        [{"id":"limit","formula":{"start":"current","steps":[{"id":"cap","op":"min","value":3000}]}},
         {"id":"times","formula":{"start":"current","steps":[{"id":"mul","op":"mul","value":3}]}},
         {"id":"arena","formula":{"start":"current","steps":[{"id":"scale","op":"mul","value":0.75}]}}]
        """;

    [Fact]
    public void StatSourcesRecomputeFromCurrentBaseAndLeavePermanentGrowthIntact()
    {
        var repo = new JsonContentLoader().LoadFromMods([TableBase, BoundInput(StatRules, StatTables)]);
        var s = new GameSession(new GameState(), repo, capabilities: ConfigCapabilities("rules.foundation", "data.tables"));
        s.PartyService.Join("a", "ally_warrior");
        var actor = s.State.Party.GetMember("a");
        var gear = s.State.EquipmentInstanceFactory.Create(repo.GetEquipment("iron_blade"));
        if (actor.GetEquipment(gear.Definition.SlotType) != null) actor.RemoveEquipment(gear.Definition.SlotType);
        actor.BaseStats[StatType.MaxHp] = 3100;
        for (var i = 0; i < 3; i++)
        {
            actor.AddEquipmentInstance(gear);
            actor.RebuildSnapshot();
            var report = actor.ExplainStat(StatType.MaxHp);
            Assert.Equal(9000, report.Effective);
            Assert.Equal(gear.Id, report.Contributions.Last().Source);
            Assert.Equal(9000, actor.GetStat(StatType.MaxHp));
            actor.RemoveEquipment(gear.Definition.SlotType);
            actor.RebuildSnapshot();
            Assert.Equal(3100, actor.GetStat(StatType.MaxHp));
        }
        actor.BaseStats[StatType.MaxHp] = 1000;
        var unit = new BattleUnit("a", actor, 1, new(0,0), hp: 600);
        Assert.Equal(750, unit.MaxHp);
        Assert.Equal(450, unit.Hp);
        Assert.Equal(-250, Assert.Single(unit.ExplainStat(StatType.MaxHp).Contributions).Delta);
        actor.AddBaseStat(StatType.MaxHp, 40);
        Assert.Equal(780, unit.MaxHp);
        Assert.Equal(1040, actor.GetStat(StatType.MaxHp));
        s.SaveGameService.LoadSave(RoundTripTask(s));
        Assert.Equal(1040, s.State.Party.GetMember("a").GetStat(StatType.MaxHp));
    }

    [Fact]
    public void BindingRequiresItsOwnCapabilityAndUnambiguousOrder()
    {
        var loader = new JsonContentLoader();
        var addon = BoundInput(StatRules, StatTables);
        Assert.Contains("rules.foundation", Assert.Throws<ContentLoadException>(() =>
            loader.LoadFromMods([TableBase with { EnableFoundation = true }, addon with { EnableFoundation = false }])).Message);
        var duplicate = BoundInput(StatRules.Replace("20}", "10}"), StatTables);
        Assert.Contains("顺序冲突", Assert.Throws<ContentLoadException>(() => loader.LoadFromMods([TableBase, duplicate])).Message);
    }

    [Fact]
    public void GrantsUseTheirOwnThresholdAndOnlyConsumeBooksOnSuccess()
    {
        var marks = Enumerable.Range(0, 21).Select(i => new
        {
            id = $"badge{i}", group = "banner", book = "healing_potion", bookLimit = 20, storyLimit = 10, exclusive = true
        });
        var input = BoundInput(System.Text.Json.JsonSerializer.Serialize(new { marks }));
        var repo = new JsonContentLoader().LoadFromMods([TableBase, input]);
        var s = new GameSession(new GameState(), repo, capabilities: ConfigCapabilities("rules.foundation"));
        s.PartyService.Join("a", "ally_warrior");
        s.PartyService.Join("b", "ally_warrior");
        var a = s.State.Party.GetMember("a");
        var b = s.State.Party.GetMember("b");
        var bag = s.State.Inventory;
        Assert.Equal("material", a.AwardMark("badge0", "book", bag));
        var stack = bag.AddItem(repo.GetItem("healing_potion"), 12);
        Assert.Equal("applied", b.AwardMark("badge0", "book", bag));
        Assert.False(b.HasMark("badge0", true));
        for (var i = 0; i < 10; i++) Assert.Equal("applied", a.AwardMark($"badge{i}", "story", bag));
        Assert.True(a.HasMark("badge0", true));
        Assert.False(a.HasMark("badge1", true));
        Assert.Equal("limit", a.AwardMark("badge10", "story", bag));
        for (var i = 10; i < 20; i++) Assert.Equal("applied", a.AwardMark($"badge{i}", "book", bag));
        Assert.Equal("limit", a.AwardMark("badge20", "book", bag));
        Assert.Equal("limit", a.AwardMark("badge20", "story", bag));
        Assert.Equal("owned", a.AwardMark("badge0", "book", bag));
        Assert.Equal(1, stack.Quantity);
        Assert.Equal("applied", a.SetMark("badge15", true));
        var save = RoundTripTask(s);
        Assert.Throws<InvalidDataException>(() => new GameSession(new GameState(), repo).SaveGameService.LoadSave(save));
        s.SaveGameService.LoadSave(save);
        var restored = s.State.Party.GetMember("a");
        Assert.Equal(20, restored.MarkCount("banner"));
        Assert.False(restored.HasMark("badge0", true));
        Assert.True(restored.HasMark("badge15", true));
    }

    private static void WriteFoundationSkills(ModContentInput input)
    {
        File.WriteAllText(Path.Combine(input.DataDirectoryPath, "special-skills.json"), """
            [{"id":"river","name":"川流","description":"","intent":"support","icon":"","cooldown":2,
              "cost":{"mp":0,"rage":0},"targeting":{},"animation":"","audio":"","speech":null,"buffs":[]}]
            """);
        File.WriteAllText(Path.Combine(input.DataDirectoryPath, "internal-skills.json"), """
            [{"id":"spring","name":"泉","formSkills":[{"id":"wave","name":"浪","description":"","icon":"",
              "unlockLevel":2,"cooldown":0,"cost":{"mp":0,"rage":0},"targeting":{},"powerExtra":0,
              "animation":"","audio":"","buffs":[]}]}]
            """);
    }

    [Fact]
    public void DerivedSpecialsFollowEquippedFormEquipmentAndLivePartyLinks()
    {
        var input = BoundInput("""
            {"derived":[
              {"id":"edge","source":{"kind":"equipment","id":"iron_blade"},"skill":"river","level":3},
              {"id":"inner","source":{"kind":"internal","id":"spring","level":2,"form":"wave"},"skill":"river","level":4},
              {"id":"duo","source":{"kind":"relation","id":"pair"},"skill":"river","level":5}
            ]}
            """) with { EnableContext = true };
        WriteFoundationSkills(input);
        var repo = new JsonContentLoader().LoadFromMods([TableBase, input]);
        var s = new GameSession(new GameState(), repo, capabilities: ConfigCapabilities("rules.foundation"));
        s.PartyService.Join("a", "ally_warrior");
        s.PartyService.Join("b", "ally_warrior");
        var party = s.State.Party;
        var a = party.GetMember("a");
        a.LearnSpecialSkill(repo.GetSpecialSkill("river"));
        a.SetInternalSkillState(repo.GetInternalSkill("spring"), 2, 0);
        a.EquipInternalSkill("spring");
        party.SetRelation("a", "pair", "b", true, false);
        var skills = a.GetBattleSpecialSkills();
        Assert.Equal(4, skills.Select(x => x.SelectionKey).Distinct().Count());
        var inner = skills.Single(x => x.Level == 4);
        inner.CurrentCooldown = 2;
        a.SetFormSkillActive("spring", "wave", false);
        Assert.DoesNotContain(inner, a.GetBattleSpecialSkills());
        party.MoveToReserves("b");
        a.RemoveEquipment(repo.GetEquipment("iron_blade").SlotType);
        Assert.Same(Assert.Single(a.SpecialSkills), Assert.Single(a.GetBattleSpecialSkills()));
        a.SetFormSkillActive("spring", "wave", true);
        Assert.Equal(2, a.GetBattleSpecialSkills().Single(x => x.Level == 4).CurrentCooldown);
        Assert.Equal(0, a.SpecialSkills[0].CurrentCooldown);
    }

    [Fact]
    public async Task ItemAccessRechecksMarkBeforeSpendingAndBlocksStorage()
    {
        var input = BoundInput("""
            {"marks":[{"id":"guest","group":"members","storyLimit":1}],
             "items":[{"id":"blade","item":"iron_blade","user":{"kind":"mark","id":"guest"},"allowStorage":false},
                      {"id":"reserved","item":"healing_potion","user":{"kind":"mark","id":"guest"},"allowStorage":false}]}
            """);
        var repo = new JsonContentLoader().LoadFromMods([TableBase, input]);
        var s = new GameSession(new GameState(), repo, capabilities: ConfigCapabilities("rules.foundation"));
        s.PartyService.Join("a", "ally_warrior");
        var a = s.State.Party.GetMember("a");
        var bag = s.State.Inventory;
        var entry = bag.AddItem(repo.GetItem("iron_blade"), 2);
        Assert.False(s.ChestService.Deposit(entry).Success);
        Assert.Equal("applied", a.AwardMark("guest", "story", bag));
        Assert.True(s.ItemUseService.AnalyzeTarget(entry, a).CanUse);
        var unit = new BattleUnit("a", a, 1, new(0, 0));
        var state = new BattleState(new BattleGrid(4, 4), [unit]);
        var potion = repo.GetItem("healing_potion");
        Assert.Null(BattleItemTargeting.Check(state, unit, unit, potion));
        a.SetMark("guest", false);
        Assert.NotNull(BattleItemTargeting.Check(state, unit, unit, potion));
        Assert.False((await s.ItemUseService.UseAsync(entry, "a")).Success);
        Assert.Equal(2, entry.Quantity);
    }

    [Fact]
    public void ChestRejectsStaleSelectionsAndTransfersOnlyTheChosenInstance()
    {
        var repo = new JsonContentLoader().LoadFromMods([TableBase]);
        var s = new GameSession(new GameState(), repo);
        var bag = s.State.Inventory;
        var chest = s.ChestService;
        var blade = repo.GetEquipment("iron_blade");
        var first = bag.AddEquipmentInstance(new EquipmentInstance("first", blade, [blade.Affixes[0]]));
        var other = new EquipmentInstance("second", blade, [blade.Affixes[0], blade.Affixes[0]]);
        var second = bag.AddEquipmentInstance(other);
        var stale = chest.Select(second, true);
        other.ReplaceExtraAffixes([blade.Affixes[0]]);
        Assert.False(chest.Confirm(stale).Success);
        var current = chest.Select(second, true);
        Assert.True(chest.Confirm(current).Success);
        Assert.False(chest.Confirm(current).Success);
        Assert.True(bag.ContainsEntry(first));
        var stored = Assert.IsType<EquipmentInstanceInventoryEntry>(Assert.Single(chest.Open().Entries));
        Assert.Same(other, stored.Equipment);
        var stack = bag.AddItem(repo.GetItem("healing_potion"), chest.GetCapacity());
        Assert.False(chest.Deposit(stack, stack.Quantity).Success);
        Assert.Equal(chest.GetCapacity(), stack.Quantity);
        Assert.True(chest.Withdraw(stored).Success);
        Assert.True(chest.Deposit(stack, stack.Quantity).Success);
        Assert.False(bag.ContainsEntry(stack));
    }

    [Fact]
    public void SharedClaimsUseActualPeriodAndSurviveSaleReopenAndReload()
    {
        var input = BoundInput("""
            {"pools":[{"id":"tea","limit":1,"products":[{"shop":"dawn","product":"a"},{"shop":"dusk","product":"b"}]}]}
            """);
        var shops = """
            [{"id":"dawn","name":"早","products":[{"id":"a","price":25,"maxClaims":2,"refreshDays":3,
                "reward":{"kind":"item","itemId":"healing_potion","quantity":1}}]},
             {"id":"dusk","name":"晚","products":[{"id":"b","price":25,"maxClaims":2,"refreshDays":3,
                "reward":{"kind":"item","itemId":"healing_potion","quantity":1}}]}]
            """;
        File.WriteAllText(Path.Combine(input.DataDirectoryPath, "shops.json"), shops);
        var repo = new JsonContentLoader().LoadFromMods([TableBase, input]);
        var s = new GameSession(new GameState(), repo, capabilities: ConfigCapabilities("rules.foundation"));
        var shop = s.ShopService;
        s.State.Currency.AddSilver(24);
        Assert.False(shop.Buy("dawn", "a").Success);
        Assert.Equal(24, s.State.Currency.Silver);
        s.State.Currency.AddSilver(1);
        Assert.True(shop.Buy("dawn", "a").Success);
        Assert.Equal(0, s.State.Currency.Silver);
        Assert.True(shop.Sell(Assert.Single(s.State.Inventory.Entries)).Success);
        s.State.Currency.AddSilver(50);
        s.SaveGameService.LoadSave(RoundTripTask(s));
        Assert.Equal(0, Assert.Single(shop.Open("dusk").Products).RemainingClaims);
        Assert.False(shop.Buy("dusk", "b").Success);
        s.State.Clock.AdvanceDays(3);
        Assert.True(shop.Buy("dusk", "b").Success);
        Assert.False(shop.Buy("dawn", "a").Success);
    }

    private const string BudgetBindings = """
        {"budgets":[
           {"id":"main","skill":"basic_attack","group":"tide","baseCooldown":6,"reduction":1,
            "categoryReduction":2,"mpTable":"cost","counter":"daily","limit":1},
           {"id":"a","skill":"staff_bolt","group":"tide","baseCooldown":2,"reduction":10},
           {"id":"b","skill":"guard_shout","group":"tide","counter":"daily","limit":1},
           {"id":"c","skill":"fireball","group":"tide","decayEvery":0}]}
        """;

    private static (BattleUnit Source, BattleUnit Target) BudgetPair()
    {
        var input = BoundInput(BudgetBindings, """
            [{"id":"cost","formula":{"start":"current","steps":[{"id":"fee","op":"add","value":3}]}}]
            """);
        var repo = new JsonContentLoader().LoadFromMods([TableBase, input]);
        var s = new GameSession(new GameState(), repo, capabilities: ConfigCapabilities("rules.foundation", "data.tables"));
        s.PartyService.Join("a", "ally_warrior");
        s.PartyService.Join("b", "ally_warrior");
        var a = s.State.Party.GetMember("a");
        a.SetExternalSkillState(repo.GetExternalSkill("staff_bolt"), 1, 0, true);
        a.SetExternalSkillState(repo.GetExternalSkill("fireball"), 1, 0, true);
        return (new("a", a, 1, new(0, 0)), new("b", s.State.Party.GetMember("b"), 2, new(1, 0)));
    }

    [Fact]
    public void GroupCooldownUsesOneOwnerOnePassAndNeverDecreasesAPeer()
    {
        var (u, other) = BudgetPair();
        var skills = u.Character.ExternalSkills.ToDictionary(x => x.Id);
        var main = skills["basic_attack"];
        var staff = skills["staff_bolt"];
        var guard = skills["guard_shout"];
        var fire = skills["fireball"];
        var budgets = u.Character.Definition.Rules!.Budgets;
        main.CurrentCooldown = 2;
        staff.CurrentCooldown = 1;
        guard.CurrentCooldown = 5;
        fire.CurrentCooldown = 7;
        budgets[main.Id].ApplyCooldown(u, main);
        Assert.Equal((5,5,5,7), (main.CurrentCooldown,staff.CurrentCooldown,guard.CurrentCooldown,fire.CurrentCooldown));
        Assert.All(other.Character.ExternalSkills, x => Assert.Equal(0, x.CurrentCooldown));
        Assert.Throws<InvalidOperationException>(() => budgets[main.Id].ApplyCooldown(other, main));
        main.CurrentCooldown = 1;
        staff.CurrentCooldown = 2;
        budgets[staff.Id].ApplyCooldown(u, staff);
        Assert.Equal((2,2,5,7), (main.CurrentCooldown,staff.CurrentCooldown,guard.CurrentCooldown,fire.CurrentCooldown));
    }

    [Fact]
    public void PreviewAndFailedCastDoNotSpendOrOccupySharedCounter()
    {
        var (u, other) = BudgetPair();
        var state = new BattleState(new BattleGrid(6, 6), [u, other]);
        var engine = new BattleEngine();
        var main = u.Character.ExternalSkills.Single(x => x.Id == "basic_attack");
        var guard = u.Character.ExternalSkills.Single(x => x.Id == "guard_shout");
        u.ActionGauge = 100;
        engine.BeginAction(state, u.Id);
        var before = u.Mp;
        var preview = engine.EvaluateSkillAvailability(state, u.Id, main);
        Assert.Equal(3, preview.MpCost);
        Assert.False(engine.CastSkill(state, u.Id, main, new(5, 5)).Success);
        Assert.Empty(u.AbilityUsageCounts);
        Assert.Equal(before, u.Mp);
        Assert.Equal(0, guard.CurrentCooldown);
        Assert.True(engine.CastSkill(state, u.Id, main, other.Position).Success);
        Assert.Equal(before - 3, u.Mp);
        Assert.Equal(3, guard.CurrentCooldown);
        Assert.Equal(1, Assert.Single(u.AbilityUsageCounts).Value);
        guard.CurrentCooldown = 0;
        Assert.Equal(BattleSkillAvailabilityStatus.Disabled, engine.EvaluateSkillAvailability(state, u.Id, guard).Status);
        Assert.Empty(other.AbilityUsageCounts);
    }

    [Fact]
    public void RejectMismatchedSharedCountersAndUnknownSkill()
    {
        foreach (var bindings in new[] { BudgetBindings.Replace("guard_shout", "missing"),
            BudgetBindings.Replace("\"id\":\"b\",\"skill\"", "\"id\":\"b\",\"countFree\":false,\"skill\"") })
        {
            var input = BoundInput(bindings, """
                [{"id":"cost","formula":{"start":"current","steps":[{"id":"fee","op":"add","value":3}]}}]
                """);
            Assert.Throws<ContentLoadException>(() => new JsonContentLoader().LoadFromMods([TableBase, input]));
        }
    }

    [Fact]
    public void RejectInvalidContinuationOwnerDuplicateFieldAndUnknownLiteralMark()
    {
        var loader = new JsonContentLoader();
        var input = BoundInput("""{"marks":[],"marks":[]}""");
        Assert.Throws<ContentLoadException>(() => loader.LoadFromMods([TableBase, input]));
        var addon = TableInput("[]");
        File.WriteAllText(Path.Combine(addon.DataDirectoryPath, "talents.json"), """
            [{"id":"pulse","name":"pulse","affixes":[{"type":"hook","timing":"BeforeActionStart",
            "effects":[{"type":"add_hp","target":{"type":"self"},"value":1}],
            "continuation":{"onSuccess":[{"type":"add_rage","target":{"type":"self"},"value":2}]}}]}]
            """);
        Assert.Contains("rules.foundation", Assert.Throws<ContentLoadException>(() =>
            loader.LoadFromMods([TableBase with {EnableFoundation = true}, addon])).Message);
        var story = BoundInput("{}");
        var stories = Directory.CreateDirectory(Path.Combine(story.DataDirectoryPath, "stories"));
        File.WriteAllText(Path.Combine(stories.FullName, "marks.story"), "# test_mark\nif has_mark('a','unknown')\n  b = true\n");
        Assert.Contains("未声明标记", Assert.Throws<ContentLoadException>(() =>
            loader.LoadFromMods([TableBase, story])).Message);
    }
}
