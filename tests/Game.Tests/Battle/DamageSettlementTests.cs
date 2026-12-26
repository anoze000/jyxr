using Game.Application.Mods;
using Game.Content.Loading;
using Game.Core.Affix;
using Game.Core.Battle;
using Game.Core.Definitions;
using Game.Core.Definitions.Skills;
using Game.Core.Model;
using Game.Expressions;

namespace Game.Tests;

public sealed partial class BattleEngineTests
{
    private static HookAffix Settle(SettlementEffect definition, int priority = 10, string? once = null) => new()
    {
        Timing = definition is ResourceFlowEffect ? HookTiming.OnDamageDealt : HookTiming.BeforeDamageApplied,
        Priority = priority, Effects = [definition],
        Continuation = new() { CheckOnly = true, Counter = once ?? "", Limit = once == null ? null : 1 }
    };

    private static BattleFact[] SettleHit(BattleUnit actor, BattleUnit target, params BattleUnit[] others)
    {
        var field = new BattleState(new BattleGrid(6, 6), [actor, target, .. others]);
        return StrikeStages(FeeEngine(), field, actor, target).Messages.OfType<BattleFact>().ToArray();
    }

    private static BattleDamageEvent Primary(BattleFact[] facts) =>
        Assert.Single(facts, f => f.Damage?.Origin == BattleDamageOrigin.Skill).Damage!;
    private static ResourceReceipt[] Flows(BattleFact[] facts) =>
        facts.Select(f => f.Flow).OfType<ResourceReceipt>().ToArray();

    [Theory]
    [InlineData("actual", 200, 15, 15, 0)]
    [InlineData("actual", 995, 15, 5, 10)]
    [InlineData("actual", 1000, 15, 0, 15)]
    [InlineData("requested", 200, 50, 50, 0)]
    [InlineData("incoming", 200, 20, 20, 0)]
    public void LifeDrainSeparatesRequestLimitOverkillAndRecipientSpace(string basis, int hp, int offer, int gain, int excess)
    {
        var effect = new ResourceFlowEffect("hp", new(basis, 0.5));
        var actor = StageCaster([Direct(100) with { Cap = 40 }],
            talents: [EventTalent("drink", Settle(effect, once: "drain"))]);
        actor.RestoreHp(hp - actor.Hp);
        var target = CreateUnit("guard", 2, new(1, 1), hp: 30);
        var facts = SettleHit(actor, target);
        Assert.Equal(new DamageReceipt(100, 40, 30, 30), Primary(facts).Receipt);
        var f = Assert.Single(Flows(facts));
        Assert.Equal((offer, offer, gain, excess), (f.Requested, f.Offered, f.Received, f.Overflow));
        Assert.Equal(hp + gain, actor.Hp);
        Assert.Equal(gain > 0 ? 1 : 0, actor.GetAbilityUsageCount("hook:success:drain"));
        Assert.Single(facts, f => f.Kind == BattleFactKind.UnitDefeated);
    }

    [Theory]
    [InlineData(110, 100, 1)]
    [InlineData(55, 45, 0)]
    [InlineData(210, 200, 2)]
    public void ExcessUsesTheActualRecoveryGapAndTheDeclaredShieldCost(int request, int excess, int levels)
    {
        var guard = new BuffDefinition { Id = "shell", Name = "shell", IsDebuff = false };
        var effect = new ResourceFlowEffect("hp", new("fixed", request),
            Shield: new("shell", 0.1, 999, ScaleByMaxMp: true));
        effect.Resolve(TestContentFactory.CreateRepository(buffs: [guard]));
        var actor = StageCaster([Direct(100)], talents: [EventTalent("drink", Settle(effect))], mp: 1000);
        actor.RestoreHp(790);
        var flow = Assert.Single(Flows(SettleHit(actor, CreateUnit("guard", 2, new(1, 1), maxHp: 500))));
        Assert.Equal((10, excess, levels), (flow.Received, flow.Overflow, flow.ShieldLevels));
        Assert.Equal(levels, actor.TryGetBuff("shell")?.Level ?? 0);
        if (levels > 0) Assert.Equal(999, actor.TryGetBuff("shell")!.RemainingTurns);
    }

