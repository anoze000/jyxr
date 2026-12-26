using Game.Core.Abstractions;
using Game.Core.Definitions;

namespace Game.Core.Battle;

public sealed record RandomBuffBattleEffectParameters(
    [property: NotWhiteSpace] string BuffId,
    [property: Probability] double Chance,
    [property: NonNegative] int MinimumLevel,
    [property: NonNegative] int MaximumLevel,
    [property: Positive] int MinimumDuration,
    [property: Positive] int MaximumDuration) : IBattleEffectParameterReferences
{
    internal BuffDefinition Buff { get; private set; } = null!;

    void IBattleEffectParameterReferences.Resolve(IContentRepository content)
    {
        Buff = content.GetBuff(BuffId);
    }
}

public sealed class RandomBuffBattleEffectHandler
    : CustomAbilityBattleEffectHandler<RandomBuffBattleEffectParameters>
{
    public override void Validate(RandomBuffBattleEffectParameters parameters)
    {
        if (parameters.MinimumLevel > parameters.MaximumLevel)
            throw new InvalidOperationException("Minimum buff level cannot exceed the maximum level.");
        if (parameters.MinimumDuration > parameters.MaximumDuration)
            throw new InvalidOperationException("Minimum buff duration cannot exceed the maximum duration.");
        if (parameters.MaximumLevel == int.MaxValue || parameters.MaximumDuration == int.MaxValue)
            throw new InvalidOperationException("Maximum buff level and duration must be lower than Int32.MaxValue.");
    }

    public override double EstimateUtility(
        BattleAbilityDamageEstimateContext context,
        RandomBuffBattleEffectParameters parameters) =>
        BattleAiUtility.ApplyBuff(context.Target, parameters.Buff,
            (parameters.MinimumLevel + (double)parameters.MaximumLevel) / 2d,
            (parameters.MinimumDuration + (double)parameters.MaximumDuration) / 2d,
            parameters.Chance, context.Source);

    public override void Execute(
        IBattleAbilityEffectContext context,
        RandomBuffBattleEffectParameters parameters)
    {
        foreach (var target in context.Targets)
        {
            if (!Probability.RollChance(context.Random, parameters.Chance))
            {
                continue;
            }

            var level = context.Random.NextInt(parameters.MinimumLevel, parameters.MaximumLevel + 1);
            var duration = context.Random.NextInt(parameters.MinimumDuration, parameters.MaximumDuration + 1);
            context.ApplyBuff(target, parameters.Buff, level, duration);
        }
    }
}
