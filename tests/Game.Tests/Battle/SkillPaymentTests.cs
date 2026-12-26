using Game.Application;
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
    private static SkillBudget Fee(SkillChargePoint point, int limit = 2) =>
        new("budget", "school", 3, 0, 0, 1, limit, "shared", true, null, point);

    private static void BindFees(BattleUnit unit, params (string Id, SkillBudget Fee)[] entries) =>
        unit.Character.Definition.BindRules(new CharacterRules
        {
            Stats = Array.Empty<StatBinding>().ToLookup(s => s.Stat),
            Budgets = entries.ToDictionary(p => p.Id, p => p.Fee),
        });

    private static BattleEngine FeeEngine() =>
        new(new BattleDamageCalculator(new FixedRandomService(0.5)), random: new FixedRandomService(0.5));

    private static BattleUnit FeeActor(SkillBudget rule, int mp = 20, int rage = 2, int price = 3,
        int rageCost = 0, SkillImpactType shape = SkillImpactType.Square, int size = 2,
        params TalentDefinition[] talents)
    {
        var art = TestContentFactory.CreateExternalSkill("flow", price, rageCost, powerBase: 10,
            impactType: shape, impactSize: size, castSize: 4);
        var actor = CreateUnit("caster", 1, new(0, 1), maxHp: 1000, maxMp: mp, rage: rage,
            stats: new Dictionary<StatType, int> { [StatType.Quanzhang] = 100, [StatType.Bili] = 120 },
            externalSkills: [new InitialExternalSkillEntryDefinition(art, 1)], talents: talents);
        BindFees(actor, ("flow", rule));
        actor.ActionGauge = 100;
        return actor;
    }

    private static SkillPaymentDecision[] Payments(IEnumerable<BattleMessage> messages) =>
        messages.OfType<BattleTrace>().Where(t => t.Payment != null).Select(t => t.Payment!).ToArray();

    [Theory]
    [InlineData(SkillChargePoint.Cast, "miss", 1)]
    [InlineData(SkillChargePoint.Hit, "miss", 0)]
    [InlineData(SkillChargePoint.EachHit, "miss", 0)]
    [InlineData(SkillChargePoint.Success, "miss", 0)]
    [InlineData(SkillChargePoint.Hit, "nullified", 1)]
    [InlineData(SkillChargePoint.Success, "nullified", 0)]
    [InlineData(SkillChargePoint.Success, "normal", 1)]
    [InlineData(SkillChargePoint.EachHit, "nullified", 1)]
    public void ChargeUsesTheDeclaredOutcome(SkillChargePoint point, string outcome, int count)
    {
        var actor = FeeActor(Fee(point), rageCost: 1);
        var shield = new HookAffix
        {
            Timing = HookTiming.BeforeDamageApplied,
            Effects = [new ModifyDamageBattleHookEffectDefinition(ModifierOp.Override, 0)]
        };
        var enemy = CreateUnit("target", 2, new(2, 1), maxHp: 10000, talents: outcome == "normal" ? [] :
            [EventTalent("avoid", outcome == "miss" ? CreateBeforeHitCancelHook() : shield)]);
        var field = new BattleState(new BattleGrid(5, 5), [actor, enemy]);
        var art = actor.Character.ExternalSkills.Single();
        var engine = FeeEngine();
        engine.BeginAction(field, actor.Id);
        var result = engine.CastSkill(field, actor.Id, art, enemy.Position);
        Assert.True(result.Success);
        Assert.Equal(20 - 3 * count, actor.Mp);
        Assert.Equal(3 * count, art.CurrentCooldown);
        Assert.Equal(count, actor.GetAbilityUsageCount("skill:shared:shared"));
        Assert.Equal(outcome == "normal", enemy.Hp < enemy.MaxHp);
        var log = Payments(result.Messages);
        Assert.Equal(count == 1 ? "charged" : "released", log.Last().Outcome);
        Assert.Equal(2 - count, log.Last().RemainingRage);
        Assert.Equal(count, log.Count(p => p.Outcome == "charged"));
        Assert.False(engine.CastSkill(field, actor.Id, art, enemy.Position).Success);
        Assert.Equal(20 - 3 * count, actor.Mp);
    }

    [Theory]
    [InlineData(SkillChargePoint.Cast, 20, 2, 3, 1, null)]
    [InlineData(SkillChargePoint.Hit, 20, 2, 3, 1, null)]
    [InlineData(SkillChargePoint.Success, 20, 2, 3, 1, null)]
    [InlineData(SkillChargePoint.EachHit, 20, 2, 2, 2, "SkillDisabled")]
    [InlineData(SkillChargePoint.EachHit, 5, 3, 1, 1, "NotEnoughMp")]
    [InlineData(SkillChargePoint.EachHit, 9, 4, 3, 3, null)]
    public void ChargeStopsBeforeAnUnfundedTargetAndNeverBillsTheFollowup(
        SkillChargePoint point, int mp, int limit, int affected, int charges, string? reason)
    {
        var actor = FeeActor(Fee(point, limit), mp, talents:
            [EventTalent("echo", Reaction(HookTiming.OnHitConfirmed, "follow"))]);
        var targets = Enumerable.Range(0, 3).Select(i => CreateUnit("e"+i, 2, new(2,i), maxHp: 10000)).ToArray();
        var field = new BattleState(new BattleGrid(5, 5), [actor, .. targets]);
        var art = actor.Character.ExternalSkills.Single();
        var engine = FeeEngine();
        engine.BeginAction(field, actor.Id);
        var result = engine.CastSkill(field, actor.Id, art, targets[1].Position);
        Assert.True(result.Success);
        Assert.Equal(targets.Take(affected).Select(t => t.Id), result.Value!.AffectedUnitIds);
        Assert.All(targets.Skip(affected), t => Assert.Equal(t.MaxHp, t.Hp));
        Assert.Equal(affected * 2, result.Messages.OfType<BattleFact>().Count(f => f.Damage != null));
        Assert.Equal(mp - charges * 3, actor.Mp);
        Assert.Equal(charges, actor.GetAbilityUsageCount("skill:shared:shared"));
        Assert.Equal(3, art.CurrentCooldown);
        var log = Payments(result.Messages);
        Assert.Equal(charges, log.Count(p => p.Outcome == "charged"));
        if (reason != null) Assert.Equal(reason, log.Last().Outcome);
    }

    [Theory]
    [InlineData(SkillImpactType.Line, 2, 5.6, true, 109)]
    [InlineData(SkillImpactType.SingleTarget, 2, 14.4, false, 140)]
    [InlineData(SkillImpactType.Line, 0, 5.6, true, 10)]
    public void BasePriceUsesTheSkillsOwnSizeEvenWhenBlinded(
        SkillImpactType shape, int size, double scale, bool multiply, int price)
    {
        var actor = FeeActor(Fee(SkillChargePoint.Cast) with
            { PowerCost = new SkillPowerCost(scale, 0.99, multiply, 10) }, 200, shape: shape, size: size);
        var target = CreateUnit("e", 2, new(1, 1), maxHp: 10000);
        var engine = FeeEngine();
        var art = actor.Character.ExternalSkills.Single();
        var field = new BattleState(new BattleGrid(6, 6), [actor, target]);
        engine.BeginAction(field, actor.Id);
        Assert.Equal(price, engine.EvaluateSkillAvailability(field, actor.Id, art).MpCost);
        var blind = new BuffDefinition { Id = "致盲", Name = "blind", IsDebuff = true };
        actor.TryApplyBuff(new BattleBuffInstance(blind, 1, 2, target.Id, 0));
        if (size == 2) Assert.Equal(1, BattleSkillTargeting.ResolveEffectiveImpactSize(actor, art));
        Assert.Equal(price, engine.EvaluateSkillAvailability(field, actor.Id, art).MpCost);
        Assert.False(engine.CastSkill(field, actor.Id, art, new(5,5)).Success);
        Assert.Empty(actor.AbilityUsageCounts);
        Assert.Equal(200, actor.Mp);
        Assert.True(engine.CastSkill(field, actor.Id, art, target.Position).Success);
        Assert.Equal(200 - price, actor.Mp);
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(2, 1)]
    public void ReservedMpDoesNotCreateMissingMpForASelfRecovery(int missing, int charges)
    {
        var art = CreateCustomSpecialSkill("pool", "mutual_destruction_sword") with
        {
            Cost = new SkillCostDefinition(3),
            Effects = [new AddMpBattleEffectDefinition(new SelfBattleUnitSelectorDefinition(), 5)]
        };
        var actor = CreateUnit("a", 1, new(0, 1), specialSkills: [art], mp: 30 - missing);
        BindFees(actor, ("pool", Fee(SkillChargePoint.Success)));
        var other = CreateUnit("b", 2, new(1, 1));
        actor.ActionGauge = 100;
        var engine = FeeEngine();
        var field = new BattleState(new BattleGrid(4, 4), [actor, other]);
        engine.BeginAction(field, actor.Id);
        var result = engine.CastSkill(field, actor.Id, actor.Character.SpecialSkills.Single(), other.Position);
        Assert.True(result.Success);
        Assert.Equal(30 - 3 * charges, actor.Mp);
        Assert.Equal(charges, actor.GetAbilityUsageCount("skill:shared:shared"));
        actor.SpendMp(actor.Mp);
        Assert.Equal(0, actor.Mp);
    }

    [Fact]
    public void SharedLimitSurvivesRemovalAndARealDefeatPrevention()
    {
        var special = CreateCustomSpecialSkill("wind", "mutual_destruction_sword") with
        {
            Cost = new SkillCostDefinition(1),
            Effects = [new AddRageBattleEffectDefinition(new SelfBattleUnitSelectorDefinition(), 1)]
        };
        var actor = TestContentFactory.CreateCharacterInstance("hero",
            TestContentFactory.CreateCharacterDefinition("hero",
                stats: new Dictionary<StatType,int> { [StatType.MaxHp] = 50, [StatType.MaxMp] = 10 },
                equipment: [TestContentFactory.CreateEquipment("coat", EquipmentSlotType.Armor)],
                talents: [CreateDefeatPreventionTalent("second", "survive_at_one_hp", 10,
                    """{"abilityId":"second","chance":1}""")], specialSkills: [special]));
        actor.GrantEquippedSkill(actor.EquippedItems.Values.Single().Id, special, 2);
        var a = new BattleUnit("a", actor, 1, new(0,1)) { ActionGauge = 100 };
        BindFees(a, ("wind", Fee(SkillChargePoint.Success, 1)));
        var foe = TestContentFactory.CreateExternalSkill("strike", powerBase: 100,
            impactType: SkillImpactType.SingleTarget, impactSize: 0, castSize: 3);
        var b = CreateUnit("b", 2, new(1,1), maxHp: 2000,
            stats: new Dictionary<StatType,int> { [StatType.Bili] = 120, [StatType.Quanzhang] = 100 },
            externalSkills: [new InitialExternalSkillEntryDefinition(foe,1)]);
        var field = new BattleState(new BattleGrid(4,4), [a,b]);
        var engine = FeeEngine();
        var worn = actor.GetBattleSpecialSkills().Single(s => s.SourceEquipmentId != null);
        var own = actor.SpecialSkills.Single();
        engine.BeginAction(field, a.Id);
        Assert.True(engine.CastSkill(field, a.Id, worn, b.Position).Success);
        Assert.Equal((3,0), (worn.CurrentCooldown, own.CurrentCooldown));
        actor.RemoveEquipment(EquipmentSlotType.Armor);
        actor.RebuildSnapshot();
        foreach (var active in actor.GetBattleSpecialSkills()) active.CurrentCooldown = 0;
        Assert.False(engine.EvaluateSkillAvailability(field, a.Id, worn).IsAvailable);
        a.TakeDamage(a.Hp - 1);
        b.ActionGauge = 100;
        Assert.True(engine.BeginAction(field, b.Id).Success);
        var incoming = engine.CastSkill(field, b.Id, b.Character.ExternalSkills.Single(), a.Position);
        Assert.Contains(incoming.Messages.OfType<BattleFact>(), f => f.Kind == BattleFactKind.DefeatPrevented);
        Assert.Equal(1, a.Hp);
        Assert.Equal(1, a.GetAbilityUsageCount("skill:shared:shared"));
        var quote = engine.EvaluateSkillAvailability(field, a.Id, own);
        Assert.False(quote.IsAvailable);
        Assert.Equal(0, quote.RemainingUses);
        var fresh = new BattleUnit("next", actor, 1, new(0,0));
        Assert.Equal(1, engine.EvaluateSkillAvailability(new BattleState(new BattleGrid(3,3), [fresh]), fresh.Id, own).RemainingUses);
    }

    [Theory]
    [InlineData(true, 0, 1)]
    [InlineData(false, 0, 0)]
    [InlineData(false, 1, 1)]
    public void FreeUsePolicyChecksBothResources(bool countFree, int rageCost, int used)
    {
        var actor = FeeActor(Fee(SkillChargePoint.Hit, 1) with { CountFree = countFree }, price: 0, rageCost: rageCost);
        var other = CreateUnit("b", 2, new(2,1));
        var field = new BattleState(new BattleGrid(4,4), [actor, other]);
        var engine = FeeEngine();
        var art = actor.Character.ExternalSkills.Single();
        engine.BeginAction(field, actor.Id);
        Assert.True(engine.CastSkill(field, actor.Id, art, other.Position).Success);
        Assert.Equal(used, actor.GetAbilityUsageCount("skill:shared:shared"));
        Assert.Equal(3, art.CurrentCooldown);
        Assert.Equal(20, actor.Mp);
    }

    [Fact]
    public void EachHitSkipsAMissThenRunsOutOfRageBeforeTheThirdTarget()
    {
        var actor = FeeActor(Fee(SkillChargePoint.EachHit), rage: 1, rageCost: 1);
        var first = CreateUnit("first", 2, new(2,0), talents: [EventTalent("dodge", CreateBeforeHitCancelHook())]);
        var second = CreateUnit("second", 2, new(2,1));
        var third = CreateUnit("third", 2, new(2,2));
        var field = new BattleState(new BattleGrid(4,4), [actor, first, second, third]);
        var engine = FeeEngine();
        engine.BeginAction(field, actor.Id);
        var result = engine.CastSkill(field, actor.Id, actor.Character.ExternalSkills.Single(), second.Position);
        Assert.Equal(["first","second"], result.Value!.AffectedUnitIds);
        var log = Payments(result.Messages);
        Assert.Equal(["reserved","charged","NotEnoughRage"], log.Select(t => t.Outcome));
        Assert.Equal("second", log[1].Target);
        Assert.Equal("third", log[2].Target);
        Assert.Equal((17, 0, 1), (log[1].RemainingMp, log[1].RemainingRage, log[1].Uses));
        Assert.Equal(100, third.Hp);
    }

    [Fact]
    public void PreCastDrainIsRecheckedBeforeAcceptingTheSkill()
    {
        var drain = new HookAffix
        {
            Timing = HookTiming.BeforeSkillCast,
            Effects = [new SetRageBattleEffectDefinition(new SelfBattleUnitSelectorDefinition(), 0)]
        };
        var actor = FeeActor(Fee(SkillChargePoint.EachHit), rageCost: 1, talents: [EventTalent("drain", drain)]);
        var other = CreateUnit("b", 2, new(2,1));
        var field = new BattleState(new BattleGrid(4,4), [actor, other]);
        var engine = FeeEngine();
        var art = actor.Character.ExternalSkills.Single();
        engine.BeginAction(field, actor.Id);
        Assert.True(engine.EvaluateSkillAvailability(field, actor.Id, art).IsAvailable);
        var result = engine.CastSkill(field, actor.Id, art, other.Position);
        Assert.Equal(BattleCommandFailureReason.NotEnoughRage, result.Failure!.Reason);
        Assert.Equal((20, 0, 100), (actor.Mp, art.CurrentCooldown, other.Hp));
        Assert.Empty(actor.AbilityUsageCounts);
        Assert.DoesNotContain(result.Messages.OfType<BattleFact>(), f => f.Kind == BattleFactKind.SkillCast);
    }

    [Fact]
    public void AThrowBeforeFirstHitReleasesBothCostsAndTheUse()
    {
        var session = EventSession();
        using var battle = session.ModState.Enter("battle");
        var actor = FeeActor(Fee(SkillChargePoint.EachHit, 1), rageCost: 2);
        var other = CreateUnit("b", 2, new(2,1), talents:
            [EventTalent("fail", CountAt(HookTiming.BeforeHitResolved, "overflow", "battle"))]);
        var engine = EventEngine(session);
        var field = new BattleState(new BattleGrid(4,4), [actor, other]);
        var art = actor.Character.ExternalSkills.Single();
        engine.BeginAction(field, actor.Id);
        session.ModState.SetRule("bell:battle", Game.Expressions.ExpressionValue.FromNumber(int.MaxValue));
        Assert.Throws<Game.Expressions.ExpressionEvaluationException>(() => engine.CastSkill(field, actor.Id, art, other.Position));
        Assert.Empty(actor.AbilityUsageCounts);
        Assert.Equal((20, 2, 0), (actor.Mp, actor.Rage, art.CurrentCooldown));
        actor.SpendMp(20);
        actor.SpendRage(2);
        actor.RestoreMp(20);
        actor.AddRage(2);
        session.ModState.SetRule("bell:battle", Game.Expressions.ExpressionValue.FromNumber(0));
        actor.ActionGauge = 100;
        Assert.True(engine.BeginAction(field, actor.Id).Success);
        Assert.True(engine.CastSkill(field, actor.Id, art, other.Position).Success);
        Assert.Equal(1, actor.GetAbilityUsageCount("skill:shared:shared"));
    }

    [Fact]
    public void PerSkillDecayCanWaitTwoRoundsOrBeFrozen()
    {
        var pair = new[] { "slow", "frozen" }.Select(id =>
            new InitialExternalSkillEntryDefinition(TestContentFactory.CreateExternalSkill(id), 1)).ToArray();
        var actor = CreateUnit("a", 1, new(0,0), externalSkills: pair);
        BindFees(actor, ("slow", Fee(SkillChargePoint.Hit) with { DecayEvery = 2 }),
            ("frozen", Fee(SkillChargePoint.Hit) with { DecayEvery = 0 }));
        var art = actor.Character.ExternalSkills.ToDictionary(x => x.Id);
        foreach (var skill in art.Values) skill.CurrentCooldown = 3;
        var engine = FeeEngine();
        var field = new BattleState(new BattleGrid(4,4), [actor, CreateUnit("b",2,new(1,1))]);
        for (int round = 1; round <= 2; round++)
        {
            for (int i = 0; i < BattleBuffInstance.TimelineTicksPerRound; i++)
            {
                foreach (var unit in field.Units) unit.ActionGauge = 0;
                engine.AdvanceUntilNextAction(field, maxTicks: 1);
            }
            Assert.Equal((round == 1 ? 3 : 2, 3), (art["slow"].CurrentCooldown, art["frozen"].CurrentCooldown));
        }
    }
}