    [Theory]
    [InlineData(2, true, true, true, 100, 150, 40)]
    [InlineData(2, false, true, true, 100, 0, 0)]
    [InlineData(1, true, true, false, 100, 0, 0)]
    [InlineData(2, true, false, true, 100, 75, 40)]
    [InlineData(1, false, false, true, 0, 150, 0)]
    [InlineData(2, true, true, true, 0, 150, 0)]
    public void SiphonUsesDistinctCurrentAndBattleLimitsWithExplicitEnergy(int distance, bool far, bool learned,
        bool enabled, int energy, int main, int extra)
    {
        var session = EventSession();
        using var lease = session.ModState.Enter("battle");
        if (enabled) session.ModState.SetRule("bell:battle", ExpressionValue.FromNumber(1));
        var effect = new ResourceFlowEffect("mp",
            new("targetMp", SourceMpCap: 0.4, PerDistance: true, DoubleIfLearned: "deep",
                Contest: new(StatType.Fuyuan, StatType.Dingli, 0.05, 0.15, BehindLow: 0.03, BehindHigh: 0.05)),
            "siphon", Range: 1, ExtendWith: "reach", Extra: new("energy", 0.4));
        var hook = Settle(effect) with { WindowKey = "open", EventRule = new(Test: Field("battle", "eq", 1)) };
        var actor = StageCaster([Direct(120) with { Energy = new("zero", [new("add", energy)]) }],
            talents: [EventTalent("flow", hook)], mp: 1500);
        if (far) actor.Character.LearnTalent(EventTalent("reach"));
        if (learned) actor.Character.LearnTalent(EventTalent("deep"));
        actor.Character.AddBaseStat(StatType.Fuyuan, 100);
        actor.DamageMp(497);
        var target = CreateUnit("guard", 2, new(distance, 1), maxHp: 400, maxMp: 1000);
        var field = new BattleState(new BattleGrid(6, 4), [actor, target]);
        var estimate = new BattleDamageEstimator().Estimate(actor, target, actor.Character.ExternalSkills.Single());
        Assert.Equal((120, 1003, 1000), (estimate.Damage, actor.Mp, target.Mp));
        var facts = StrikeStages(EventEngine(session), field, actor, target).Messages.OfType<BattleFact>().ToArray();
        Assert.Equal(energy, Primary(facts).Receipt!.Value.Energy);
        Assert.Equal((1500 + main, 1000 + main + extra), (actor.MaxMp, actor.Mp));
        Assert.Equal((1000 - main, 1000 - main - extra), (target.MaxMp, target.Mp));
        Assert.Equal(main == 0 ? 0 : extra > 0 ? 2 : 1, Flows(facts).Length);
        if (main > 0)
        {
            var receipt = Flows(facts)[0];
            Assert.Equal((main, main, main, 0), (receipt.Debited, receipt.Received, receipt.LimitMoved, receipt.Clipped));
            if (extra > 0) Assert.Equal(0, Flows(facts)[1].LimitMoved);
            Assert.Equal(-main, target.ExplainStat(StatType.MaxMp).Contributions.Last().Delta);
        }
        Assert.Equal(1000, new BattleUnit("next", target.Character, 2, new(0, 1)).MaxMp);
    }

