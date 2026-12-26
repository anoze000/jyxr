using Game.Core.Affix;
using Game.Core.Abstractions;
using Game.Core.Definitions;
using Game.Core.Definitions.Skills;
using Game.Core.Model;
using Game.Core.Model.Skills;
using Game.Core;

namespace Game.Core.Battle;

public sealed partial class BattleEngine
{
    private readonly record struct BattleSkillHitCheck(bool IsCancelled, bool SuppressHitEffects);

    internal void ExecuteSkillDamageStep(
        BattleState state,
        BattleUnit source,
        IEnumerable<BattleUnit> targets,
        SkillInstance skill, BattleSkillExecutionResult result, BattleSkillPayment? payment, Displacement? move,
        SkillDamagePlan? damage, BattleTargetPlan? space, ImpactOpening? opening)
    {
        foreach (var target in targets)
        {
            var generation = target.LifeGeneration;
            DamageSample? sample = null;
            int previous = 0;
            int count = damage?.Hits.Count ?? 1;
            for (int i = 0; i < count; i++)
            {
                if (!state.IsCastLifeCurrent) return;
                if (target.HasFallen || target.LifeGeneration != generation) break;
                if (damage != null && (!source.IsAlive || !state.IsCastSourceCurrent() ||
                    space?.StillEligible(target) != true)) break;
                if (payment?.Reserve(target.Id) != null) return;
                result.RecordTarget(target);
                using var frame = EnterHit(state);
                // The selected first hit follows the target; subsequent stages recheck geometry.
                if (i == 0 && opening != null)
                {
                    opening.Apply(this, state, source, target, skill);
                    if (!state.IsCastLifeCurrent || !state.IsCastSourceCurrent()) return;
                    if (!target.IsAlive || target.LifeGeneration != generation) break;
                }
                var stage = damage?.Hits[i];
                var hit = damage == null
                    ? ResolveDamage(state, source, target, BattleDamageSpec.Ordinary, skill, payment: payment)
                    : ResolveStage(state, source, target, skill, damage, i, ref sample, previous, payment);
                previous = hit.ActualAmount;
                if (!state.IsCastLifeCurrent) return;
                if (hit.LifeChanged) break;
                var hitGeneration = hit.Target.LifeGeneration;
                if (hit.IsHitConfirmed && stage?.Confirm != false)
                {
                    TriggerHooks(state, HookTiming.OnHitConfirmed, source, context =>
                    {
                        context.Source = source;
                        context.Target = hit.Target;
                        context.Skill = skill;
                        context.DamageAmount = hit.ActualAmount;
                        context.IsCritical = hit.IsCritical;
                    });
                }
                if (!hit.IsHitConfirmed && stage != null)
                {
                    if (stage.StopOnMiss) break;
                    continue;
                }
                if (!state.IsCastLifeCurrent) return;
                if (hit.SuppressHitEffects || hit.Target.HasFallen || hit.Target.LifeGeneration != hitGeneration) continue;
                if (stage?.ApplyBuffs != false)
                    ApplySkillBuffs(state, source, hit.Target, skill.Buffs, payment, hit.ClearPendingDebuffs);
                if (move != null && stage?.Move != false && hit.IsHitConfirmed &&
                    hit.Target == target && target.LifeGeneration == generation && state.IsCastSourceCurrent())
                    BattleSpace.Displace(state, source, target, move);
            }
        }
    }

