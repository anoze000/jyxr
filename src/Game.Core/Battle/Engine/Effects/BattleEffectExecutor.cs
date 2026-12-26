using Game.Core.Affix;
using Game.Core.Model.Skills;

namespace Game.Core.Battle;

internal sealed class BattleEffectExecutor(BattleEngine engine)
{
    public (long Delivered, IReadOnlyList<BattleUnit> Targets) ExecuteHook(
        BattleHookContext context, BattleEffectDefinition effect)
    {
        if (context.State.IsForecast && effect is (CustomBattleEffectDefinition or
            ResourceFlowEffect { Permanent: true } or NotifyFormEffect { StartCooldown: true }))
            throw new ForecastBoundary("external");
        if (effect is CooldownEffect reduce)
        {
            int changed = context.State.ApplyCooldownEffect(context, reduce);
            return changed == 0 ? (0, []) : (changed, [context.Unit]);
        }
        if (effect is LethalGuardEffect guard)
            return DefeatResolver.Protect(context, guard) ? (1, [context.Unit]) : (0, []);
        if (effect is MarkDefeatEffect)
        {
            context.MarkedForDefeat = true;
            return (0, []);
        }
        if (effect is ReviveEffect revive)
        {
            var returned = context.State.Revive(context.Unit, revive, engine.RandomService, context.Timing);
            return (returned.Count, returned);
        }
        if (effect is SettlementEffect flow)
        {
            if (!flow.Allowed(context)) return (0, []);
            return flow switch
            {
                RouteDamageEffect route => DamageRouting.Route(context, route),
                AbsorbDamageEffect absorb => DamageRouting.Absorb(context, absorb),
                ResourceFlowEffect transfer => ResourceSettlement.Apply(context, transfer),
                _ => throw new InvalidOperationException("Unknown settlement rule.")
            };
        }
        if (effect is InterceptHpEffect intercept)
            return Intercept(context, intercept);
        if (effect is NotifyFormEffect notice)
            return NotifyForm(context, notice);
        if (effect is ReactionStrikeBattleEffectDefinition reaction)
            return React(context, reaction);
        IReadOnlyList<BattleUnit> targets = effect is ITargetedBattleEffectDefinition targeted
            ? BattleUnitSelectorResolver.ResolveHook(context, targeted.Target, legacySourceFallback: context.Chain == null)
            : [];
        var source = context.Chain == null ? context.Source ?? context.Unit : context.Unit;
        if (context.Chain is { } chain && targets.Count > 1)
        {
            long total = 0;
            var visited = new List<BattleUnit>();
            foreach (var target in targets.DistinctBy(t => t.Id, StringComparer.Ordinal))
            {
                if (!chain.IsCurrent()) break;
                visited.Add(target);
                total += Execute(context.State, context.Unit, source, [target], effect, context.Timing, context);
            }
            return (total, visited);
        }
        var actual = Execute(context.State, context.Unit, source,
            targets, effect, context.Timing, context);
        return (actual, targets);
    }

    private static (long, IReadOnlyList<BattleUnit>) Intercept(BattleHookContext context, InterceptHpEffect effect)
    {
        var unit = context.Unit;
        if (!unit.IsAlive || unit != context.Target || context.DamageAmount is not int incoming || incoming <= 0 ||
            !context.DamageSpec.Allows(BattleDamageResponse.Reduce)) return (0, []);
        var limit = (long)unit.MaxHp * effect.Below;
        int hp = unit.Hp;
        if (((long)hp - incoming) * 10000 >= limit) return (0, [unit]);
        int next = (int)Math.Clamp(limit / 10000 + effect.Offset, 1, unit.MaxHp);
        unit.SetLivingHp(next);
        context.DamageAmount = effect.Damage;
        context.ClearPendingDebuffs |= effect.ClearDebuffs;
        context.State.AddMessage(new BattleFact(BattleFactKind.HpIntervened, unit.Id, context.Timing)
        {
            Intervention = new(hp, incoming, next, effect.Damage, effect.ClearDebuffs)
        });
        return (1, [unit]);
    }