    [Theory]
    [InlineData(false, 30, 30, 5, 25)]
    [InlineData(true, 30, 5, 5, 0)]
    [InlineData(false, 2, 2, 2, 0)]
    [InlineData(false, 0, 0, 0, 0)]
    public void CurrentOnlyTransferCannotMintOrExceedAnAvailableBalance(bool fit, int mp, int paid, int received, int overflow)
    {
        var effect = new ResourceFlowEffect("mp", new("fixed", 50), "drain", FitReceiver: fit);
        var actor = StageCaster([Direct(1)], talents: [EventTalent("drain", Settle(effect))]);
        actor.DamageMp(2);
        var target = CreateUnit("guard", 2, new(1, 1), mp: mp);
        var receipt = Assert.Single(Flows(SettleHit(actor, target)));
        Assert.Equal((paid, received, overflow), (receipt.Debited, receipt.Received, receipt.Overflow));
        Assert.Equal((mp - paid, 35 + received), (target.Mp, actor.Mp));
        Assert.Equal((30, 40), (target.MaxMp, actor.MaxMp));
    }

    [Theory]
    [InlineData(14, 10, "hp", 4)]
    [InlineData(3, 1, "mp", 2)]
    public void TemporaryReductionsRecordOnlyTheFloorBoundDelta(int initial, int min, string key, int expected)
    {
        var rule = new ResourceFlowEffect(key, new("fixed", 20), "lower", Floor: min);
        var actor = StageCaster([Direct(1)], talents: [EventTalent("loss", Settle(rule))]);
        var target = CreateUnit("guard", 2, new(1, 1), maxHp: 14, maxMp: 3);
        var receipt = Assert.Single(Flows(SettleHit(actor, target)));
        Assert.Equal(expected, receipt.LimitMoved);
        Assert.Equal(initial - expected, key == "hp" ? target.MaxHp : target.MaxMp);
        Assert.Equal(min, key == "hp" ? target.Hp : target.Mp);
        Assert.Equal(initial, target.Character.GetBaseStat(key == "hp" ? StatType.MaxHp : StatType.MaxMp));
    }

    [Fact]
    public void TemporaryScalingAndExplicitBaseTransferHaveDifferentLifetimes()
    {
        var lower = new ResourceFlowEffect("mp", new("targetMaxMp", 0.25), "lower", ScaleCurrent: true);
        var actor = StageCaster([Direct(1)], talents: [EventTalent("loss", Settle(lower))]);
        var target = CreateUnit("guard", 2, new(1, 1), maxMp: 1000, mp: 600);
        var receipt = Assert.Single(Flows(SettleHit(actor, target)));
        Assert.Equal((750, 450, 250, 150), (target.MaxMp, target.Mp, receipt.LimitMoved, receipt.Clipped));
        target.Character.AddBaseStat(StatType.MaxMp, 40);
        Assert.Equal(790, target.MaxMp);
        var next = new BattleUnit("next", target.Character, 2, new(1, 1));
        Assert.Equal(1040, next.MaxMp);
        var mover = StageCaster([Direct(1)], talents: [EventTalent("gain", Settle(
            new ResourceFlowEffect("mp", new("fixed", 40), "limit", Permanent: true)))]);
        var permanent = Assert.Single(Flows(SettleHit(mover, next)));
        Assert.Equal(40, permanent.LimitMoved);
        Assert.Equal((1000, 80), (target.Character.GetBaseStat(StatType.MaxMp), mover.Character.GetBaseStat(StatType.MaxMp)));
    }

    [Theory]
    [InlineData(301, 2, 90, 90, 31)]
    [InlineData(299, 2, 299, 0, 0)]
    [InlineData(301, 1, 301, 0, 0)]
    [InlineData(300, 2, 90, 90, 30)]
    public void FormationSplitsAtThresholdAndDropsOnlyDeclaredRemainders(int amount, int friends,
        int primary, int loss, int discarded)
    {
        var group = new RouteDamageEffect(new AllAlliesBattleUnitSelectorDefinition(false),
            "share", 0.9, MinimumAllies: 2, Threshold: 0.2, Remainder: "discard");
        var talent = EventTalent("line", Settle(group));
        var actor = StageCaster([Direct(amount)]);
        var target = CreateUnit("main", 2, new(1, 1), maxHp: 1500, talents: [talent]);
        var side = Enumerable.Range(0, friends).Select(i => CreateUnit($"side{i}", 2, new(2, i),
            maxHp: 200, talents: [talent])).ToArray();
        var facts = SettleHit(actor, target, side);
        Assert.Equal(primary, Primary(facts).Amount);
        Assert.All(side, unit => Assert.Equal(200 - loss, unit.Hp));
        Assert.Equal(discarded, facts.SingleOrDefault(f => f.Route != null)?.Route?.Discarded ?? 0);
        Assert.Equal(loss > 0 ? 3 : 1, facts.Count(f => f.Damage != null));
    }

