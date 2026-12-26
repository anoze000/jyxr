using Game.Application.Mods;
using Game.Content.Loading;
using Game.Core.Affix;
using Game.Core.Battle;
using Game.Core.Definitions;
using Game.Core.Definitions.Skills;
using Game.Core.Model;

namespace Game.Tests;

public sealed partial class BattleEngineTests
{
    private static BuffDefinition MistStatus(BuffRules rules, bool negative = false, string id = "mist",
        params AffixDefinition[] affixes) => new()
        { Id = id, Name = id, IsDebuff = negative, BuffRules = rules, Affixes = affixes };

    private static ApplyBuffBattleEffectDefinition MistEffect(BuffDefinition buff, int level, int duration,
        string? mode = null)
    {
        var effect = new ApplyBuffBattleEffectDefinition(new SelfBattleUnitSelectorDefinition(), buff.Id,
            level, duration) { ReapplyBuff = mode };
        effect.Resolve(TestContentFactory.CreateRepository(buffs: [buff]));
        return effect;
    }

    private static HookAffix MistHook(HookTiming timing, params BattleEffectDefinition[] effects) =>
        new() { Timing = timing, Effects = effects };

    private static BuffReceipt[] Receipts(IEnumerable<BattleMessage> messages) =>
        messages.OfType<BattleFact>().Select(m => m.BuffChange).OfType<BuffReceipt>().ToArray();

    [Theory]
    [InlineData("merge", "max", 5, 8, 7, 2, 7, 8, "refreshed")]
    [InlineData("first", "max", 5, 8, 7, 2, 5, 8, "kept")]
    [InlineData("replace", "max", 5, 8, 7, 2, 7, 2, "replaced")]
    [InlineData("merge", "max", 5, 4, 5, 2, 5, 4, "unchanged")]
    [InlineData("replace", "max", 5, 4, 5, 2, 5, 2, "replaced")]
    [InlineData("merge", "keep", 5, 2, 6, 8, 6, 2, "refreshed")]
    [InlineData("merge", "max", 5, 2, 6, 8, 6, 8, "refreshed")]
    [InlineData("merge", "add", 5, 2, 1, 8, 5, 10, "refreshed")]
    public void IncomingStatusSeparatesRankDurationAndFirstGrant(string policy, string duration,
        int old, int left, int rank, int turns, int expected, int remaining, string outcome)
    {
        var mist = MistStatus(new() { Reapply = policy, Duration = duration });
        var talent = EventTalent("gift",
            MistHook(HookTiming.BeforeActionStart, MistEffect(mist, old, left), MistEffect(mist, rank, turns)),
            MistHook(HookTiming.OnBuffApplied, new AddRageBattleEffectDefinition(new SelfBattleUnitSelectorDefinition(), 1)));
        var owner = CreateUnit("u", 1, new(0, 0), talents: [talent]);
        owner.ActionGauge = 100;
        var field = new BattleState(new BattleGrid(4, 4), [owner]);
        var log = Receipts(FeeEngine().BeginAction(field, owner.Id).Messages);
        var result = Assert.Single(owner.ActiveBuffs);
        Assert.Equal((expected, remaining, 1), (result.Level, result.RemainingTurns, owner.Rage));
        Assert.Equal(new BuffReceipt(outcome, "u", "u", rank, turns, expected, remaining), log[1]);
        Assert.Equal(policy == "replace" ? 1 : 0, log.Count(r => r.Outcome == "replaced" && r.Level == 0));
    }

    [Fact]
    public void CappedStacksUsePostHookValuesAndNeverOverflowOrRepeatFirstGrant()
    {
        var mist = MistStatus(new() { Level = "add", Duration = "add", MaxLevel = 9, MaxDuration = 6 });
        var grant = MistEffect(mist, 2, 1);
        var owner = CreateUnit("u", 1, new(0, 0), talents: [EventTalent("push",
            MistHook(HookTiming.BeforeActionStart, grant, MistEffect(mist, int.MaxValue, int.MaxValue), grant),
            MistHook(HookTiming.BeforeBuffApplied, new StrengthenContextBuffBattleHookEffectDefinition(2, 1)),
            MistHook(HookTiming.OnBuffApplied, grant))]);
        owner.ActionGauge = 100;
        var field = new BattleState(new BattleGrid(4, 4), [owner]);
        var log = Receipts(FeeEngine().BeginAction(field, owner.Id).Messages);
        Assert.Equal(new BuffReceipt("applied", "u", "u", 2, 1, 4, 2), log[0]);
        Assert.Equal(["applied", "reentrant", "refreshed", "unchanged"], log.Select(r => r.Outcome));
        Assert.Equal((9, 6), (log[2].Level, log[2].RemainingTurns));
    }