    private static (long, IReadOnlyList<BattleUnit>) NotifyForm(BattleHookContext context, NotifyFormEffect notice)
    {
        var unit = context.Unit;
        var form = unit.Character.GetInternalSkills().FirstOrDefault(s => s.IsEquipped)?
            .GetFormSkills().ElementAtOrDefault(notice.Index);
        if (form == null || !unit.IsAlive) return (0, []);
        var cooldown = notice.StartCooldown ? form.Cooldown : form.CurrentCooldown;
        context.State.AddMessage(new BattleFact(BattleFactKind.FormNotified, unit.Id, context.Timing)
        {
            FormNotice = new(form.Id, form.Name, 0, cooldown)
        });
        if (notice.StartCooldown) form.CurrentCooldown = cooldown;
        return (1, [unit]);
    }

    private (long, IReadOnlyList<BattleUnit>) React(BattleHookContext context, ReactionStrikeBattleEffectDefinition effect)
    {
        if (context.Chain == null || !double.IsFinite(effect.Factor) || effect.Factor <= 0)
            throw new InvalidOperationException("reaction_strike requires a chain and a positive factor.");
        bool counter = context.Timing == HookTiming.OnDamageResolved;
        var target = counter ? context.Source : context.Target;
        if (context.DamageAmount is not > 0 || !context.Unit.IsAlive || target is not { IsAlive: true } ||
            !BattleState.AreEnemies(context.Unit, target)) return (0, []);
        if (counter && context.DamageSpec.Origin != BattleDamageOrigin.Skill &&
            !(effect.IncludeSecondary && context.DamageSpec.Origin is BattleDamageOrigin.ExtraStrike or BattleDamageOrigin.Counter))
            return (0, []);

        int amount = (int)Math.Min(int.MaxValue, context.DamageAmount.Value * effect.Factor);
        if (amount == 0) return (0, [target]);
        var spec = counter ? BattleDamageSpec.Secondary(BattleDamageOrigin.Counter) : BattleDamageSpec.ExtraStrike;
        var hit = engine.ApplyDamage(context.State, context.Unit, target, spec, counter ? null : context.Skill,
            amount, eventTiming: context.Timing, detail: counter ? "counter" : "follow");
        return (hit.ActualAmount, [hit.Target]);
    }

    public IReadOnlyList<BattleUnit> ExecuteAbility(
        BattleState state,
        BattleUnit source,
        IReadOnlyList<BattleUnit> primaryTargets,
        BattleEffectDefinition effect,
        SkillInstance skill, BattleSkillPayment? payment)
    {
        if (!BattleEffectTimingPolicy.SupportsAbility(effect))
            throw new InvalidOperationException($"Skill '{skill.Id}' cannot run '{effect.GetType().Name}' as an ability.");
        if (effect is ReviveEffect revive)
        {
            var returned = state.Revive(source, revive, engine.RandomService);
            if (returned.Count > 0) payment?.OnSuccess(returned[0].Id);
            return returned;
        }
        var targets = BattleUnitSelectorResolver.ResolveSkillEffect(state, source, primaryTargets, effect);
        if (effect is CustomAbilityBattleEffectDefinition custom)
        {
            custom.ExecuteAbility(new BattleAbilityEffectContext(
                engine,
                state,
                source,
                targets,
                skill,
                engine.RandomService,
                custom.Invocation.AppliesSkillBuffsOnHit, payment));
            return targets;
        }

        if (payment?.NeedsSuccess == true)
        {
            foreach (var target in targets)
                if (Execute(state, source, source, [target], effect, null, null) > 0)
                    payment.OnSuccess(target.Id);
        }
        else Execute(state, source, source, targets, effect, null, null);
        return targets;
    }