public sealed partial class ModSystemTests
{
    [Theory]
    [InlineData("1.0", false, false)]
    [InlineData("1.1", false, false)]
    [InlineData("1.2", true, false)]
    [InlineData("1.2", false, true)]
    public void ChargeStrategyMustBeDeclaredByItsOwnPackage(string version, bool optional, bool enabled)
    {
        var mod = CreateContext(CreateTempProjectDataRoot(), "pool", ModType.Game);
        var manifest = mod.Manifest with { Capabilities = [new("rules.foundation",version,optional)] };
        Assert.Equal(enabled, ModCapabilities.RequestsSkillPayments(manifest));
        var input = BoundInput("""
            {"budgets":[{"id":"a","skill":"basic_attack","chargeAt":"eachHit",
                "powerCost":{"scale":5.6,"exponent":0.99,"multiplySize":true,"minimum":10}}]}
            """) with { EnableSkillPayments = enabled };
        var primary = TableBase with { EnableFoundation = true, EnableSkillPayments = true };
        if (!enabled)
        {
            var error = Assert.Throws<ContentLoadException>(() => new JsonContentLoader().LoadFromMods([primary,input]));
            Assert.Contains("rules.foundation 1.2", error.Message);
            return;
        }
        var repository = new JsonContentLoader().LoadFromMods([primary,input]);
        var fee = repository.Characters["ally_warrior"].Rules!.Budgets["basic_attack"];
        Assert.Equal(SkillChargePoint.EachHit, fee.ChargeAt);
        Assert.Equal(5.6, fee.PowerCost!.Scale);
    }

