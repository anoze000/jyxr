namespace Game.Core.Battle.SpecialSkills;

public sealed record HeavenAndEarthSameLifespanBattleEffectParameters;

public sealed class HeavenAndEarthSameLifespanBattleEffectHandler
    : CustomAbilityBattleEffectHandler<HeavenAndEarthSameLifespanBattleEffectParameters>
{
    public override int GetCastHpCost(BattleUnit source, HeavenAndEarthSameLifespanBattleEffectParameters parameters) =>
        source.Hp;

    public override void Execute(
        IBattleAbilityEffectContext context,
        HeavenAndEarthSameLifespanBattleEffectParameters parameters)
    {
        if (context.Targets.Count == 0) return;

        var sourceHp = context.Source.Hp;
        foreach (var target in context.Targets)
        {
            var damage = (int)(sourceHp * (0.5d + context.Random.NextDouble() * 0.5d));
            context.ApplyDamage(target, damage, BattleDamageSpec.Sacrificial);
        }

        context.ApplyDamage(context.Source, GetCastHpCost(context.Source, parameters), BattleDamageSpec.CastCost);
    }

    public override int? EstimateDamage(
        BattleAbilityDamageEstimateContext context,
        HeavenAndEarthSameLifespanBattleEffectParameters parameters) =>
        (int)(context.Source.Hp * 0.75d);
}
