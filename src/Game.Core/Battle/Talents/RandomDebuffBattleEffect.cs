using Game.Core.Abstractions;
using Game.Core.Definitions;
using System.ComponentModel.DataAnnotations;
using Game.Core.Affix;

namespace Game.Core.Battle.Talents;

public sealed record RandomDebuffBattleEffectParameters(
    [property: Required, MinLength(1)] IReadOnlyList<string> BuffIds,
    [property: NonNegative] int Level,
    [property: Positive] int Duration) : IBattleEffectParameterReferences
{
    internal IReadOnlyList<BuffDefinition> Buffs { get; private set; } = null!;

    void IBattleEffectParameterReferences.Resolve(IContentRepository content)
    {
        Buffs = BuffIds.Select(content.GetBuff).ToArray();
    }
}

internal sealed class RandomDebuffBattleEffectHandler
    : CustomBattleEffectHandler<RandomDebuffBattleEffectParameters, IHitConfirmedEffectContext>
{
    public override IReadOnlySet<HookTiming> SupportedTimings { get; } =
        new HashSet<HookTiming> { HookTiming.OnHitConfirmed };

    public override void Validate(RandomDebuffBattleEffectParameters parameters)
    {
        if (parameters.BuffIds.Any(string.IsNullOrWhiteSpace))
            throw new InvalidOperationException("Random debuff IDs cannot contain blank values.");
        if (parameters.BuffIds.Distinct(StringComparer.Ordinal).Count() != parameters.BuffIds.Count)
            throw new InvalidOperationException("Random debuff IDs cannot contain duplicate values.");
    }

    public override void Execute(
        IHitConfirmedEffectContext context,
        RandomDebuffBattleEffectParameters parameters)
    {
        if (context.Source is null || context.Target is null ||
            !BattleState.AreEnemies(context.Source, context.Target))
        {
            return;
        }

        var buff = parameters.Buffs[context.Random.NextInt(0, parameters.Buffs.Count)];
        context.ApplyBuff(context.Target, buff, parameters.Level, parameters.Duration);
    }
}
