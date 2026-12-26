using Game.Core.Affix;
using Game.Core.Model;
using Game.Core.Model.Skills;

namespace Game.Core.Battle;

internal readonly record struct BattleDamageApplicationResult(
    BattleUnit Target,
    int ActualAmount,
    bool SuppressHitEffects,
    bool IsHitConfirmed,
    bool IsCritical)
{
    internal bool LifeChanged { get; init; }
    internal bool ClearPendingDebuffs { get; init; }
}

internal sealed record BattleDamageTakenContext(
    BattleUnit Source,
    BattleUnit Target,
    SkillInstance? Skill,
    int IncomingAmount,
    int ActualAmount,
    bool IsCritical);

internal sealed class GuardFieldRejected(string key) : Exception(key);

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
        string? detail,
        BattleSkillPayment? payment = null, DamageStageResult? stage = null, bool observe = true)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(target);
        ArgumentOutOfRangeException.ThrowIfNegative(amount);

        if (target.HasFallen) return new(target, 0, true, false, isCritical);
        var initialTarget = target;
        long initialLife = target.LifeGeneration;
        int requested = stage?.Requested ?? amount;
        using var legacyHit = engine.RuleWindows is IBattleEventWindows ? null : engine.RuleWindows?.EnterHit();
        var suppressHitEffects = false;
        var clearPendingDebuffs = false;
        bool protectedBeforeTransfer = false;
        var transferredAmount = 0;
        string? Immunity(BattleUnit unit) => state.RuleSettings.EnableGuardRules
            ? unit.ActiveBuffs.FirstOrDefault(b => b.Definition.BuffRules?.DamageImmunity?.Contains(spec.Origin) == true)
                ?.Definition.Id : null;
        var immunity = Immunity(target);
        if (immunity == null && spec.Allows(BattleDamageResponse.BeforeApplication))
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
            protectedBeforeTransfer = application.IsDefeatPrevented && application.Target == target;
            if (protectedBeforeTransfer && application.ProtectedHp is { } floor)
                amount = Math.Min(amount, Math.Max(0, target.Hp - floor));
            transferredAmount = application.TransferredAmount;
            target = application.Target ?? target;
            suppressHitEffects = application.SuppressHitEffects;
            clearPendingDebuffs = application.ClearPendingDebuffs;
        }

        if (target.HasFallen) return new(target, 0, true, false, isCritical);
        if (target == initialTarget && target.LifeGeneration != initialLife)
            return new(target, 0, true, false, isCritical) { LifeChanged = true };
        if (target != initialTarget) immunity = Immunity(target);
        if (immunity != null) amount = 0;
        BattleBuffInstance? protection = null;
        var generation = target.LifeGeneration;
        int hpBefore = target.Hp;
        int maxBefore = state.RuleSettings.EnableDefeatRules && amount >= hpBefore ? target.MaxHp : 0;
        if (state.RuleSettings.EnableDefeatRules && !protectedBeforeTransfer && amount >= hpBefore &&
            hpBefore > 0 && spec.Allows(BattleDamageResponse.Reduce) &&
            state.ProjectionResolver.HasHooks(target, HookTiming.BeforeLethalDamage))
        {
            var guard = engine.TriggerHooks(state, HookTiming.BeforeLethalDamage, target, context =>
            {
                context.Source = source;
                context.Target = target;
                context.Skill = skill;
                context.DamageAmount = amount;
                context.DamageSpec = spec;
                context.PreHitHp = hpBefore;
                context.PreHitMaxHp = maxBefore;
                context.IsCritical = isCritical;
            });
            // An independent fallback may already have settled this hit. Otherwise a malformed
            // required write cannot silently take a life or leave a paid but unapplied guard.
            if (!guard.IsDefeatPrevented && guard.InvalidGuardField is { } key)
            {
                if (state.CastSource != null) throw new GuardFieldRejected(key);
                state.AddMessage(new BattleTrace(BattleTraceKind.HookDecision, target.Id,
                    HookTiming.BeforeLethalDamage, ["invalidField", key]));
            }
            protection = guard.GrantedProtection;
            amount = guard.DamageAmount ?? amount;
            if (guard.ProtectedHp is { } floor) amount = Math.Min(amount, Math.Max(0, target.Hp - floor));
        }

        var actualAmount = target.TakeDamage(amount);
        int statistic = state.RecordHealth(source, target, spec.Origin, requested, amount, actualAmount, detail ?? skill?.Id);
        payment?.OnDamage(target, actualAmount);
        var dealtAmount = (int)Math.Min(int.MaxValue, (long)actualAmount + transferredAmount);
        var receipt = new DamageReceipt(requested, amount, actualAmount, dealtAmount, stage?.Energy ?? 0);
        var defeat = target.DefeatSerial;
        BattleEngine.AddMessage(state, new BattleFact(
            BattleFactKind.Damaged,
            target.Id,
            eventTiming,
            detail: detail ?? source.Id,
            damage: new BattleDamageEvent(actualAmount, isCritical, source.Id, spec.Origin, skill?.Id)
            {
                ImmunityBuffId = immunity,
                Receipt = receipt,
                Stage = stage == null ? null : stage with { Incoming = amount, Actual = actualAmount }
            }));

        // No observer sees the new protection before its counter, cost and HP have committed.
        if (protection != null) engine.BuffResolver.NotifyApplied(state, target, target, protection);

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

        // A nested reaction may already have settled a different lethal hit.
        if (actualAmount > 0 && !target.IsAlive && target.DefeatSerial == defeat)
            ResolveDefeat(state, takenContext, defeat, spec, hpBefore, maxBefore, statistic);

        if (dealtAmount > 0 && spec.Allows(BattleDamageResponse.Dealt))
            ResolveDealt(state, takenContext with { ActualAmount = dealtAmount }, lifestealRateBonus,
                spec, receipt, target.LifeGeneration == generation);

        if (observe && target.LifeGeneration == generation && state.ProjectionResolver.HasHooks(target, HookTiming.OnDamageResolved))
            engine.TriggerHooks(state, HookTiming.OnDamageResolved, target, context =>
            {
                context.Source = source;
                context.Target = target;
                context.Skill = skill;
                context.DamageAmount = actualAmount;
                context.IncomingDamageAmount = amount;
                context.DamageSpec = spec;
                context.IsCritical = isCritical;
            });
        return new BattleDamageApplicationResult(target, actualAmount, suppressHitEffects, true, isCritical)
        {
            LifeChanged = target.LifeGeneration != generation,
            ClearPendingDebuffs = clearPendingDebuffs
        };
    }

    private void ResolveDefeat(BattleState state, BattleDamageTakenContext takenContext, long defeat,
        BattleDamageSpec spec, int hpBefore, int maxBefore, int statistic)
    {
        if (takenContext.Target.HasFallen) return;
        var decision = engine.TriggerHooks(state, HookTiming.BeforeDefeated, takenContext.Target, context =>
        {
            context.DamageSpec = spec;
            context.PreHitHp = hpBefore;
            context.PreHitMaxHp = maxBefore;
            context.Source = takenContext.Source;
            context.Target = takenContext.Target;
            context.Skill = takenContext.Skill;
            context.IncomingDamageAmount = takenContext.IncomingAmount;
            context.DamageAmount = takenContext.ActualAmount;
            context.IsCritical = takenContext.IsCritical;
        });

        var victim = takenContext.Target;
        if ((!victim.IsAlive || decision.MarkedForDefeat) && victim.DefeatSerial == defeat && !victim.HasFallen)
        {
            var record = state.RegisterDefeat(victim, takenContext.Source, spec.Origin, decision.MarkedForDefeat);
            state.AddMessage(new BattleFact(
                BattleFactKind.UnitDefeated,
                takenContext.Target.Id,
                HookTiming.OnDefeated,
                takenContext.Source.Id)
            {
                Life = record == null ? null : new("fallen", record.SourceId, record.Generation,
                    record.HpAtDecision, 0, takenContext.IncomingAmount, Marked: record.Marked,
                    Entry: record.Entry, Cell: record.Position)
            });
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
            if (!takenContext.Target.IsAlive && takenContext.Target.DefeatSerial == defeat)
            {
                foreach (var owner in state.Units)
                {
                    if (!owner.ActiveBuffs.Any(b => b.Definition.BuffRules?.RequiresSource == true &&
                        b.SourceUnitId == takenContext.Target.Id)) continue;
                    engine.BuffResolver.Remove(state, takenContext.Target, owner,
                        b => b.Definition.BuffRules?.RequiresSource == true && b.SourceUnitId == takenContext.Target.Id,
                        HookTiming.OnDefeated, reason: "sourceLost");
                }
            }
            if (record != null)
            {
                state.FinishDefeat(record);
                if (state.ProjectionResolver.HasHooks(victim, HookTiming.AfterDefeat))
                    engine.TriggerHooks(state, HookTiming.AfterDefeat, victim, context =>
                    {
                        context.Source = takenContext.Source;
                        context.Target = victim;
                        context.DamageSpec = spec;
                        context.Skill = takenContext.Skill;
                        context.DamageAmount = takenContext.ActualAmount;
                    });
            }
            // AfterDefeat may have already returned this life or settled a nested hit.
            if (!victim.IsAlive && victim.DefeatSerial == defeat && BattleState.AreEnemies(takenContext.Source, victim))
                state.CreditKill(statistic);
            if (!takenContext.Target.IsAlive && takenContext.Target.DefeatSerial == defeat &&
                BattleState.AreEnemies(takenContext.Source, takenContext.Target) &&
                state.ProjectionResolver.HasHooks(takenContext.Source, HookTiming.OnKillConfirmed))
                engine.TriggerHooks(state, HookTiming.OnKillConfirmed, takenContext.Source, context =>
                {
                    context.Source = takenContext.Source;
                    context.Target = takenContext.Target;
                    context.Skill = takenContext.Skill;
                    context.DamageAmount = takenContext.ActualAmount;
                    context.IncomingDamageAmount = takenContext.IncomingAmount;
                    context.IsCritical = takenContext.IsCritical;
                });
        }
    }

    private void ResolveDealt(
        BattleState state, BattleDamageTakenContext takenContext, double lifestealRateBonus, BattleDamageSpec spec, DamageReceipt receipt,
        bool sameLife)
    {
        var lifestealRate = Math.Max(
            0d,
            takenContext.Source.GetStat(StatType.Lifesteal) + (takenContext.Skill?.LifestealRate ?? 0d) + lifestealRateBonus);
        // A new life is not a payer or a target for the previous hit. Built-in lifesteal
        // is credited to the source from the damage already applied.
        var dealt = sameLife ? engine.TriggerHooks(state, HookTiming.OnDamageDealt, takenContext.Source, context =>
        {
            context.Source = takenContext.Source;
            context.Target = takenContext.Target;
            context.Skill = takenContext.Skill;
            context.DamageAmount = takenContext.ActualAmount;
            context.IsCritical = takenContext.IsCritical;
            context.LifestealRate = lifestealRate;
            context.DamageSpec = spec;
            context.Receipt = receipt;
        }) : null;

        if (sameLife && receipt.Actual > 0 && spec.Origin == BattleDamageOrigin.Skill &&
            takenContext.Skill is { } skill && state.RuleSettings.Instance?.Entry.Parameters.Exchange != null)
            state.ResolveExchanges(takenContext.Source, takenContext.Target, skill, engine.RandomService);
        if (spec.Allows(BattleDamageResponse.Lifesteal))
            ApplyLifesteal(state, takenContext, dealt?.LifestealRate ?? lifestealRate);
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
            requestedAmount, "lifesteal").ActualAmount;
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