    private long Execute(
        BattleState state,
        BattleUnit contextUnit,
        BattleUnit source,
        IReadOnlyList<BattleUnit> targets,
        BattleEffectDefinition effect,
        HookTiming? timing,
        BattleHookContext? hookContext)
    {
        long delivered = 0;
        switch (effect)
        {
            case ModifyDamageBattleHookEffectDefinition modify:
                if (!RequireHook().DamageSpec.Allows(BattleDamageResponse.Reduce)) break;
                RequireHook().DamageAmount = ApplyModifier(RequireHook().DamageAmount, RequireHook(), modify.Op,
                    modify.Delta, modify.DeltaPerBuffLevel, modify.Rounding);
                break;
            case ModifyDamageContextBattleHookEffectDefinition modifyContext:
                ApplyDamageContextModifier(RequireHook(), modifyContext);
                break;
            case ModifyMpCostBattleHookEffectDefinition modifyCost:
                RequireHook().MpCost = ApplyModifier(RequireHook().MpCost, RequireHook(), modifyCost.Op,
                    modifyCost.Delta, modifyCost.DeltaPerBuffLevel, modifyCost.Rounding);
                break;
            case ModifyRecoveryBattleHookEffectDefinition modifyRecovery:
                RequireHook().RecoveryAmount = ApplyModifier(RequireHook().RecoveryAmount, RequireHook(), modifyRecovery.Op,
                    modifyRecovery.Delta, modifyRecovery.DeltaPerBuffLevel, modifyRecovery.Rounding);
                break;
            case StrengthenContextBuffBattleHookEffectDefinition strengthen:
                (RequireHook().Buff ?? throw new InvalidOperationException("Battle effect requires a context buff."))
                    .Strengthen(strengthen.LevelDelta, strengthen.TurnDelta);
                RequireHook().Unit.InvalidateLocalBattleProjection();
                break;
            case ApplyBuffBattleEffectDefinition applyBuff:
                foreach (var target in targets)
                {
                    if (Probability.RollPercentage(hookContext?.Random ?? engine.RandomService, applyBuff.Chance))
                    {
                        if (engine.BuffResolver.Apply(state, source, target, engine.BuffResolver.Resolve(applyBuff), applyBuff.Level,
                            applyBuff.Duration, timing, applyBuff.ReapplyBuff)) delivered++;
                    }
                }
                break;
            case RemoveBuffBattleEffectDefinition remove:
                foreach (var target in targets)
                    delivered += engine.BuffResolver.Remove(state, source, target,
                        buff => string.Equals(buff.Definition.Id, remove.BuffId, StringComparison.Ordinal), timing, remove.DispelFilter).Count;
                break;
            case RemoveNegativeBuffsBattleEffectDefinition negative:
                foreach (var target in targets)
                    delivered += engine.BuffResolver.Remove(state, source, target, buff => buff.Definition.IsDebuff, timing, negative.DispelFilter).Count;
                break;
            case RemovePositiveBuffsBattleEffectDefinition positive:
                foreach (var target in targets)
                    delivered += engine.BuffResolver.Remove(state, source, target, buff => !buff.Definition.IsDebuff, timing, positive.DispelFilter).Count;
                break;
            case RemoveContextBuffBattleEffectDefinition:
                var context = RequireHook();
                var contextBuff = context.Buff
                    ?? throw new InvalidOperationException("Battle effect requires a context buff.");
                if (!contextBuff.IsExpired)
                {
                    engine.BuffResolver.Remove(
                        state,
                        source,
                        context.Unit,
                        buff => ReferenceEquals(buff, contextBuff),
                        timing, reason: "ended");
                }
                break;
            case AddRageBattleEffectDefinition addRage:
                foreach (var target in targets)
                    delivered += Math.Abs((long)BattleResourceResolver.AddRage(state, target, addRage.Value, timing));
                break;
            case SetRageBattleEffectDefinition setRage:
                foreach (var target in targets)
                    delivered += Math.Abs((long)BattleResourceResolver.SetRage(state, target, setRage.Value, timing));
                break;
            case AddActionGaugeBattleEffectDefinition addGauge:
                foreach (var target in targets)
                    if (BattleResourceResolver.AddActionGauge(state, target, addGauge.Value, timing) != 0) delivered++;
                break;
            case SetActionGaugeBattleEffectDefinition gauge:
                foreach (var target in targets)
                {
                    var before = target.ActionGauge;
                    BattleResourceResolver.SetActionGauge(target, gauge.Value);
                    if (target.ActionGauge != before) delivered++;
                }
                break;
            case AddHpBattleEffectDefinition hp:
                foreach (var target in targets)
                {
                    var actual = engine.RecoveryResolver
                        .Apply(state, source, target, BattleRecoveryKind.Hp, hp.Value)
                        .ActualAmount;
                    delivered += actual;
                    state.AddMessage(new BattleFact(BattleFactKind.Healed, target.Id, timing, detail: BattleFact.FormatAmount(actual)));
                }
                break;
            case AddMpBattleEffectDefinition mp:
                foreach (var target in targets)
                    delivered += engine.RecoveryResolver.Apply(state, source, target, BattleRecoveryKind.Mp, mp.Value).ActualAmount;
                break;
            case ModifyLifestealBattleHookEffectDefinition lifesteal:
                var dealtContext = RequireHook();
                dealtContext.LifestealRate =
                    (dealtContext.LifestealRate ?? 0d) +
                    lifesteal.Factor +
                    lifesteal.FactorPerUnitLevel * dealtContext.Unit.Character.Level;
                break;
            case CancelHitBattleHookEffectDefinition cancel:
                RequireHook().HitState = BattleHitState.Miss;
                RequireHook().DamageAmount = 0;
                RequireHook().SuppressHitEffects = cancel.SuppressHitEffects;
                break;
            case SetHitSuccessBattleHookEffectDefinition:
                RequireHook().HitState = BattleHitState.Hit;
                RequireHook().SuppressHitEffects = false;
                break;
            case ExtraStrikeBattleHookEffectDefinition extra:
                foreach (var target in targets) engine.ApplyHookExtraStrikeEffect(RequireHook(), target, extra);
                break;
            case CustomBattleEffectDefinition custom:
                custom.ExecuteHook(RequireHook());
                break;
            case GrantScopedBattleEffectDefinition grant:
                if (RequireHook().IsPreview)
                    throw new InvalidOperationException("Scoped battle effects cannot be granted during preview.");
                state.ScopedEffects.Grant(state, contextUnit, grant.Effect, timing);
                break;
            default:
                throw new NotSupportedException($"Unsupported battle effect '{effect.GetType().Name}'.");
        }

        return delivered;

        BattleHookContext RequireHook() => hookContext
            ?? throw new InvalidOperationException($"Effect '{effect.GetType().Name}' requires a hook context.");
    }