    private BattleDamageApplicationResult ResolveStage(BattleState state, BattleUnit source, BattleUnit target,
        SkillInstance skill, SkillDamagePlan plan, int i, ref DamageSample? sample, int previous,
        BattleSkillPayment? payment)
    {
        var stage = plan.Hits[i];
        if (stage.Refresh) sample = null;
        var check = stage.Spec.Hit == BattleHitMode.Roll ? ResolveSkillHit(state, source, target, skill) : default;
        if (check.IsCancelled)
        {
            AddMessage(state, new BattleFact(BattleFactKind.Damaged, target.Id, detail: source.Id,
                damage: new BattleDamageEvent(0, false, source.Id, stage.Spec.Origin, skill.Id)
                {
                    Stage = new(plan.Id, i + 1, stage.Spec.Mitigation, false, false, 0, 0, 0, null)
                }));
            return new(target, 0, true, false, false);
        }
        if (sample == null)
        {
            var calculation = _damageCalculator.CreateSkillDamageContext(new(source, target, skill, state.RuleSettings));
            ConfigureDamageCalculationHooks(state, source, target, skill, calculation);
            sample = new(calculation, i + 1);
        }
        var inputs = sample.Read(stage.Formula, _damageCalculator, preview: false);
        var multiplier = BattleDamageRules.GetSkillDamageMultiplier(source, target);
        var requested = stage.Formula.Evaluate(inputs, i + 1, previous, multiplier);
        var energy = stage.Energy?.Evaluate(inputs, i + 1, previous, multiplier) ?? 0;
        var defence = stage.Defence;
        bool eligible = requested > 0 && (defence == null || defence.Eligible(source, target, skill, requested));
        bool parried = eligible && defence != null && defence.TryParry(this, state, target, requested, plan.Id);
        bool blocked = eligible && !parried && Probability.RollChance(_random, stage.BlockChance);
        if ((parried || blocked) && defence is { GaugeLoss: > 0 })
            BattleResourceResolver.AddActionGauge(state, target, -defence.GaugeLoss);
        var amount = parried ? 0 : stage.Resolve(requested, blocked);
        var trace = new DamageStageResult(plan.Id, i + 1, stage.Spec.Mitigation, true, blocked, requested, amount, 0,
            inputs, parried ? 0 : energy, parried);
        var applied = _damageResolver.Apply(state, source, target, amount, stage.Spec, skill,
            stage.Formula.NeedsRoll && inputs.Critical, inputs.Lifesteal, null, null, payment, trace, stage.Observe);
        if (parried) applied = applied with { ClearPendingDebuffs = true };
        return check.SuppressHitEffects ? applied with { SuppressHitEffects = true } : applied;
    }

    internal BattleDamageApplicationResult ApplyDamage(
        BattleState state,
        BattleUnit source,
        BattleUnit target,
        BattleDamageSpec spec,
        SkillInstance? skill = null,
        int amount = 0,
        bool isCritical = false,
        HookTiming? eventTiming = null,
        string? detail = null,
        BattleSkillPayment? payment = null)
    {
        using var frame = EnterHit(state);
        return ResolveDamage(state, source, target, spec, skill, amount, isCritical, eventTiming, detail, payment);
    }

    private IDisposable? EnterHit(BattleState state) =>
        RuleWindows is IBattleEventWindows windows ? state.BeginHit(windows.EnterHit()) : null;

    private BattleDamageApplicationResult ResolveDamage(
        BattleState state, BattleUnit source, BattleUnit target, BattleDamageSpec spec, SkillInstance? skill,
        int amount = 0, bool isCritical = false, HookTiming? eventTiming = null, string? detail = null,
        BattleSkillPayment? payment = null)
    {
        var hitCheck = spec.Hit == BattleHitMode.Roll
            ? ResolveSkillHit(state, source, target, skill ?? throw new ArgumentNullException(nameof(skill)))
            : default;
        if (hitCheck.IsCancelled)
        {
            AddMessage(state, new BattleFact(
                BattleFactKind.Damaged,
                target.Id,
                eventTiming,
                detail: detail ?? source.Id,
                damage: new BattleDamageEvent(0, false, source.Id, spec.Origin, skill?.Id)));
            return new BattleDamageApplicationResult(target, 0, hitCheck.SuppressHitEffects, false, false);
        }

        var lifestealBonus = 0d;
        if (spec.Mitigation == BattleMitigation.Standard)
        {
            ArgumentNullException.ThrowIfNull(skill);
            var calculation = _damageCalculator.CreateSkillDamageContext(
                new BattleDamageContext(source, target, skill, state.RuleSettings));
            ConfigureDamageCalculationHooks(state, source, target, skill, calculation);
            var result = _damageCalculator.CalculateSkillDamage(calculation);
            amount = (int)Math.Floor(result.Amount * BattleDamageRules.GetSkillDamageMultiplier(source, target));
            isCritical = result.IsCritical;
            lifestealBonus = calculation.AdditionalLifestealRate;
        }

        var applied = _damageResolver.Apply(
            state, source, target, amount, spec, skill, isCritical, lifestealBonus, eventTiming, detail, payment);
        return hitCheck.SuppressHitEffects ? applied with { SuppressHitEffects = true } : applied;
    }