    [Theory]
    [InlineData("keep", 1, "unchanged")]
    [InlineData("max", 3, "refreshed")]
    [InlineData("add", 4, "refreshed")]
    public void ARequestToRenewIsNotProofOfExtraTurns(string mode, int turns, string outcome)
    {
        var mist = MistStatus(new() { Duration = mode });
        var request = MistEffect(mist, 8, 3, "renew");
        var guard = CreateUnit("g", 2, new(1, 1), hp: 101, maxHp: 200,
            talents: [EventTalent("keep", MistHook(HookTiming.OnDamageTaken, request))]);
        guard.TryApplyBuff(new(mist, 1, 1, guard.Id, 0));
        var facts = SettleHit(StageCaster([Direct(11)]), guard);
        var change = Assert.Single(Receipts(facts));
        Assert.Equal((90, 1, turns, outcome), (guard.Hp, change.Level, change.RemainingTurns, change.Outcome));
    }

    [Theory]
    [InlineData(true, 2)]
    [InlineData(false, 1)]
    public void RefreshHasAnExplicitClockPolicy(bool reset, int remaining)
    {
        var buff = MistStatus(new() { ResetClock = reset, IntervalTicks = 3 });
        var owner = CreateUnit("u", 1, new(0, 0));
        var field = new BattleState(new BattleGrid(4, 4), [owner]);
        var engine = FeeEngine();
        owner.TryApplyBuff(new(buff, 1, 2, owner.Id, 0));
        engine.AdvanceUntilNextAction(field, 2);
        owner.TryApplyBuff(new(buff, 3, 1, "second", 0));
        engine.AdvanceUntilNextAction(field, 1);
        var status = Assert.Single(owner.ActiveBuffs);
        Assert.Equal((3, remaining, owner.Id), (status.Level, status.RemainingTurns, status.SourceUnitId));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void LastPulseRunsAndPauseMembershipIsFixedForTheBatch(bool pauseFirst)
    {
        var pause = MistStatus(new() { IntervalTicks = 1 }, id: "lock");
        var reward = MistHook(HookTiming.AfterBuffRound,
            new AddRageBattleEffectDefinition(new SelfBattleUnitSelectorDefinition(), 1));
        var buff = MistStatus(new() { IntervalTicks = 1, PauseWhile = "lock" }, false, "mist", reward);
        var owner = CreateUnit("u", 1, new(0, 0));
        foreach (var def in pauseFirst ? new[] { pause, buff } : [buff, pause])
            owner.TryApplyBuff(new(def, 1, 1, owner.Id, 0));
        var engine = FeeEngine();
        var field = new BattleState(new BattleGrid(4, 4), [owner]);
        var first = engine.AdvanceUntilNextAction(field, 1);
        Assert.Equal("expired", Assert.Single(Receipts(first.Messages)).Outcome);
        Assert.Equal(1, Assert.Single(owner.ActiveBuffs).RemainingTurns);
        Assert.Equal(1, owner.Rage);
        var next = engine.AdvanceUntilNextAction(field, 2);
        Assert.Equal("expired", Assert.Single(Receipts(next.Messages)).Outcome);
        Assert.Equal(2, owner.Rage);
        Assert.Empty(owner.Buffs);
    }

    [Theory]
    [InlineData("actionStart", false)]
    [InlineData("actionEnd", false)]
    [InlineData("actionEnd", true)]
    public void OnlyTheOwnersSelectedActionEdgeCounts(string clock, bool skip)
    {
        var owner = CreateUnit("u", 1, new(0, 0));
        var ally = CreateUnit("v", 1, new(1, 0));
        var field = new BattleState(new BattleGrid(4, 4), [owner, ally]);
        var engine = FeeEngine();
        owner.TryApplyBuff(new(MistStatus(new() { Clock = clock, SkipFirst = skip }), 1, 1, ally.Id, 0));
        foreach (var unit in skip ? new[] { ally, owner, owner } : [ally, owner])
        {
            unit.ActionGauge = 100;
            engine.BeginAction(field, unit.Id);
            Assert.Equal(unit != owner || skip || clock == "actionEnd", owner.HasBuff("mist"));
            engine.EndAction(field, unit.Id);
            Assert.Equal(unit != owner || skip, owner.HasBuff("mist"));
            if (unit == owner) skip = false;
        }
    }

    [Fact]
    public void CleanseAndReapplyDuringAnotherPulseCannotRunTheWithdrawnExpiry()
    {
        var owner = CreateUnit("u", 1, new(0, 0));
        var stale = MistStatus(new() { IntervalTicks = 1 }, true, "old",
            MistHook(HookTiming.AfterBuffRound, new AddRageBattleEffectDefinition(new SelfBattleUnitSelectorDefinition(), 1)));
        var clear = new RemoveNegativeBuffsBattleEffectDefinition(new SelfBattleUnitSelectorDefinition());
        owner.TryApplyBuff(new(MistStatus(new() { IntervalTicks = 1 }, false, "wash",
            MistHook(HookTiming.AfterBuffRound, clear, MistEffect(stale, 2, 2))), 1, 1, owner.Id, 0));
        owner.TryApplyBuff(new(stale, 1, 1, owner.Id, 0));
        var field = new BattleState(new BattleGrid(4, 4), [owner]);
        var engine = FeeEngine();
        var result = engine.AdvanceUntilNextAction(field, 1);
        Assert.Equal(["dispelled", "applied", "expired"], Receipts(result.Messages).Select(r => r.Outcome));
        Assert.Equal(2, Assert.Single(owner.Buffs).RemainingTurns);
        Assert.Equal(0, owner.Rage);
        Assert.Single(Receipts(engine.AdvanceUntilNextAction(field, 2).Messages));
        Assert.Equal(2, owner.Rage);
        Assert.Empty(owner.Buffs);
    }

    [Fact]
    public void SameActionDifferentProvidersKeepTheirOwnPulseAndProjection()
    {
        var owner = CreateUnit("u", 1, new(0, 0));
        var second = CreateUnit("v", 1, new(1, 0));
        var field = new BattleState(new BattleGrid(4, 4), [owner, second]);
        var mist = MistStatus(new() { PerSource = true, IntervalTicks = 1 }, false, "mist",
            new BuffLevelStatModifierAffix(StatType.Bili, AddPerLevel: 3),
            MistHook(HookTiming.AfterBuffRound, new RemoveContextBuffBattleEffectDefinition()));
        var before = owner.GetStat(StatType.Bili);
        owner.TryApplyBuff(new(mist, 1, 5, owner.Id, 0));
        owner.TryApplyBuff(new(mist, 2, 5, second.Id, 0));
        Assert.Equal(before + 9, owner.GetStat(StatType.Bili));
        var result = FeeEngine().AdvanceUntilNextAction(field, 1);
        Assert.Equal(["u", "v"], Receipts(result.Messages).Select(r => r.OwnerId));
        Assert.Empty(owner.Buffs);
        Assert.Equal(before, owner.GetStat(StatType.Bili));
    }

    [Fact]
    public void DispelRespectsCategoryProtectionOwnerAndLimitBeforeCallbacks()
    {
        var filter = new DispelFilter { Limit = 1, OwnSourceOnly = true, Category = "seal" };
        var clear = new RemoveNegativeBuffsBattleEffectDefinition(new SelfBattleUnitSelectorDefinition())
            { DispelFilter = filter };
        var owner = CreateUnit("u", 1, new(0, 0), talents: [EventTalent("wash", MistHook(HookTiming.BeforeActionStart, clear))]);
        var rules = new BuffRules { PerSource = true, Category = "seal" };
        var mist = MistStatus(rules, true);
        owner.TryApplyBuff(new(mist, 1, 3, "v", 0));
        owner.TryApplyBuff(new(MistStatus(rules with { Category = "frost" }, true, "ice"), 1, 3, owner.Id, 0));
        owner.TryApplyBuff(new(MistStatus(rules with { Dispellable = false }, true, "bound"), 1, 3, owner.Id, 0));
        owner.TryApplyBuff(new(mist, 2, 3, owner.Id, 0));
        owner.TryApplyBuff(new(MistStatus(rules, true, "other"), 1, 3, owner.Id, 0));
        owner.ActionGauge = 100;
        var field = new BattleState(new BattleGrid(4, 4), [owner]);
        var result = FeeEngine().BeginAction(field, owner.Id);
        Assert.Equal("dispelled", Assert.Single(Receipts(result.Messages)).Outcome);
        Assert.Equal(["mist", "ice", "bound", "other"], owner.ActiveBuffs.Select(b => b.Definition.Id));
        Assert.Equal("v", owner.TryGetBuff("mist")!.SourceUnitId);
    }

    [Fact]
    public void DefeatedSourceOnlyWithdrawsItsOwnTemporaryContribution()
    {
        var actor = StageCaster([Direct(100)]);
        var enemy = CreateUnit("e", 2, new(1, 1), hp: 50);
        var buff = MistStatus(new() { RequiresSource = true, PerSource = true, Dispellable = false });
        actor.TryApplyBuff(new(buff, 1, 2, enemy.Id, 0));
        actor.TryApplyBuff(new(buff, 2, 4, actor.Id, 0));
        var facts = SettleHit(actor, enemy);
        Assert.Equal("sourceLost", Assert.Single(Receipts(facts)).Outcome);
        Assert.Equal(actor.Id, Assert.Single(actor.ActiveBuffs).SourceUnitId);
    }

    [Theory]
    [InlineData(true, false, false, "ineligible")]
    [InlineData(false, true, false, "immune")]
    [InlineData(false, false, false, "resisted")]
    [InlineData(false, false, true, "applied")]
    public void EligibilityAndImmunityPrecedeOptionalResistance(bool ally, bool immune, bool ignore, string result)
    {
        var negative = MistStatus(new() { EnemiesOnly = true, ImmuneWhile = "wall", IgnoreResistance = ignore }, true);
        var apply = MistEffect(negative, 1, 2) with { Target = ally ? new SelfBattleUnitSelectorDefinition() :
            new AllEnemiesBattleUnitSelectorDefinition() };
        var owner = CreateUnit("u", 1, new(0, 0), talents: [EventTalent("mist", MistHook(HookTiming.BeforeActionStart, apply))]);
        var target = CreateUnit("v", 2, new(1, 0), stats: new Dictionary<StatType, int> { [StatType.AntiDebuff] = 1 });
        if (immune) target.TryApplyBuff(new(MistStatus(new(), id: "wall"), 1, 2, target.Id, 0));
        owner.ActionGauge = 100;
        var field = new BattleState(new BattleGrid(4, 4), [owner, target]);
        var log = Receipts(FeeEngine().BeginAction(field, owner.Id).Messages);
        Assert.Equal(result, Assert.Single(log).Outcome);
        Assert.Equal(result == "applied", target.HasBuff("mist"));
    }

    [Theory]
    [InlineData(300, 2)]
    [InlineData(301, 1)]
    public void HpInterventionOnlyDropsThePendingNegative(int damage, int layers)
    {
        var negative = MistStatus(new() { Level = "add" }, true);
        var good = MistStatus(new(), id: "good");
        var actor = StageCaster([Direct(damage)], buffs: [new(negative, chance: 100), new(good, chance: 100)]);
        var target = ThresholdTarget();
        target.TryApplyBuff(new(negative, 1, 2, actor.Id, 0));
        var facts = SettleHit(actor, target);
        Assert.Equal(layers, target.TryGetBuff("mist")!.Level);
        Assert.True(actor.HasBuff("good"));
        Assert.Equal(layers, Receipts(facts).Length);
    }

    [Fact]
    public void SourceOwnedShieldSpendsTheProviderSelectedByHookOrder()
    {
        var buff = MistStatus(new() { PerSource = true }, false, "shell",
            Settle(new AbsorbDamageEffect(PerUnit: 10, BuffId: "shell")));
        var actor = StageCaster([Direct(20)]);
        var target = CreateUnit("guard", 2, new(1, 1));
        target.TryApplyBuff(new(buff, 4, 4, target.Id, 0));
        target.TryApplyBuff(new(buff, 2, 4, actor.Id, 0));
        var facts = SettleHit(actor, target);
        var remaining = Assert.Single(target.ActiveBuffs);
        Assert.Equal((target.Id, 4), (remaining.SourceUnitId, remaining.Level));
        Assert.Equal(actor.Id, Assert.Single(Receipts(facts)).OwnerId);
        Assert.Equal(100, target.Hp);
    }

    [Fact]
    public void OnlyNewShieldLevelsCountWhenOverflowHitsACap()
    {
        var ward = MistStatus(new() { Level = "add", MaxLevel = 4 }, id: "ward");
        var rule = new ResourceFlowEffect("hp", new("actual"), Shield: new("ward", 10, 3));
        rule.Resolve(TestContentFactory.CreateRepository(buffs: [ward]));
        var actor = StageCaster([Direct(30)], talents: [EventTalent("grant", Settle(rule))]);
        actor.RestoreHp(1000);
        actor.TryApplyBuff(new(ward, 3, 2, actor.Id, 0));
        var log = SettleHit(actor, CreateUnit("enemy", 2, new(1, 1)));
        Assert.Equal(1, Assert.Single(Flows(log)).ShieldLevels);
        Assert.Equal(4, Assert.Single(actor.ActiveBuffs).Level);
    }

    [Theory]
    [InlineData(true, 0)]
    [InlineData(false, 1)]
    public void ExpiryRewardDoesNotRunOnDispel(bool dispel, int reward)
    {
        var mist = MistStatus(new() { Clock = "actionEnd" }, true);
        var talent = EventTalent("expiry",
            MistHook(HookTiming.OnBuffRemoved, new AddRageBattleEffectDefinition(new SelfBattleUnitSelectorDefinition(), 1))
                with { Conditions = [new ContextBuffIdBattleHookConditionDefinition(mist.Id) { RemovalReason = "expired" }] });
        var clean = EventTalent("clean", MistHook(HookTiming.BeforeActionStart,
            new RemoveNegativeBuffsBattleEffectDefinition(new SelfBattleUnitSelectorDefinition())));
        var owner = CreateUnit("u", 1, new(0, 0), talents: dispel ? [talent, clean] : [talent]);
        owner.TryApplyBuff(new(mist, 1, 1, "u", 0));
        owner.ActionGauge = 100;
        var field = new BattleState(new BattleGrid(4, 4), [owner]);
        var engine = FeeEngine();
        engine.BeginAction(field, owner.Id);
        engine.EndAction(field, owner.Id);
        Assert.Empty(owner.Buffs);
        Assert.Equal(reward, owner.Rage);
    }

    [Theory]
    [InlineData("renew", false, "absent", 0)]
    [InlineData("renew", true, "unchanged", 0)]
    [InlineData("replace", true, "replaced", 1)]
    [InlineData("first", true, "kept", 0)]
    public void OnlyCommittedChangesSpendASuccessBudget(string mode, bool present, string outcome, int count)
    {
        var mist = MistStatus(new());
        var hook = MistHook(HookTiming.BeforeActionStart, MistEffect(mist, 7, 2, mode)) with
            { Continuation = new() { CheckOnly = true, Limit = 1, Counter = "mist" } };
        var owner = CreateUnit("u", 1, new(0, 0), talents: [EventTalent("mark", hook)]);
        if (present) owner.TryApplyBuff(new(mist, 5, 8, "v", 0));
        owner.ActionGauge = 100;
        var field = new BattleState(new BattleGrid(4, 4), [owner]);
        var result = FeeEngine().BeginAction(field, owner.Id);
        Assert.Equal(outcome, Receipts(result.Messages)[0].Outcome);
        Assert.Equal(count, owner.GetAbilityUsageCount("hook:success:mist"));
        if (count == 1)
        {
            var current = Assert.Single(owner.ActiveBuffs);
            Assert.Equal(("u", 7, 2), (current.SourceUnitId, current.Level, current.RemainingTurns));
        }
    }

    [Fact]
    public void AbsorptionExhaustsOneSourceEvenWhenProtectedFromDispel()
    {
        var shield = MistStatus(new() { PerSource = true, Dispellable = false });
        var actor = StageCaster([Direct(30)]);
        var target = CreateUnit("guard", 2, new(1, 1), talents:
            [EventTalent("barrier", Settle(new AbsorbDamageEffect(PerUnit: 10, BuffId: shield.Id)))]);
        target.TryApplyBuff(new(shield, 2, 4, actor.Id, 0));
        target.TryApplyBuff(new(shield, 3, 4, target.Id, 0));
        var facts = SettleHit(actor, target);
        Assert.Equal(10, Primary(facts).Amount);
        Assert.Equal("depleted", Assert.Single(Receipts(facts)).Outcome);
        Assert.Equal(3, Assert.Single(target.ActiveBuffs).Level);
    }
}

public sealed partial class ModSystemTests
{
    private static ModContentInput MistAddon(string json, bool enable = true)
    {
        var input = TableInput("[]") with { EnableFoundation = true, EnableBuffRules = enable };
        File.WriteAllText(Path.Combine(input.ModDirectoryPath, "data", "buffs.json"), $$$"""
            [{"id":"mist","name":"雾","isDebuff":true,"buffRules":{{{json}}}}]
            """);
        return input;
    }