    [Theory]
    [InlineData("\"chargeAt\":\"other\"")]
    [InlineData("\"powerCost\":{\"scale\":-1}")]
    [InlineData("\"powerCost\":{\"scale\":1,\"minimum\":-1}")]
    [InlineData("\"powerCost\":{\"scale\":1,\"exponent\":0}")]
    public void MalformedSkillPricesAreRejected(string fields)
    {
        var input = BoundInput($$$"""
            {"budgets":[{"id":"fee","skill":"basic_attack",{{{fields}}}}]}
            """) with { EnableSkillPayments = true };
        Assert.Throws<ContentLoadException>(() => new JsonContentLoader().LoadFromMods([TableBase,input]));
    }

    [Fact]
    public async Task MovingALoanBetweenOwnersDoesNotMoveOrRefillTheSharedUse()
    {
        var linked = LinkInput(LinkPlans) with { EnableFoundation = true, EnableSkillPayments = true };
        File.WriteAllText(Path.Combine(linked.DataDirectoryPath, "rule-bindings.json"), """
            {"budgets":[{"id":"ring-cost","skill":"circle","chargeAt":"hit","group":"lake","counter":"lake","limit":1}]}
            """);
        var data = new JsonContentLoader().LoadFromMods([TableBase,linked]);
        var session = new GameSession(new GameState(), data, config: new GameConfig { MaximizeNewPartyCharacterSkills = false },
            capabilities: ConfigCapabilities("party.companions","skill.mastery","rules.foundation"));
        var party = session.State.Party;
        foreach (var id in new[] { "a","b","c" })
        {
            session.PartyService.Join(id, "ally_warrior");
            var member = party.GetMember(id);
            member.BaseStats[StatType.Wuxing] = 30;
            member.BaseStats[StatType.MaxHp] = 10000;
            session.CharacterService.GrantExternalSkill(member, "circle");
            member.RebuildSnapshot();
        }
        party.MoveToFollowers("b");
        await session.StoryService.ExecuteAsync("lend");
        var a = new BattleUnit("first", party.GetMember("a"), 1, new(0,0)) { ActionGauge = 100 };
        var c = new BattleUnit("second", party.GetMember("c"), 2, new(1,0));
        var field = new BattleState(new BattleGrid(4,4), [a,c]);
        var engine = new BattleEngine();
        SkillInstance Loan(BattleUnit u) => BattleSkillCatalog.CollectSelectableSkills(u).Single(s => s.Id == "circle" && s.Loan != null);
        var first = Loan(a);
        engine.BeginAction(field, a.Id);
        Assert.True(engine.CastSkill(field, a.Id, first, c.Position).Success);
        var own = a.Character.ExternalSkills.Single(s => s.Id == "circle");
        Assert.Equal((3,0), (first.CurrentCooldown, own.CurrentCooldown));
        Assert.False(engine.EvaluateSkillAvailability(field, a.Id, own).IsAvailable);
        Assert.Equal("bound", party.BindCompanion("b", "c"));
        Assert.False(engine.EvaluateSkillAvailability(field, a.Id, first).IsAvailable);
        Assert.Equal(1, engine.EvaluateSkillAvailability(field, c.Id, Loan(c)).RemainingUses);
        Assert.Equal("bound", party.BindCompanion("b", "a"));
        var fresh = Loan(a);
        fresh.CurrentCooldown = 0;
        Assert.False(engine.EvaluateSkillAvailability(field, a.Id, fresh).IsAvailable);
        Assert.Equal(1, a.GetAbilityUsageCount("skill:shared:lake"));
        Assert.Empty(c.AbilityUsageCounts);
    }

    [Fact]
    public void OneSharedUseCannotHaveConflictingChargePoints()
    {
        var input = BoundInput("""
            {"budgets":[{"id":"out","skill":"basic_attack","limit":2,"counter":"x","chargeAt":"hit"},
                        {"id":"other","skill":"guard_shout","limit":2,"counter":"x","chargeAt":"success"}]}
            """) with { EnableSkillPayments = true };
        var error = Assert.Throws<ContentLoadException>(() => new JsonContentLoader().LoadFromMods([TableBase,input]));
        Assert.Contains("共享计次策略冲突", error.Message);
    }
}
