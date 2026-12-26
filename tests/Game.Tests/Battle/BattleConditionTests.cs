using Game.Application.Mods;
using Game.Content.Loading;
using Game.Core.Affix;
using Game.Core.Battle;
using Game.Core.Definitions;
using Game.Core.Definitions.Skills;
using Game.Core.Model;
using Game.Core.Model.Skills;

namespace Game.Tests;

public sealed partial class BattleEngineTests
{
    private static BattleConditionGroup Group(string op, params BattleHookConditionDefinition[] terms) =>
        new(op, terms);

    [Theory]
    [InlineData(29, 0.8, 0, true)]
    [InlineData(30, 0.49, 1, true)]
    [InlineData(30, 0.50, 1, false)]
    [InlineData(100, 0.20, 0, false)]
    public void NestedPredicatesDrawOnlyOnVisitedPaths(int hp, double sample, int drawCount, bool accepted)
    {
        var session = EventSession();
        using var battle = session.ModState.Enter("battle");
        var draws = new HookDraws(sample);
        var engine = EventEngine(session, draws);
        var chance = new ChanceBattleHookConditionDefinition(0.5);
        var hook = CountAt(HookTiming.BeforeActionStart, "check", "battle") with
        {
            Conditions = [Group("all",
                Group("not", new ContextUnitHpRatioBattleHookConditionDefinition { MinInclusive = 1 }),
                Group("any", new ContextUnitHpRatioBattleHookConditionDefinition { MaxExclusive = 0.30 }, chance))],
        };
        var owner = CreateUnit("a", 1, new(0, 0), hp: hp, talents: [EventTalent("ready", hook)]);
        owner.ActionGauge = 100;
        var state = new BattleState(new BattleGrid(4, 4), [owner]);
        var result = engine.BeginAction(state, owner.Id);
        var trace = Assert.Single(Decisions(result.Messages));
        Assert.Equal(accepted ? "accepted" : "miss", trace.HookLabels![0]);
        Assert.Equal(drawCount, draws.Count);
        Assert.Equal(drawCount, trace.Window!.Draws.Count);
        if (drawCount == 1) Assert.Equal(new BattleWindowDraw(0.5, sample), trace.Window.Draws[0]);
        Assert.Equal(accepted ? 1 : 0, session.ModState.Read("bell:battle").Number);
    }

    [Theory]
    [InlineData(100, 0, "zero", 1, 4)]
    [InlineData(98, 2, "miss", 2, 4)]
    [InlineData(97, 3, "success", 3, 0)]
    [InlineData(60, 10, "success", 3, 0)]
    public void RecoveryBranchesOnNetChangeAndOnlySuccessClaimsTheGroup(
        int hp, int actual, string outcome, int reward, int fallback)
    {
        var session = EventSession();
        using var battle = session.ModState.Enter("battle");
        var draws = new HookDraws(0.1);
        var engine = EventEngine(session, draws);
        var self = new SelfBattleUnitSelectorDefinition();
        var recover = CountAt(HookTiming.BeforeActionStart, "aid", "battle", 10) with
        {
            ExclusiveGroup = "rescue",
            Effects = [new AddHpBattleEffectDefinition(new AllAlliesBattleUnitSelectorDefinition(false), 10)],
            Continuation = new()
            {
                Minimum = 3, Limit = 1, Counter = "treat",
                OnZero = [new AddRageBattleEffectDefinition(self, 1)],
                OnMiss = [new AddRageBattleEffectDefinition(self, 2)],
                OnSuccess = [new AddRageBattleEffectDefinition(self, 3)],
            },
            FloatText = new BattleFloatTextDefinition { Text = "treated" },
        };
        var second = new HookAffix
        {
            Timing = recover.Timing, Priority = 5, WindowKey = "fallback", EventRule = new(),
            ExclusiveGroup = "rescue",
            Conditions = [new ChanceBattleHookConditionDefinition(0.5)],
            Effects = [new AddRageBattleEffectDefinition(self, 4)],
        };
        var history = CountAt(recover.Timing, "history", "action") with
        {
            Conditions = [new BattleSuccessCountCondition("treat", 1, 1)],
        };
        var owner = Striker(EventTalent("aid", history, second, recover));
        var friend = CreateUnit("friend", 1, new(0, 1), hp: hp);
        var state = new BattleState(new BattleGrid(4, 4), [owner, friend]);
        var start = engine.BeginAction(state, owner.Id);
        var decisions = Decisions(start.Messages);
        var success = outcome == "success";
        Assert.Equal(success ? "accepted" : "miss", decisions[0].HookLabels![0]);
        var main = decisions[0].Window!.Branch!;
        Assert.Equal(actual, main.Actual);
        Assert.Equal(3, main.Minimum);
        Assert.Equal(outcome, main.Outcome);
        Assert.Equal(["friend"], main.Recipients);
        Assert.Equal(success ? "excluded" : "accepted", decisions[1].HookLabels![0]);
        Assert.Null(decisions[1].Window!.Branch);
        Assert.Equal(success ? 0 : 1, draws.Count);
        Assert.Equal(hp + actual, friend.Hp);
        Assert.Equal(reward + fallback, owner.Rage);
        Assert.Equal(success ? 1 : 0, session.ModState.Read("bell:battle").Number);
        Assert.Equal(success ? 1 : 0, session.ModState.Read("bell:action").Number);
        Assert.Equal(success ? 1 : 0, start.Messages.OfType<BattleCue>().Count(c => c.FloatText?.Text == "treated"));
    }

