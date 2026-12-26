using System.Text.Json;
using Game.Content.Loading;
using Game.Core.Affix;
using Game.Core.Battle;
using Game.Core.Definitions;
using Game.Core.Definitions.Skills;
using Game.Core.Serialization;

namespace Game.Tests;

public sealed class BattleContentDefinitionTests
{
    private sealed class InvalidHitHandler<T> : CustomBattleEffectHandler<object, T>
        where T : class, IBattleEffectContext
    {
        public override IReadOnlySet<HookTiming> SupportedTimings { get; } =
            new HashSet<HookTiming> { HookTiming.OnHitConfirmed };

        public override void Execute(T context, object parameters) => throw new NotSupportedException();
    }

    [Fact]
    public void Registration_RejectsBareContextAndWrongCapabilityBeforeMutatingRegistry()
    {
        var registry = CustomBattleEffectRegistry.Default;
        Assert.Contains(nameof(IBattleEffectContext), Assert.Throws<InvalidOperationException>(
            () => registry.Register("invalid_base", new InvalidHitHandler<IBattleEffectContext>())).Message);
        Assert.Contains(nameof(IActionStartEffectContext), Assert.Throws<InvalidOperationException>(
            () => registry.Register("invalid_phase", new InvalidHitHandler<IActionStartEffectContext>())).Message);
    }

    [Fact]
    public void SingleTargetPreservesModJsonName()
    {
        Assert.Equal("\"single\"", JsonSerializer.Serialize(SkillImpactType.SingleTarget, GameJson.Default));
        Assert.Equal(SkillImpactType.SingleTarget, JsonSerializer.Deserialize<SkillImpactType>("\"single\"", GameJson.Default));
    }

    [Fact]
    public void Loading_RejectsCustomReferencesAndUnsupportedTimings()
    {
        static void Load(HookAffix hook) => new JsonContentLoader().LoadFromPackage(new ContentPackage
        {
            Talents = [new TalentDefinition { Id = "test", Name = "test", Affixes = [hook] }],
        });

        var missing = new CustomBattleEffectDefinition("random_debuff",
            JsonElement.Parse("""{"buffIds":["missing"],"level":1,"duration":1}"""));
        var hook = new HookAffix { Timing = HookTiming.OnHitConfirmed, Effects = [missing] };
        var referenceError = Assert.Throws<InvalidOperationException>(() => Load(hook));
        Assert.Contains("random_debuff", referenceError.Message);
        Assert.Contains("missing", referenceError.Message);

        var energy = new CustomBattleEffectDefinition("internal_energy_attack",
            JsonSerializer.SerializeToElement(new { power = 1 }));
        Assert.Contains("BeforeActionStart", Assert.Throws<InvalidOperationException>(
            () => Load(hook with { Timing = HookTiming.BeforeActionStart, Effects = [energy] })).Message);
        var beforeHit = hook with
        {
            Timing = HookTiming.BeforeHitResolved,
            Conditions =
            [
                new ContextUnitRoleBattleHookConditionDefinition(BattleHookContextUnitRole.Source),
                new ContextHitStateBattleHookConditionDefinition(BattleHitState.Hit),
            ],
            Effects = [new CancelHitBattleHookEffectDefinition()],
        };
        Assert.Contains("OnHitConfirmed", Assert.Throws<InvalidOperationException>(() => Load(beforeHit)).Message);
    }

    [Fact]
    public void AttackStrengthening_DefinesLegacyCompleteAttackMultiplier()
    {
        var buff = JsonSerializer.Deserialize<BuffDefinition>(
            """
            {
              "id": "attack_up",
              "name": "Attack Up",
              "isDebuff": false,
              "affixes": [
                {
                  "type": "hook",
                  "timing": "BeforeDamageCalculation",
                  "conditions": [
                    {"type": "context_unit_role", "role": "source"}
                  ],
                  "effects": [
                    {
                      "type": "modify_damage_context",
                      "field": "source_attack",
                      "op": "more",
                      "delta": 1.0,
                      "deltaPerBuffLevel": 0.1
                    }
                  ]
                }
              ]
            }
            """,
            GameJson.Default);

        Assert.NotNull(buff);

        var hook = Assert.IsType<HookAffix>(Assert.Single(buff.Affixes));
        Assert.Equal(HookTiming.BeforeDamageCalculation, hook.Timing);

        var role = Assert.IsType<ContextUnitRoleBattleHookConditionDefinition>(Assert.Single(hook.Conditions));
        Assert.Equal(BattleHookContextUnitRole.Source, role.Role);

        var effect = Assert.IsType<ModifyDamageContextBattleHookEffectDefinition>(Assert.Single(hook.Effects));
        Assert.Equal(BattleDamageContextField.SourceAttack, effect.Field);
        Assert.Equal(ModifierOp.More, effect.Op);
        Assert.Equal(1d, effect.Delta);
        Assert.Equal(0.1d, effect.DeltaPerBuffLevel);
    }
}
