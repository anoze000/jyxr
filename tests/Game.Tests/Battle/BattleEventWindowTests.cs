using System.Text.Json;
using Game.Application;
using Game.Application.Mods;
using Game.Content.Loading;
using Game.Core.Abstractions;
using Game.Core.Affix;
using Game.Core.Battle;
using Game.Core.Definitions;
using Game.Core.Definitions.Skills;
using Game.Core.Model;
using Game.Core.Model.Skills;
using Game.Expressions;

namespace Game.Tests;

public sealed partial class BattleEngineTests
{
    private static GameSession EventSession(bool declareState = true)
    {
        var manifest = new ModManifest("bell", "Bell", "1", ModType.Game, SaveImpact.Structural, Dependencies: [])
        {
            Capabilities = [new("state.scoped", "1.0"), new("rules.windows", "1.1")],
            States = declareState ? new[] { "battle", "action", "hit", "save" }
                .Select(s => new ModStateDeclaration(s, s, "int", JsonSerializer.SerializeToElement(0), "rule")).ToArray() : [],
        };
        var mod = new ModContext(new ProjectDataRoot(AppContext.BaseDirectory), manifest.Id, manifest);
        return new GameSession(new GameState(),
            TestContentFactory.CreateRepository(characters: [TestContentFactory.CreateCharacterDefinition("actor")]),
            config: new GameConfig { InitialPartyCharacterIds = ["actor"] },
            capabilities: new ModLoadout(mod, []).Capabilities);
    }

    private static BattleStateOperand Field(string scope, string op, int value) =>
        new("bell:" + scope, op, JsonSerializer.SerializeToElement(value));

    private static HookAffix CountAt(HookTiming timing, string key, string scope, int priority = 0,
        BattleStateOperand? test = null) => new()
    {
        Timing = timing, Priority = priority, WindowKey = key,
        EventRule = new(Test: test, Write: Field(scope, "add", 1)),
    };

    private static TalentDefinition EventTalent(string id, params HookAffix[] hooks) =>
        new() { Id = id, Name = id, Affixes = hooks };

    private static BattleTrace[] Decisions(IEnumerable<BattleMessage> messages) =>
        messages.OfType<BattleTrace>().Where(t => t.Kind == BattleTraceKind.HookDecision).ToArray();

    private static BattleEngine EventEngine(GameSession session, IRandomService? draws = null) =>
        new(new BattleDamageCalculator(new FixedRandomService(0.5)), random: draws ?? new FixedRandomService(0.25),
            ruleWindows: session.ModState.BattleWindows);

    private static BattleUnit Striker(params TalentDefinition[] talents)
    {
        var skill = TestContentFactory.CreateExternalSkill("strike", powerBase: 10,
            impactType: SkillImpactType.SingleTarget, impactSize: 0, castSize: 3);
        var unit = CreateUnit("a", 1, new(0, 0), talents: talents,
            stats: new Dictionary<StatType, int> { [StatType.Quanzhang] = 100, [StatType.Bili] = 120 },
            externalSkills: [new InitialExternalSkillEntryDefinition(skill, 1)]);
        unit.ActionGauge = 100;
        return unit;
    }

