using Game.Core.Affix;
using Game.Core.Model;
using Game.Core.Model.Skills;

namespace Game.Core.Battle;

internal readonly record struct BattleDamageApplicationResult(
    BattleUnit Target,
    int ActualAmount,
    bool SuppressHitEffects,
    bool IsHitConfirmed,
    bool IsCritical);

internal sealed record BattleDamageTakenContext(
    BattleUnit Source,
    BattleUnit Target,
    SkillInstance? Skill,
    int IncomingAmount,
    int ActualAmount,
    bool IsCritical);

internal sealed class BattleDamageResolver(BattleEngine engine)
{
    public BattleDamageApplicationResult Apply(
        BattleState state,
        BattleUnit source,
        BattleUnit target,
        int amount,
        BattleDamageSpec spec,
        SkillInstance? skill,
        bool isCritical,
        double lifestealRateBonus,
        HookTiming? eventTiming,
        string? detail)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(target);
        ArgumentOutOfRangeException.ThrowIfNegative(amount);

        var suppressHitEffects = false;
        var transferredAmount = 0;
        if (spec.Allows(BattleDamageResponse.BeforeApplication))
        {
            var application = engine.TriggerHooks(
                state,
                HookTiming.BeforeDamageApplied,
                target,
                context =>
                {
                    context.Source = source;
                    context.Target = target;
                    context.Skill = skill;
                    context.DamageAmount = amount;
                    context.DamageSpec = spec;
                    context.IsCritical = isCritical;
                });
            amount = Math.Max(0, application.DamageAmount ?? amount);
            transferredAmount = application.TransferredAmount;
            target = application.Target ?? target;
            suppressHitEffects = application.SuppressHitEffects;
        }

        var actualAmount = target.TakeDamage(amount);
        BattleEngine.AddMessage(state, new BattleFact(
            BattleFactKind.Damaged,
            target.Id,
            eventTiming,
            detail: detail ?? source.Id,
            damage: new BattleDamageEvent(actualAmount, isCritical, source.Id, spec.Origin, skill?.Id)));

        var takenContext = new BattleDamageTakenContext(source, target, skill, amount, actualAmount, isCritical);
        if (actualAmount > 0 && spec.Allows(BattleDamageResponse.Taken))
        {
            engine.TriggerHooks(state, HookTiming.OnDamageTaken, takenContext.Target, context =>
            {
                context.Source = takenContext.Source;
                context.Target = takenContext.Target;
                context.Skill = takenContext.Skill;
                context.DamageAmount = takenContext.ActualAmount;
                context.IsCritical = takenContext.IsCritical;
            });

            TryGainRageFromTakingDamage(state, source, target);
        }

        if (actualAmount > 0 && !target.IsAlive)
            ResolveDefeat(state, takenContext);

        var dealtAmount = (int)Math.Min(int.MaxValue, (long)actualAmount + transferredAmount);
        if (dealtAmount > 0 && spec.Allows(BattleDamageResponse.Dealt))
            ResolveDealt(state, takenContext with { ActualAmount = dealtAmount }, lifestealRateBonus,
                spec.Allows(BattleDamageResponse.Lifesteal));

        return new BattleDamageApplicationResult(target, actualAmount, suppressHitEffects, true, isCritical);
    }

    private void ResolveDefeat(BattleState state, BattleDamageTakenContext takenContext)
    {
        engine.TriggerHooks(state, HookTiming.BeforeDefeated, takenContext.Target, context =>
        {
            context.Source = takenContext.Source;
            context.Target = takenContext.Target;
            context.Skill = takenContext.Skill;
            context.IncomingDamageAmount = takenContext.IncomingAmount;
            context.DamageAmount = takenContext.ActualAmount;
            context.IsCritical = takenContext.IsCritical;
        });

        if (!takenContext.Target.IsAlive)
        {
            state.AddMessage(new BattleFact(
                BattleFactKind.UnitDefeated,
                takenContext.Target.Id,
                HookTiming.OnDefeated,
                takenContext.Source.Id));
            engine.TriggerHooks(state, HookTiming.OnDefeated, takenContext.Target, context =>
            {
                context.Source = takenContext.Source;
                context.Target = takenContext.Target;
                context.Skill = takenContext.Skill;
                context.IncomingDamageAmount = takenContext.IncomingAmount;
                context.DamageAmount = takenContext.ActualAmount;
                context.IsCritical = takenContext.IsCritical;
            });
            state.ScopedEffects.NotifyUnitDefeated(state, takenContext.Target);
        }
    }

    private void ResolveDealt(
        BattleState state, BattleDamageTakenContext takenContext, double lifestealRateBonus, bool allowLifesteal)
    {
        var lifestealRate = Math.Max(
            0d,
            takenContext.Source.GetStat(StatType.Lifesteal) + (takenContext.Skill?.LifestealRate ?? 0d) + lifestealRateBonus);
        var dealt = engine.TriggerHooks(state, HookTiming.OnDamageDealt, takenContext.Source, context =>
        {
            context.Source = takenContext.Source;
            context.Target = takenContext.Target;
            context.Skill = takenContext.Skill;
            context.DamageAmount = takenContext.ActualAmount;
            context.IsCritical = takenContext.IsCritical;
            context.LifestealRate = lifestealRate;
        });

        if (allowLifesteal)
            ApplyLifesteal(state, takenContext, dealt.LifestealRate ?? lifestealRate);
    }

    private void TryGainRageFromTakingDamage(BattleState state, BattleUnit source, BattleUnit target)
    {
        if (!BattleState.AreEnemies(source, target))
        {
            return;
        }

        BattleRageGainResolver.TryGain(
            state,
            target,
            engine.RandomService,
            HookTiming.OnDamageTaken,
            "damaged");
    }

    private void ApplyLifesteal(BattleState state, BattleDamageTakenContext context, double rate)
    {
        if (context.Skill is null ||
            !context.Source.IsAlive ||
            context.Source.Team == context.Target.Team)
        {
            return;
        }

        var requestedAmount = (int)Math.Min(int.MaxValue, context.ActualAmount * Math.Max(0d, rate));
        if (requestedAmount <= 0)
        {
            return;
        }

        var actualAmount = engine.RecoveryResolver.Apply(
            state,
            context.Source,
            context.Source,
            BattleRecoveryKind.Hp,
            requestedAmount).ActualAmount;
        if (actualAmount > 0)
        {
            BattleEngine.AddMessage(state, new BattleFact(
                BattleFactKind.Lifesteal,
                context.Source.Id,
                HookTiming.OnDamageDealt,
                lifesteal: new BattleLifestealEvent(actualAmount)));
        }
    }
}