    [Theory]
    [InlineData("primary", 35, 33, 0)]
    [InlineData("first", 33, 35, 0)]
    [InlineData("discard", 33, 33, 2)]
    public void IntegerRemainderIsPaidOnceInBattleOrder(string policy, int main, int first, int discarded)
    {
        var group = new RouteDamageEffect(new AllAlliesBattleUnitSelectorDefinition(false),
            "share", Remainder: policy);
        var actor = StageCaster([Direct(101)]);
        var target = CreateUnit("main", 2, new(1, 1), talents: [EventTalent("line", Settle(group))]);
        var a = CreateUnit("a", 2, new(2, 0));
        var b = CreateUnit("b", 2, new(2, 1));
        var facts = SettleHit(actor, target, a, b);
        Assert.Equal((main, first, 33), (100 - target.Hp, 100 - a.Hp, 100 - b.Hp));
        Assert.Equal(discarded, Assert.Single(facts, f => f.Route != null).Route!.Discarded);
    }

    [Theory]
    [InlineData(false, false, 50, 30, 50, 25)]
    [InlineData(true, false, 50, 30, 80, 40)]
    [InlineData(true, true, 71, 29, 100, 50)]
    public void TransferCreditsOnlyAssignedActualLossAndCannotBounce(bool credit, bool keepAlive,
        int main, int loss, int total, int gain)
    {
        var protect = new RouteDamageEffect(new NearbyAlliesBattleUnitSelectorDefinition(1, false),
            Rate: 0.5, IncludeInAttack: credit, KeepAlive: keepAlive);
        var talent = EventTalent("link", Settle(protect));
        var actor = StageCaster([Direct(100)], Fee(SkillChargePoint.EachHit),
            [EventTalent("drink", Settle(new ResourceFlowEffect("hp", new("dealt", 0.5))))]);
        var target = CreateUnit("guard", 2, new(1, 1), talents: [talent]);
        var friend = CreateUnit("friend", 2, new(2, 1), hp: 30, talents: [talent]);
        var far = CreateUnit("far", 2, new(4, 1), talents: [talent]);
        var facts = SettleHit(actor, target, friend, far);
        Assert.Equal(new DamageReceipt(100, main, main, total), Primary(facts).Receipt);
        Assert.Equal((200 + gain, 30 - loss, 100, 37), (actor.Hp, friend.Hp, far.Hp, actor.Mp));
        Assert.Single(facts, f => f.Route != null);
        Assert.Single(facts, f => f.Damage?.Origin == BattleDamageOrigin.Transfer);
        Assert.Equal(keepAlive ? 0 : 1, facts.Count(f => f.Kind == BattleFactKind.UnitDefeated));
    }

    [Theory]
    [InlineData(true, 20, 50)]
    [InlineData(false, 35, 35)]
    public void PriorityDecidesWhetherThirtyPointsAreAbsorbedBeforeOrAfterSharing(bool routeFirst, int primary, int ally)
    {
        var group = new RouteDamageEffect(new AllAlliesBattleUnitSelectorDefinition(false), "share");
        var actor = StageCaster([Direct(100)]);
        var target = CreateUnit("guard", 2, new(1, 1), talents:
            [EventTalent("wall", Settle(group, routeFirst ? 20 : 1), Settle(new AbsorbDamageEffect()))]);
        var friend = CreateUnit("friend", 2, new(2, 1));
        var facts = SettleHit(actor, target, friend);
        Assert.Equal((primary, ally, 0), (Primary(facts).Amount, 100 - friend.Hp, target.Mp));
        Assert.Equal(30, Assert.Single(facts, f => f.Absorption != null).Absorption!.Prevented);
    }