    [Theory]
    [InlineData(true, 0)]
    [InlineData(false, 3)]
    public void EmptySelectionIsNotAWinAndMissingSourceNeverAliasesTheOwner(bool checkOnly, int bonus)
    {
        var recipients = new FilteredBattleUnitSelectorDefinition(new SourceBattleUnitSelectorDefinition());
        var self = new SelfBattleUnitSelectorDefinition();
        var first = new HookAffix
        {
            Timing = HookTiming.BeforeActionStart, Priority = 20, WindowKey = "main", EventRule = new(),
            Conditions = [new BattleUnitCountCondition(new SourceBattleUnitSelectorDefinition(), 0, 0)],
            ExclusiveGroup = "aid", Effects = [new AddRageBattleEffectDefinition(recipients, 20)],
            Continuation = checkOnly ? new() { CheckOnly = true } :
                new() { OnMiss = [new AddRageBattleEffectDefinition(self, 3)] },
            FloatText = new BattleFloatTextDefinition { Text = "primary" },
        };
        var second = first with
        {
            WindowKey = "second", Priority = 1, Conditions = [], Effects = [new AddRageBattleEffectDefinition(self, 2)],
            Continuation = new() { CheckOnly = true }, FloatText = null,
        };
        var owner = Striker(EventTalent("none", first, second));
        var state = new BattleState(new BattleGrid(4, 4), [owner]);
        var start = new BattleEngine().BeginAction(state, owner.Id);
        var trace = Decisions(start.Messages);
        Assert.Equal(["miss", "accepted"], trace.Select(t => t.HookLabels![0]));
        Assert.Empty(trace[0].Window!.Branch!.Recipients);
        Assert.Empty(start.Messages.OfType<BattleCue>());
        Assert.Equal(2 + bonus, owner.Rage);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void CappedRageIsZeroButAFailedConditionSkipsTheWholeBranch(bool eligible)
    {
        var self = new SelfBattleUnitSelectorDefinition();
        var first = new HookAffix
        {
            Timing = HookTiming.BeforeActionStart, WindowKey = "charge", EventRule = new(), Priority = 2,
            ExclusiveGroup = "pulse", Conditions = [new BattleUnitCountCondition(self, eligible ? 1 : 2)],
            Effects = [new AddRageBattleEffectDefinition(self, 3)],
            Continuation = new()
            {
                Counter = "full", Limit = 1, OnZero = [new AddHpBattleEffectDefinition(
                    new AllAlliesBattleUnitSelectorDefinition(false), 2)],
            },
            FloatText = new BattleFloatTextDefinition { Text = "charged" },
        };
        var fallback = first with
        {
            WindowKey = "aid", Priority = 1, Conditions = [], FloatText = null,
            Effects = [new AddHpBattleEffectDefinition(new AllAlliesBattleUnitSelectorDefinition(false), 1)],
            Continuation = new() { CheckOnly = true },
        };
        var owner = Striker(EventTalent("pulse", first, fallback));
        owner.SetRage(BattleUnit.MaxRage);
        var friend = CreateUnit("b", 1, new(1, 0), hp: 70);
        var state = new BattleState(new BattleGrid(4, 4), [owner, friend]);
        var start = new BattleEngine().BeginAction(state, owner.Id);
        var trace = Decisions(start.Messages);
        Assert.Equal(["miss", "accepted"], trace.Select(t => t.HookLabels![0]));
        Assert.Equal(eligible ? "zero" : null, trace[0].Window!.Branch?.Outcome);
        Assert.Equal(eligible ? 73 : 71, friend.Hp);
        Assert.Equal(BattleUnit.MaxRage, owner.Rage);
        Assert.Equal(0, owner.GetAbilityUsageCount("hook:success:full"));
        Assert.Empty(start.Messages.OfType<BattleCue>());
    }

    [Theory]
    [InlineData(1, 0, 1)]
    [InlineData(2, 10, 0)]
    public void EligibilityChecksOneSideAndRecipientsAreFilteredIndependently(
        int enemyDistance, int expectedHeal, int expectedSkipped)
    {
        var candidates = new FilteredBattleUnitSelectorDefinition(
            new AllAlliesBattleUnitSelectorDefinition(false), HpBelow: 0.5, MinMp: 5,
            Requires: new("talent", "badge"), Excludes: new("buff", "excluded", 2), Order: "lowest_hp", Limit: 1);
        var draws = new HookDraws(0.1);
        var hook = new HookAffix
        {
            Timing = HookTiming.BeforeActionStart, WindowKey = "treat", EventRule = new(),
            Conditions =
            [
                Group("not", new BattleUnitCountCondition(new NearbyEnemiesBattleUnitSelectorDefinition(1))),
                new BattleUnitCountCondition(candidates, 1, 1),
                new ChanceBattleHookConditionDefinition(0.5),
            ],
            Effects = [new AddHpBattleEffectDefinition(candidates, 10)],
            Continuation = new() { CheckOnly = true },
        };
        var owner = Striker(EventTalent("treat", hook));
        BattleUnit Friend(string id, int x, int hp, int max = 100, int mp = 5) =>
            CreateUnit(id, 1, new(x, 1), hp: hp, maxHp: max, mp: mp, talents: [EventTalent("badge")]);
        var excluded = Friend("excluded", 0, 3);
        excluded.TryApplyBuff(new BattleBuffInstance(
            new BuffDefinition { Id = "excluded", Name = "Excluded", IsDebuff = true }, 2, 2, owner.Id, 0));
        var units = new[]
        {
            owner, CreateUnit("enemy", 2, new(enemyDistance, 0), hp: 1),
            excluded, Friend("half", 1, 50), Friend("low_mp", 2, 1, mp: 4),
            Friend("later", 3, 30), Friend("z", 4, 40, 200), Friend("a2", 5, 20),
            Friend("dead", 6, 0), CreateUnit("unmarked", 1, new(7, 1), hp: 1),
        };
        var state = new BattleState(new BattleGrid(8, 3), units);
        var before = units.Select(u => u.Hp).ToArray();
        var start = new BattleEngine(random: draws).BeginAction(state, owner.Id);
        var decision = Assert.Single(Decisions(start.Messages));
        Assert.Equal(1 - expectedSkipped, draws.Count);
        if (expectedHeal > 0) Assert.Equal(["z"], decision.Window!.Branch!.Recipients);
        else Assert.Null(decision.Window!.Branch);
        for (int i = 0; i < units.Length; i++)
            Assert.Equal(before[i] + (units[i].Id == "z" ? expectedHeal : 0), units[i].Hp);
    }

    [Fact]
    public void FollowUpRechecksAfterHealingAndDoesNotReplaceTheEventTarget()
    {
        var filter = new FilteredBattleUnitSelectorDefinition(new AllAlliesBattleUnitSelectorDefinition(false),
            HpBelow: 1, Order: "lowest_hp", Limit: 1);
        var hook = new HookAffix
        {
            Timing = HookTiming.OnHitConfirmed, WindowKey = "signal", EventRule = new(),
            Conditions = [new BattleUnitCountCondition(new TargetBattleUnitSelectorDefinition())],
            Effects = [new AddHpBattleEffectDefinition(filter, 20)],
            Continuation = new() { OnSuccess = [new AddRageBattleEffectDefinition(filter, 2)] },
        };
        var owner = Striker(EventTalent("signal", hook));
        var enemy = CreateUnit("b", 2, new(1, 0), maxHp: 5000);
        var first = CreateUnit("c", 1, new(0, 1), hp: 80);
        var second = CreateUnit("d", 1, new(1, 1), hp: 90);
        var state = new BattleState(new BattleGrid(4, 4), [owner, enemy, first, second]);
        var engine = new BattleEngine(new BattleDamageCalculator(new FixedRandomService(0.5)), random: new FixedRandomService(0.5));
        engine.BeginAction(state, owner.Id);
        var result = engine.CastSkill(state, owner.Id, owner.Character.ExternalSkills.Single(), enemy.Position);
        var trace = Assert.Single(Decisions(result.Messages)).Window!;
        Assert.Equal("b", trace.Target);
        Assert.Equal(["c"], trace.Branch!.Recipients);
        Assert.Equal(100, first.Hp);
        Assert.Equal(0, first.Rage);
        Assert.Equal(2, second.Rage);
    }

    [Fact]
    public void FailedRescueDoesNotConsumeSuccessOrAnnounceTheWrongWinner()
    {
        HookAffix Rescue(string key, int priority, bool succeeds)
        {
            var talent = CreateDefeatPreventionTalent(key, "survive_at_one_hp", priority,
                succeeds ? """{"abilityId":"second","chance":1}""" : """{"abilityId":"first","chance":0}""");
            return ((HookAffix)talent.Affixes.Single()) with
            {
                WindowKey = key, EventRule = new(), ExclusiveGroup = "save",
                Conditions = [Group("any", new DamagePositiveBattleHookConditionDefinition(),
                    new ChanceBattleHookConditionDefinition(0.5))],
                Continuation = new()
                {
                    Counter = key, Limit = 1,
                    OnSuccess = [new ApplyBuffBattleEffectDefinition(new SelfBattleUnitSelectorDefinition(), key, 1, 2)],
                },
                FloatText = new BattleFloatTextDefinition { Text = key },
            };
        }
        var source = Striker();
        var target = CreateUnit("b", 2, new(1, 0), maxHp: 1, talents:
            [EventTalent("cover", Rescue("first", 3, false), Rescue("second", 2, true), Rescue("last", 1, true))]);
        var state = new BattleState(new BattleGrid(4, 4), [source, target]);
        var engine = new BattleEngine(new BattleDamageCalculator(new FixedRandomService(0.5)),
            random: new FixedRandomService(0.2), buffResolver: id => new BuffDefinition { Id = id, Name = id, IsDebuff = false });
        engine.BeginAction(state, source.Id);
        var result = engine.CastSkill(state, source.Id, source.Character.ExternalSkills.Single(), target.Position);
        Assert.True(result.Success);
        var decisions = Decisions(result.Messages);
        Assert.Equal(["miss", "accepted", "prevented"], decisions.Select(e => e.HookLabels![0]));
        Assert.All(decisions, e => Assert.Empty(e.Window!.Draws));
        Assert.Equal(0, decisions[0].Window!.Branch!.Actual);
        Assert.Equal(1, decisions[1].Window!.Branch!.Actual);
        Assert.Null(decisions[2].Window!.Branch);
        Assert.Equal(0, target.GetAbilityUsageCount("hook:success:first"));
        Assert.Equal(1, target.GetAbilityUsageCount("hook:success:second"));
        Assert.Equal("second", Assert.Single(target.Buffs).Definition.Id);
        Assert.Equal(["second"], result.Messages.OfType<BattleCue>().Where(c => c.FloatText != null)
            .Select(c => c.FloatText!.Text));
    }

    [Fact]
    public void CostPreviewAndExecutionSharePureFiltersAndRejectHiddenRolls()
    {
        var team = new FilteredBattleUnitSelectorDefinition(new AllAlliesBattleUnitSelectorDefinition(false), HpBelow: 0.5);
        var eligible = new BattleUnitCountCondition(team);
        var hook = new HookAffix
        {
            Timing = HookTiming.BeforeSkillCost,
            Conditions = [Group("any", eligible, new DamagePositiveBattleHookConditionDefinition())],
            Effects = [new ModifyMpCostBattleHookEffectDefinition(ModifierOp.Add, Delta: 3)],
        };
        var invalid = hook with { Conditions = [Group("any", eligible, Group("not", new ChanceBattleHookConditionDefinition(0.5)))] };
        Assert.Throws<InvalidOperationException>(() => BattleHookPreviewPolicy.EnsureSafe(invalid));
        var owner = Striker(EventTalent("aid", hook));
        var enemy = CreateUnit("b", 2, new(1, 0), maxHp: 5000);
        var friend = CreateUnit("friend", 1, new(0, 1), hp: 49);
        var state = new BattleState(new BattleGrid(4, 4), [owner, enemy, friend]);
        var draws = new HookDraws(0.5);
        var engine = new BattleEngine(new BattleDamageCalculator(new FixedRandomService(0.5)), random: draws);
        var skill = owner.Character.ExternalSkills.Single();
        var mp = owner.Mp;
        engine.BeginAction(state, owner.Id);
        for (int i = 0; i < 3; i++)
            Assert.Equal(3, engine.EvaluateSkillAvailability(state, owner.Id, skill).MpCost);
        Assert.Equal(0, draws.Count);
        Assert.Equal(mp, owner.Mp);
        Assert.True(engine.CastSkill(state, owner.Id, skill, enemy.Position).Success);
        Assert.Equal(mp - 3, owner.Mp);
    }

    [Theory]
    [InlineData(0, true, 2, true)]
    [InlineData(1, true, 2, false)]
    [InlineData(0, false, 2, false)]
    [InlineData(0, true, 3, false)]
    public void ItemEligibilityUsesTheActualAccessCooldownAndRangeWithoutSpending(
        int cooldown, bool qualified, int distance, bool shouldPass)
    {
        var item = new NormalItemDefinition
        {
            Id = "water", Name = "Water", Type = ItemType.Consumable, ConsumeOnUse = true,
            UseEffects = [new AddMpItemUseEffectDefinition(5)],
        };
        item.BindAccess(new("water", new RuleSource("talent", "drink"), true));
        var filter = new FilteredBattleUnitSelectorDefinition(new AllUnitsBattleUnitSelectorDefinition(),
            MissingMp: true, ForItem: item.Id);
        filter.BindItem(item);
        var hook = new HookAffix
        {
            Timing = HookTiming.BeforeActionStart, Conditions = [new BattleUnitCountCondition(filter, 1, 1)],
            Effects = [new AddRageBattleEffectDefinition(filter, 4)],
        };
        var owner = Striker(new TalentDefinition { Id = "offer", Name = "Offer",
            Affixes = [new TraitAffix(TraitId.CanUseItemOnAlly), hook] });
        var friend = CreateUnit("b", 1, new(distance, 0), mp: 1, talents: qualified ? [EventTalent("drink")] : []);
        var enemy = CreateUnit("enemy", 2, new(1, 0), mp: 1, talents: [EventTalent("drink")]);
        friend.AddItemCooldown(cooldown);
        var state = new BattleState(new BattleGrid(4, 4), [owner, friend, enemy]);
        Assert.Equal(shouldPass, BattleItemTargeting.Check(state, owner, friend, item) == null);
        var result = new BattleEngine().BeginAction(state, owner.Id);
        Assert.Equal(shouldPass ? 4 : 0, friend.Rage);
        Assert.Equal(0, enemy.Rage);
        Assert.Equal(cooldown, friend.ItemCooldown);
        Assert.Equal(1, friend.Mp);
        Assert.DoesNotContain(result.Messages.OfType<BattleFact>(), f => f.Kind == BattleFactKind.ItemUsed);
    }

    [Fact]
    public void SkillEstimateUsesProjectedPositionAndTheSameFilteredRecipientsAsExecution()
    {
        var selector = new FilteredBattleUnitSelectorDefinition(new NearbyAlliesBattleUnitSelectorDefinition(1, false),
            MissingMp: true, Order: "lowest_mp", Limit: 1);
        var ability = CreateCustomSpecialSkill("aid", "mutual_destruction_sword") with
        {
            Intent = SpecialSkillIntent.Support,
            Targeting = new SkillTargetingDefinition(CanCastAtSelf: true, CanImpactSelf: true, CastSize: 0,
                ImpactType: SkillImpactType.SingleTarget, ImpactSize: 0),
            Effects = [new AddMpBattleEffectDefinition(selector, 10)],
        };
        var owner = CreateUnit("a", 1, new(0, 0), specialSkills: [ability]);
        var first = CreateUnit("b", 1, new(2, 0), mp: 29);
        var second = CreateUnit("c", 1, new(1, 1), mp: 3);
        var state = new BattleState(new BattleGrid(4, 4), [owner, first, second]);
        var instance = owner.Character.GetSpecialSkills().Single();
        var next = new GridPosition(1, 0);
        var scorer = new SpecialSkillAiScorer();
        Assert.Equal(0, scorer.Score(new(state, owner, instance, owner.Position, owner.Position, [owner])).Utility);
        Assert.Equal(10, scorer.Score(new(state, owner, instance, next, next, [owner])).Utility);
        Assert.Equal(3, second.Mp);
        owner.ActionGauge = 100;
        var engine = new BattleEngine();
        engine.BeginAction(state, owner.Id);
        Assert.True(engine.MoveTo(state, owner.Id, next).Success);
        var result = engine.CastSkill(state, owner.Id, instance, next);
        Assert.True(result.Success);
        Assert.Equal(29, first.Mp);
        Assert.Equal(13, second.Mp);
    }
}

public sealed partial class ModSystemTests
{
    private static ModContentInput ConditionalPatch(string json)
    {
        var input = TableInput("[]") with { EnableFoundation = true, EnableBattleConditions = true };
        WritePatch(input.ModDirectoryPath, $$$"""
            {"format":2,"operations":[{"op":"append","target":{"kind":"item","id":"iron_blade"},
              "path":["affixes"],"values":[{{{json}}}]}]}
            """);
        return input;
    }

