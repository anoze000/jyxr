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
        IReadOnlyList<BattleUnit> targets,
        SkillInstance skill)
    {
        foreach (var target in targets)
        {
            var hit = ApplyDamage(state, source, target, BattleDamageSpec.Ordinary, skill);
            if (hit.IsHitConfirmed)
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

            if (!hit.SuppressHitEffects)
            {
                ApplySkillBuffs(state, source, hit.Target, skill.Buffs);
            }
        }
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
        string? detail = null)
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
            state, source, target, amount, spec, skill, isCritical, lifestealBonus, eventTiming, detail);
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
            Apply(TriggerHooks(
                state,
                HookTiming.BeforeHitResolved,
                source,
                Configure,
                hookFilter: static hook => hook.Conditions
                    .OfType<ContextHitStateBattleHookConditionDefinition>()
                    .Any(condition => condition.State == BattleHitState.Miss)));
            Apply(TriggerHooks(
                state,
                HookTiming.BeforeHitResolved,
                source,
                Configure,
                hookFilter: static hook => !hook.Conditions
                    .OfType<ContextHitStateBattleHookConditionDefinition>()
                    .Any()));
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
        IReadOnlyList<SkillBuffDefinition> buffs)
    {
        foreach (var buff in buffs)
        {
            var chance = BattleSkillBuffChanceResolver.Resolve(buff, source, target);
            if (!Probability.RollChance(_random, chance))
            {
                continue;
            }

            var buffTarget = BattleSkillBuffChanceResolver.Recipient(buff, source, target);
            _battleBuffResolver.Apply(state, source, buffTarget, buff.Buff, buff.Level, buff.Duration);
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

        foreach (var factor in effect.DamageFactors)
        {
            if (!target.IsAlive)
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
        IReadOnlyList<ItemUseEffectDefinition> effects)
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
                        hp.Value);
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
                        target.MaxHp * hpPercent.Value / 100);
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

    private void AdvanceBuffTimelines(BattleState state, BattleUnit unit)
    {
        foreach (var buff in unit.ActiveBuffs)
        {
            if (!buff.AdvanceTimeline())
            {
                continue;
            }

            ApplyPeriodicBuffEffect(state, unit, buff);
            buff.ConsumeRound();
            if (buff.IsExpired)
            {
                unit.InvalidateLocalBattleProjection();
            }
            TriggerHooks(state, HookTiming.AfterBuffRound, unit, context =>
            {
                context.Source = state.TryGetUnit(buff.SourceUnitId) ?? unit;
                context.Target = unit;
                context.Buff = buff;
            });
        }

        var expired = unit.RemoveExpiredBuffs();
        foreach (var buff in expired)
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
            amount).ActualAmount;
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
