using Game.Application.Mods;
using Game.Content.Loading;
using Game.Core.Abstractions;
using Game.Core.Affix;
using Game.Core.Battle;
using Game.Core.Definitions;
using Game.Core.Definitions.Skills;
using Game.Core.Model;
using Game.Core.Model.Skills;

namespace Game.Tests;

public sealed partial class BattleEngineTests
{
    private static BattleState LifeField(params BattleUnit[] units) =>
        new(new BattleGrid(6, 5), units, new() { EnableDefeatRules = true });

    private static HookAffix SaveLife(LethalGuardEffect guard, int priority = 1, string? counter = null,
        HookTiming timing = HookTiming.BeforeDefeated, params BattleEffectDefinition[] then) => new()
    {
        Timing = timing, Priority = priority, Effects = [guard],
        Continuation = guard.Continue ? null : new()
        {
            CheckOnly = then.Length == 0, OnSuccess = then, Limit = counter == null ? null : 1, Counter = counter ?? ""
        }
    };

    private static BattleUnit LifeTarget(int hp, int mp, params HookAffix[] hooks) =>
        CreateUnit("victim", 2, new(1, 1), maxHp: 100, hp: hp, maxMp: 200, mp: mp,
            talents: [EventTalent("heart", hooks)]);

    private static BattleFact[] LifeHit(BattleState field, BattleUnit target, BattleEngine? engine = null) =>
        StrikeStages(engine ?? FeeEngine(), field, field.GetUnit("actor"), target).Messages.OfType<BattleFact>().ToArray();

    [Theory]
    [InlineData(false, 200, 200, "first", 0)]
    [InlineData(true, 200, 0, "second", 1)]
    [InlineData(true, 199, 199, null, 0)]
    public void WriteStopAndFallbackAreIndependent(bool proceed, int mp, int left, string? winner, int draws)
    {
        var first = SaveLife(new("first", "write", Continue: proceed), 30);
        var second = SaveLife(new("second", "write", Chance: 0.75, MpPerDamage: 2), 10, "second")
            with { WindowKey = "second", EventRule = new() };
        var target = LifeTarget(10, mp, second, first);
        var session = EventSession();
        using var battle = session.ModState.Enter("battle");
        var state = LifeField(StageCaster([Direct(100)]), target);
        var result = StrikeStages(EventEngine(session), state, state.GetUnit("actor"), target);
        var facts = result.Messages.OfType<BattleFact>().ToArray();
        Assert.Equal((1, left), (target.Hp, target.Mp));
        Assert.Equal(draws, Decisions(result.Messages).Sum(x => x.Window!.Draws.Count));
        Assert.Equal(winner, facts.SingleOrDefault(f => f.Kind == BattleFactKind.DefeatPrevented)?.Detail);
        Assert.Equal(winner == "second" ? 1 : 0, target.GetAbilityUsageCount("hook:success:second"));
        Assert.Equal(proceed, facts.Any(f => f.Life?.Result == "continued"));
        Assert.Empty(state.Fallen);
    }

    [Fact]
    public void SharedSuccessBlocksTheFourthFallbackOnTheNextHit()
    {
        var first = SaveLife(new("miss", Chance: 0), 40);
        var second = SaveLife(new("expensive", MpPerDamage: 3), 30);
        var third = SaveLife(new("spirit", HpRate: 10000, MpRate: 10000, Rage: 6,
            Chance: 0.1, FirstWithTalent: "heart"), 20);
        var fourth = SaveLife(new("backup", "write", Hp: 10), 10) with
        {
            Conditions = [new BattleSuccessCountCondition("used", 0, 0)]
        };
        third = third with { Continuation = third.Continuation! with { Limit = 5, Counter = "used" } };
        var target = LifeTarget(40, 0, fourth, third, first, second);
        var field = LifeField(StageCaster([Direct(100)]), target);
        var hit = LifeHit(field, target);
        Assert.Equal("spirit", Assert.Single(hit, f => f.Kind == BattleFactKind.DefeatPrevented).Detail);
        Assert.Equal((100, 200, 6), (target.Hp, target.Mp, target.Rage));
        Assert.Equal(1, target.GetAbilityUsageCount("spirit"));
        var again = LifeHit(field, target);
        Assert.False(target.IsAlive);
        Assert.Single(field.Fallen);
        Assert.Single(again, f => f.Kind == BattleFactKind.UnitDefeated);
        Assert.DoesNotContain(again, f => f.Kind == BattleFactKind.DefeatPrevented);
        Assert.Equal(1, target.GetAbilityUsageCount("hook:success:used"));
    }