    [Theory]
    [InlineData("1.5", false, false)]
    [InlineData("1.6", true, false)]
    [InlineData("1.6", false, true)]
    public void StatusRulesRequireTheirOwnAuthorsCapability(string version, bool optional, bool enabled)
    {
        var mod = CreateContext(CreateTempProjectDataRoot(), "misty", ModType.Game);
        var manifest = mod.Manifest with { Capabilities = [new("rules.foundation", version, optional)] };
        Assert.Equal(enabled, ModCapabilities.RequestsBuffRules(manifest));
        var input = MistAddon("""{"perSource":true,"duration":"keep"}""", enabled);
        var primary = TableBase with { EnableFoundation = true, EnableBuffRules = true };
        var loader = new JsonContentLoader();
        if (!enabled)
        {
            Assert.Contains("rules.foundation 1.6", Assert.Throws<ContentLoadException>(
                () => loader.LoadFromMods([primary, input])).Message);
            return;
        }
        var buff = loader.LoadFromMods([primary, input]).GetBuff("mist");
        Assert.True(buff.BuffRules!.PerSource);
        Assert.Equal("keep", buff.BuffRules.Duration);
    }

    [Theory]
    [InlineData("duration","infinite")]
    [InlineData("pauseWhile","mist")]
    [InlineData("immuneWhile","missing")]
    [InlineData("maxLevel",0)]
    [InlineData("intervalTicks",-1)]
    [InlineData("clock","round")]
    public void InvalidStatusRulesAreRejectedDuringAssembly(string field, object value)
    {
        var input = MistAddon(System.Text.Json.JsonSerializer.Serialize(new Dictionary<string, object> { [field] = value }));
        Assert.Contains("buffRules", Assert.Throws<InvalidOperationException>(
            () => new JsonContentLoader().LoadFromMods([TableBase, input])).Message);
    }

    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, 0)]
    [InlineData(true, 1)]
    public void ADispelPatchIsCheckedEvenWhenTheGameIsEnabled(bool enabled, int limit)
    {
        var input = ConditionalPatch($$$"""
            {"type":"hook","timing":"BeforeActionStart","effects":[{"type":"remove_negative_buffs",
            "target":{"type":"self"},"dispelFilter":{"category":"seal","limit":{{{limit}}}}}]}
            """) with { EnableBuffRules = enabled };
        var primary = TableBase with { EnableFoundation = true, EnableBuffRules = true };
        var loader = new JsonContentLoader();
        if (enabled && limit > 0)
        {
            var hook = Assert.Single(loader.LoadFromMods([primary, input]).Equipments["iron_blade"].Affixes.OfType<HookAffix>());
            Assert.Equal("seal", Assert.IsType<RemoveNegativeBuffsBattleEffectDefinition>(Assert.Single(hook.Effects)).DispelFilter!.Category);
            return;
        }
        Assert.Contains(enabled ? "dispelFilter" : "rules.foundation 1.6",
            Assert.ThrowsAny<InvalidOperationException>(() => loader.LoadFromMods([primary, input])).Message);
    }
}
