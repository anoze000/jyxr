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
    private static DamageStage Direct(int amount) =>
        new(new("zero", [new("add", amount)]), BattleDamageSpec.Ordinary with { Mitigation = BattleMitigation.True });

    private static BattleUnit StageCaster(IReadOnlyList<DamageStage> hits, SkillBudget? fee = null,
        IReadOnlyList<TalentDefinition>? talents = null, IReadOnlyList<SkillBuffDefinition>? buffs = null,
        SkillSpace? space = null, bool area = false, int mp = 40, bool? canImpactSelf = null)
    {
        var skill = TestContentFactory.CreateExternalSkill("echo", mpCost: 3, cooldown: 0,
            powerBase: 10, castSize: 4, impactType: area ? SkillImpactType.Plus : SkillImpactType.SingleTarget,
            impactSize: area ? 1 : 0, buffs: buffs, canImpactSelf: canImpactSelf);
        var actor = CreateUnit("actor", 1, new(0, 1), hp: 200, maxHp: 1000, maxMp: mp, talents: talents,
            stats: new Dictionary<StatType, int> { [StatType.Bili] = 120, [StatType.Quanzhang] = 100 },
            externalSkills: [new InitialExternalSkillEntryDefinition(skill, 1)]);
        actor.Character.Definition.BindRules(new CharacterRules
        {
            Stats = Array.Empty<StatBinding>().ToLookup(s => s.Stat),
            DamagePlans = new Dictionary<string, SkillDamagePlan> { ["echo"] = new("stages", hits) },
            Budgets = fee == null ? new Dictionary<string, SkillBudget>() : new Dictionary<string, SkillBudget> { ["echo"] = fee },
            Spaces = space == null ? new Dictionary<string, SkillSpace>() : new Dictionary<string, SkillSpace> { ["echo"] = space }
        });
        actor.ActionGauge = 100;
        return actor;
    }

    private static BattleCommandResult<BattleActionResult> StrikeStages(BattleEngine engine,
        BattleState state, BattleUnit actor, BattleUnit target)
    {
        actor.ActionGauge = 100;
        Assert.True(engine.BeginAction(state, actor.Id).Success);
        var result = engine.CastSkill(state, actor.Id, actor.Character.ExternalSkills.Single(), target.Position);
        Assert.True(result.Success);
        return result;
    }

    private static DamageStageResult[] Stages(BattleCommandResult<BattleActionResult> result) =>
        result.Messages.OfType<BattleFact>().Select(f => f.Damage?.Stage).OfType<DamageStageResult>().ToArray();

    private static BattleUnit ThresholdTarget(int hp = 800, int max = 1000, int level = 10, bool hasForm = true,
        HookAffix? extra = null, bool scoped = false)
    {
        var form = new FormSkillDefinition("turn", "回转", "", null, 1, 4, new(0, 0),
            new SkillTargetingDefinition(CastSize: 1, ImpactType: SkillImpactType.SingleTarget), 0, "", "", []);
        var inner = TestContentFactory.CreateInternalSkill("still", formSkills: hasForm ? [form] : []);
        var protection = new BuffDefinition { Id = "cover", Name = "cover", IsDebuff = false };
        var grant = new ApplyBuffBattleEffectDefinition(new SelfBattleUnitSelectorDefinition(), "cover", 10, 3);
        grant.Resolve(TestContentFactory.CreateRepository(buffs: [protection]));
        var hook = new HookAffix
        {
            Timing = HookTiming.BeforeDamageApplied, Priority = 100, WindowKey = "line",
            EventRule = scoped ? new(Test: Field("battle", "eq", 0), Write: Field("battle", "set", 1)) : null,
            Conditions = [new BattleUnitCountCondition(new FilteredBattleUnitSelectorDefinition(
                new SelfBattleUnitSelectorDefinition(), Requires: new RuleSource("internal", "still", 10)))],
            Effects = [new InterceptHpEffect(5000, ClearDebuffs: true)],
            Continuation = new HookContinuation
            {
                Counter = "line", Limit = 1, OnSuccess = [grant, new NotifyFormEffect(StartCooldown: true)]
            }
        };
        return CreateUnit("guard", 2, new(1, 1), hp: hp, maxHp: max,
            internalSkills: [new InitialInternalSkillEntryDefinition(inner, level, Equipped: true)],
            talents: [EventTalent("line", extra == null ? [hook] : [hook, extra])]);
    }

    [Theory]
    [InlineData(300, 800, 1000, 10, false, 500)]
    [InlineData(301, 800, 1000, 10, true, 500)]
    [InlineData(301, 800, 1000, 9, false, 499)]
    [InlineData(300, 800, 1001, 10, true, 500)]
    [InlineData(0, 400, 1000, 10, false, 400)]
    [InlineData(1, 400, 1000, 10, true, 500)]
    [InlineData(1200, 800, 1000, 10, true, 500)]
    public void ProjectedThresholdIsStrictAndPrecedesTheOneActualDebit(int request, int hp, int max, int level,
        bool triggers, int finalHp)
    {
        var session = EventSession();
        using var lease = session.ModState.Enter("battle");
        var actor = StageCaster([Direct(request)]);
        var target = ThresholdTarget(hp, max, level, scoped: true);
        var field = new BattleState(new BattleGrid(4, 4), [actor, target]);
        var result = StrikeStages(EventEngine(session), field, actor, target);
        var facts = result.Messages.OfType<BattleFact>().ToList();
        var stage = Assert.Single(Stages(result));
        Assert.Equal(request, stage.Requested);
        Assert.Equal(triggers ? 1 : request, stage.Incoming);
        Assert.Equal(stage.Incoming, stage.Actual);
        Assert.Equal(finalHp, target.Hp);
        Assert.Equal(triggers ? 1 : 0, target.GetAbilityUsageCount("hook:success:line"));
        Assert.Equal(triggers ? 1 : 0, session.ModState.Read("bell:battle").Number);
        Assert.Equal(triggers ? 4 : 0, target.Character.InternalSkills.Single().GetFormSkills().Single().CurrentCooldown);
        Assert.Single(facts, f => f.Kind == BattleFactKind.Damaged);
        Assert.Single(facts, f => f.Kind == BattleFactKind.SkillCast);
        Assert.DoesNotContain(facts, f => f.Kind is BattleFactKind.UnitDefeated or BattleFactKind.Healed);
        if (triggers)
        {
            var rewrite = Assert.Single(facts, f => f.Intervention != null);
            Assert.Equal(new BattleHpIntervention(hp, request, 501, 1, true), rewrite.Intervention);
            var notice = Assert.Single(facts, f => f.FormNotice != null);
            Assert.Equal(new BattleFormNotice("turn", "回转", 0, 4), notice.FormNotice);
            Assert.True(facts.IndexOf(rewrite) < facts.IndexOf(notice));
            Assert.True(facts.IndexOf(notice) < facts.FindIndex(f => f.Damage != null));
            Assert.Equal(10, target.TryGetBuff("cover")!.Level);
            Assert.Equal(3, target.TryGetBuff("cover")!.RemainingTurns);
        }
        else
        {
            Assert.False(target.HasBuff("cover"));
            Assert.DoesNotContain(facts, f => f.FormNotice != null || f.Intervention != null);
        }
    }

    [Fact]
    public void ASharedBattleMarkerCanSuppressTheFirstUseWithoutSpendingIt()
    {
        var session = EventSession();
        using var lease = session.ModState.Enter("battle");
        session.ModState.SetRule("bell:battle", ExpressionValue.FromNumber(2));
        var actor = StageCaster([Direct(301)]);
        var target = ThresholdTarget(scoped: true);
        var field = new BattleState(new BattleGrid(4, 4), [actor, target]);
        var engine = EventEngine(session);
        StrikeStages(engine, field, actor, target);
        Assert.Equal(499, target.Hp);
        Assert.Equal(2, session.ModState.Read("bell:battle").Number);
        Assert.False(target.HasBuff("cover"));
        session.ModState.SetRule("bell:battle", ExpressionValue.FromNumber(0));
        StrikeStages(engine, field, actor, target);
        Assert.Equal(500, target.Hp);
        Assert.Equal(1, session.ModState.Read("bell:battle").Number);
    }

    [Fact]
    public void OneInterventionClearsOnlyPendingDebuffsAndTheNextStrikeCanStillApplyThem()
    {
        var bad = new BuffDefinition { Id = "slow", Name = "slow", IsDebuff = true };
        var good = new BuffDefinition { Id = "swift", Name = "swift", IsDebuff = false };
        var actor = StageCaster([Direct(301)], buffs: [new(bad, chance: 100), new(good, chance: 100)]);
        var target = ThresholdTarget();
        var field = new BattleState(new BattleGrid(4, 4), [actor, target]);
        var engine = FeeEngine();
        var first = StrikeStages(engine, field, actor, target);
        Assert.Single(first.Messages.OfType<BattleFact>(), f => f.Intervention != null);
        Assert.False(target.HasBuff("slow"));
        Assert.True(actor.HasBuff("swift"));
        var next = StrikeStages(engine, field, actor, target);
        Assert.True(target.HasBuff("slow"));
        Assert.Equal(199, target.Hp);
        Assert.DoesNotContain(next.Messages.OfType<BattleFact>(), f => f.FormNotice != null || f.Intervention != null);
    }

    [Fact]
    public void LaterReductionSeesRewrittenDamageEvenWhenThereIsNoFormToNotify()
    {
        var later = new HookAffix
        {
            Timing = HookTiming.BeforeDamageApplied, Priority = 1,
            Effects = [new ModifyDamageBattleHookEffectDefinition(ModifierOp.Add, 2)]
        };
        var actor = StageCaster([Direct(301)]);
        var target = ThresholdTarget(hasForm: false, extra: later);
        var result = StrikeStages(FeeEngine(), new BattleState(new BattleGrid(4, 4), [actor, target]), actor, target);
        Assert.Equal(498, target.Hp);
        Assert.Equal(3, Assert.Single(Stages(result)).Actual);
        Assert.True(target.HasBuff("cover"));
        Assert.DoesNotContain(result.Messages.OfType<BattleFact>(), f => f.FormNotice != null);
    }

    [Theory]
    [InlineData(true, 300)]
    [InlineData(false, 400)]
    public void PackageCanChooseAdditiveAndMultiplicativeOrder(bool scaleFirst, int expected)
    {
        var multiply = new DamageOperation("mul", 0.5);
        var subtract = new DamageOperation("sub", 200);
        var formula = new DamageFormula("targetMaxHp", scaleFirst ? [multiply, subtract] : [subtract, multiply]);
        var actor = StageCaster([Direct(1) with { Formula = formula }]);
        var target = CreateUnit("guard", 2, new(1, 1), maxHp: 1000);
        var field = new BattleState(new BattleGrid(4, 4), [actor, target]);
        var estimate = new BattleDamageEstimator().Estimate(actor, target, actor.Character.ExternalSkills.Single());
        Assert.Equal(expected, estimate.Damage);
        Assert.Equal(1000, target.Hp);
        var result = StrikeStages(FeeEngine(), field, actor, target);
        Assert.Equal(expected, Assert.Single(Stages(result)).Actual);
    }

    [Theory]
    [InlineData(0, 101, 101)]
    [InlineData(1, 101, 51)]
    [InlineData(1, 50, 50)]
    [InlineData(1, 0, 0)]
    public void BlockRoundsAwayFromZeroThenCapAndReductionRun(double chance, int cap, int incoming)
    {
        var actor = StageCaster([Direct(101) with { BlockChance = chance, Cap = cap }]);
        var target = CreateUnit("guard", 2, new(1, 1), maxHp: 500);
        var preview = new BattleDamageEstimator().Estimate(actor, target, actor.Character.ExternalSkills.Single());
        var result = StrikeStages(FeeEngine(), new BattleState(new BattleGrid(4, 4), [actor, target]), actor, target);
        var stage = Assert.Single(Stages(result));
        Assert.Equal(incoming, preview.Damage);
        Assert.Equal((101, incoming, incoming, chance == 1, true),
            (stage.Requested, stage.Incoming, stage.Actual, stage.Blocked, stage.Hit));
    }

    [Fact]
    public void FrozenStatsRefreshOnlyOnDeclaredSegmentsAndPreviousMeansActual()
    {
        var ratio = Direct(1) with { Formula = new("targetHp", [new("div", 10)]) };
        var actor = StageCaster([ratio, ratio, ratio with { Refresh = true },
            Direct(1) with { Formula = new("previous", [new("add", Input: "index")]) }]);
        var target = CreateUnit("guard", 2, new(1, 1), maxHp: 1000);
        var field = new BattleState(new BattleGrid(4, 4), [actor, target]);
        var preview = new BattleDamageEstimator().Estimate(actor, target, actor.Character.ExternalSkills.Single());
        Assert.Equal([100, 100, 80, 84], preview.Stages.Select(s => s.Estimated));
        Assert.Equal(1000, target.Hp);
        var result = StrikeStages(FeeEngine(), field, actor, target);
        var stages = Stages(result);
        Assert.Equal([1, 1, 3, 3], stages.Select(s => s.Snapshot!.CapturedAt));
        Assert.Equal([100, 100, 80, 84], stages.Select(s => s.Actual));
        Assert.Equal(636, target.Hp);
    }

    private sealed class StageDice(Action? onDraw = null) : IRandomService
    {
        public int Calls { get; private set; }
        public double NextDouble() { Calls++; onDraw?.Invoke(); return 0.25; }
        public int NextInt(int minInclusive, int maxExclusive) => minInclusive;
    }

    [Fact]
    public void RolledAttackAndCounterpartDefenceAreReadAfterBothCalculationWindows()
    {
        static TalentDefinition Modifier(string key, BattleDamageContextField field, double value) =>
            EventTalent(key, new HookAffix
            {
                Timing = HookTiming.BeforeDamageCalculation,
                Effects = [new ModifyDamageContextBattleHookEffectDefinition(field, ModifierOp.Override, value)]
            });
        var plain = new DamageStage(new("attack", [new("sub", Input: "defence")]), BattleDamageSpec.Ordinary);
        var actor = StageCaster([plain, plain, plain with { Refresh = true }],
            talents: [Modifier("attack", BattleDamageContextField.SourceAttack, 500),
                Modifier("crit", BattleDamageContextField.CriticalChance, 0.5)]);
        var target = CreateUnit("guard", 2, new(1, 1), maxHp: 5000,
            talents: [Modifier("armour", BattleDamageContextField.TargetDefence, 220)]);
        var field = new BattleState(new BattleGrid(4, 4), [actor, target]);
        var dice = new StageDice();
        var calculator = new BattleDamageCalculator(dice);
        var preview = new BattleDamageEstimator(calculator).Estimate(actor, target, actor.Character.ExternalSkills.Single());
        Assert.Equal(3, preview.Stages.Count);
        Assert.Equal(0, dice.Calls);
        var result = StrikeStages(new BattleEngine(calculator, random: new FixedRandomService(0.5)), field, actor, target);
        Assert.Equal([280, 280, 280], Stages(result).Select(s => s.Actual));
        Assert.Equal(2, dice.Calls);
        Assert.All(Stages(result), s => Assert.True(s.Snapshot!.Critical));
    }

    [Theory]
    [InlineData(false, false, true, 0)]
    [InlineData(false, false, false, 1)]
    [InlineData(true, false, false, 2)]
    [InlineData(true, true, false, 0)]
    public void MissAndOptOutDoNotStealOrConsumeHitFees(bool recover, bool skipDrain, bool stop, int heals)
    {
        var drain = new HookAffix
        {
            Timing = HookTiming.OnDamageDealt, Effects = [new ModifyLifestealBattleHookEffectDefinition(0.5)]
        };
        var stage = Direct(40);
        if (skipDrain) stage = stage with { Spec = stage.Spec with
            { Responses = BattleDamageResponse.All & ~BattleDamageResponse.Lifesteal } };
        var actor = StageCaster([stage with { StopOnMiss = stop },
            stage with { Spec = stage.Spec with { Hit = BattleHitMode.Guaranteed } }],
            Fee(SkillChargePoint.EachHit, 4),
            [EventTalent("drain", recover ? [drain, CreateSetHitSuccessWhenMissHook()] : [drain])]);
        var target = CreateUnit("guard", 2, new(1, 1), maxHp: 500, talents: [EventTalent("evade", CreateBeforeHitCancelHook())]);
        var result = StrikeStages(FeeEngine(), new BattleState(new BattleGrid(4, 4), [actor, target]), actor, target);
        Assert.Equal(recover, Stages(result)[0].Hit);
        if (!recover) Assert.Null(Stages(result)[0].Snapshot);
        Assert.Equal(heals, result.Messages.OfType<BattleFact>().Count(f => f.Lifesteal != null));
        Assert.Equal(200 + 20 * heals, actor.Hp);
        Assert.Equal(40 - (recover ? 2 : stop ? 0 : 1) * 3, actor.Mp);
        Assert.Equal(500 - (recover ? 2 : stop ? 0 : 1) * 40, target.Hp);
    }

    [Theory]
    [InlineData("fee", 2, 80, 34)]
    [InlineData("death", 1, 20, 37)]
    [InlineData("move", 1, 40, 37)]
    public void StopBeforeChargingANonexistentStrike(string cause, int count, int loss, int mp)
    {
        var stage = Direct(40);
        var actor = StageCaster([stage, stage, stage], Fee(SkillChargePoint.EachHit, 2),
            space: cause == "move" ? new("shift", new(), Move: new(1)) : null);
        var target = CreateUnit("guard", 2, new(1, 1), maxHp: cause == "death" ? 20 : 1000);
        var field = new BattleState(new BattleGrid(5, 4), [actor, target]);
        var result = StrikeStages(FeeEngine(), field, actor, target);
        Assert.Equal(count, Stages(result).Length);
        Assert.Equal(loss, Stages(result).Sum(s => s.Actual));
        Assert.Equal(mp, actor.Mp);
        Assert.Equal(count, Payments(result.Messages).Count(p => p.Outcome == "charged"));
    }

    [Fact]
    public void AnUnboundAreaCannotFollowSomeoneDisplacedOutOfItsCoverage()
    {
        var hit = Direct(40);
        var actor = StageCaster([hit with { BlockChance = 0.5, BlockFactor = 1 }, hit],
            Fee(SkillChargePoint.EachHit, 2));
        var target = CreateUnit("guard", 2, new(1, 1), maxHp: 1000);
        var field = new BattleState(new BattleGrid(4, 4), [actor, target]);
        var dice = new StageDice(() =>
        {
            if (target.Position.X == 1) Assert.True(BattleSpace.Displace(field, actor, target, new(1)).Success);
        });
        var result = StrikeStages(new BattleEngine(random: dice), field, actor, target);
        Assert.Equal(2, target.Position.X);
        Assert.Equal(40, Assert.Single(Stages(result)).Actual);
        Assert.Equal(37, actor.Mp);
    }

    [Fact]
    public void BypassedReductionCannotRunAFallbackOrExcludeAnotherRule()
    {
        var first = new HookAffix
        {
            Timing = HookTiming.BeforeDamageApplied, Priority = 20, WindowKey = "hp", ExclusiveGroup = "guard",
            Effects = [new ModifyDamageBattleHookEffectDefinition(ModifierOp.Add, 15)]
        };
        var second = new HookAffix
        {
            Timing = first.Timing, Priority = 10,
            Effects = [new InterceptHpEffect(5000)],
            Continuation = new HookContinuation
            {
                OnMiss = [new AddHpBattleEffectDefinition(new SelfBattleUnitSelectorDefinition(), 5)]
            }
        };
        var third = new HookAffix
        {
            Timing = first.Timing, Priority = 1, ExclusiveGroup = "guard",
            Effects = [new AddHpBattleEffectDefinition(new SelfBattleUnitSelectorDefinition(), 20)]
        };
        var hit = Direct(301);
        var actor = StageCaster([hit with { Spec = hit.Spec with
            { Responses = BattleDamageResponse.All & ~BattleDamageResponse.Reduce } }]);
        var target = CreateUnit("guard", 2, new(1, 1), hp: 800, maxHp: 1000,
            talents: [EventTalent("wall", first, second, third)]);
        var result = StrikeStages(FeeEngine(), new BattleState(new BattleGrid(4, 4), [actor, target]), actor, target);
        Assert.Equal(301, Assert.Single(Stages(result)).Actual);
        Assert.Equal(519, target.Hp);
        Assert.DoesNotContain(result.Messages.OfType<BattleFact>(), f => f.Intervention != null);
    }

    [Fact]
    public void AreaUsesANewSnapshotForEachRecipient()
    {
        var stage = Direct(1) with { Formula = new("targetHp", [new("div", 10)]) };
        var actor = StageCaster([stage, stage], area: true);
        var first = CreateUnit("first", 2, new(2, 1), maxHp: 400);
        var second = CreateUnit("second", 2, new(3, 1), maxHp: 800);
        var field = new BattleState(new BattleGrid(5, 4), [actor, first, second]);
        var result = StrikeStages(FeeEngine(), field, actor, first);
        Assert.Equal([40, 40, 80, 80], Stages(result).Select(s => s.Actual));
        Assert.Equal((320, 640), (first.Hp, second.Hp));
    }

    [Fact]
    public void TrueDamageDoesNotImplicitlyDisableInterceptionOrDealtEvents()
    {
        var actor = StageCaster([Direct(301), Direct(20)]);
        var target = ThresholdTarget();
        var result = StrikeStages(FeeEngine(), new BattleState(new BattleGrid(4, 4), [actor, target]), actor, target);
        Assert.Equal([1, 20], Stages(result).Select(s => s.Actual));
        Assert.Single(result.Messages.OfType<BattleFact>(), f => f.Intervention != null);
    }
}