    [Theory]
    [InlineData(200, 200, 400)]
    [InlineData(100, 0, 0)]
    [InlineData(405, 405, 810)]
    [InlineData(999, 405, 810)]
    public void MpAbsorptionSpendsOnlyRealBalanceAndHonoursStrictThreshold(int mp, int spent, int absorbed)
    {
        var talent = EventTalent("ward", Settle(new AbsorbDamageEffect(0.81, 2, AboveMpRatio: 0.1)));
        var target = CreateUnit("guard", 2, new(1, 1), maxHp: 2000, maxMp: 1000, mp: mp, talents: [talent]);
        var facts = SettleHit(StageCaster([Direct(1000)]), target);
        Assert.Equal(mp - spent, target.Mp);
        Assert.Equal(1000 - absorbed, Primary(facts).Amount);
        if (spent > 0) Assert.Equal(new DamageAbsorption("mp", 1000, 810, spent, absorbed, 1000 - absorbed),
            Assert.Single(facts, f => f.Absorption != null).Absorption);
    }

    [Theory]
    [InlineData(9, 1000, "floor", 3, 0)]
    [InlineData(29, 1000, "floor", 1, 0)]
    [InlineData(39, 1000, "floor", 0, 9)]
    [InlineData(29, 1000, "ceil", 0, 0)]
    [InlineData(9, 99, "floor", 3, 9)]
    public void ShieldChargeAndAbsorbedDamageAreNotTheSameNumber(int damage, int mp, string rounding,
        int left, int remaining)
    {
        var effect = new AbsorbDamageEffect(PerUnit: 0.01, BuffId: "shield", ScaleByMaxMp: true, CostRounding: rounding);
        var target = CreateUnit("guard", 2, new(1, 1), maxMp: mp, talents: [EventTalent("ward", Settle(effect))]);
        target.TryApplyBuff(new(new BuffDefinition { Id = "shield", Name = "shield", IsDebuff = false }, 3, 4, target.Id, 0));
        var facts = SettleHit(StageCaster([Direct(damage)]), target);
        Assert.Equal((remaining, left, mp), (Primary(facts).Amount, target.TryGetBuff("shield")?.Level ?? 0, target.Mp));
    }

