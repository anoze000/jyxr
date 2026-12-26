using Game.Core.Abstractions;
using Game.Core.Definitions;
using Game.Core.Affix;

namespace Game.Core.Battle.Talents;

public sealed record PoisonedTargetLevelDamageBattleEffectParameters(
    [property: NotWhiteSpace] string BuffId,
    [property: NonNegative] double MaximumBonus,
    [property: Positive] int ReferenceLevel) : IBattleEffectParameterReferences
{
    internal BuffDefinition Buff { get; private set; } = null!;

    void IBattleEffectParameterReferences.Resolve(IContentRepository content)
    {
        Buff = content.GetBuff(BuffId);
    }
}

internal sealed class PoisonedTargetLevelDamageBattleEffectHandler
    : CustomBattleEffectHandler<PoisonedTargetLevelDamageBattleEffectParameters, IDamageCalculationEffectContext>
{
    public override IReadOnlySet<HookTiming> SupportedTimings { get; } =
        new HashSet<HookTiming> { HookTiming.BeforeDamageCalculation };

    public override void Execute(
        IDamageCalculationEffectContext context,
        PoisonedTargetLevelDamageBattleEffectParameters parameters)
    {
        if (context.Source is null || context.Target is null ||
            !string.Equals(context.Unit.Id, context.Source.Id, StringComparison.Ordinal) ||
            !context.Target.HasBuff(parameters.Buff.Id))
        {
            return;
        }

        TalentDamageModifier.MultiplyAttack(
            context,
            1d + parameters.MaximumBonus * context.Source.Character.Level / parameters.ReferenceLevel);
    }
}
