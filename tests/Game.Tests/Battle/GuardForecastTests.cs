using Game.Application.Mods;
using Game.Content.Loading;
using Game.Core.Abstractions;
using Game.Core.Affix;
using Game.Core.Battle;
using Game.Core.Definitions;
using Game.Core.Model;
using Game.Core.Model.Skills;

namespace Game.Tests;

public sealed partial class BattleEngineTests
{
    private const string GuardKey = "hook:success:reed.guard";
    private static BattleState ReedField(params BattleUnit[] units) =>
        new(new BattleGrid(7, 6), units, new() { EnableGuardRules = true, EnableDefeatRules = true });

    private static BuffDefinition ReedWard(string? blocked = null, int max = 2) =>
        MistStatus(new()
        {
            Clock = "actionEnd", SkipCurrentAction = true, MaxDuration = max,
            ImmuneWhile = blocked, DamageImmunity = [BattleDamageOrigin.Skill, BattleDamageOrigin.ExtraStrike]
        }, id: "reed");

    private static HookAffix ReedGuard(BuffDefinition? ward = null, int cost = 5, double chance = 1,
        int priority = 30)
    {
        var rule = new LethalGuardEffect("reed.stay", "limit", Hp: 1, Below: 3000, MpCost: cost,
            Chance: chance, Origin: BattleDamageOrigin.Skill, RequiredBuff: new("reed", 2));
        rule.Resolve(TestContentFactory.CreateRepository(buffs: [ward ?? ReedWard()]));
        return SaveLife(rule, priority, "reed.guard", HookTiming.BeforeLethalDamage);
    }

    private static SkillInstance Ready(BattleEngine engine, BattleState state)
    {
        var source = state.GetUnit("actor");
        source.ActionGauge = 100;
        Assert.True(engine.BeginAction(state, source.Id).Success);
        return source.Character.ExternalSkills.Single();
    }

    private static void CompleteTurn(BattleEngine engine, BattleState field, BattleUnit unit)
    {
        unit.ActionGauge = 100;
        Assert.True(engine.BeginAction(field, unit.Id).Success);
        Assert.True(engine.EndAction(field, unit.Id).Success);
    }

    private static void SameOutcome(CastForecast view, BattleState state, BattleCommandResult<BattleActionResult> cast)
    {
        Assert.True(view.Resolved, view.Unavailable ?? view.Failure?.ToString());
        Assert.True(cast.Success);
        var actual = cast.Messages.OfType<BattleFact>().ToArray();
        Assert.Equal(view.Facts.Where(f => f.Damage != null).Select(f => f.Damage),
            actual.Where(f => f.Damage != null).Select(f => f.Damage));
        Assert.Equal(view.Facts.Where(f => f.Life != null).Select(f => f.Life),
            actual.Where(f => f.Life != null).Select(f => f.Life));
        Assert.Equal(Flows(view.Facts.ToArray()), Flows(actual));
        Assert.Equal(view.Payments.Select(p => (p.Outcome, p.Mp, p.Rage, p.Uses, p.Cooldown, p.Payments)),
            Payments(cast.Messages).Select(p => (p.Outcome, p.Mp, p.Rage, p.Uses, p.Cooldown, p.Payments)));
        foreach (var expected in view.Units)
        {
            var unit = state.GetUnit(expected.Id);
            Assert.Equal((expected.Hp, expected.Mp, expected.Position, expected.Alive, expected.Generation),
                (unit.Hp, unit.Mp, unit.Position, unit.IsAlive, unit.LifeGeneration));
            Assert.Equal(expected.Uses.OrderBy(p => p.Key), unit.AbilityUsageCounts.OrderBy(p => p.Key));
            Assert.Equal(expected.Buffs, unit.ActiveBuffs.Select(b =>
                new ProjectedBuff(b.Definition.Id, b.SourceUnitId, b.Level, b.RemainingTurns)));
        }
        Assert.Equal(view.Cooldown, state.GetUnit("actor").Character.ExternalSkills.Single().CurrentCooldown);
    }