    private BattleSkillHitCheck ResolveSkillHit(
        BattleState state,
        BattleUnit source,
        BattleUnit target,
        SkillInstance skill)
    {
        var hitState = BattleHitState.Hit;
        var suppressHitEffects = false;

        if (Probability.RollChance(_random, target.GetStat(StatType.Evasion)))
        {
            hitState = BattleHitState.Miss;
            suppressHitEffects = true;
        }

        void Configure(BattleHookContext context)
        {
            context.Source = source;
            context.Target = target;
            context.Skill = skill;
            context.HitState = hitState;
            context.SuppressHitEffects = suppressHitEffects;
        }

        void Apply(BattleHookContext context)
        {
            hitState = context.HitState;
            suppressHitEffects = context.SuppressHitEffects;
        }

        Apply(TriggerHooks(state, HookTiming.BeforeHitResolved, target, Configure));
        if (!string.Equals(source.Id, target.Id, StringComparison.Ordinal))
        {
            // The two source passes have distinct hit predicates but share a single event.
            var candidates = state.ProjectionResolver.GetHooks(source, HookTiming.BeforeHitResolved);
            var window = candidates.Count == 0 ? null : new HookWindow(candidates);
            if (window != null)
            {
                Apply(TriggerHooks(
                    state,
                    HookTiming.BeforeHitResolved,
                    source,
                    Configure,
                    hookFilter: static hook => hook.Conditions
                        .OfType<ContextHitStateBattleHookConditionDefinition>()
                        .Any(condition => condition.State == BattleHitState.Miss), window: window));
                Apply(TriggerHooks(
                    state,
                    HookTiming.BeforeHitResolved,
                    source,
                    Configure,
                    hookFilter: static hook => !hook.Conditions
                        .OfType<ContextHitStateBattleHookConditionDefinition>()
                        .Any(), window: candidates.Any(e => e.Hook.EventRule != null) ? window : null));
            }
        }

        if (hitState == BattleHitState.Miss && Probability.RollChance(_random, source.GetStat(StatType.Accuracy)))
        {
            hitState = BattleHitState.Hit;
            suppressHitEffects = false;
        }

        return new BattleSkillHitCheck(hitState == BattleHitState.Miss, suppressHitEffects);
    }

    private void ConfigureDamageCalculationHooks(
        BattleState state,
        BattleUnit source,
        BattleUnit target,
        SkillInstance skill,
        BattleDamageCalculationContext damageCalculation)
    {
        void Configure(BattleHookContext context)
        {
            context.Source = source;
            context.Target = target;
            context.Skill = skill;
            context.DamageCalculation = damageCalculation;
        }

        TriggerHooks(state, HookTiming.BeforeDamageCalculation, source, Configure);
        if (!string.Equals(source.Id, target.Id, StringComparison.Ordinal))
        {
            TriggerHooks(state, HookTiming.BeforeDamageCalculation, target, Configure);
        }
    }

    internal void ApplySkillBuffs(
        BattleState state,
        BattleUnit source,
        BattleUnit target,
        IReadOnlyList<SkillBuffDefinition> buffs, BattleSkillPayment? payment = null, bool clearDebuffs = false)
    {
        foreach (var buff in buffs)
        {
            if (clearDebuffs && buff.Buff.IsDebuff) continue;
            var chance = BattleSkillBuffChanceResolver.Resolve(buff, source, target);
            if (!Probability.RollChance(_random, chance))
            {
                continue;
            }

            var buffTarget = BattleSkillBuffChanceResolver.Recipient(buff, source, target);
            if (_battleBuffResolver.Apply(state, source, buffTarget, buff.Buff, buff.Level, buff.Duration))
                payment?.OnSuccess(buffTarget.Id);
        }
    }

    internal void ApplyHookExtraStrikeEffect(
        BattleHookContext context,
        BattleUnit target,
        ExtraStrikeBattleHookEffectDefinition effect)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(effect);

        if (context.DamageAmount is not > 0 || !target.IsAlive)
        {
            return;
        }

        var chance = Math.Clamp(
            (effect.Chance + effect.ChancePerBuffLevel * (context.Buff?.Level ?? 0)) / 100d,
            0d,
            1d);
        if (chance <= 0d)
        {
            return;
        }

