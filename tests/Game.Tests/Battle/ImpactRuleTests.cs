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
    private sealed class ImpactDraws(params double[] rolls) : IRandomService
    {
        public int Count { get; private set; }
        public double NextDouble() => Count++ < rolls.Length ? rolls[Count - 1] : 0.95;
        public int NextInt(int minInclusive, int maxExclusive) => minInclusive;
    }

    private static BuffDefinition ImpactBuff(string id, bool negative = true) =>
        new() { Id = id, Name = id, IsDebuff = negative };

    private static BattleUnit OpeningActor(bool special, bool includeSpecial, bool selfImpact,
        bool excludeSelf, bool ally, double chance, bool talent = true)
    {
        var attack = TestContentFactory.CreateExternalSkill("gust", mpCost: 0, cooldown: 0, powerBase: 1,
            castSize: 6, impactType: SkillImpactType.SingleTarget, impactSize: 0,
            canCastAtSelf: true, canImpactSelf: selfImpact);
        var unique = new SpecialSkillDefinition("gust", "gust", "", SpecialSkillIntent.Offensive, "", 0,
            SkillCostDefinition.None, new SkillTargetingDefinition(CanCastAtSelf: true, CanImpactSelf: selfImpact,
                CastSize: 6, ImpactType: SkillImpactType.SingleTarget, ImpactSize: 0), "", "", null, [],
            [new AddRageBattleEffectDefinition(new TargetBattleUnitSelectorDefinition(), 1),
             new AddRageBattleEffectDefinition(new TargetBattleUnitSelectorDefinition(), 1)]);
        var a = CreateUnit("actor", 1, new(1, 1), specialSkills: special ? [unique] : [],
            talents: talent ? [EventTalent("wind")] : [],
            externalSkills: special ? [] : [new InitialExternalSkillEntryDefinition(attack, 1)]);
        a.Character.Definition.BindRules(new CharacterRules
        {
            Stats = Array.Empty<StatBinding>().ToLookup(r => r.Stat),
            Openings = new Dictionary<string, ImpactOpening>
            {
                ["gust"] = new("open", "gust", "veil", new(new("talent", "wind"), chance,
                    IncludeSpecial: includeSpecial), excludeSelf)
            },
            Spaces = ally ? new Dictionary<string, SkillSpace>
                { ["gust"] = new("friends", new(), TargetSide.Allies) } : new Dictionary<string, SkillSpace>(),
            DamagePlans = new Dictionary<string, SkillDamagePlan>
                { ["gust"] = new("trace", [Direct(0) with { Formula = new("distance", []) }, Direct(99)]) }
        });
        a.TryApplyBuff(new(ImpactBuff("veil"), 1, 5, a.Id, 0));
        a.ActionGauge = 100;
        return a;
    }

    [Theory]
    [InlineData(false, false, true, 1, true, false, 6, 4)]
    [InlineData(false, false, true, 0.30, true, false, 6, 4)]
    [InlineData(false, false, true, 1, true, true, 6, 4)]
    [InlineData(false, false, true, 1, false, false, 4, 2)]
    [InlineData(true, false, true, 1, true, false, 4, 2)]
    [InlineData(false, true, true, 1, true, false, 4, 2)]
    [InlineData(false, true, false, 1, true, false, 6, 4)]
    public void Impact_T294_PushBeforeHitAndCalculation(bool ally, bool selfImpact, bool excludeSelf,
        double chance, bool talent, bool miss, int x, int y)
    {
        var a = OpeningActor(false, false, selfImpact, excludeSelf, ally, chance, talent);
        var b = CreateUnit("victim", ally ? 1 : 2, new(4, 2), maxHp: 200,
            talents: miss ? [EventTalent("dodge", CreateBeforeHitCancelHook())] : []);
        var wall = CreateUnit("wall", 2, new(7, 5));
        var state = new BattleState(new BattleGrid(10, 8), [a, b, wall],
            new() { EnableGuardRules = true, EnableDefeatRules = true });
        var draws = new ImpactDraws(0.29);
        var engine = new BattleEngine(random: draws);
        var skill = Ready(engine, state);
        var before = draws.Count;
        var quote = engine.PreviewCast(state, a.Id, skill, b.Position);
        Assert.Equal(before, draws.Count);
        Assert.True(a.HasBuff("veil"));
        Assert.Equal(new GridPosition(4, 2), b.Position);
        if (chance < 1) Assert.Equal("random", quote.Unavailable);
        var result = engine.CastSkill(state, a.Id, skill, b.Position);
        Assert.True(result.Success);
        var stages = Stages(result);
        Assert.Equal(new GridPosition(x, y), b.Position);
        Assert.Equal(ally || selfImpact && excludeSelf, a.HasBuff("veil"));
        Assert.Equal(x == 6 ? 1 : 2, stages.Length);
        Assert.Equal(!miss, stages[0].Hit);
        if (miss) Assert.Equal(200, b.Hp);
        else
        {
            Assert.Equal(x == 6 ? 8 : 4, stages[0].Snapshot!.Distance);
            Assert.Equal(ally ? 1 : x == 6 ? 8 : 4, stages[0].Requested);
            if (chance == 1) SameOutcome(quote, state, result);
        }
    }

    [Theory]
    [InlineData(true, false, false, true, true)]
    [InlineData(true, false, true, true, true)]
    [InlineData(true, true, true, false, false)]
    [InlineData(false, false, true, true, false)]
    [InlineData(false, true, true, false, false)]
    public void Impact_T454_SpecialUsesOneOpening(bool allow, bool self, bool exclude, bool remove, bool push)
    {
        var a = OpeningActor(true, allow, self, exclude, false, 1);
        var b = CreateUnit("target", 2, new(4, 2));
        var state = new BattleState(new BattleGrid(10, 8), [a, b, CreateUnit("wall", 1, new(7, 5))]);
        var engine = FeeEngine();
        Assert.True(engine.BeginAction(state, a.Id).Success);
        var result = engine.CastSkill(state, a.Id, a.Character.GetSpecialSkills().Single(), b.Position);
        Assert.True(result.Success);
        Assert.Equal(remove, !a.HasBuff("veil"));
        Assert.Equal(push ? new GridPosition(6, 4) : new GridPosition(4, 2), b.Position);
        Assert.Equal(2, b.Rage);
        Assert.Equal(push ? 1 : 0, result.Messages.OfType<BattleFact>().Count(x => x.Kind == BattleFactKind.Moved));
    }

    private static DamageStage DefenceStage(int damage, double chance, double block) => Direct(damage) with
    {
        BlockChance = block, Energy = new("zero", [new("add", 32)]),
        Defence = new(chance, 1000, 10, 100, 5000, "stance")
    };

    [Theory]
    [InlineData(11, 0.09, 0, true, false, 0, 1)]
    [InlineData(10, 0.19, 0, false, true, 51, 10)]
    [InlineData(10, 0.20, 0, false, false, 101, 10)]
    [InlineData(11, 0.10, 0.19, false, true, 51, 11)]
    [InlineData(11, 0.10, 0.20, false, false, 101, 11)]
    public void Impact_T282_CheckFundsBeforeRoundingAndOrder(int mp, double first, double second,
        bool parry, bool block, int loss, int balance)
    {
        var actor = StageCaster([DefenceStage(101, 0.1, 0.2)],
            buffs: [new SkillBuffDefinition(ImpactBuff("new"), 1, 2, 100)]);
        var target = CreateUnit("victim", 2, new(1, 1), maxHp: 10000, mp: mp);
        target.TryApplyBuff(new(ImpactBuff("old"), 1, 2, actor.Id, 0));
        target.TryApplyBuff(new(ImpactBuff("stance", false), 1, 2, target.Id, 0));
        target.ActionGauge = 40;
        var draws = new ImpactDraws(first, second);
        var engine = new BattleEngine(random: draws);
        var field = ReedField(actor, target);
        var art = Ready(engine, field);
        Assert.Equal("random", engine.PreviewCast(field, actor.Id, art, target.Position).Unavailable);
        Assert.Equal(0, draws.Count);
        var cast = engine.CastSkill(field, actor.Id, art, target.Position);
        var stage = Assert.Single(Stages(cast));
        Assert.Equal((true, parry, block, 101, loss), (stage.Hit, stage.Parried, stage.Blocked, stage.Requested, stage.Actual));
        Assert.Equal(parry ? 0 : 32, Primary(cast.Messages.OfType<BattleFact>().ToArray()).Receipt!.Value.Energy);
        Assert.Equal((10000 - loss, balance, parry || block ? 30d : 40d), (target.Hp, target.Mp, target.ActionGauge));
        Assert.Equal(parry ? 1 : 2, target.TryGetBuff("stance")!.RemainingTurns);
        Assert.True(target.HasBuff("old"));
        Assert.Equal(!parry, target.HasBuff("new"));
    }

    [Theory]
    [InlineData(100, 201, false, false, false)]
    [InlineData(100, 200, false, false, true)]
    [InlineData(101, 900, false, false, true)]
    [InlineData(101, 900, true, false, false)]
    [InlineData(101, 900, false, true, false)]
    [InlineData(0, 900, false, false, false)]
    public void Impact_T282_DefenceGate(int amount, int hp, bool stun, bool miss, bool defended)
    {
        var actor = StageCaster([DefenceStage(amount, 1, 1)]);
        var b = CreateUnit("victim", 2, new(1, 1), maxHp: 10000, hp: hp, mp: amount == 100 ? 10 : 11,
            talents: miss ? [EventTalent("dodge", CreateBeforeHitCancelHook())] : []);
        if (stun) b.TryApplyBuff(new(ImpactBuff("晕眩"), 1, 2, b.Id, 0));
        b.TryApplyBuff(new(ImpactBuff("stance", false), 1, 1, b.Id, 0));
        b.ActionGauge = 5;
        var field = ReedField(actor, b);
        var engine = FeeEngine();
        var skill = Ready(engine, field);
        var quote = engine.PreviewCast(field, actor.Id, skill, b.Position);
        Assert.True(b.HasBuff("stance"));
        var result = engine.CastSkill(field, actor.Id, skill, b.Position);
        SameOutcome(quote, field, result);
        var stage = Assert.Single(Stages(result));
        Assert.Equal((!miss, defended, false), (stage.Hit, stage.Parried, stage.Blocked));
        Assert.Equal(hp - (defended || miss ? 0 : amount), b.Hp);
        Assert.Equal(!defended, b.HasBuff("stance"));
        Assert.Equal(defended ? 0d : 5d, b.ActionGauge);
    }

    [Theory]
    [InlineData(8, 20, true, false, false, false, 10, 12)]
    [InlineData(7, 20, true, false, false, false, 10, 0)]
    [InlineData(8, 0, true, false, false, false, 10, 0)]
    [InlineData(8, 7, true, false, false, false, 10, 7)]
    [InlineData(8, 20, false, false, false, false, 10, 0)]
    [InlineData(8, 20, true, true, false, false, 10, 0)]
    [InlineData(8, 20, true, false, true, false, 10, 0)]
    [InlineData(8, 20, true, false, false, true, 10, 0)]
    [InlineData(8, 20, true, false, false, false, 0, 0)]
    public void Impact_A612_R17_PaidDrain(int funds, int available, bool attacker, bool ally,
        bool selfImpact, bool miss, int damage, int transferred)
    {
        var rule = new ResourceFlowEffect("mp", new("fixed", 12), "drain", FitReceiver: true,
            TransferMpCost: 5, ExcludeSelfImpact: true);
        var talent = EventTalent("drain", Settle(rule, once: "toll"));
        var actor = StageCaster([Direct(damage), Direct(damage)], talents: attacker ? [talent] : [],
            space: ally ? new("friendly", new(), TargetSide.Allies) : null, canImpactSelf: selfImpact);
        actor.SpendMp(actor.Mp - funds);
        var b = CreateUnit("victim", ally ? 1 : 2, new(1, 1), mp: available,
            talents: miss ? [EventTalent("dodge", CreateBeforeHitCancelHook())] : attacker ? [] : [talent]);
        var state = ReedField(actor, b);
        var engine = FeeEngine();
        var skill = Ready(engine, state);
        var quote = engine.PreviewCast(state, actor.Id, skill, b.Position);
        Assert.Equal((funds, available), (actor.Mp, b.Mp));
        var result = engine.CastSkill(state, actor.Id, skill, b.Position);
        SameOutcome(quote, state, result);
        Assert.False(engine.CastSkill(state, actor.Id, skill, b.Position).Success);
        var facts = result.Messages.OfType<BattleFact>().ToArray();
        int expected = transferred > 0 ? 1 : 0;
        Assert.Equal(expected, facts.Count(x => x.Kind == BattleFactKind.MpSpent && x.Detail == "resource_flow"));
        Assert.Equal(expected, actor.GetAbilityUsageCount("hook:success:toll"));
        Assert.Equal(expected, Flows(facts).Length);
        Assert.Equal(transferred, Flows(facts).Sum(f => f.Received));
        Assert.Equal((funds - 3 - 5 * expected + transferred, available - transferred), (actor.Mp, b.Mp));
    }
}