    [Theory]
    [InlineData(20, 0.49, false, true)]
    [InlineData(20, 0.50, false, false)]
    [InlineData(40, 0.74, false, true)]
    [InlineData(40, 0.75, false, false)]
    [InlineData(40, 0.25, true, false)]
    public void WindowRollsOnlyOnceAcrossSourcesEvenOnMissOrExistingStatus(
        int level, double sample, bool existing, bool wins)
    {
        var guard = new BuffDefinition { Id = "guard", Name = "Guard", IsDebuff = false };
        var hook = new HookAffix
        {
            Timing = HookTiming.BeforeActionStart, WindowKey = "echo",
            EventRule = new(Once: "owner", LearnedOnly: true, UnlessBuff: guard.Id),
            Conditions = [new UnitLevelChanceBattleHookConditionDefinition(0.25, 0.0125, 0.75)],
            Effects = [new ApplyBuffBattleEffectDefinition(new SelfBattleUnitSelectorDefinition(), guard.Id, 1, 5)],
        };
        var unit = CreateUnit("a", 1, new(0, 0), level: level,
            talents: [EventTalent("lower", hook), EventTalent("first", hook with { Priority = 10 }, hook)]);
        if (existing) unit.TryApplyBuff(new BattleBuffInstance(guard, 1, 3, "a", 0));
        unit.ActionGauge = 100;
        var state = new BattleState(new BattleGrid(4, 4), [unit, CreateUnit("b", 2, new(1, 0))]);
        var random = new HookDraws(sample);
        var engine = new BattleEngine(random: random, buffResolver: _ => guard);
        var result = engine.BeginAction(state, unit.Id);
        var decisions = Decisions(result.Messages);
        Assert.Equal([wins ? "accepted" : "miss", "duplicate", "duplicate"],
            decisions.Select(d => d.HookLabels![0]));
        var first = decisions[0].Window!;
        Assert.All(decisions, d => Assert.Equal(first.Event, d.Window!.Event));
        Assert.Equal(10, first.Priority);
        Assert.Equal(new BattleWindowDraw(level == 20 ? 0.5 : 0.75, sample), Assert.Single(first.Draws));
        Assert.Equal(1, random.Count);
        Assert.Equal(wins || existing, unit.HasBuff(guard.Id));
        if (wins || existing)
        {
            var buff = Assert.Single(unit.Buffs);
            Assert.Equal(1, buff.Level);
            Assert.Equal(existing ? 3 : 5, buff.RemainingTurns);
        }
    }

    [Fact]
    public void ReplacingTheSameBuffInOneActionInvalidatesItsQueuedHook()
    {
        var queued = new HookAffix
        {
            Timing = HookTiming.BeforeActionStart, WindowKey = "old", EventRule = new(),
            Conditions = [new ChanceBattleHookConditionDefinition(0.5)],
            FloatText = new BattleFloatTextDefinition { Text = "old" },
        };
        var buff = new BuffDefinition { Id = "echo", Name = "echo", IsDebuff = false, Affixes = [queued] };
        var replace = new HookAffix
        {
            Timing = HookTiming.BeforeActionStart, Priority = 10, WindowKey = "replace", EventRule = new(),
            Effects = [new ApplyBuffBattleEffectDefinition(new SelfBattleUnitSelectorDefinition(), buff.Id, 2, 4)],
        };
        var unit = Striker(EventTalent("echo", replace, queued with { Priority = -2, WindowKey = "other" }));
        var state = new BattleState(new BattleGrid(4, 4), [unit, CreateUnit("b", 2, new(1, 0))]);
        unit.TryApplyBuff(new BattleBuffInstance(buff, 1, 4, unit.Id, state.ActionSerial + 1));
        var random = new HookDraws(0.3);
        var engine = new BattleEngine(random: random, buffResolver: _ => buff);
        var result = engine.BeginAction(state, unit.Id);
        Assert.Equal(["accepted", "removed", "accepted"], Decisions(result.Messages).Select(d => d.HookLabels![0]));
        Assert.Equal(2, Assert.Single(unit.Buffs).Level);
        Assert.Equal(1, random.Count);
    }

