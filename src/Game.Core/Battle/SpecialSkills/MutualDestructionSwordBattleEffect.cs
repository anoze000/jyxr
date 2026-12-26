namespace Game.Core.Battle.SpecialSkills;

public sealed record MutualDestructionSwordBattleEffectParameters;

public sealed class MutualDestructionSwordBattleEffectHandler
    : CustomAbilityBattleEffectHandler<MutualDestructionSwordBattleEffectParameters>
{
    public override int GetCastHpCost(BattleUnit source, MutualDestructionSwordBattleEffectParameters parameters) =>
        1000;

    public override void Execute(
        IBattleAbilityEffectContext context,
        MutualDestructionSwordBattleEffectParameters parameters)
    {
        if (context.Targets.Count == 0) return;

        foreach (var target in context.Targets)
        {
            var damage = 1000 + (int)(target.MaxHp * context.Random.NextDouble() * 0.2d);
            context.ApplyDamage(target, damage, BattleDamageSpec.Sacrificial);
        }

        context.ApplyDamage(context.Source, GetCastHpCost(context.Source, parameters), BattleDamageSpec.CastCost);
    }

    public override int? EstimateDamage(
        BattleAbilityDamageEstimateContext context,
        MutualDestructionSwordBattleEffectParameters parameters) =>
        1000 + (int)(context.Target.MaxHp * 0.1d);
}