public sealed partial class ModSystemTests
{
    private const string StagedBinding = """
        {"damage":[{"id":"flow","skill":"basic_attack","hits":[{},
            {"channel":"true","formula":{"start":"power","steps":[{"op":"mul","value":5}]},
             "refresh":true,"blockChance":0.2,"skip":["lifesteal","buffs","move"]}]}]}
        """;
    private const string ThresholdPatch = """
        {"type":"hook","timing":"BeforeDamageApplied",
         "effects":[{"type":"intercept_hp","below":5000,"clearDebuffs":true}],
         "continuation":{"limit":1,"counter":"guard","onSuccess":[{"type":"notify_form","startCooldown":true}]}}
        """;

    [Theory]
    [InlineData("1.3", false, false)]
    [InlineData("1.4", true, false)]
    [InlineData("1.4", false, true)]
    public void DamageBindingsAndPatchedEffectsRequireTheAuthorsCapability(string version, bool optional, bool enabled)
    {
        var mod = CreateContext(CreateTempProjectDataRoot(), "cliff", ModType.Game);
        var manifest = mod.Manifest with { Capabilities = [new("rules.foundation", version, optional)] };
        Assert.Equal(enabled, ModCapabilities.RequestsDamageStages(manifest));
        var primary = TableBase with { EnableFoundation = true, EnableDamageStages = true };
        var binding = BoundInput(StagedBinding) with { EnableDamageStages = enabled };
        var patch = ConditionalPatch(ThresholdPatch) with { EnableDamageStages = enabled };
        var loader = new JsonContentLoader();
        if (!enabled)
        {
            foreach (var input in new[] { binding, patch })
                Assert.Contains("rules.foundation 1.4", Assert.Throws<ContentLoadException>(
                    () => loader.LoadFromMods([primary, input])).Message);
            return;
        }
        var repository = loader.LoadFromMods([primary, binding]);
        var hits = repository.GetCharacter("ally_warrior").Rules!.DamagePlans["basic_attack"].Hits;
        Assert.Equal(2, hits.Count);
        Assert.False(hits[1].ApplyBuffs);
        Assert.False(hits[1].Move);
        Assert.False(hits[1].Spec.Allows(BattleDamageResponse.Lifesteal));
        var hook = Assert.Single(loader.LoadFromMods([primary, patch]).Equipments["iron_blade"].Affixes.OfType<HookAffix>());
        Assert.IsType<InterceptHpEffect>(Assert.Single(hook.Effects));
    }