    [Fact]
    public void ActionFieldsCoverReadinessMovementPreviewAndEndButNeverTheNextAction()
    {
        var session = EventSession();
        using var battle = session.ModState.Enter("battle");
        var draws = new HookDraws(0.2);
        var engine = EventEngine(session, draws);
        var unit = Striker(EventTalent("steps",
            CountAt(HookTiming.BeforeActionReadiness, "open", "action", test: Field("action", "eq", 0)),
            CountAt(HookTiming.AfterMove, "moved", "action", test: Field("action", "eq", 1)),
            new HookAffix
            {
                Timing = HookTiming.BeforeSkillCost, WindowKey = "fee", EventRule = new(Test: Field("action", "eq", 2)),
                Effects = [new ModifyMpCostBattleHookEffectDefinition(ModifierOp.Increase, DeltaPerBuffLevel: 0)],
            },
            CountAt(HookTiming.AfterActionEnd, "finish", "battle", test: Field("action", "eq", 2))));
        var state = new BattleState(new BattleGrid(4, 4), [unit, CreateUnit("b", 2, new(1, 0))]);
        var start = engine.BeginAction(state, unit.Id);
        Assert.Equal(1, session.ModState.Read("bell:action").Number);
        Assert.False(engine.EndAction(state, "b").Success);
        var move = engine.MoveTo(state, unit.Id, new(0, 1));
        Assert.True(move.Success);
        var skill = unit.Character.ExternalSkills.Single();
        Assert.True(engine.EvaluateSkillAvailability(state, unit.Id, skill).IsAvailable);
        Assert.True(engine.EvaluateSkillAvailability(state, unit.Id, skill).IsAvailable);
        Assert.Equal(0, draws.Count);
        Assert.Equal(2, session.ModState.Read("bell:action").Number);
        var end = engine.EndAction(state, unit.Id);
        var events = Decisions(start.Messages.Concat(move.Messages).Concat(end.Messages));
        Assert.Equal(3, events.Select(d => d.Window!.Event).Distinct().Count());
        Assert.Single(events.Select(d => d.Window!.Action).Distinct());
        Assert.Equal(1, session.ModState.Read("bell:battle").Number);
        Assert.Throws<InvalidOperationException>(() => session.ModState.Read("bell:action"));
        unit.ActionGauge = 100;
        Assert.True(engine.BeginAction(state, unit.Id).Success);
        Assert.Equal(1, session.ModState.Read("bell:action").Number);
        Assert.True(engine.Rest(state, unit.Id).Success);
        Assert.Equal(1, session.ModState.Read("bell:battle").Number);
        Assert.Throws<InvalidOperationException>(() => session.ModState.Read("bell:action"));
    }

    [Fact]
    public void ExtraStrikeHasFreshHitFieldsThenRestoresParent()
    {
        var session = EventSession();
        using var battle = session.ModState.Enter("battle");
        var engine = EventEngine(session);
        var unit = Striker(EventTalent("readParent",
            CountAt(HookTiming.OnHitConfirmed, "resume", "battle", -100, Field("hit", "eq", 1))));
        unit.TryApplyBuff(new BattleBuffInstance(CreateExtraStrikeBuff("extra", [0.6]), 20, 3, unit.Id, 0));
        var target = CreateUnit("b", 2, new(1, 0), maxHp: 10000, talents:
            [EventTalent("respond", CountAt(HookTiming.OnDamageResolved, "hit", "hit", 10, Field("hit", "eq", 0)),
                CountAt(HookTiming.OnDamageResolved, "total", "battle", 0, Field("hit", "eq", 1)))]);
        var state = new BattleState(new BattleGrid(4, 4), [unit, target]);
        engine.BeginAction(state, unit.Id);
        var result = engine.CastSkill(state, unit.Id, unit.Character.ExternalSkills.Single(), target.Position);
        Assert.True(result.Success);
        var events = Decisions(result.Messages);
        Assert.Equal(5, events.Length);
        Assert.All(events, e => Assert.Equal("accepted", e.HookLabels![0]));
        var parent = events[0].Window!;
        var child = events[2].Window!;
        Assert.NotNull(parent.Hit);
        Assert.Null(parent.ParentHit);
        Assert.NotEqual(parent.Hit, child.Hit);
        Assert.Equal(parent.Hit, child.ParentHit);
        Assert.Equal(parent.Hit, events[^1].Window!.Hit);
        Assert.Equal(parent.Action, child.Action);
        Assert.Equal(3, session.ModState.Read("bell:battle").Number);
        Assert.Throws<InvalidOperationException>(() => session.ModState.Read("bell:hit"));
        Assert.Throws<InvalidOperationException>(() => session.ModState.Read("bell:action"));
    }