    [Theory]
    [InlineData("miss")]
    [InlineData("zero")]
    [InlineData("bypass")]
    public void DisabledResponsesCannotClaimAWindowOrPayForAMiss(string reason)
    {
        var hit = Direct(reason == "zero" ? 0 : 40);
        if (reason == "bypass") hit = hit with { Spec = hit.Spec with
            { Responses = BattleDamageResponse.All & ~(BattleDamageResponse.Absorb | BattleDamageResponse.Lifesteal) } };
        var actor = StageCaster([hit], Fee(SkillChargePoint.EachHit),
            [EventTalent("drain", Settle(new ResourceFlowEffect("hp", new("actual")), once: "drink"))]);
        var ward = Settle(new AbsorbDamageEffect(), once: "ward");
        var target = CreateUnit("guard", 2, new(1, 1), talents:
            [EventTalent("wall", reason == "miss" ? [ward, CreateBeforeHitCancelHook()] : [ward])]);
        var facts = SettleHit(actor, target);
        Assert.DoesNotContain(facts, f => f.Flow != null || f.Absorption != null);
        Assert.Equal(reason != "miss", Primary(facts).Receipt.HasValue);
        Assert.Equal((reason == "miss" ? 40 : 37, 200, 30), (actor.Mp, actor.Hp, target.Mp));
        Assert.Equal(0, target.GetAbilityUsageCount("hook:success:ward"));
        Assert.Equal(0, actor.GetAbilityUsageCount("hook:success:drink"));
    }
    [Theory]
    [InlineData(4, false)]
    [InlineData(5, true)]
    public void SkillPaymentPrecedesTransferAndCannotBeRepeated(int funds, bool accepted)
    {
        var art = TestContentFactory.CreateExternalSkill("draw", mpCost: 5, cooldown: 0, powerBase: 1,
            castSize: 2, impactType: SkillImpactType.SingleTarget, impactSize: 0);
        var effect = new ResourceFlowEffect("hp", new("actual", 0.5));
        var actor = CreateUnit("actor", 1, new(0, 1), maxMp: funds, hp: 95,
            talents: [EventTalent("drink", Settle(effect))],
            externalSkills: [new InitialExternalSkillEntryDefinition(art, 1)]);
        actor.Character.Definition.BindRules(new CharacterRules
        {
            Stats = Array.Empty<StatBinding>().ToLookup(s => s.Stat),
            DamagePlans = new Dictionary<string, SkillDamagePlan> { ["draw"] = new("test", [Direct(100)]) },
            Budgets = new Dictionary<string, SkillBudget> { ["draw"] = Fee(SkillChargePoint.Success) }
        });
        var target = CreateUnit("guard", 2, new(1, 1), hp: 30);
        var field = new BattleState(new BattleGrid(4, 4), [actor, target]);
        var engine = FeeEngine();
        actor.ActionGauge = 100;
        Assert.True(engine.BeginAction(field, actor.Id).Success);
        var skill = actor.Character.ExternalSkills.Single();
        var attempt = engine.CastSkill(field, actor.Id, skill, target.Position);
        Assert.Equal(accepted, attempt.Success);
        Assert.Equal(accepted ? 1 : 0, Payments(attempt.Messages).Count(p => p.Outcome == "charged"));
        Assert.False(engine.CastSkill(field, actor.Id, skill, target.Position).Success);
        Assert.Equal(accepted ? (0, 100, 0) : (4, 95, 30), (actor.Mp, actor.Hp, target.Hp));
    }

    [Theory]
    [InlineData(100, 100, 120)]
    [InlineData(200, 100, 150)]
    [InlineData(0, 100, 50)]
    public void ContestUsesBoundedDifferenceAndDoesNotRollAtAnEndpoint(int attack, int defence, int expected)
    {
        var session = EventSession();
        using var lease = session.ModState.Enter("battle");
        var amount = new FlowAmount("targetMp", Contest: new(StatType.Fuyuan, StatType.Dingli, 0.05, 0.15));
        var hook = Settle(new ResourceFlowEffect("mp", amount, "drain")) with
            { WindowKey = "rate", EventRule = new() };
        var actor = StageCaster([Direct(1)], talents: [EventTalent("test", hook)], mp: 1600);
        actor.Character.AddBaseStat(StatType.Fuyuan, attack);
        actor.DamageMp(200);
        var target = CreateUnit("guard", 2, new(1, 1), maxMp: 1000,
            stats: new Dictionary<StatType, int> { [StatType.Dingli] = defence });
        var result = StrikeStages(EventEngine(session, new FixedRandomService(0.7)),
            new BattleState(new BattleGrid(4, 4), [actor, target]), actor, target);
        var trace = Assert.Single(Decisions(result.Messages));
        Assert.Equal(expected, 1000 - target.Mp);
        Assert.Equal(attack == defence ? 1 : 0, trace.Window!.Draws.Count);
    }

    [Theory]
    [InlineData(40, 5, 35)]
    [InlineData(0, 0, 0)]
    public void OnlyTheUnreceivedExtraBecomesOverflow(int energy, int gain, int overflow)
    {
        var actor = StageCaster([Direct(1) with { Energy = new("zero", [new("add", energy)]) }],
            talents: [EventTalent("drain", Settle(new ResourceFlowEffect("mp", new("fixed", 150), "siphon",
                Extra: new("energy"))))], mp: 1000);
        actor.DamageMp(2);
        var target = CreateUnit("guard", 2, new(1, 1), maxMp: 200);
        var receipts = Flows(SettleHit(actor, target));
        Assert.Equal((1150, 1145 + gain, 50, 50 - energy), (actor.MaxMp, actor.Mp, target.MaxMp, target.Mp));
        Assert.Equal(overflow, receipts.Sum(f => f.Overflow));
        Assert.Equal(energy > 0 ? 2 : 1, receipts.Length);
    }