    [Theory]
    [InlineData("basic_attack", "missing")]
    [InlineData("power", "damage")]
    [InlineData("power", "magic")]
    [InlineData("0.2", "-0.1")]
    [InlineData("0.2", "1.1")]
    [InlineData("lifesteal", "move")]
    [InlineData("lifesteal", "defeat")]
    [InlineData("mul", "unknown")]
    [InlineData("\"value\":5", "\"input\":\"power\",\"value\":5")]
    [InlineData("\"mul\",\"value\":5", "\"div\",\"value\":0")]
    [InlineData("\"mul\",\"value\":5", "\"div\",\"input\":\"targetMp\"")]
    [InlineData("\"refresh\":true", "\"hit\":\"sometimes\"")]
    [InlineData("\"refresh\":true", "\"cap\":-1")]
    [InlineData("\"channel\":\"true\"", "\"channel\":\"strange\"")]
    public void InvalidDamageSettingsAreRejected(string part, string replacement)
    {
        var input = BoundInput(StagedBinding.Replace(part, replacement)) with { EnableDamageStages = true };
        Assert.Throws<ContentLoadException>(() => new JsonContentLoader().LoadFromMods([TableBase, input]));
    }

    [Theory]
    [InlineData("5000", "0")]
    [InlineData("5000", "10001")]
    [InlineData("BeforeDamageApplied", "AfterSkillCast")]
    [InlineData("onSuccess", "onMiss")]
    [InlineData("\"startCooldown\":true", "\"index\":-1")]
    [InlineData("\"clearDebuffs\":true", "\"damage\":-1")]
    public void InvalidInterceptionCannotBeAssembled(string part, string replacement)
    {
        var input = ConditionalPatch(ThresholdPatch.Replace(part, replacement)) with { EnableDamageStages = true };
        Assert.ThrowsAny<InvalidOperationException>(() => new JsonContentLoader().LoadFromMods([TableBase, input]));
    }

    [Fact]
    public void DuplicateDamageBindingIsNotChosenByLoadOrder()
    {
        var input = BoundInput("""
            {"damage":[{"id":"left","skill":"basic_attack","hits":[{}]},
                       {"id":"right","skill":"basic_attack","hits":[{}]}]}
            """) with { EnableDamageStages = true };
        Assert.Contains("重复绑定伤害", Assert.Throws<ContentLoadException>(
            () => new JsonContentLoader().LoadFromMods([TableBase, input])).Message);
    }
}