    [Theory]
    [InlineData(true, 1)]
    [InlineData(false, 0)]
    public void DeathMarkSurvivesAWriteAndExcludesTheUnitFromFurtherHits(bool write, int hpAtDecision)
    {
        var target = LifeTarget(20, 100,
            new HookAffix { Timing = HookTiming.BeforeDefeated, Priority = 100, Effects = [new MarkDefeatEffect()] },
            SaveLife(new("late", "write", Chance: write ? 1 : 0, MpCost: 10), 1, "late"));
        var field = LifeField(StageCaster([Direct(30), Direct(30)]), target);
        var facts = LifeHit(field, target);
        var entry = Assert.Single(field.Fallen);
        Assert.True(entry.Marked);
        Assert.Equal(hpAtDecision, entry.HpAtDecision);
        Assert.Equal(0, target.RestoreHp(50));
        Assert.False(target.IsAlive);
        Assert.Equal(100, target.Mp);
        Assert.Equal(0, target.GetAbilityUsageCount("hook:success:late"));
        Assert.Single(facts, f => f.Kind == BattleFactKind.Damaged);
        Assert.DoesNotContain(facts, f => f.Kind == BattleFactKind.DefeatPrevented);
        Assert.Single(facts, f => f.Kind == BattleFactKind.UnitDefeated);
        Assert.Contains(target, field.Units);
        Assert.DoesNotContain(target, field.GetLivingUnits());
        Assert.Null(field.GetUnitAt(entry.Position));
        Assert.Equal(1, BattleOutcomeEvaluator.Evaluate(field).WinningTeam);
    }

    [Theory]
    [InlineData(29, 29, 1, 28)]
    [InlineData(29, 28, 1, 28)]
    [InlineData(30, 30, 0, 30)]
    [InlineData(1, 50, 1, 0)]
    [InlineData(25, 100, 1, 24)]
    public void FinalLethalWindowUsesPreHitStrictRatioAndChangesActualLoss(int hp, int damage, int finalHp, int loss)
    {
        var protection = SaveLife(new("stay", "limit", Below: 3000, Origin: BattleDamageOrigin.Skill),
            5, "stay", HookTiming.BeforeLethalDamage);
        var target = LifeTarget(hp, 50, protection);
        var field = LifeField(StageCaster([Direct(damage)]), target);
        var facts = LifeHit(field, target);
        Assert.Equal(finalHp, target.Hp);
        Assert.Equal(loss, Primary(facts).Receipt!.Value.Actual);
        Assert.Equal(damage, Primary(facts).Receipt!.Value.Requested);
        Assert.Equal(hp < 30 && hp <= damage ? 1 : 0, target.GetAbilityUsageCount("hook:success:stay"));
        Assert.DoesNotContain(facts, f => f.Kind == BattleFactKind.Healed);
    }

    [Theory]
    [InlineData(true, 0, 10)]
    [InlineData(false, 1, 1)]
    public void ProtectionOrderRelativeToAbsorptionIsExplicit(bool last, int cost, int hp)
    {
        var guard = SaveLife(new("stay", "limit"), 30, "stay",
            last ? HookTiming.BeforeLethalDamage : HookTiming.BeforeDamageApplied);
        var target = LifeTarget(30, 10, guard, Settle(new AbsorbDamageEffect(), 10));
        var field = LifeField(StageCaster([Direct(30)]), target);
        var facts = LifeHit(field, target);
        Assert.Equal(cost, target.GetAbilityUsageCount("hook:success:stay"));
        Assert.Equal(last ? hp : hp + 10, target.Hp);
        Assert.Equal(10, Assert.Single(facts, f => f.Absorption != null).Absorption!.Prevented);
    }