    [Theory]
    [InlineData("1.0", false, false)]
    [InlineData("1.1", true, false)]
    [InlineData("1.1", false, true)]
    public void ConditionalExtensionsRequireAPackageLocalMinimum(string version, bool optional, bool enabled)
    {
        var main = CreateContext(CreateTempProjectDataRoot(), "courtyard", ModType.Game);
        var manifest = main.Manifest with { Capabilities = [new("rules.foundation", version, optional)] };
        Assert.Equal(enabled, ModCapabilities.RequestsBattleConditions(manifest));
        var input = ConditionalPatch("""
            {"type":"hook","timing":"BeforeActionStart",
             "conditions":[{"type":"condition_group","op":"not","items":[
                 {"type":"success_count","counter":"charge"}]}],
             "effects":[{"type":"add_hp","target":{"type":"filtered_units",
                 "from":{"type":"all_allies"},"hpBelow":1,"limit":1},"value":5}],
             "continuation":{"checkOnly":true,"counter":"charge","limit":1}}
            """) with { EnableBattleConditions = enabled };
        var loader = new JsonContentLoader();
        var primary = TableBase with { EnableFoundation = true, EnableBattleConditions = true };
        if (!enabled)
        {
            Assert.Contains("rules.foundation 1.1", Assert.Throws<ContentLoadException>(
                () => loader.LoadModContent([primary, input])).Message);
            return;
        }
        var repository = loader.LoadFromMods([primary, input]);
        var hook = Assert.Single(repository.Equipments["iron_blade"].Affixes.OfType<HookAffix>());
        Assert.IsType<BattleConditionGroup>(Assert.Single(hook.Conditions));
        Assert.True(hook.Continuation!.CheckOnly);
    }