    private static void ApplyDamageContextModifier(BattleHookContext context, ModifyDamageContextBattleHookEffectDefinition effect)
    {
        var calculation = context.DamageCalculation
            ?? throw new InvalidOperationException("Battle effect requires a damage calculation context.");
        var delta = ResolveDelta(context, effect) + effect.DeltaPerUnitLevel * context.Unit.Character.Level
            + effect.DeltaPerBuffLevel * (context.Buff?.Level ?? 0);
        if (effect.DeltaPowerBasePerBuffLevel is { } powerBase)
            delta *= Math.Pow(powerBase, context.Buff?.Level ?? 0);
        calculation.AddModifier(effect.Field, effect.Op, delta);
    }

    private static double ResolveDelta(BattleHookContext context, ModifyDamageContextBattleHookEffectDefinition effect)
    {
        if (effect.DeltaMin is null || effect.DeltaMax is null) return effect.Delta;
        if (context.IsPreview) return (effect.DeltaMin.Value + effect.DeltaMax.Value) / 2d;
        return effect.DeltaMin.Value + (effect.DeltaMax.Value - effect.DeltaMin.Value) * context.Random.NextDouble();
    }

    private static int? ApplyModifier(int? current, BattleHookContext context, ModifierOp op,
        double delta, double perBuffLevel, BattleHookRounding rounding)
    {
        if (current is null) return null;
        var resolved = delta + perBuffLevel * (context.Buff?.Level ?? 0);
        var value = op switch
        {
            ModifierOp.Add or ModifierOp.PostAdd => current.Value + resolved,
            ModifierOp.Increase => current.Value * (1d + resolved),
            ModifierOp.More => current.Value * resolved,
            ModifierOp.Override => resolved,
            _ => throw new ArgumentOutOfRangeException(nameof(op), op, null),
        };
        var rounded = rounding switch
        {
            BattleHookRounding.Truncate => (int)value,
            BattleHookRounding.Floor => (int)Math.Floor(value),
            BattleHookRounding.Ceiling => (int)Math.Ceiling(value),
            BattleHookRounding.Round => (int)Math.Round(value, MidpointRounding.AwayFromZero),
            _ => throw new ArgumentOutOfRangeException(nameof(rounding), rounding, null),
        };
        return Math.Max(0, rounded);
    }
}
