using Game.Core.Abstractions;
using Game.Core.Affix;
using Game.Core.Definitions;

namespace Game.Core.Battle;

internal sealed class BattleBuffResolver(
    BattleHookTrigger triggerHooks,
    IRandomService random,
    Func<string, BuffDefinition> definitionResolver)
{
    public BuffDefinition Resolve(ApplyBuffBattleEffectDefinition effect) =>
        effect.Buff ?? definitionResolver(effect.BuffId);

    public BuffDefinition Resolve(string buffId) => definitionResolver(buffId);

    public bool Apply(
        BattleState state,
        BattleUnit source,
        BattleUnit target,
        BuffDefinition definition,
        int level,
        int duration,
        HookTiming? timing = null,
        string? mode = null) =>
        Apply(state, source, target, definition, level, duration, out _, timing, mode);

    internal bool Apply(BattleState state, BattleUnit source, BattleUnit target, BuffDefinition definition,
        int level, int duration, out int gainedLevels, HookTiming? timing = null, string? mode = null,
        BattleHookContext? guard = null)
    {
        gainedLevels = 0;
        if (target.HasFallen) return false;
        var rules = definition.BuffRules;
        if (rules == null)
        {
            var applied = ApplyLegacy(state, source, target, definition, level, duration, timing);
            if (applied) gainedLevels = level;
            return applied;
        }

        bool Reject(string reason)
        {
            var current = target.MatchingBuff(definition, source.Id);
            state.AddMessage(new BattleFact(reason == "resisted" ? BattleFactKind.BuffResisted :
                BattleFactKind.BuffUnchanged, target.Id, timing, detail: definition.Id)
            {
                BuffChange = new(reason, source.Id, current?.SourceUnitId, level, duration,
                    current?.Level ?? 0, current?.RemainingTurns ?? 0)
            });
            return false;
        }

        var key = (target, definition.Id, rules.PerSource ? source.Id : null);
        var pending = state.ApplyingBuffs ??= [];
        if (!pending.Add(key)) return Reject("reentrant");
        try
        {
            if (rules.Blocked(source, target) is { } reason) return Reject(reason);
            if (definition.IsDebuff && target.HasBuff(BattleContentIds.HolyWar)) return Reject("immune");
            if (definition.IsDebuff && !rules.IgnoreResistance && RollDebuffResistance(target))
                return Reject("resisted");

            var request = new BattleBuffInstance(definition, level, duration, source.Id, state.ActionSerial);
            var check = triggerHooks(state, HookTiming.BeforeBuffApplied, source, context =>
            {
                context.Source = source;
                context.Target = target;
                context.Buff = request;
            });
            if (check.Cancel) return Reject("cancelled");
            if (rules.Blocked(source, target) is { } blocked) return Reject(blocked);
            if (definition.IsDebuff && target.HasBuff(BattleContentIds.HolyWar)) return Reject("immune");
            if (guard != null)
            {
                // BeforeBuffApplied can change the provider, recipient, available MP or slot.
                // Recheck without rolling again; a rejected grant cannot pay or win the window.
                if (guard.ActiveGuard is not { } entry || !BattleHookRunner.IsCurrent(guard, entry) ||
                    entry.Hook.Effects is not [LethalGuardEffect effect] ||
                    !DefeatResolver.Eligible(guard, effect) ||
                    target.Hp != guard.PreHitHp || target.MaxHp != guard.PreHitMaxHp ||
                    !state.IsCastSourceCurrent()) return Reject("withdrawn");
                if (request.Level > rules.MaxLevel || request.RemainingTurns > rules.MaxDuration)
                    return Reject("capped");
                if (entry.Hook.EventRule?.Write is { } write && !guard.CanCommitGuardField(write))
                    return Reject("invalidField");
            }
            var applied = target.CommitBuff(request, mode, out var previous, out var plan);
            if (applied == null) return Reject(plan.Result);
            gainedLevels = Math.Max(0, applied.Level - (previous?.Level ?? 0));
            state.AddMessage(new BattleFact(BattleFactKind.BuffApplied, target.Id, timing, detail: definition.Id)
            {
                BuffChange = new(plan.Result, source.Id, applied.SourceUnitId, level, duration,
                    applied.Level, applied.RemainingTurns)
            });
            if (plan.Result == "replaced")
                NotifyRemoved(state, source, target, previous!, timing, "replaced");
            if (guard != null) guard.GrantedProtection = applied;
            else if (previous == null) NotifyApplied(state, source, target, applied);
            return true;
        }
        finally { pending.Remove(key); }
    }

    internal void NotifyApplied(BattleState state, BattleUnit source, BattleUnit target, BattleBuffInstance applied) =>
        triggerHooks(state, HookTiming.OnBuffApplied, target, context =>
        {
            context.Source = source;
            context.Target = target;
            context.Buff = applied;
        });

    private bool ApplyLegacy(BattleState state, BattleUnit source, BattleUnit target, BuffDefinition definition,
        int level, int duration, HookTiming? timing)
    {
        if (definition.IsDebuff && target.HasBuff(BattleContentIds.HolyWar))
        {
            return false;
        }

        if (definition.IsDebuff && RollDebuffResistance(target))
        {
            state.AddMessage(new BattleFact(BattleFactKind.BuffResisted, target.Id, timing, detail: definition.Id));
            return false;
        }

        var instance = new BattleBuffInstance(definition, level, duration, source.Id, state.ActionSerial);
        var hookContext = triggerHooks(state, HookTiming.BeforeBuffApplied, source, context =>
        {
            context.Source = source;
            context.Target = target;
            context.Buff = instance;
        });
        if (hookContext.Cancel)
        {
            return false;
        }

        if (!target.TryApplyBuff(instance))
        {
            return false;
        }

        state.AddMessage(new BattleFact(BattleFactKind.BuffApplied, target.Id, timing, detail: definition.Id));
        triggerHooks(state, HookTiming.OnBuffApplied, target, context =>
        {
            context.Source = source;
            context.Target = target;
            context.Buff = instance;
        });
        return true;
    }

    public IReadOnlyList<BattleBuffInstance> Remove(
        BattleState state,
        BattleUnit source,
        BattleUnit target,
        Func<BattleBuffInstance, bool> predicate,
        HookTiming? timing = null,
        DispelFilter? filter = null,
        string reason = "dispelled")
    {
        var matches = reason == "dispelled"
            ? DispelFilter.Select(target, source, predicate, filter).ToArray()
            : target.ActiveBuffs.Where(predicate).ToArray();
        if (matches.Length == 0) return [];
        var removedBuffs = target.RemoveBuffs(buff => matches.Contains(buff));
        foreach (var removedBuff in removedBuffs)
        {
            NotifyRemoved(state, source, target, removedBuff, timing, reason);
        }

        return removedBuffs;
    }

    public BattleBuffReductionEvent? Reduce(
        BattleState state,
        BattleUnit source,
        BattleUnit target,
        string buffId,
        int levelReduction,
        int durationReduction,
        HookTiming? timing = null,
        BattleBuffInstance? exact = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(buffId);
        ArgumentOutOfRangeException.ThrowIfNegative(levelReduction);
        ArgumentOutOfRangeException.ThrowIfNegative(durationReduction);
        if (levelReduction == 0 && durationReduction == 0)
        {
            throw new ArgumentException("At least one buff reduction must be positive.");
        }

        var buff = exact ?? target.TryGetBuff(buffId);
        if (buff == null || buff.Definition.Id != buffId || buff.IsExpired || !target.Buffs.Contains(buff))
        {
            return null;
        }

        var remainingLevel = Math.Max(0, buff.Level - levelReduction);
        var remainingDuration = Math.Max(0, buff.RemainingTurns - durationReduction);
        var reduction = new BattleBuffReductionEvent(
            buff.Definition.Id,
            buff.Level - remainingLevel,
            buff.RemainingTurns - remainingDuration,
            remainingLevel,
            remainingDuration);

        if (remainingLevel == 0 || remainingDuration == 0)
        {
            if (!target.RemoveBuff(buff))
            {
                throw new InvalidOperationException($"Buff '{buff.Definition.Id}' is no longer attached to unit '{target.Id}'.");
            }

            NotifyRemoved(state, source, target, buff, timing, "depleted");
            return reduction;
        }

        buff.Reduce(levelReduction, durationReduction);
        target.InvalidateLocalBattleProjection();
        target.ClampResourcesToLimits();
        state.AddMessage(new BattleFact(
            BattleFactKind.BuffReduced,
            target.Id,
            timing,
            detail: buff.Definition.Id,
            buffReduction: reduction)
        {
            BuffChange = buff.Definition.BuffRules == null ? null :
                new("reduced", source.Id, buff.SourceUnitId, levelReduction, durationReduction,
                    remainingLevel, remainingDuration)
        });
        return reduction;
    }

    public void NotifyRemoved(
        BattleState state,
        BattleUnit source,
        BattleUnit target,
        BattleBuffInstance removedBuff,
        HookTiming? timing = null,
        string reason = "expired")
    {
        state.AddMessage(new BattleFact(
            BattleFactKind.BuffRemoved,
            target.Id,
            timing,
            detail: removedBuff.Definition.Id)
        {
            BuffChange = removedBuff.Definition.BuffRules == null ? null :
                new(reason, source.Id, removedBuff.SourceUnitId, 0, 0, 0, 0)
        });

        triggerHooks(state, HookTiming.OnBuffRemoved, target, context =>
        {
            context.Source = source;
            context.Target = target;
            context.Buff = removedBuff;
            context.RemovalReason = reason;
        });
    }

    private bool RollDebuffResistance(BattleUnit target)
    {
        var resistance = Math.Clamp(target.GetStat(Game.Core.Model.StatType.AntiDebuff), 0d, 1d);
        return Probability.RollChance(random, resistance);
    }
}