    [Theory]
    [InlineData("""{"type":"condition_group","op":"any","items":[]}""", "条件组")]
    [InlineData("""{"type":"condition_group","op":"not","items":[{"type":"damage_positive"},{"type":"damage_positive"}]}""", "条件组")]
    [InlineData("""{"type":"unit_count","selector":{"type":"filtered_units","from":{"type":"all_units"},"limit":0}}""", "filtered_units")]
    [InlineData("""{"type":"unit_count","selector":{"type":"filtered_units","from":{"type":"self"},"order":"random"}}""", "filtered_units")]
    [InlineData("""{"type":"unit_count","selector":{"type":"filtered_units","from":{"type":"self"},"requires":{"kind":"buff","id":"nonexistent"}}}""", "资格引用")]
    [InlineData("""{"type":"unit_count","selector":{"type":"filtered_units","from":{"type":"self"},"forItem":"nonexistent"}}""", "可用物品")]
    [InlineData("""{"type":"unit_count","selector":{"type":"explicit_units"}}""", "explicit_units")]
    [InlineData("""{"type":"success_count","counter":"test","min":3,"max":2}""", "success_count")]
    [InlineData("""{"type":"condition_group","op":"any","items":[{"type":"chance","value":1},{"type":"chance","value":1.2}]}""", "invalid chance")]
    [InlineData("""{"type":"condition_group","op":"not","items":[{"type":"context_hit_state","state":"miss"}]}""", "顶层")]
    public void ConditionsValidateEvenUnreachableAlternatives(string condition, string reason)
    {
        var input = ConditionalPatch($$$"""
            {"type":"hook","timing":"BeforeActionStart","conditions":[{{{condition}}}],"floatText":{"text":"ok"}}
            """);
        var error = Assert.ThrowsAny<InvalidOperationException>(() => new JsonContentLoader().LoadFromMods([TableBase, input]));
        Assert.Contains(reason, error.Message);
    }