    [Theory]
    [InlineData("hp", 59000, 10000)]
    [InlineData("mp", 60000, 9000)]
    public void RevivalPriceUsesOnlyTheConfiguredBattleLimit(string stat, int hp, int mp)
    {
        var save = SaveLife(new("ash", HpRate: 2000, LimitCost: stat, MaxMpRateCost: 1000), 40, "ash");
        var lower = SaveLife(new("other", HpRate: 5000, LimitCost: stat == "hp" ? "mp" : "hp",
            MaxMpRateCost: 1000), 20, "other");
        var target = CreateUnit("bird", 2, new(1, 1), maxHp: 60000, maxMp: 10000, hp: 10,
            talents: [EventTalent("ash", lower, save)]);
        var facts = LifeHit(LifeField(StageCaster([Direct(10)]), target), target);
        Assert.Equal((12000, hp, mp), (target.Hp, target.MaxHp, target.MaxMp));
        Assert.Equal(1000, Assert.Single(facts, f => f.Kind == BattleFactKind.DefeatPrevented).Life!.LimitPaid);
        Assert.Equal(0, target.GetAbilityUsageCount("hook:success:other"));
        var fresh = new BattleUnit("next", target.Character, 2, new(1, 1));
        Assert.Equal((60000, 10000), (fresh.MaxHp, fresh.MaxMp));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void NoRecoveryDoesNotChargeOrOccupyAnExclusiveGroup(bool fallback)
    {
        var gift = MistStatus(new(), id: "grace");
        var noHeal = MistHook(HookTiming.BeforeRecoveryResolved,
            new ModifyRecoveryBattleHookEffectDefinition(ModifierOp.Override, 0));
        var first = SaveLife(new("heal", Hp: 15, MpCost: 20), 50, "bad", HookTiming.BeforeDefeated,
            MistEffect(gift, 1, 5)) with { ExclusiveGroup = "choice" };
        var second = SaveLife(new("save", "write", Chance: fallback ? 1 : 0, MpCost: 10), 20,
            "good", HookTiming.BeforeDefeated, MistEffect(gift, 2, 2)) with { ExclusiveGroup = "choice" };
        var target = LifeTarget(50, 40, noHeal, first, second);
        var field = LifeField(StageCaster([Direct(100)]), target);
        var facts = LifeHit(field, target);
        Assert.Equal(0, target.GetAbilityUsageCount("hook:success:bad"));
        Assert.Equal(fallback ? 1 : 0, target.GetAbilityUsageCount("hook:success:good"));
        Assert.Equal(fallback ? 2 : 0, target.TryGetBuff("grace")?.Level ?? 0);
        Assert.Equal(fallback ? 30 : 40, target.Mp);
        Assert.Equal(fallback ? 1 : 0, facts.Count(f => f.Kind == BattleFactKind.DefeatPrevented));
        Assert.Equal(fallback ? 0 : 1, field.Fallen.Count);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public void DeathTrackingIsLocalToExplicitlyEnabledBattles(bool enabled, bool tracks)
    {
        var target = LifeTarget(10, 0);
        var state = new BattleState(new BattleGrid(5, 5), [StageCaster([Direct(100)]), target],
            new() { EnableDefeatRules = enabled });
        var facts = LifeHit(state, target);
        Assert.Equal(tracks, state.Fallen.Count == 1);
        Assert.Equal(tracks, Assert.Single(facts, f => f.Kind == BattleFactKind.UnitDefeated).Life != null);
        Assert.Equal(tracks ? 0 : 20, target.RestoreHp(20));
    }

    private static SpecialSkillDefinition RaiseArt(ReviveEffect effect) =>
        new("raise", "渡魂", "", SpecialSkillIntent.Support, "", 0, SkillCostDefinition.None,
            new SkillTargetingDefinition(CastSize: 5, ImpactType: SkillImpactType.SingleTarget, ImpactSize: 0),
            "", "", null, [], [effect]);

    private static BattleUnit RaiseCaster(ReviveEffect effect) =>
        CreateUnit("healer", 2, new(2, 2), specialSkills: [RaiseArt(effect)]);

    private static BattleFact[] CastRaise(BattleState state, GridPosition center, BattleEngine? engine = null)
    {
        var caster = state.GetUnit("healer");
        caster.ActionGauge = 100;
        engine ??= FeeEngine();
        Assert.True(engine.BeginAction(state, caster.Id).Success);
        var result = engine.CastSkill(state, caster.Id, caster.Character.GetSpecialSkills().Single(), center);
        Assert.True(result.Success, result.Failure?.Reason.ToString());
        return result.Messages.OfType<BattleFact>().Where(f => f.Kind == BattleFactKind.UnitRevived).ToArray();
    }

    [Theory]
    [InlineData("original", 1, false, "a", 1)]
    [InlineData("preferCenter", 1, false, "b", 1)]
    [InlineData("preferCenter", 1, true, "a", 1)]
    [InlineData("original", 9, false, "b", 1)]
    [InlineData("original", -1, false, "a", 2)]
    [InlineData("original", 0, false, "a", 1)]
    public void RevivalSelectionLinksEachFallenUnitToItsOwnCell(string placement, int pick, bool exclude,
        string expected, int count)
    {
        var rule = new ReviveEffect(5000, 1000, pick, placement, "permit", "ban", !exclude);
        var healer = RaiseCaster(rule);
        var a = CreateUnit("a", 2, new(1, 1), maxHp: 501, maxMp: 99, hp: 10, talents: [EventTalent("permit")]);
        var b = CreateUnit("b", 2, new(2, 1), maxHp: 501, maxMp: 99, hp: 10,
            talents: [EventTalent("permit"), EventTalent("ban")]);
        var field = LifeField(StageCaster([Direct(20)]), b, a, healer);
        LifeHit(field, a);
        LifeHit(field, b);
        Assert.Equal(["a", "b"], field.Fallen.Select(x => x.UnitId));
        var old = field.Fallen.ToArray();
        var cell = b.Position;
        var preview = field.PreviewRevival(healer, rule, cell);
        Assert.Equal(expected, preview[0].Fallen.UnitId);
        Assert.Equal(old, field.Fallen);
        var facts = CastRaise(field, cell);
        Assert.Equal(count, facts.Length);
        Assert.Equal(expected, facts[0].UnitId);
        Assert.Equal(2 - count, field.Fallen.Count);
        foreach (var fact in facts)
        {
            var returned = field.GetUnit(fact.UnitId);
            Assert.Equal((250, 9, 1L), (returned.Hp, returned.Mp, returned.LifeGeneration));
            Assert.Equal(old.Single(row => row.UnitId == fact.UnitId).Entry, fact.Life!.Entry);
            Assert.Same(returned, field.GetUnitAt(returned.Position));
        }
        Assert.Equal(2 + count, field.GetLivingUnits().Count);
    }

    [Theory]
    [InlineData("center", false)]
    [InlineData("preferCenter", true)]
    public void OccupiedRequestedCellRejectsOrFallsBackWithoutLosingTheEntry(string policy, bool usesOrigin)
    {
        var rule = new ReviveEffect(5000, Placement: policy);
        var target = LifeTarget(20, 20);
        var healer = RaiseCaster(rule);
        var field = LifeField(StageCaster([Direct(100)]), healer, target);
        LifeHit(field, target);
        var old = Assert.Single(field.Fallen);
        var occupied = field.GetUnit("actor").Position;
        Assert.Equal(usesOrigin, Assert.Single(field.PreviewRevival(healer, rule, occupied)).Destination != null);
        var result = CastRaise(field, occupied);
        Assert.Equal(usesOrigin, result.Length == 1);
        Assert.Same(field.GetUnit("actor"), field.GetUnitAt(occupied));
        if (!usesOrigin)
        {
            Assert.Same(old, Assert.Single(field.Fallen));
            Assert.Single(CastRaise(field, new(3, 1)));
            Assert.Equal(new GridPosition(3, 1), target.Position);
        }
        Assert.Empty(field.Fallen);
    }

    [Fact]
    public void AFailedMemberOfABatchKeepsTheirOwnRecordForRetry()
    {
        var tiny = CreateUnit("tiny", 2, new(1, 1), maxHp: 1);
        var big = CreateUnit("big", 2, new(1, 2), maxHp: 100);
        var field = LifeField(StageCaster([Direct(100)]), RaiseCaster(new(5000, Pick: -1)), tiny, big);
        LifeHit(field, tiny);
        LifeHit(field, big);
        Assert.Equal("big", Assert.Single(CastRaise(field, tiny.Position)).UnitId);
        Assert.Equal("tiny", Assert.Single(field.Fallen).UnitId);
        Assert.False(tiny.IsAlive);
        Assert.Equal(50, big.Hp);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ReturnDoesNotRefreshBattleChargesOrReplayAnOldHit(bool keepBuffs)
    {
        var one = SaveLife(new("save", "write"), 100, "save");
        var comeback = new HookAffix
        {
            Timing = HookTiming.AfterDefeat, Effects = [new ReviveEffect(5000, KeepBuffs: keepBuffs)],
            Continuation = new() { Limit = 1, Counter = "back", CheckOnly = true }
        };
        var target = LifeTarget(20, 0, comeback, one);
        var actor = StageCaster([Direct(100), Direct(100), Direct(100)],
            talents: [EventTalent("credit", CountAt(HookTiming.OnKillConfirmed, "kill", "battle"))]);
        var session = EventSession();
        using var lease = session.ModState.Enter("battle");
        var engine = EventEngine(session);
        var field = LifeField(actor, target);
        var bond = MistStatus(new() { RequiresSource = true }, id: "bond");
        actor.TryApplyBuff(new(bond, 1, 4, target.Id, 0));
        target.TryApplyBuff(new(MistStatus(new()), 1, 4, target.Id, 0));
        target.ActionGauge = 70;
        var first = LifeHit(field, target, engine);
        Assert.Equal(2, first.Count(f => f.Damage != null));
        Assert.Equal(1L, target.LifeGeneration);
        Assert.Equal(50, target.Hp);
        Assert.Equal(0, target.ActionGauge);
        Assert.Equal(keepBuffs, target.HasBuff("mist"));
        Assert.False(actor.HasBuff("bond"));
        Assert.Empty(field.Fallen);
        Assert.Equal(0, session.ModState.Read("bell:battle").Number);
        Assert.Equal(1, target.GetAbilityUsageCount("hook:success:save"));
        Assert.Equal(1, target.GetAbilityUsageCount("hook:success:back"));
        var second = LifeHit(field, target, engine);
        var fallen = Assert.Single(field.Fallen);
        Assert.Equal(1L, fallen.Generation);
        Assert.NotEqual(fallen.Entry, Assert.Single(first, f => f.Kind == BattleFactKind.UnitRevived).Life!.Entry);
        Assert.Single(second, f => f.Kind == BattleFactKind.UnitDefeated);
        Assert.Equal(1, session.ModState.Read("bell:battle").Number);
    }

    [Fact]
    public void RevivalPreviewIsReadOnlyAndEmptyFailureCanBranchToFallback()
    {
        var rule = new ReviveEffect(5000, Pick: 0);
        var revive = new HookAffix
        {
            Timing = HookTiming.BeforeActionStart, Effects = [rule],
            Continuation = new()
            {
                Counter = "aid", Limit = 1,
                OnZero = [new AddHpBattleEffectDefinition(new SelfBattleUnitSelectorDefinition(), 50)]
            }
        };
        var owner = CreateUnit("healer", 2, new(2, 2), maxHp: 500, hp: 400, talents: [EventTalent("aid", revive)],
            specialSkills: [RaiseArt(rule)]);
        var target = LifeTarget(10, 0);
        var state = LifeField(StageCaster([Direct(20)]), target, owner);
        var engine = FeeEngine();
        owner.ActionGauge = 100;
        engine.BeginAction(state, owner.Id);
        engine.EndAction(state, owner.Id);
        Assert.Equal(450, owner.Hp);
        Assert.Equal(0, owner.GetAbilityUsageCount("hook:success:aid"));
        LifeHit(state, target);
        var skill = owner.Character.GetSpecialSkills().Single();
        var score = new SpecialSkillAiScorer().Score(new(state, owner, skill, owner.Position, target.Position, []));
        Assert.Equal(50d, score.Utility);
        Assert.Single(state.Fallen);
        Assert.False(target.IsAlive);
        owner.ActionGauge = 100;
        engine.BeginAction(state, owner.Id);
        Assert.Equal(1, owner.GetAbilityUsageCount("hook:success:aid"));
        Assert.Equal(450, owner.Hp);
        Assert.Equal(50, target.Hp);
    }

    [Theory]
    [InlineData(false, 50)]
    [InlineData(true, 100)]
    public void ReturnQuoteReadsOnlyRetainedBuffsAndCommitsTheSameHp(bool keep, int amount)
    {
        var rule = new ReviveEffect(5000, KeepBuffs: keep);
        var caster = RaiseCaster(rule);
        var target = LifeTarget(10, 0);
        var state = LifeField(StageCaster([Direct(100)]), target, caster);
        var bonus = MistStatus(new(), false, "bonus",
            new BuffLevelStatModifierAffix(StatType.MaxHp, AddPerLevel: 100));
        target.TryApplyBuff(new(bonus, 1, 3, target.Id, 0));
        LifeHit(state, target);
        var preview = Assert.Single(state.PreviewRevival(caster, rule));
        Assert.Equal(amount, preview.Hp);
        Assert.Equal((0, 200, true), (target.Hp, target.MaxHp, target.HasBuff("bonus")));
        Assert.Single(CastRaise(state, target.Position));
        Assert.Equal((amount, keep), (target.Hp, target.HasBuff("bonus")));
    }

    [Fact]
    public void AutomaticReturnIsBoundToThisDeathAndCannotReceiveAnOldHitEffect()
    {
        var revive = new HookAffix
        {
            Timing = HookTiming.AfterDefeat, Effects = [new ReviveEffect(5000, 5000)],
            Continuation = new() { CheckOnly = true, Limit = 1, Counter = "rise" }
        };
        var earlier = CreateUnit("ally", 2, new(1, 2), hp: 1);
        var target = LifeTarget(10, 0, revive);
        var drain = MistHook(HookTiming.OnDamageDealt,
            new AddMpBattleEffectDefinition(new TargetBattleUnitSelectorDefinition(), 30));
        var state = LifeField(StageCaster([Direct(50)], talents: [EventTalent("old", drain)]), target, earlier);
        LifeHit(state, earlier);
        var original = Assert.Single(state.Fallen);
        var returned = Assert.Single(LifeHit(state, target), f => f.Kind == BattleFactKind.UnitRevived);
        Assert.Equal(target.Id, returned.UnitId);
        Assert.Equal((50, 100), (target.Hp, target.Mp));
        Assert.Same(original, Assert.Single(state.Fallen));
        Assert.Equal(BattleOutcome.Ongoing, BattleOutcomeEvaluator.Evaluate(state));
    }

    [Fact]
    public void ABlockedReturnReleasesTheFullFeeAndARetryCommitsOnce()
    {
        var art = RaiseArt(new(5000, Placement: "center")) with { Cost = new SkillCostDefinition(7) };
        var healer = CreateUnit("healer", 2, new(2, 2), maxMp: 20, specialSkills: [art]);
        BindFees(healer, ("raise", Fee(SkillChargePoint.Success, 1)));
        var target = LifeTarget(10, 0);
        var state = LifeField(StageCaster([Direct(20)]), target, healer);
        LifeHit(state, target);
        Assert.Empty(CastRaise(state, state.GetUnit("actor").Position));
        Assert.Equal((20, 0), (healer.Mp, healer.GetAbilityUsageCount("skill:shared:shared")));
        Assert.Single(state.Fallen);
        Assert.Single(CastRaise(state, target.Position));
        Assert.Equal((13, 1), (healer.Mp, healer.GetAbilityUsageCount("skill:shared:shared")));
        Assert.Empty(state.Fallen);
        healer.SpendMp(13);
        Assert.Equal(0, healer.Mp);
    }

    [Fact]
    public void BatchDefeatRegistersBothEnemiesAndTheFatalCostBeforeTheDraw()
    {
        var skill = CreateCustomSpecialSkill("cost", "mutual_destruction_sword") with
        {
            Intent = SpecialSkillIntent.Offensive,
            Targeting = new SkillTargetingDefinition(CastSize: 1, ImpactType: SkillImpactType.Plus, ImpactSize: 1)
        };
        var owner = CreateUnit("owner", 1, new(0, 0), maxHp: 1000, specialSkills: [skill]);
        var a = CreateUnit("a", 2, new(1, 0), maxHp: 5000, hp: 1);
        var b = CreateUnit("b", 2, new(2, 0), maxHp: 5000, hp: 1);
        var state = LifeField(owner, a, b);
        var engine = FeeEngine();
        owner.ActionGauge = 100;
        engine.BeginAction(state, owner.Id);
        var result = engine.CastSkill(state, owner.Id, owner.Character.GetSpecialSkills().Single(), a.Position);
        Assert.True(result.Success);
        Assert.Equal(3, state.Fallen.Count);
        Assert.Equal(3, state.Fallen.Select(x => x.UnitId).Distinct().Count());
        Assert.Equal(state.Fallen.Select(x => x.Entry), result.Messages.OfType<BattleFact>()
            .Where(f => f.Kind == BattleFactKind.UnitDefeated).Select(f => f.Life!.Entry!.Value));
        Assert.Equal(BattleOutcome.Draw, BattleOutcomeEvaluator.Evaluate(state));
    }

    [Fact]
    public void AnEarlierGuardCannotBeChargedAgainByALaterMultiplier()
    {
        var first = SaveLife(new("early", "limit", Hp: 3, MpCost: 10), 100, "early",
            HookTiming.BeforeDamageApplied);
        var multiplier = MistHook(HookTiming.BeforeDamageApplied,
            new ModifyDamageBattleHookEffectDefinition(ModifierOp.Override, 500));
        var target = LifeTarget(20, 100, first, multiplier, SaveLife(new("late", MpCost: 30), 1, "late"));
        var state = LifeField(StageCaster([Direct(50)]), target);
        Assert.Single(LifeHit(state, target), f => f.Kind == BattleFactKind.DefeatPrevented);
        Assert.Equal((3, 90), (target.Hp, target.Mp));
        Assert.Equal(0, target.GetAbilityUsageCount("hook:success:late"));
    }
}

public sealed partial class ModSystemTests
{
    private const string LifePatch = """
        {"type":"hook","timing":"BeforeDefeated",
         "effects":[{"type":"lethal_guard","id":"save","mode":"write","hp":1}],
         "continuation":{"checkOnly":true,"counter":"test.save","limit":1}}
        """;

    [Theory]
    [InlineData("1.6", false, false)]
    [InlineData("1.7", true, false)]
    [InlineData("1.7", false, true)]
    public void LifeEffectsNeedAnExplicitVersionFromTheirAuthor(string version, bool optional, bool enabled)
    {
        var mod = CreateContext(CreateTempProjectDataRoot(), "life", ModType.Game);
        var manifest = mod.Manifest with { Capabilities = [new("rules.foundation", version, optional)] };
        Assert.Equal(enabled, ModCapabilities.RequestsDefeatRules(manifest));
        var main = TableBase with { EnableFoundation = true, EnableDefeatRules = true };
        var input = ConditionalPatch(LifePatch) with { EnableDefeatRules = enabled };
        var loader = new JsonContentLoader();
        if (!enabled)
        {
            Assert.Contains("rules.foundation 1.7", Assert.Throws<ContentLoadException>(
                () => loader.LoadFromMods([main, input])).Message);
            return;
        }
        var hook = Assert.Single(loader.LoadFromMods([main, input]).Equipments["iron_blade"].Affixes.OfType<HookAffix>());
        Assert.IsType<LethalGuardEffect>(Assert.Single(hook.Effects));
    }

    [Theory]
    [InlineData("BeforeDefeated","BeforeSkillCost")]
    [InlineData("BeforeDefeated","BeforeLethalDamage")]
    [InlineData("write","limit")]
    [InlineData("1","0")]
    [InlineData("1","1,\"continue\":true")]
    [InlineData("1","1,\"mpCost\":-1")]
    [InlineData("1","1,\"below\":10001")]
    [InlineData("1","1,\"hpRate\":1000")]
    [InlineData("1","1,\"origin\":99")]
    [InlineData("1","1,\"firstWithTalent\":\"missing\"")]
    public void BadLifePoliciesAreRejectedBeforeBattle(string text, string replacement)
    {
        string patch = text == "1" ? LifePatch.Replace("\"hp\":1", "\"hp\":" + replacement) :
            LifePatch.Replace(text, replacement);
        var input = ConditionalPatch(patch) with { EnableDefeatRules = true };
        Assert.ThrowsAny<InvalidOperationException>(() => new JsonContentLoader().LoadFromMods([TableBase, input]));
    }

    [Theory]
    [InlineData(0,1,"original",false)]
    [InlineData(10001,1,"original",false)]
    [InlineData(5000,-2,"original",false)]
    [InlineData(5000,-1,"center",false)]
    [InlineData(5000,1,"unknown",false)]
    [InlineData(5000,1,"original",true)]
    public void ReviveOnlyAcceptsValidSelectionAndRatios(int hp, int pick, string placement, bool valid)
    {
        var input = ConditionalPatch($$$"""
            {"type":"hook","timing":"AfterSkillCast","effects":[{"type":"revive","hpRate":{{{hp}}},
             "pick":{{{pick}}},"placement":"{{{placement}}}"}],"continuation":{"checkOnly":true}}
            """) with { EnableDefeatRules = true };
        var loader = new JsonContentLoader();
        if (!valid)
        {
            Assert.ThrowsAny<InvalidOperationException>(() => loader.LoadFromMods([TableBase, input]));
            return;
        }
        var hook = Assert.Single(loader.LoadFromMods([TableBase, input]).Equipments["iron_blade"].Affixes.OfType<HookAffix>());
        Assert.IsType<ReviveEffect>(Assert.Single(hook.Effects));
    }
}