    [Fact]
    public void ExtraLegCannotDrainMoreThanTheBalanceLeftAfterTheFirst()
    {
        var actor = StageCaster([Direct(1)],
            talents: [EventTalent("drain", Settle(new ResourceFlowEffect("mp", new("fixed", 150), "siphon",
                Extra: new("fixed", 40))))], mp: 1000);
        actor.DamageMp(100);
        var target = CreateUnit("guard", 2, new(1, 1), maxMp: 160);
        var legs = Flows(SettleHit(actor, target));
        Assert.Equal((40, 10, 10), (legs[1].Requested, legs[1].Debited, legs[1].Received));
        Assert.Equal((1057, 0), (actor.Mp, target.Mp));
    }

    [Fact]
    public void AShieldCanUseOverflowEvenIfTheHpBarIsAlreadyFull()
    {
        var ward = new BuffDefinition { Id = "ward", Name = "ward", IsDebuff = false };
        var rule = new ResourceFlowEffect("hp", new("actual"), Shield: new("ward", 10, 3));
        rule.Resolve(TestContentFactory.CreateRepository(buffs: [ward]));
        var actor = StageCaster([Direct(30)], talents: [EventTalent("grant", Settle(rule, once: "ward"))]);
        actor.RestoreHp(1000);
        var target = CreateUnit("guard", 2, new(1, 1));
        var outcome = Assert.Single(Flows(SettleHit(actor, target)));
        Assert.Equal((0, 30, 3), (outcome.Received, outcome.Overflow, outcome.ShieldLevels));
        Assert.Equal(1, actor.GetAbilityUsageCount("hook:success:ward"));
    }
}

public sealed partial class ModSystemTests
{
    [Theory]
    [InlineData("1.4", false, true, false)]
    [InlineData("1.5", true, true, false)]
    [InlineData("1.5", false, false, false)]
    [InlineData("1.5", false, true, true)]
    public void PermanentLimitsRequireAnExplicitStructuralPackage(string version, bool optional,
        bool structural, bool allowed)
    {
        var mod = CreateContext(CreateTempProjectDataRoot(), "settle", ModType.Game);
        var manifest = mod.Manifest with
        {
            SaveImpact = structural ? SaveImpact.Structural : SaveImpact.Gameplay,
            Capabilities = [new("rules.foundation", version, optional), new("rules.permanentLimits", "1.0")]
        };
        Assert.Equal(allowed, ModCapabilities.RequestsPermanentLimits(manifest));
    }

    [Theory]
    [InlineData(false, "zero", false)]
    [InlineData(true, "damage", false)]
    [InlineData(true, "zero", true)]
    public void EnergyIsIndependentOfTrueDamageAndNeedsItsOwnDeclaration(bool enabled, string basis, bool valid)
    {
        var input = BoundInput($$$"""
            {"damage":[{"id":"energy","skill":"basic_attack","hits":[{"energy":{"start":"{{{basis}}}","steps":[]} }]}]}
            """) with { EnableDamageStages = true, EnableSettlement = enabled };
        var loader = new JsonContentLoader();
        if (!valid)
        {
            Assert.Throws<ContentLoadException>(() => loader.LoadFromMods([TableBase, input]));
            return;
        }
        var result = loader.LoadFromMods([TableBase, input]);
        Assert.Equal(basis, result.GetCharacter("ally_warrior").Rules!.DamagePlans["basic_attack"].Hits.Single().Energy!.Start);
    }

    private const string TransferPatch = """
        {"type":"hook","timing":"OnDamageDealt",
         "effects":[{"type":"resource_flow","resource":"mp","mode":"limit","amount":{"basis":"actual","rate":0.5}}],
         "continuation":{"checkOnly":true}}
        """;