    [Theory]
    [InlineData("""{"checkOnly":true}""")]
    [InlineData("""{"onZero":[{"type":"add_rage","target":{"type":"self"},"value":1}]}""")]
    public void AnOlderPatchCannotBorrowNewBranchesFromThePrimary(string branch)
    {
        var input = ConditionalPatch($$$"""
            {"type":"hook","timing":"BeforeActionStart","effects":[{"type":"add_hp","target":{"type":"self"},"value":3}],
             "continuation":{{{branch}}} }
            """) with { EnableBattleConditions = false };
        var primary = TableBase with { EnableFoundation = true, EnableBattleConditions = true };
        var error = Assert.Throws<ContentLoadException>(() => new JsonContentLoader().LoadFromMods([primary, input]));
        Assert.Contains("rules.foundation 1.1", error.Message);
    }

    [Theory]
    [InlineData(7, true)]
    [InlineData(8, false)]
    public void ZeroAndSuccessShareTheFollowUpBudget(int count, bool valid)
    {
        const string effect = """{"type":"add_hp","target":{"type":"self"},"value":1}""";
        var effects = string.Join(",", Enumerable.Repeat(effect, count));
        var input = ConditionalPatch($$$"""
            {"type":"hook","timing":"BeforeActionStart","effects":[{{{effect}}}],
             "continuation":{"onSuccess":[{{{effects}}}],"onZero":[{{{effect}}}] } }
            """);
        var loader = new JsonContentLoader();
        if (valid) loader.LoadFromMods([TableBase, input]);
        else Assert.Contains("八个", Assert.ThrowsAny<InvalidOperationException>(
            () => loader.LoadFromMods([TableBase, input])).Message);
    }

    [Theory]
    [InlineData(4, 28, true)]
    [InlineData(5, 1, false)]
    [InlineData(4, 29, false)]
    public void ConditionGroupsAreBoundedAtLoadTime(int depth, int leaves, bool valid)
    {
        var group = string.Join(",", Enumerable.Repeat("""{"type":"damage_positive"}""", leaves));
        for (int i = 0; i < depth; i++)
            group = $$$"""{"type":"condition_group","op":"all","items":[{{{group}}}]}""";
        var input = ConditionalPatch($$$"""
            {"type":"hook","timing":"BeforeActionStart","conditions":[{{{group}}}],"floatText":{"text":"ok"}}
            """);
        var loader = new JsonContentLoader();
        if (valid) loader.LoadFromMods([TableBase, input]);
        else Assert.ThrowsAny<InvalidOperationException>(() => loader.LoadFromMods([TableBase, input]));
    }
}