    [Theory]
    [InlineData(29,29,1,28,1)]
    [InlineData(29,35,1,28,1)]
    [InlineData(30,40,0,30,0)]
    [InlineData(29,28,1,28,0)]
    [InlineData(1,1,1,0,1)]
    [InlineData(80,100,0,80,0)]
    public void CastForecastPreservesTheStrictThresholdAndActualPayment(int hp, int amount, int left, int lost, int uses)
    {
        var source = StageCaster([Direct(amount)], Fee(SkillChargePoint.Success));
        var target = LifeTarget(hp, 20, ReedGuard());
        var state = ReedField(source, target);
        var draws = new HookDraws(0.31);
        var engine = new BattleEngine(random: draws);
        var skill = Ready(engine, state);
        var action = state.CurrentAction;
        int before = draws.Count;
        for (int i = 0; i < 2; i++)
        {
            var quote = engine.PreviewCast(state, source.Id, skill, target.Position);
            Assert.True(quote.Resolved, quote.Unavailable);
            Assert.Equal(left, quote.Units.Single(u => u.Id == target.Id).Hp);
            Assert.Equal(lost, Primary(quote.Facts.ToArray()).Amount);
            Assert.Equal(before, draws.Count);
            Assert.Equal((hp, 20, 40, 0), (target.Hp, target.Mp, source.Mp, skill.CurrentCooldown));
            Assert.Same(action, state.CurrentAction);
            Assert.Empty(target.ActiveBuffs);
            Assert.Empty(target.AbilityUsageCounts);
            Assert.Empty(source.AbilityUsageCounts);
            Assert.Empty(state.Fallen);
        }
        var projection = engine.PreviewCast(state, source.Id, skill, target.Position);
        var result = engine.CastSkill(state, source.Id, skill, target.Position);
        SameOutcome(projection, state, result);
        Assert.Equal((left, 20 - 5 * uses, uses), (target.Hp, target.Mp, target.GetAbilityUsageCount(GuardKey)));
        Assert.Equal(uses * 2, target.TryGetBuff("reed")?.RemainingTurns ?? 0);
        Assert.Equal(lost > 0 ? 37 : 40, source.Mp);
        Assert.Equal(uses, result.Messages.OfType<BattleFact>().Count(f => f.Kind == BattleFactKind.BuffApplied));
        Assert.False(engine.CastSkill(state, source.Id, skill, target.Position).Success);
        Assert.Equal(uses, target.GetAbilityUsageCount(GuardKey));
    }