        long targetGeneration = target.LifeGeneration;
        foreach (var factor in effect.DamageFactors)
        {
            if (!target.IsAlive || target.LifeGeneration != targetGeneration || !context.IsHitCurrent ||
                context.Chain?.IsCurrent() == false)
            {
                return;
            }

            if (!Probability.RollChance(_random, chance))
            {
                continue;
            }

            var amount = (int)(context.DamageAmount.Value * factor);
            if (amount <= 0)
            {
                continue;
            }

            ApplyDamage(
                context.State,
                context.Source ?? context.Unit,
                target,
                BattleDamageSpec.ExtraStrike,
                context.Skill,
                amount,
                context.IsCritical,
                eventTiming: context.Timing,
                detail: "extra_strike");
        }
    }

    private void ApplyItemEffects(
        BattleState state,
        BattleUnit source,
        BattleUnit target,
        IReadOnlyList<ItemUseEffectDefinition> effects, string itemId)
    {
        foreach (var effect in effects)
        {
            switch (effect)
            {
                case AddHpItemUseEffectDefinition hp:
                    _recoveryResolver.Apply(
                        state,
                        source,
                        target,
                        BattleRecoveryKind.Hp,
                        hp.Value, itemId);
                    break;
                case AddMpItemUseEffectDefinition mp:
                    _recoveryResolver.Apply(
                        state,
                        source,
                        target,
                        BattleRecoveryKind.Mp,
                        mp.Value);
                    break;
                case AddHpPercentItemUseEffectDefinition hpPercent:
                    _recoveryResolver.Apply(
                        state,
                        source,
                        target,
                        BattleRecoveryKind.Hp,
                        target.MaxHp * hpPercent.Value / 100, itemId);
                    break;
                case AddMpPercentItemUseEffectDefinition mpPercent:
                    _recoveryResolver.Apply(
                        state,
                        source,
                        target,
                        BattleRecoveryKind.Mp,
                        target.MaxMp * mpPercent.Value / 100);
                    break;
                case AddRageItemUseEffectDefinition rage:
                    BattleResourceResolver.AddRage(state, target, rage.Value, detailSource: "item");
                    break;
                case AddBuffItemUseEffectDefinition addBuff:
                {
                    var definition = _battleBuffResolver.Resolve(addBuff.BuffId);
                    _battleBuffResolver.Apply(
                        state,
                        source,
                        target,
                        definition,
                        addBuff.Level,
                        addBuff.Duration);
                    break;
                }
                case DetoxifyItemUseEffectDefinition detoxify:
                    _battleBuffResolver.Reduce(
                        state,
                        source,
                        target,
                        BattleContentIds.Poison,
                        detoxify.Values![0],
                        detoxify.Values[1]);
                    break;
            }
        }
    }

    private void AdvanceBuffTimelines(BattleState state, BattleUnit unit, string clock = "timeline", bool skipped = false)
    {
        var snapshot = unit.ActiveBuffs;
        if (clock != "timeline" && !snapshot.Any(b => b.Definition.BuffRules?.Clock == clock)) return;
        foreach (var buff in snapshot)
        {
            var rules = buff.Definition.BuffRules;
            if ((rules?.Clock ?? "timeline") != clock || buff.IsExpired || !unit.Buffs.Contains(buff)) continue;
            if (rules?.RequiresSource == true && state.TryGetUnit(buff.SourceUnitId) is not { IsAlive: true })
            {
                _battleBuffResolver.Remove(state, state.TryGetUnit(buff.SourceUnitId) ?? unit, unit,
                    other => ReferenceEquals(other, buff), reason: "sourceLost");
                continue;
            }
            if (state.RuleSettings.EnableGuardRules && rules?.SkipCurrentAction == true &&
                (skipped || state.ActionSerial == buff.AppliedAtActionSerial)) continue;
            if (clock == "timeline" && !buff.AdvanceTimeline() || buff.SkipEdge()) continue;

            ApplyPeriodicBuffEffect(state, unit, buff);
            if (buff.IsExpired || !unit.Buffs.Contains(buff)) continue;
            if (rules == null)
            {
                // Legacy observers see the post-decrement state, including expiry.
                Consume();
                NotifyRound();
                continue;
            }

            // Configured periodic effects get their last tick. Test the pause condition
            // against membership at the edge, even if its source expired earlier in this batch.
            NotifyRound();
            if (!buff.IsExpired && unit.Buffs.Contains(buff) &&
                (rules.PauseWhile == null || !snapshot.Any(b => b.Definition.Id == rules.PauseWhile)))
                Consume();

            void Consume()
            {
                buff.ConsumeRound();
                if (buff.IsExpired) unit.InvalidateLocalBattleProjection();
            }
            void NotifyRound() => TriggerHooks(state, HookTiming.AfterBuffRound, unit, context =>
            {
                context.Source = state.TryGetUnit(buff.SourceUnitId) ?? unit;
                context.Target = unit;
                context.Buff = buff;
            });
        }

        foreach (var buff in unit.RemoveExpiredBuffs())
        {
            var source = state.TryGetUnit(buff.SourceUnitId) ?? unit;
            _battleBuffResolver.NotifyRemoved(state, source, unit, buff);
        }
    }

    private void ApplyPeriodicBuffEffect(BattleState state, BattleUnit unit, BattleBuffInstance buff)
    {
        switch (buff.Definition.Id)
        {
            case BattleContentIds.Poison:
                ApplyPoisonTick(state, unit, buff);
                break;
            case BattleContentIds.Recovery:
                ApplyRecoveryTick(state, unit, buff);
                break;
            case BattleContentIds.InternalInjury:
                ApplyInternalInjuryTick(state, unit, buff);
                break;
            case BattleContentIds.Charge:
                ApplyChargeTick(state, unit, buff);
                break;
        }
    }

    private void ApplyPoisonTick(BattleState state, BattleUnit unit, BattleBuffInstance buff)
    {
        var dingli = Math.Min(unit.GetStat(StatType.Dingli), 200d);
        var resistanceFactor = 1d - dingli / 200d * 0.5d;
        var roll = 0.5d + _random.NextDouble() * 0.5d;
        var damage = Math.Max(1, (int)(35d * buff.Level * resistanceFactor * roll));
        if (unit.Hp - damage < 1)
        {
            damage = Math.Max(0, unit.Hp - 1);
        }

        if (unit.HasTrait(TraitId.PoisonResistance))
        {
            damage /= 2;
        }

        if (damage <= 0)
        {
            return;
        }

        var source = state.TryGetUnit(buff.SourceUnitId) ?? unit;
        ApplyDamage(state, source, unit, BattleDamageSpec.Periodic, amount: damage, detail: buff.Definition.Id);
    }

    private void ApplyRecoveryTick(BattleState state, BattleUnit unit, BattleBuffInstance buff)
    {
        var roll = 1d + _random.NextDouble() * 0.5d;
        var amount = Math.Max(1, (int)(unit.GetStat(StatType.Gengu) / 3d * buff.Level * roll));
        var source = state.TryGetUnit(buff.SourceUnitId) ?? unit;
        var restored = _recoveryResolver.Apply(
            state,
            source,
            unit,
            BattleRecoveryKind.Hp,
            amount, buff.Definition.Id).ActualAmount;
        AddMessage(state, new BattleFact(BattleFactKind.Healed, unit.Id, detail: BattleFact.FormatAmount(restored, buff.Definition.Id)));
    }

    private void ApplyInternalInjuryTick(BattleState state, BattleUnit unit, BattleBuffInstance buff)
    {
        var baseValue = Math.Max(0d, (150d - unit.GetStat(StatType.Dingli)) / 4d);
        var roll = 1d + _random.NextDouble() * 0.5d;
        var amount = Math.Max(1, (int)(baseValue * buff.Level * roll));
        var drained = unit.DamageMp(amount);
        AddMessage(state, new BattleFact(BattleFactKind.MpDamaged, unit.Id, detail: BattleFact.FormatAmount(drained, buff.Definition.Id)));
    }

    private void ApplyChargeTick(BattleState state, BattleUnit unit, BattleBuffInstance buff)
    {
        var chance = 0.15d + 0.2d * buff.Level;
        if (!Probability.RollChance(_random, chance))
        {
            return;
        }

        BattleResourceResolver.AddRage(state, unit, 1, detailSource: buff.Definition.Id);
    }

}