public sealed partial class ModSystemTests
{
    private const string ImpactConfig = """
        {"openings":[{"id":"wind","skill":"basic_attack","push":{"source":{"kind":"actor"},"chance":0.3}}],
         "damage":[{"id":"pulse","skill":"basic_attack","hits":[{"formula":{"start":"distance","steps":[]},
           "blockChance":0.2,"defence":{"parryChance":0.1,"mpRate":1000,"gaugeLoss":10,"aboveMaxHp":100,"atLeastHp":5000}}]}]}
        """;

    [Theory]
    [InlineData("1.9", false, false)]
    [InlineData("1.10", true, false)]
    [InlineData("1.10", false, true)]
    public void Impact_RequiresOwnDeclarationForBindingAndPatch(string version, bool optional, bool enabled)
    {
        var manifest = CreateContext(CreateTempProjectDataRoot(), "opening", ModType.Game).Manifest with
            { Capabilities = [new("rules.foundation", version, optional)] };
        Assert.Equal(enabled, ModCapabilities.RequestsImpactRules(manifest));
        var basis = TableBase with { EnableFoundation = true, EnableImpactRules = true };
        var input = BoundInput(ImpactConfig) with { EnableDamageStages = true, EnableImpactRules = enabled };
        var patch = ConditionalPatch("""
            {"type":"hook","windowKey":"toll","eventRule":{},"timing":"OnDamageDealt",
             "effects":[{"type":"resource_flow","mode":"drain","resource":"mp","amount":{"basis":"fixed","rate":12},
             "transferMpCost":5,"excludeSelfImpact":true}],"continuation":{"checkOnly":true}}
            """) with { EnableImpactRules = enabled, EnableSettlement = true, EnableWindows = true, EnableBattleEvents = true };
        var loader = new JsonContentLoader();
        if (!enabled)
        {
            foreach (var addon in new[] { input, patch })
                Assert.Contains("1.10", Assert.Throws<ContentLoadException>(() => loader.LoadFromMods([basis, addon])).Message);
            return;
        }
        var rules = loader.LoadFromMods([basis, input]).Characters["ally_warrior"].Rules!;
        Assert.Equal(0.3, rules.Openings["basic_attack"].Push!.Chance);
        Assert.Equal(1000, rules.DamagePlans["basic_attack"].Hits[0].Defence!.MpRate);
        var hook = Assert.Single(loader.LoadFromMods([basis, patch]).Equipments["iron_blade"].Affixes.OfType<HookAffix>());
        Assert.Equal(5, Assert.IsType<ResourceFlowEffect>(Assert.Single(hook.Effects)).TransferMpCost);
    }

    [Theory]
    [InlineData("0.3", "1.2")]
    [InlineData("actor", "unknown")]
    [InlineData("0.1", "-0.1")]
    [InlineData("1000", "10001")]
    [InlineData("5000", "0")]
    [InlineData("distance", "unknown")]
    [InlineData("pulse", "wind")]
    public void Impact_RejectsInvalidBinding(string from, string to)
    {
        var input = BoundInput(ImpactConfig.Replace(from, to)) with { EnableDamageStages = true, EnableImpactRules = true };
        Assert.Throws<ContentLoadException>(() => new JsonContentLoader().LoadFromMods([TableBase, input]));
    }
}
