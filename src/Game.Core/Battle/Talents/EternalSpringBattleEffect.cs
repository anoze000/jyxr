using Game.Core.Abstractions;
using Game.Core.Definitions;
using Game.Core.Affix;

namespace Game.Core.Battle.Talents;

public sealed record EternalSpringBattleEffectParameters(
    [property: NotWhiteSpace] string EnhancedTalentId,
    [property: Probability] double Chance,
    [property: Probability] double EnhancedChance,
    [property: Probability] double RecoveryFactor,
    string FloatText) : IBattleEffectParameterReferences
{
    internal TalentDefinition EnhancedTalent { get; private set; } = null!;

    void IBattleEffectParameterReferences.Resolve(IContentRepository content)
    {
        EnhancedTalent = content.GetTalent(EnhancedTalentId);
    }
}

internal sealed class EternalSpringBattleEffectHandler
    : CustomBattleEffectHandler<EternalSpringBattleEffectParameters, IDamageApplicationRuntimeContext>
{
    public override IReadOnlySet<HookTiming> SupportedTimings { get; } =
        new HashSet<HookTiming> { HookTiming.BeforeDamageApplied };

    public override void Execute(
        IDamageApplicationRuntimeContext context,
        EternalSpringBattleEffectParameters parameters)
    {
        if (!context.DamageSpec.Allows(BattleDamageResponse.Absorb) || context.DamageAmount <= 0)
        {
            return;
        }

        var chance = context.Unit.Character.HasCandidateTalent(parameters.EnhancedTalent.Id)
            ? parameters.EnhancedChance
            : parameters.Chance;
        if (!Probability.RollChance(context.Random, chance))
        {
            return;
        }

        var recovery = (int)(context.DamageAmount * parameters.RecoveryFactor);
        var actual = context.ApplyHpRecovery(context.Unit, recovery, "不老长春");
        context.RequestFloatText(
            context.Unit,
            parameters.FloatText,
            BattleFloatTextStyle.Recovery, amount: actual);
        context.CancelDamage(suppressHitEffects: true);
    }
}