    [Fact]
    public void TimelinePoisonHasAHitWithoutAnActionOrExtraDraw()
    {
        var session = EventSession();
        using var battle = session.ModState.Enter("battle");
        var draws = new HookDraws(0.2);
        var engine = EventEngine(session, draws);
        var unit = CreateUnit("a", 1, new(0, 0), actionSpeed: 1, talents: [EventTalent("tick",
            CountAt(HookTiming.OnDamageResolved, "hit", "hit", 20),
            CountAt(HookTiming.OnDamageResolved, "closed", "action", 10) with
                { Conditions = [new ChanceBattleHookConditionDefinition(0.5)] },
            CountAt(HookTiming.OnDamageResolved, "count", "battle", 0, Field("hit", "eq", 1)))]);
        var poison = new BuffDefinition { Id = "中毒", Name = "中毒", IsDebuff = true };
        unit.TryApplyBuff(new BattleBuffInstance(poison, 2, 2, unit.Id, 0));
        var state = new BattleState(new BattleGrid(4, 4), [unit]);
        var events = Decisions(engine.AdvanceUntilNextAction(state, 50).Messages);
        Assert.Equal(["accepted", "closed", "accepted"], events.Select(d => d.HookLabels![0]));
        Assert.Null(events[0].Window!.Action);
        Assert.NotNull(events[0].Window!.Hit);
        Assert.Equal(1, session.ModState.Read("bell:battle").Number);
        var baseline = CreateUnit("a", 1, new(0, 0), actionSpeed: 1);
        baseline.TryApplyBuff(new BattleBuffInstance(poison, 2, 2, baseline.Id, 0));
        var originalDraws = new HookDraws(0.2);
        new BattleEngine(random: originalDraws).AdvanceUntilNextAction(new BattleState(new BattleGrid(4, 4), [baseline]), 50);
        Assert.Equal(baseline.Hp, unit.Hp);
        Assert.Equal(1, originalDraws.Count);
        Assert.Equal(originalDraws.Count, draws.Count);
        Assert.All(events, d => Assert.Empty(d.Window!.Draws));
        Assert.Throws<InvalidOperationException>(() => session.ModState.Read("bell:hit"));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void OnlyFinalEnemyDeathEmitsOneKillAndRescueStopsLowerDraws(bool prevent)
    {
        var session = EventSession();
        using var battle = session.ModState.Enter("battle");
        var engine = EventEngine(session);
        var count = CountAt(HookTiming.OnKillConfirmed, "credit", "battle");
        var unit = Striker(EventTalent("credit", count, count));
        var rescue = CreateDefeatPreventionTalent("survive", "survive_at_one_hp", 100,
            """{"abilityId":"survive","chance":1}""");
        var high = ((HookAffix)rescue.Affixes.Single()) with
        {
            WindowKey = "high", EventRule = new(),
            Conditions = [new ChanceBattleHookConditionDefinition(prevent ? 1 : 0)],
        };
        var low = high with { Priority = 1, WindowKey = "low", Conditions = [new ChanceBattleHookConditionDefinition(0.1)] };
        var target = CreateUnit("b", 2, new(1, 0), maxHp: 1, talents: [rescue with { Affixes = [low, high] }]);
        var state = new BattleState(new BattleGrid(4, 4), [unit, target]);
        engine.BeginAction(state, unit.Id);
        var result = engine.CastSkill(state, unit.Id, unit.Character.ExternalSkills.Single(), target.Position);
        Assert.True(result.Success);
        var events = Decisions(result.Messages);
        Assert.Equal(prevent, target.IsAlive);
        Assert.Equal(prevent ? 0 : 1, session.ModState.Read("bell:battle").Number);
        Assert.Equal(prevent ? "prevented" : "miss", events[1].HookLabels![0]);
        Assert.Equal(prevent ? 0 : 1, events[1].Window!.Draws.Count);
        Assert.Equal(prevent ? 0 : 1, result.Messages.OfType<BattleFact>().Count(f => f.Kind == BattleFactKind.UnitDefeated));
        if (!prevent)
        {
            Assert.Equal(["accepted", "duplicate"], events.Skip(2).Select(d => d.HookLabels![0]));
            Assert.Equal(unit.Id, events[2].Window!.Source);
            Assert.Equal(target.Id, events[2].Window!.Target);
        }
    }

    [Fact]
    public void SourcePassesShareOneAttemptEvenWhenTheMissCheckFails()
    {
        var session = EventSession();
        using var battle = session.ModState.Enter("battle");
        var engine = EventEngine(session);
        var fallback = CountAt(HookTiming.BeforeHitResolved, "one", "battle");
        var unit = Striker(EventTalent("source", fallback, fallback with
        {
            Conditions = [new ContextHitStateBattleHookConditionDefinition(BattleHitState.Miss)],
        }));
        var target = CreateUnit("b", 2, new(1, 0), maxHp: 5000);
        var state = new BattleState(new BattleGrid(4, 4), [unit, target]);
        engine.BeginAction(state, unit.Id);
        var events = Decisions(engine.CastSkill(state, unit.Id, unit.Character.ExternalSkills.Single(), target.Position).Messages);
        Assert.Equal(["miss", "duplicate"], events.Select(e => e.HookLabels![0]));
        Assert.Equal(events[0].Window!.Event, events[1].Window!.Event);
        Assert.Equal(0, session.ModState.Read("bell:battle").Number);
    }

    [Fact]
    public void SkippedAndExpiredActionsDoNotKeepOrStealAWindow()
    {
        var session = EventSession();
        using var first = session.ModState.Enter("battle");
        var lease = Assert.IsAssignableFrom<IBattleEventWindows>(session.ModState.BattleWindows);
        Assert.False(lease.TryRead("bell:save", true, out _));
        var old = EventEngine(session);
        var unit = Striker(EventTalent("ready", CountAt(HookTiming.BeforeActionReadiness, "ready", "battle")));
        var stun = new BuffDefinition { Id = "晕眩", Name = "Stun", IsDebuff = true };
        unit.TryApplyBuff(new BattleBuffInstance(stun, 1, 1, unit.Id, 0));
        var state = new BattleState(new BattleGrid(4, 4), [unit, CreateUnit("b", 2, new(1, 0))]);
        Assert.True(old.BeginAction(state, unit.Id).Success);
        Assert.Null(state.CurrentAction);
        Assert.Equal(1, session.ModState.Read("bell:battle").Number);
        Assert.Throws<InvalidOperationException>(() => session.ModState.Read("bell:action"));
        first!.Dispose();
        using var second = session.ModState.Enter("battle");
        Assert.False(lease.IsCurrent);
        Assert.Throws<InvalidOperationException>(() => lease.Write("bell:battle", ExpressionValue.FromNumber(3)));
        unit.ActionGauge = 100;
        var stale = old.BeginAction(state, unit.Id);
        Assert.Equal("expired", Assert.Single(Decisions(stale.Messages)).HookLabels![0]);
        Assert.Equal(0, session.ModState.Read("bell:battle").Number);
    }

    [Fact]
    public void NoDeclarationsStillOpenHitFramesForEventOnlyMods()
    {
        var session = EventSession(false);
        using var battle = session.ModState.Enter("battle");
        var engine = EventEngine(session);
        var unit = Striker(EventTalent("notify", new HookAffix
        {
            Timing = HookTiming.OnKillConfirmed, WindowKey = "flag", EventRule = new(),
            FloatText = new BattleFloatTextDefinition { Text = "得分" },
        }));
        var target = CreateUnit("b", 2, new(1, 0), maxHp: 1);
        var state = new BattleState(new BattleGrid(4, 4), [unit, target]);
        engine.BeginAction(state, unit.Id);
        var result = engine.CastSkill(state, unit.Id, unit.Character.ExternalSkills.Single(), target.Position);
        Assert.NotNull(Assert.Single(Decisions(result.Messages)).Window!.Hit);
    }
    [Fact]
    public void EquipmentAloneDoesNotRegisterALearnedOnlyTalent()
    {
        var guarded = new HookAffix
        {
            Timing = HookTiming.BeforeActionStart, WindowKey = "school", EventRule = new(LearnedOnly: true),
            Conditions = [new ChanceBattleHookConditionDefinition(0.5)],
            FloatText = new BattleFloatTextDefinition { Text = "school" },
        };
        var talent = EventTalent("school", guarded);
        var grant = new GrantTalentAffix(talent.Id);
        grant.Resolve(TestContentFactory.CreateRepository(talents: [talent]));
        var badge = TestContentFactory.CreateEquipment("badge") with { Affixes = [grant] };
        var definition = TestContentFactory.CreateCharacterDefinition("a",
            stats: new Dictionary<StatType, int> { [StatType.MaxHp] = 100 }, equipment: [badge]);
        var character = TestContentFactory.CreateCharacterInstance("a", definition);
        Assert.True(character.HasCandidateTalent(talent.Id));
        Assert.False(character.HasTalent(talent.Id));
        var unit = new BattleUnit("a", character, 1, new(0, 0)) { ActionGauge = 100 };
        var state = new BattleState(new BattleGrid(4, 4), [unit, CreateUnit("b", 2, new(1, 0))]);
        var random = new HookDraws(0.2);
        var engine = new BattleEngine(random: random);
        Assert.Empty(Decisions(engine.BeginAction(state, unit.Id).Messages));
        Assert.Equal(0, random.Count);
        engine.EndAction(state, unit.Id);
        Assert.True(character.LearnTalent(talent));
        unit.ActionGauge = 100;
        Assert.Equal("accepted", Assert.Single(Decisions(engine.BeginAction(state, unit.Id).Messages)).HookLabels![0]);
        Assert.Equal(1, random.Count);
    }

    [Fact]
    public void ReentryIsBlockedWhileAChildRunsAndOuterAddUsesTheLatestValue()
    {
        var session = EventSession();
        using var battle = session.ModState.Enter("battle");
        var buff = new BuffDefinition { Id = "echo", Name = "echo", IsDebuff = false };
        var apply = new ApplyBuffBattleEffectDefinition(new SelfBattleUnitSelectorDefinition(), buff.Id, 1, 2);
        var unit = Striker(EventTalent("echo",
            CountAt(HookTiming.BeforeActionStart, "outer", "battle") with { Effects = [apply] },
            CountAt(HookTiming.OnBuffApplied, "repeat", "battle") with { Effects = [apply] }));
        var state = new BattleState(new BattleGrid(4, 4), [unit, CreateUnit("b", 2, new(1, 0))]);
        var engine = new BattleEngine(buffResolver: _ => buff, ruleWindows: session.ModState.BattleWindows);
        for (int i = 1; i <= 2; i++)
        {
            unit.ActionGauge = 100;
            var events = Decisions(engine.BeginAction(state, unit.Id).Messages);
            Assert.Equal(["reentrant", "accepted", "accepted"], events.Select(d => d.HookLabels![0]));
            Assert.Equal(2 * i, session.ModState.Read("bell:battle").Number);
            engine.EndAction(state, unit.Id);
        }
    }

    [Fact]
    public void FailedStateWriteReleasesTheHitActionAndReentryLock()
    {
        var session = EventSession();
        using var battle = session.ModState.Enter("battle");
        var engine = EventEngine(session);
        session.ModState.SetRule("bell:battle", ExpressionValue.FromNumber(int.MaxValue));
        var unit = Striker(EventTalent("count", CountAt(HookTiming.OnHitConfirmed, "landed", "battle")));
        var target = CreateUnit("b", 2, new(1, 0), maxHp: 10000);
        var state = new BattleState(new BattleGrid(4, 4), [unit, target]);
        engine.BeginAction(state, unit.Id);
        var skill = unit.Character.ExternalSkills.Single();
        Assert.Throws<ExpressionEvaluationException>(() => engine.CastSkill(state, unit.Id, skill, target.Position));
        Assert.Null(state.CurrentAction);
        Assert.Throws<InvalidOperationException>(() => session.ModState.Read("bell:hit"));
        Assert.Throws<InvalidOperationException>(() => session.ModState.Read("bell:action"));
        Assert.Equal(int.MaxValue, session.ModState.Read("bell:battle").Number);
        session.ModState.SetRule("bell:battle", ExpressionValue.FromNumber(0));
        unit.ActionGauge = 100;
        engine.BeginAction(state, unit.Id);
        Assert.True(engine.CastSkill(state, unit.Id, skill, target.Position).Success);
        Assert.Equal(1, session.ModState.Read("bell:battle").Number);
    }

    [Fact]
    public void ClosedStateAndUnmetGateDoNotDrawOrClaimAnAttempt()
    {
        var session = EventSession();
        using var battle = session.ModState.Enter("battle");
        var draws = new HookDraws(0.4);
        var engine = EventEngine(session, draws);
        var hook = CountAt(HookTiming.OnBattleStart, "open", "battle") with
            { Conditions = [new ChanceBattleHookConditionDefinition(0.5)] };
        var unit = Striker(EventTalent("start",
            hook with { Priority = 10, EventRule = new(Write: Field("hit", "add", 1)) },
            hook with { Priority = 5, EventRule = new(Test: Field("battle", "gt", 0)) }, hook));
        var state = new BattleState(new BattleGrid(4, 4), [unit, CreateUnit("b", 2, new(1, 0))]);
        var events = Decisions(engine.StartBattle(state).Messages);
        Assert.Equal(["closed", "condition", "accepted"], events.Select(d => d.HookLabels![0]));
        Assert.Empty(Decisions(engine.StartBattle(state).Messages));
        Assert.Equal(1, draws.Count);
        Assert.Equal(1, session.ModState.Read("bell:battle").Number);
    }
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TwoEnemiesGiveTwoKillWindowsWhileTheFatalCastCostGivesNone(bool subscribe)
    {
        var session = EventSession();
        using var battle = session.ModState.Enter("battle");
        var skill = CreateCustomSpecialSkill("cost", "mutual_destruction_sword") with
        {
            Intent = SpecialSkillIntent.Offensive,
            Targeting = new SkillTargetingDefinition(CastSize: 1, ImpactType: SkillImpactType.Plus, ImpactSize: 1),
        };
        var tally = CountAt(HookTiming.OnKillConfirmed, "credit", "battle");
        var unit = CreateUnit("a", 1, new(0, 0), maxHp: 1000,
            talents: subscribe ? [EventTalent("tally", tally, tally)] : [], specialSkills: [skill]);
        var one = CreateUnit("b", 2, new(1, 0), maxHp: 5000, hp: 1);
        var two = CreateUnit("c", 2, new(2, 0), maxHp: 5000, hp: 1);
        var state = new BattleState(new BattleGrid(3, 2), [unit, one, two]);
        var draws = new HookDraws(0);
        var engine = EventEngine(session, draws);
        unit.ActionGauge = 100;
        engine.BeginAction(state, unit.Id);
        var result = engine.CastSkill(state, unit.Id, unit.Character.GetSpecialSkills().Single(), one.Position);
        Assert.True(result.Success);
        Assert.Equal(3, result.Messages.OfType<BattleFact>().Count(f => f.Kind == BattleFactKind.UnitDefeated));
        Assert.Equal(subscribe ? 2 : 0, session.ModState.Read("bell:battle").Number);
        var events = Decisions(result.Messages);
        if (!subscribe)
        {
            Assert.Empty(events);
            return;
        }
        Assert.Equal(2, events.Select(e => e.Window!.Hit).Distinct().Count());
        Assert.Equal(2, events.Select(e => e.Window!.Event).Distinct().Count());
        Assert.Equal(["b", "c"], events.Where(e => e.HookLabels![0] == "accepted")
            .Select(e => e.Window!.Target).Order());
    }

    [Theory]
    [InlineData("1.0", false)]
    [InlineData("1.1", true)]
    public void OldAndOptionalWindowContractsDoNotOpenOutOfActionFields(string version, bool optional)
    {
        var manifest = new ModManifest("bell", "Bell", "1", ModType.Game, SaveImpact.Structural, Dependencies: [])
        {
            Capabilities = [new("state.scoped", "1.0"), new("rules.windows", version, optional)],
            States = [new("hit", "hit", "int", JsonSerializer.SerializeToElement(0), "rule")],
        };
        var mod = new ModContext(new ProjectDataRoot(AppContext.BaseDirectory), manifest.Id, manifest);
        var session = new GameSession(new GameState(),
            TestContentFactory.CreateRepository(characters: [TestContentFactory.CreateCharacterDefinition("actor")]),
            config: new GameConfig { InitialPartyCharacterIds = ["actor"] },
            capabilities: new ModLoadout(mod, []).Capabilities);
        using var battle = session.ModState.Enter("battle");
        Assert.False(session.Capabilities.UsesBattleEvents);
        Assert.Null(session.ModState.BattleWindows!.EnterHit());
        Assert.Throws<InvalidOperationException>(() => session.ModState.Enter("hit"));
    }
}

public sealed partial class ModSystemTests
{
    [Theory]
    [InlineData(false, "OnDamageResolved", "bell:x", "add", "1", "battle", true, false)]
    [InlineData(true, "OnDamageResolved", "other:x", "add", "1", "battle", true, false)]
    [InlineData(true, "OnDamageResolved", "bell:x", "add", "1", "save", true, false)]
    [InlineData(true, "OnDamageResolved", "bell:x", "add", "1", "hit", false, false)]
    [InlineData(true, "OnDamageResolved", "bell:x", "add", "1.5", "hit", true, false)]
    [InlineData(true, "OnDamageResolved", "bell:x", "mul", "1", "battle", true, false)]
    [InlineData(true, "BeforeSkillCost", "bell:x", "set", "1", "action", true, false)]
    [InlineData(true, "OnDamageResolved", "bell:x", "add", "1", "hit", true, true)]
    public void BattleStatePatchRequiresLocalWritableFieldAndExecutableTiming(bool enabled,
        string timing, string key, string op, string value, string scope, bool writable, bool valid)
    {
        var input = TableInput("[]") with
        {
            EnableWindows = true, EnableBattleEvents = enabled,
            BattleFields = new Dictionary<string, BattleStateField> { ["bell:x"] = new(scope, "int", writable) },
        };
        WritePatch(input.ModDirectoryPath, $$$$"""
            {"format":2,"operations":[{"op":"append","target":{"kind":"item","id":"iron_blade"},"path":["affixes"],
              "values":[{"type":"hook","timing":"{{{{timing}}}}","windowKey":"tone",
              "eventRule":{"write":{"key":"{{{{key}}}}","op":"{{{{op}}}}","value":{{{{value}}}} }}}]}]}
            """);
        var loader = new JsonContentLoader();
        if (!valid)
        {
            if (timing == "BeforeSkillCost")
            {
                var error = Assert.Throws<InvalidOperationException>(() => loader.LoadModContent([TableBase, input]));
                Assert.Contains("state write", error.Message);
            }
            else Assert.Throws<ContentLoadException>(() => loader.LoadModContent([TableBase, input]));
            return;
        }
        var loaded = loader.LoadModContent([TableBase, input]);
        var hook = Assert.Single(loaded.Repository.Equipments["iron_blade"].Affixes.OfType<HookAffix>());
        Assert.Equal(key, hook.EventRule!.Write!.Key);
    }
}