    [Theory]
    [InlineData(29,28,14)]
    [InlineData(1,0,0)]
    public void ImmunityStartsWithTheNextHitAndDrainUsesOnlyActualLoss(int hp, int loss, int gain)
    {
        var flow = Settle(new ResourceFlowEffect("hp", new("actual", 0.5)));
        var actor = StageCaster([Direct(29), Direct(60)], Fee(SkillChargePoint.EachHit),
            talents: [EventTalent("drain", flow)]);
        var target = LifeTarget(hp, 20, ReedGuard());
        var state = ReedField(actor, target);
        var engine = FeeEngine();
        var skill = Ready(engine, state);
        var view = engine.PreviewCast(state, actor.Id, skill, target.Position);
        var result = engine.CastSkill(state, actor.Id, skill, target.Position);
        SameOutcome(view, state, result);
        var facts = result.Messages.OfType<BattleFact>().ToArray();
        var hits = facts.Where(f => f.Damage != null).Select(f => f.Damage!).ToArray();
        Assert.Equal([loss, 0], hits.Select(d => d.Amount));
        Assert.Null(hits[0].ImmunityBuffId);
        Assert.Equal("reed", hits[1].ImmunityBuffId);
        Assert.Equal(60, hits[1].Receipt!.Value.Requested);
        Assert.Equal(200 + gain, actor.Hp);
        Assert.Equal(34, actor.Mp);
        Assert.Equal(1, target.GetAbilityUsageCount(GuardKey));
        Assert.Equal(2, target.TryGetBuff("reed")!.RemainingTurns);
        Assert.Empty(state.Fallen);
        Assert.DoesNotContain(facts, f => f.Kind == BattleFactKind.UnitDefeated);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public void RefusedRequiredBuffCannotConsumeTheSaveOrExcludeAFallback(bool noBackup, bool capped)
    {
        var block = MistStatus(new(), id: "seal");
        var first = ReedGuard(ReedWard(capped ? null : "seal")) with { ExclusiveGroup = "last" };
        var backup = SaveLife(new("spare", "limit", Hp: 3, MpCost: 2), 10, "spare",
            HookTiming.BeforeLethalDamage) with { ExclusiveGroup = "last" };
        var strengthen = MistHook(HookTiming.BeforeBuffApplied,
            new StrengthenContextBuffBattleHookEffectDefinition(0, 1));
        var target = LifeTarget(25, 20, noBackup ? [first] : capped ? [first, backup, strengthen] : [first, backup]);
        if (!capped) target.TryApplyBuff(new(block, 1, 3, target.Id, 0));
        var state = ReedField(StageCaster([Direct(30)]), target);
        var facts = LifeHit(state, target);
        Assert.Equal(noBackup ? 0 : 3, target.Hp);
        Assert.Equal(noBackup ? 20 : 18, target.Mp);
        Assert.False(target.HasBuff("reed"));
        Assert.Equal(0, target.GetAbilityUsageCount(GuardKey));
        Assert.Equal(noBackup ? 0 : 1, target.GetAbilityUsageCount("hook:success:spare"));
        Assert.DoesNotContain(facts, f => f.Detail == "reed.stay");
        Assert.Equal(noBackup ? 1 : 0, state.Fallen.Count);
    }

    [Fact]
    public void OptionalFollowupKeepsItsIndependentFailurePolicy()
    {
        var gift = MistEffect(ReedWard("seal"), 1, 2);
        var guard = SaveLife(new("optional", "limit", MpCost: 5), 10, "independent",
            HookTiming.BeforeLethalDamage, gift);
        var target = LifeTarget(29, 20, guard);
        target.TryApplyBuff(new(MistStatus(new(), id: "seal"), 1, 3, target.Id, 0));
        LifeHit(ReedField(StageCaster([Direct(40)]), target), target);
        Assert.Equal((1, 15, 1), (target.Hp, target.Mp, target.GetAbilityUsageCount("hook:success:independent")));
        Assert.False(target.HasBuff("reed"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DispelOrTwoFullTurnsEndProtectionButDoNotRefundTheUse(bool dispel)
    {
        var actor = StageCaster([Direct(40)]);
        var victim = LifeTarget(29, 20, dispel ? [ReedGuard(), MistHook(HookTiming.BeforeActionStart,
            new RemovePositiveBuffsBattleEffectDefinition(new SelfBattleUnitSelectorDefinition()))] : [ReedGuard()]);
        var engine = FeeEngine();
        var field = ReedField(actor, victim);
        LifeHit(field, victim, engine);
        Assert.Equal(2, victim.TryGetBuff("reed")!.RemainingTurns);
        var blocked = Primary(LifeHit(field, victim, engine));
        Assert.Equal(("reed", 0), (blocked.ImmunityBuffId, blocked.Amount));
        if (dispel)
        {
            victim.ActionGauge = 100;
            var begin = engine.BeginAction(field, victim.Id);
            Assert.True(begin.Success);
            Assert.Contains(begin.Messages.OfType<BattleFact>(), f => f.BuffChange?.Outcome == "dispelled");
            Assert.True(engine.EndAction(field, victim.Id).Success);
        }
        else
        {
            CompleteTurn(engine, field, victim);
            Assert.Equal(1, victim.TryGetBuff("reed")!.RemainingTurns);
            Assert.Equal(0, Primary(LifeHit(field, victim, engine)).Amount);
            CompleteTurn(engine, field, victim);
        }
        Assert.False(victim.HasBuff("reed"));
        LifeHit(field, victim, engine);
        Assert.Single(field.Fallen);
        Assert.Equal(1, victim.GetAbilityUsageCount(GuardKey));
        var other = new BattleUnit("fresh", victim.Character, 2, new(1, 1), hp: 29, mp: 20);
        var next = ReedField(StageCaster([Direct(40)]), other);
        LifeHit(next, other);
        Assert.True(other.HasBuff("reed"));
        Assert.Equal(1, other.Hp);
    }

    [Fact]
    public void ReceivingProtectionDuringOwnActionSkipsOnlyThatEnd()
    {
        var first = MistHook(HookTiming.BeforeActionStart, MistEffect(ReedWard(), 1, 2)) with
        {
            Continuation = new() { Limit = 1, Counter = "start", CheckOnly = true }
        };
        var owner = LifeTarget(29, 20, first);
        var field = ReedField(StageCaster([Direct(30)]), owner);
        var engine = FeeEngine();
        owner.ActionGauge = 100;
        Assert.True(engine.BeginAction(field, owner.Id).Success);
        Assert.True(engine.EndAction(field, owner.Id).Success);
        Assert.Equal(2, owner.TryGetBuff("reed")!.RemainingTurns);
        CompleteTurn(engine, field, owner);
        Assert.Equal(1, owner.TryGetBuff("reed")!.RemainingTurns);
        CompleteTurn(engine, field, owner);
        Assert.False(owner.HasBuff("reed"));
    }

    [Theory]
    [InlineData(BattleDamageOrigin.Skill,0)]
    [InlineData(BattleDamageOrigin.ExtraStrike,0)]
    [InlineData(BattleDamageOrigin.CastCost,9)]
    [InlineData(BattleDamageOrigin.Periodic,9)]
    [InlineData(BattleDamageOrigin.Reflection,9)]
    public void OnlyDeclaredDamageOriginsAreSuppressed(BattleDamageOrigin origin, int loss)
    {
        var target = LifeTarget(29, 0);
        target.TryApplyBuff(new(ReedWard(), 1, 2, target.Id, 0));
        var stage = Direct(9) with { Spec = BattleDamageSpec.Fixed with { Origin = origin } };
        var actor = StageCaster([stage]);
        var facts = LifeHit(ReedField(actor, target), target);
        Assert.Equal(loss, Assert.Single(facts, f => f.Damage != null).Damage!.Amount);
        Assert.Equal(29 - loss, target.Hp);
    }

    [Fact]
    public void ForecastAndExecutionStopAtTheSameDisplacementAndPrice()
    {
        var actor = StageCaster([Direct(29), Direct(20)], Fee(SkillChargePoint.EachHit),
            space: new("push", new(), Move: new(1)));
        var target = LifeTarget(29, 50, ReedGuard());
        var state = ReedField(actor, target);
        var engine = FeeEngine();
        var skill = Ready(engine, state);
        var view = engine.PreviewCast(state, actor.Id, skill, target.Position);
        Assert.Equal(new GridPosition(1, 1), target.Position);
        var score = new DamageSkillAiScorer().Score(new(state, actor, skill, actor.Position, target.Position, [target]));
        Assert.Equal((28, 0), (score.EnemyDamage, score.EnemyKills));
        var cast = engine.CastSkill(state, actor.Id, skill, target.Position);
        SameOutcome(view, state, cast);
        Assert.Single(Stages(cast));
        Assert.Equal((37, 1, new GridPosition(2, 1)), (actor.Mp, target.Hp, target.Position));
    }

    [Fact]
    public void SharedDamageIsSettledBeforeTheFinalGuard()
    {
        var cut = Settle(new RouteDamageEffect(new AllAlliesBattleUnitSelectorDefinition(false), Cap: 15));
        var target = LifeTarget(29, 20, cut, ReedGuard());
        var ally = CreateUnit("friend", 2, new(2, 2), maxHp: 100);
        var actor = StageCaster([Direct(35)]);
        var field = ReedField(actor, target, ally);
        var engine = FeeEngine();
        var art = Ready(engine, field);
        var view = engine.PreviewCast(field, actor.Id, art, target.Position);
        var cast = engine.CastSkill(field, actor.Id, art, target.Position);
        SameOutcome(view, field, cast);
        Assert.Equal((9, 85, 20), (target.Hp, ally.Hp, target.Mp));
        Assert.Empty(target.AbilityUsageCounts);
        Assert.False(target.HasBuff("reed"));
    }

    [Fact]
    public void ForecastCopiesBattleAndActionFieldsWithoutTouchingTheRealLease()
    {
        var session = EventSession();
        using var lease = session.ModState.Enter("battle");
        var engine = EventEngine(session);
        var guard = ReedGuard() with { WindowKey = "save", EventRule = new(
            Test: Field("battle", "eq", 0), Write: Field("battle", "add", 1)) };
        var target = LifeTarget(29, 20, guard);
        var actor = StageCaster([Direct(29)], talents: [EventTalent("trace",
            CountAt(HookTiming.OnHitConfirmed, "test", "action", test: Field("battle","eq",1)))]);
        var state = ReedField(actor, target);
        var skill = Ready(engine, state);
        var view = engine.PreviewCast(state, actor.Id, skill, target.Position);
        Assert.Equal(0, session.ModState.Read("bell:battle").Number);
        Assert.Equal(0, session.ModState.Read("bell:action").Number);
        var actual = engine.CastSkill(state, actor.Id, skill, target.Position);
        SameOutcome(view, state, actual);
        Assert.Equal(1, session.ModState.Read("bell:battle").Number);
        Assert.Throws<InvalidOperationException>(() => session.ModState.Read("bell:action"));
    }

    [Theory]
    [InlineData(0.1,true)]
    [InlineData(0.9,false)]
    public void UncertainPreviewCannotStealTheNextDrawOrRetainAPayment(double roll, bool succeeds)
    {
        (int Draws, int Hp, int Mp, int Cost, int Time) Play(bool preview)
        {
            var draws = new HookDraws(roll);
            var engine = new BattleEngine(random: draws);
            var actor = StageCaster([Direct(35)], Fee(SkillChargePoint.Cast));
            var target = LifeTarget(29, 20, ReedGuard(chance: 0.5));
            var field = ReedField(actor, target);
            var skill = Ready(engine, field);
            if (preview)
            {
                var view = engine.PreviewCast(field, actor.Id, skill, target.Position);
                Assert.Equal("random", view.Unavailable);
                Assert.Empty(view.Units);
                Assert.Empty(view.Facts);
                Assert.Equal((0, 40, 0, 20), (draws.Count, actor.Mp, skill.CurrentCooldown, target.Mp));
            }
            var result = engine.CastSkill(field, actor.Id, skill, target.Position);
            Assert.True(result.Success);
            Assert.Equal(succeeds, target.HasBuff("reed"));
            return (draws.Count, target.Hp, target.Mp, actor.Mp, skill.CurrentCooldown);
        }
        Assert.Equal(Play(false), Play(true));
    }

    [Fact]
    public void AnEarlierSaveLeavesNoSecondChargeAndNoWard()
    {
        var other = SaveLife(new("other", "limit", Hp: 2, MpCost: 4), 90, "other",
            HookTiming.BeforeLethalDamage);
        var target = LifeTarget(29, 20, other, ReedGuard());
        var field = ReedField(StageCaster([Direct(35)]), target);
        LifeHit(field, target);
        Assert.Equal((2, 16, 0, false), (target.Hp, target.Mp, target.GetAbilityUsageCount(GuardKey), target.HasBuff("reed")));
    }

    [Fact]
    public void AFollowUpUsesTheNewWardWithOneCastAndOneCharge()
    {
        var session = EventSession();
        using var lease = session.ModState.Enter("battle");
        var engine = EventEngine(session);
        var follow = Reaction(HookTiming.OnHitConfirmed, "follow");
        var source = StageCaster([Direct(29)], Fee(SkillChargePoint.EachHit),
            talents: [EventTalent("echo", follow, Settle(new ResourceFlowEffect("hp", new("actual", 0.5))))]);
        var target = LifeTarget(29, 20, ReedGuard());
        var state = ReedField(source, target);
        var art = Ready(engine, state);
        var view = engine.PreviewCast(state, source.Id, art, target.Position);
        Assert.Empty(source.AbilityUsageCounts);
        var result = engine.CastSkill(state, source.Id, art, target.Position);
        SameOutcome(view, state, result);
        var facts = result.Messages.OfType<BattleFact>().ToArray();
        Assert.Single(facts, f => f.Kind == BattleFactKind.SkillCast);
        Assert.Equal(14, Assert.Single(Flows(facts)).Received);
        Assert.Equal(28, Primary(facts).Amount);
        var next = Assert.Single(facts, f => f.Damage?.Origin == BattleDamageOrigin.ExtraStrike);
        Assert.Equal(0, next.Damage!.Amount);
        Assert.Equal("reed", next.Damage.ImmunityBuffId);
        Assert.Equal(14, next.Damage.Receipt!.Value.Requested);
        Assert.Equal((37, 214), (source.Mp, source.Hp));
        Assert.Equal(1, target.GetAbilityUsageCount(GuardKey));
        Assert.Equal(0, source.GetAbilityUsageCount("hook:success:follow"));
    }

    [Theory]
    [InlineData(true, 37, 1, 15)]
    [InlineData(false, 40, 29, 20)]
    public void SecondStageInputFreezesOrRefreshesOnTheSameBoundary(bool refresh, int mp, int hp, int targetMp)
    {
        var next = Direct(17) with { Refresh = refresh };
        var actor = StageCaster([Direct(29), next], Fee(SkillChargePoint.Success));
        var target = LifeTarget(29, 20, ReedGuard());
        var state = ReedField(actor, target);
        var engine = FeeEngine();
        var art = Ready(engine, state);
        var view = engine.PreviewCast(state, actor.Id, art, target.Position);
        var cast = engine.CastSkill(state, actor.Id, art, target.Position);
        SameOutcome(view, state, cast);
        var captured = Stages(cast)[1].Snapshot!;
        Assert.Equal((mp, hp, targetMp), (captured.SourceMp, captured.TargetHp, captured.TargetMp));
        Assert.Equal(37, actor.Mp);
        Assert.Equal(15, target.Mp);
    }

    [Fact]
    public void PreviewCopiesTheShieldAndCannotActivateAConsumedGuard()
    {
        var ward = MistStatus(new() { PerSource = true }, false, "shell",
            Settle(new AbsorbDamageEffect(PerUnit: 10, BuffId: "shell")));
        var target = LifeTarget(29, 20, ReedGuard());
        var actor = StageCaster([Direct(35)]);
        target.TryApplyBuff(new(ward, 1, 2, target.Id, 0));
        var shell = target.TryGetBuff("shell");
        var state = ReedField(actor, target);
        var engine = FeeEngine();
        var skill = Ready(engine, state);
        var quote = engine.PreviewCast(state, actor.Id, skill, target.Position);
        Assert.Same(shell, target.TryGetBuff("shell"));
        Assert.Equal(1, shell!.Level);
        Assert.Equal(2, shell.RemainingTurns);
        var cast = engine.CastSkill(state, actor.Id, skill, target.Position);
        SameOutcome(quote, state, cast);
        Assert.Null(target.TryGetBuff("shell"));
        Assert.Equal((4, 0, false), (target.Hp, target.GetAbilityUsageCount(GuardKey), target.HasBuff("reed")));
    }

    [Fact]
    public void AWithdrawnBuffProviderCannotFinishTheRequiredGrant()
    {
        var remove = new RemoveBuffBattleEffectDefinition(new SelfBattleUnitSelectorDefinition(), "loan");
        var target = LifeTarget(29, 20,
            MistHook(HookTiming.BeforeBuffApplied, remove),
            SaveLife(new("spare", "limit", Hp: 4), 10, "spare", HookTiming.BeforeLethalDamage));
        var source = MistStatus(new(), false, "loan", ReedGuard());
        target.TryApplyBuff(new(source, 1, 4, target.Id, 0));
        var actor = StageCaster([Direct(29)]);
        var state = ReedField(actor, target);
        var engine = FeeEngine();
        var art = Ready(engine, state);
        var view = engine.PreviewCast(state, actor.Id, art, target.Position);
        Assert.True(target.HasBuff("loan"));
        var cast = engine.CastSkill(state, actor.Id, art, target.Position);
        SameOutcome(view, state, cast);
        Assert.Empty(target.ActiveBuffs);
        Assert.Equal((4, 20, 0), (target.Hp, target.Mp, target.GetAbilityUsageCount(GuardKey)));
        Assert.Equal(1, target.GetAbilityUsageCount("hook:success:spare"));
    }

    [Fact]
    public void SharedKeysFollowTheBeneficiaryEvenAfterTheProviderChanges()
    {
        var target = LifeTarget(29, 20, ReedGuard());
        var provider = MistStatus(new(), false, "loan", ReedGuard(priority: 40));
        target.TryApplyBuff(new(provider, 1, 1, target.Id, 0));
        var state = ReedField(StageCaster([Direct(29)]), target);
        LifeHit(state, target);
        Assert.Equal(15, target.Mp);
        target.RemoveBuffs(_ => true);
        var engine = FeeEngine();
        var skill = Ready(engine, state);
        var preview = engine.PreviewCast(state, "actor", skill, target.Position);
        Assert.False(preview.Units.Single(u => u.Id == target.Id).Alive);
        Assert.Empty(state.Fallen);
        SameOutcome(preview, state, engine.CastSkill(state, "actor", skill, target.Position));
        Assert.Single(state.Fallen);
        Assert.Equal(1, target.GetAbilityUsageCount(GuardKey));
    }

    [Fact]
    public void AGuardObserverSeesTheFinalHpAndCounterExactlyOnce()
    {
        var after = MistHook(HookTiming.OnBuffApplied,
            new AddMpBattleEffectDefinition(new SelfBattleUnitSelectorDefinition(), 2),
            new AddHpBattleEffectDefinition(new SelfBattleUnitSelectorDefinition(), 99)) with
        {
            Conditions = [new BattleSuccessCountCondition("reed.guard", 1, 1)]
        };
        var target = LifeTarget(29, 20, ReedGuard(), after);
        var facts = LifeHit(ReedField(StageCaster([Direct(29), Direct(29)]), target), target);
        Assert.Equal((100, 17), (target.Hp, target.Mp));
        Assert.Equal("99", Assert.Single(facts, f => f.Kind == BattleFactKind.Healed).Detail);
        Assert.Single(facts, f => f.Kind == BattleFactKind.BuffApplied);
        Assert.True(Array.FindIndex(facts, f => f.Damage != null) <
            Array.FindIndex(facts, f => f.Kind == BattleFactKind.Healed));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DisabledPackageOrInsufficientEnergyCannotSupplyAFreeProtection(bool enabled)
    {
        var actor = StageCaster([Direct(29)]);
        var target = LifeTarget(29, enabled ? 4 : 20, ReedGuard());
        var state = enabled ? ReedField(actor, target) : LifeField(actor, target);
        var engine = FeeEngine();
        var skill = Ready(engine, state);
        var view = engine.PreviewCast(state, actor.Id, skill, target.Position);
        var result = engine.CastSkill(state, actor.Id, skill, target.Position);
        if (enabled) SameOutcome(view, state, result);
        else Assert.Equal("disabled", view.Unavailable);
        Assert.False(target.IsAlive);
        Assert.Equal(enabled ? 4 : 20, target.Mp);
        Assert.Empty(target.ActiveBuffs);
        Assert.Equal(0, target.GetAbilityUsageCount(GuardKey));
    }

    [Fact]
    public void AnUnusableCastReturnsTheSameReasonAndCanBeRetried()
    {
        var actor = StageCaster([Direct(40)]);
        var target = LifeTarget(29, 20, ReedGuard());
        var state = ReedField(actor, target);
        var engine = FeeEngine();
        var skill = Ready(engine, state);
        var view = engine.PreviewCast(state, actor.Id, skill, actor.Position);
        Assert.False(view.Resolved);
        Assert.Equal(BattleCommandFailureReason.SkillCannotTargetSelf, view.Failure);
        Assert.Equal(view.Failure, engine.CastSkill(state, actor.Id, skill, actor.Position).Failure!.Reason);
        Assert.Equal(40, actor.Mp);
        var retry = engine.PreviewCast(state, actor.Id, skill, target.Position);
        SameOutcome(retry, state, engine.CastSkill(state, actor.Id, skill, target.Position));
    }
}

public sealed partial class ModSystemTests
{
    private const string GuardJson = """
        {"type":"hook","timing":"BeforeLethalDamage",
         "effects":[{"type":"lethal_guard","id":"stay","mode":"limit","below":3000,
                     "requiredBuff":{"buffId":"reed","duration":2}}],
         "continuation":{"checkOnly":true,"limit":1,"counter":"reed.guard"}}
        """;
    private const string ProtectionJson = """
        [{"id":"reed","name":"芦衣","isDebuff":false,
          "buffRules":{"clock":"actionEnd","skipCurrentAction":true,"damageImmunity":["skill","extraStrike"]}}]
        """;

    private static ModContentInput WardInput(string definition, string hook, bool enabled = true)
    {
        var input = ConditionalPatch(hook) with
        {
            EnableGuardRules = enabled, EnableBuffRules = true, EnableDefeatRules = true
        };
        File.WriteAllText(Path.Combine(input.ModDirectoryPath, "data", "buffs.json"), definition);
        return input;
    }

    [Theory]
    [InlineData("1.7",false,false)]
    [InlineData("1.8",true,false)]
    [InlineData("1.8",false,true)]
    public void BothProviderAndConsumerNeedTheirOwnOptIn(string version, bool optional, bool enabled)
    {
        var mod = CreateContext(CreateTempProjectDataRoot(), "reed", ModType.Game);
        var manifest = mod.Manifest with { Capabilities = [new("rules.foundation", version, optional)] };
        Assert.Equal(enabled, ModCapabilities.RequestsGuardRules(manifest));
        var primary = TableBase with { EnableFoundation = true, EnableGuardRules = true, EnableBuffRules = true,
            EnableDefeatRules = true };
        var loader = new JsonContentLoader();
        var input = WardInput(ProtectionJson, GuardJson, enabled);
        if (!enabled)
        {
            Assert.Contains("rules.foundation 1.8", Assert.Throws<ContentLoadException>(
                () => loader.LoadFromMods([primary, input])).Message);
            var consumer = ConditionalPatch(GuardJson) with { EnableBuffRules = true, EnableDefeatRules = true };
            Assert.Contains("rules.foundation 1.8", Assert.Throws<ContentLoadException>(
                () => loader.LoadFromMods([primary, consumer])).Message);
            return;
        }
        var content = loader.LoadFromMods([primary, input]);
        var ward = content.GetBuff("reed");
        Assert.True(ward.BuffRules!.SkipCurrentAction);
        Assert.Equal([BattleDamageOrigin.Skill, BattleDamageOrigin.ExtraStrike], ward.BuffRules.DamageImmunity);
        var guard = Assert.Single(content.Equipments["iron_blade"].Affixes.OfType<HookAffix>());
        Assert.Equal(2, Assert.IsType<LethalGuardEffect>(Assert.Single(guard.Effects)).RequiredBuff!.Duration);
    }

    [Theory]
    [InlineData("BeforeLethalDamage","BeforeDamageApplied")]
    [InlineData("\"duration\":2","\"duration\":0")]
    [InlineData("\"buffId\":\"reed\"","\"buffId\":\"missing\"")]
    [InlineData("\"mode\":\"limit\"","\"mode\":\"limit\",\"rage\":1")]
    [InlineData("\"isDebuff\":false","\"isDebuff\":true")]
    [InlineData("\"skipCurrentAction\":true","\"skipCurrentAction\":true,\"skipFirst\":true")]
    [InlineData("\"actionEnd\"","\"timeline\"")]
    [InlineData("[\"skill\",\"extraStrike\"]","[]")]
    [InlineData("[\"skill\",\"extraStrike\"]","[\"skill\",\"skill\"]")]
    [InlineData("[\"skill\",\"extraStrike\"]","[99]")]
    [InlineData("\"damageImmunity\"","\"maxDuration\":1,\"damageImmunity\"")]
    [InlineData("\"damageImmunity\"","\"reapply\":\"renew\",\"damageImmunity\"")]
    public void InvalidAtomicConfigurationsFailBeforeCombat(string before, string after)
    {
        var input = WardInput(ProtectionJson.Replace(before, after), GuardJson.Replace(before, after));
        Assert.ThrowsAny<InvalidOperationException>(() => new JsonContentLoader().LoadFromMods([TableBase, input]));
    }
}