    [Theory]
    [InlineData("1.4", false, false)]
    [InlineData("1.5", true, false)]
    [InlineData("1.5", false, true)]
    public void ANewSettlementMustBeDeclaredByItsOwnAuthor(string version, bool optional, bool enabled)
    {
        var mod = CreateContext(CreateTempProjectDataRoot(), "settle", ModType.Game);
        var manifest = mod.Manifest with { Capabilities = [new("rules.foundation", version, optional)] };
        Assert.Equal(enabled, ModCapabilities.RequestsSettlement(manifest));
        var input = ConditionalPatch(TransferPatch) with { EnableSettlement = enabled };
        var primary = TableBase with { EnableFoundation = true, EnableSettlement = true, AllowPermanentLimits = true };
        var loader = new JsonContentLoader();
        if (!enabled)
        {
            Assert.Contains("rules.foundation 1.5", Assert.Throws<ContentLoadException>(
                () => loader.LoadFromMods([primary, input])).Message);
            return;
        }
        var hook = Assert.Single(loader.LoadFromMods([primary, input]).Equipments["iron_blade"].Affixes.OfType<HookAffix>());
        Assert.IsType<ResourceFlowEffect>(Assert.Single(hook.Effects));
        var permanent = ConditionalPatch(TransferPatch.Replace("\"mode\":", "\"permanent\":true,\"mode\":"))
            with { EnableSettlement = true };
        Assert.Contains("rules.permanentLimits", Assert.Throws<ContentLoadException>(
            () => loader.LoadFromMods([primary, permanent])).Message);
        var allowed = permanent with { AllowPermanentLimits = true };
        var changed = Assert.Single(loader.LoadFromMods([primary, allowed]).Equipments["iron_blade"].Affixes.OfType<HookAffix>());
        Assert.True(Assert.IsType<ResourceFlowEffect>(Assert.Single(changed.Effects)).Permanent);
    }

    [Theory]
    [InlineData("OnDamageDealt","BeforeSkillCost")]
    [InlineData("OnDamageDealt","OnDamageTaken")]
    [InlineData("actual","unknown")]
    [InlineData("limit","invalid")]
    [InlineData("0.5","-0.1")]
    [InlineData("0.5","0.5,\"doubleIfLearned\":\"unknown\"")]
    [InlineData("0.5","0.5,\"sourceMpCap\":1.5")]
    [InlineData("0.5","0.5,\"contest\":{\"attack\":\"bili\",\"defence\":\"dingli\",\"low\":0.3,\"high\":0.2}")]
    [InlineData("\"limit\"","\"limit\",\"floor\":-1")]
    [InlineData("\"limit\"","\"limit\",\"extendWith\":\"missing\"")]
    public void BadFlowDeclarationsAreRejectedBeforeCombat(string value, string replacement)
    {
        var input = ConditionalPatch(TransferPatch.Replace(value, replacement)) with { EnableSettlement = true };
        Assert.ThrowsAny<InvalidOperationException>(() => new JsonContentLoader().LoadFromMods([TableBase, input]));
    }

    [Theory]
    [InlineData("""{"type":"route_damage","target":{"type":"self"}}""")]
    [InlineData("""{"type":"route_damage","target":{"type":"all_allies","includeSelf":false},"rate":2}""")]
    [InlineData("""{"type":"absorb_damage","buffId":"ghost"}""")]
    [InlineData("""{"type":"absorb_damage","costRounding":"floor"}""")]
    [InlineData("""{"type":"absorb_damage","perUnit":0}""")]
    public void UnsafeOrAmbiguousDefenceRulesAreRejected(string effect)
    {
        var input = ConditionalPatch($$$"""
            {"type":"hook","timing":"BeforeDamageApplied","effects":[{{{effect}}}],
             "continuation":{"checkOnly":true}}
            """) with { EnableSettlement = true };
        Assert.ThrowsAny<InvalidOperationException>(() => new JsonContentLoader().LoadFromMods([TableBase, input]));
    }
}
