using Game.Core.Abstractions;
using Game.Core.Affix;

namespace Game.Core.Battle;

internal delegate BattleHookContext BattleHookTrigger(
    BattleState state,
    HookTiming timing,
    BattleUnit unit,
    Action<BattleHookContext>? configure = null);

internal readonly record struct HookAttempt(BattleUnit Owner, HookTiming Timing, AffixOrigin? Origin,
    BattleUnit? Provider, long Source, string Key, bool Preview);

// The two source passes share an event. Nested hits receive their own snapshot.
internal sealed class HookWindow(IReadOnlyList<ActiveHookEntry> entries)
{
    internal IReadOnlyList<ActiveHookEntry> Entries { get; } = entries;
    internal HashSet<HookAttempt>? Attempted;
    internal HashSet<string>? Winners;
    internal long? Sequence;
}

internal sealed class BattleHookRunner(
    BattleEngine engine,
    BattleHookExecutor executor,
    IRandomService random)
{
    public BattleHookContext Run(
        BattleState state,
        HookTiming timing,
        BattleUnit unit,
        Action<BattleHookContext>? configure = null,
        BattleHookExecutionMode executionMode = BattleHookExecutionMode.Execute,
        bool recordEvents = true,
        Func<HookAffix, bool>? hookFilter = null,
        HookWindow? window = null)
    {
        var context = new BattleHookContext(engine, state, timing, unit, random, executionMode);
        configure?.Invoke(context);
        context.BindHit();

        RunHooks(
            context,
            (window?.Entries ?? state.ProjectionResolver.GetHooks(unit, timing))
                .Where(entry => MatchesFilter(entry.Hook) && IsEligible(unit, entry))
                .OrderByDescending(static entry => entry.Hook.Priority)
                .ThenBy(static entry => entry.Origin.LayerOrder)
                .ThenBy(entry => entry.Provider is null ? int.MaxValue : FindUnitOrder(state, entry.Provider))
                .ThenBy(static entry => entry.SourceSequence)
                .ThenBy(static entry => entry.AffixOrder)
                .ToList(),
            recordEvents, window);

        return context;

        bool MatchesFilter(HookAffix hook) => hookFilter is null || hookFilter(hook);
    }

    private static bool IsEligible(BattleUnit unit, ActiveHookEntry entry) =>
        entry.Hook.EventRule?.LearnedOnly != true ||
        entry.Origin is CharacterAffixOrigin { ProviderKind: ProviderKind.Talent } talent &&
        unit.Character.HasTalent(talent.SourceId);

    internal static bool IsCurrent(BattleHookContext context, ActiveHookEntry entry) =>
        context.State.ProjectionResolver.GetHooks(context.Unit, context.Timing).Any(current =>
            ReferenceEquals(current.Hook, entry.Hook) && current.Origin == entry.Origin &&
            ReferenceEquals(current.Provider, entry.Provider) && current.AffixOrder == entry.AffixOrder &&
            ReferenceEquals(current.BuffInstance, entry.BuffInstance) && IsEligible(context.Unit, current) &&
            current.SourceSequence == entry.SourceSequence);

    private void RunHooks(
        BattleHookContext context,
        List<ActiveHookEntry> entries,
        bool recordEvents, HookWindow? window)
    {
        if (entries.Count == 0)
        {
            return;
        }

        if (recordEvents)
        {
            context.State.AddMessage(new BattleTrace(
                BattleTraceKind.HooksTriggered,
                context.Unit.Id,
                context.Timing,
                BuildHookLabels(entries),
                context.State.CurrentExecutionScope));
        }

        var fields = engine.RuleWindows as IBattleEventWindows;
        long generation = context.Unit.LifeGeneration;
        foreach (var entry in entries)
        {
            if (context.Unit.LifeGeneration != generation || !context.IsHitCurrent) break;
            if (entry.BuffInstance is { Definition.BuffRules: not null } current &&
                (current.IsExpired || !context.Unit.Buffs.Contains(current) ||
                 context.Timing == HookTiming.AfterBuffRound && !ReferenceEquals(current, context.Buff)))
                continue;
            if (entry.Hook.Effects is [LethalGuardEffect or MarkDefeatEffect or ReviveEffect] &&
                (!context.State.RuleSettings.EnableDefeatRules || !IsCurrent(context, entry))) continue;
            if (entry.Hook.Effects is [SettlementEffect flow] &&
                (!flow.Allowed(context) || !IsCurrent(context, entry))) continue;
            // A bypassed reduction cannot attempt a window, commit its fallback or win a group.
            if (context.Timing == HookTiming.BeforeDamageApplied &&
                !context.DamageSpec.Allows(BattleDamageResponse.Reduce) &&
                entry.Hook.Effects.Count != 0 &&
                entry.Hook.Effects.All(e => e is InterceptHpEffect or ModifyDamageBattleHookEffectDefinition))
                continue;
            var rule = entry.Hook.EventRule;
            if (context.State.IsForecast && fields == null && rule is ({ Test: not null } or { Write: not null }))
                throw new ForecastBoundary("window");
            bool managed = rule != null || entry.Hook.WindowKey != null || entry.Hook.ExclusiveGroup != null ||
                entry.Hook.Continuation?.Limit != null;
            var prevented = context.IsDefeatPrevented &&
                (context.IsLethalWindow || entry.Hook.Effects is [LethalGuardEffect]);
            if (context.State.Chain != null && context.State.AtEffectLimit)
            {
                window ??= new HookWindow(entries);
                if (recordEvents && !context.IsPreview) window.Sequence ??= context.State.NextEvent();
                Trace(entry, "depth");
                continue;
            }
            if (!managed)
            {
                if (!prevented) ExecuteEntry(context, entry);
                continue;
            }

            window ??= new HookWindow(entries);
            if (recordEvents && !context.IsPreview) window.Sequence ??= context.State.NextEvent();
            if (prevented) { Trace(entry, "prevented"); continue; }
            if (rule != null && fields is { IsCurrent: false }) { Trace(entry, "expired"); continue; }
            var group = entry.Hook.ExclusiveGroup;
            var once = entry.Hook.WindowKey;
            var counter = entry.Hook.Continuation is { Limit: not null } limited ? limited.Counter : null;
            var running = context.State.RunningHooks;
            var groupKey = new HookAttempt(context.Unit, context.Timing, null, null, 0, group ?? "", context.IsPreview);
            var sourceKey = rule?.Once == "owner"
                ? new HookAttempt(context.Unit, context.Timing, null, null, -2, once ?? "", context.IsPreview)
                : new HookAttempt(context.Unit, context.Timing, entry.Origin, entry.Provider,
                    entry.SourceSequence, once ?? "", context.IsPreview);
            var budgetKey = new HookAttempt(context.Unit, default, null, null, -1, counter ?? "", context.IsPreview);
            if (counter != null && running.Contains(budgetKey)) { Trace(entry, "reentrant"); continue; }
            if (group != null && window.Winners?.Contains(group) == true) { Trace(entry, "excluded"); continue; }
            if (group != null && running.Contains(groupKey) || once != null && running.Contains(sourceKey))
            {
                Trace(entry, "reentrant");
                continue;
            }

            // Preserve the original order and identity, but never run a withdrawn source or its replacement.
            if (!IsCurrent(context, entry))
            {
                Trace(entry, "removed");
                continue;
            }
            if (rule?.Write is { } write && (fields == null || !fields.TryRead(write.Key, true, out _)))
            { Trace(entry, "closed"); continue; }
            if (rule?.Test is { } test)
            {
                if (fields == null || !fields.TryRead(test.Key, false, out var value)) { Trace(entry, "closed"); continue; }
                if (!test.Matches(value)) { Trace(entry, "condition"); continue; }
            }
            if (rule?.Chain != null && !context.State.IsCastSourceCurrent()) { Trace(entry, "withdrawn"); continue; }
            if (once != null && !(window.Attempted ??= []).Add(sourceKey)) { Trace(entry, "duplicate"); continue; }
            if (rule?.Chain is { } chain)
            {
                if (context.IsPreview) throw new InvalidOperationException("Cannot preview an effect chain.");
                if (BattleEffectChain.Enter(context, entry, sourceKey, chain) is { } reason)
                {
                    Trace(entry, reason);
                    continue;
                }
            }
            if (counter != null) running.Add(budgetKey);
            if (once != null) running.Add(sourceKey);
            if (group != null) running.Add(groupKey);
            try
            {
                if (rule != null && recordEvents && !context.IsPreview) context.WindowDraws = [];
                var succeeded = ExecuteEntry(context, entry);
                if (context.Chain?.Stop is { } stop) { Trace(entry, stop); continue; }
                if (succeeded && rule?.Write is { } change)
                {
                    // Read the latest value after child effects, never a stale pre-effect sum.
                    if (!fields!.TryRead(change.Key, true, out var before)) { Trace(entry, "expired"); continue; }
                    fields.Write(change.Key, change.Result(before));
                }
                if (succeeded && context.Chain != null) BattleHookExecutor.CommitChain(context, entry.Hook);
                if (succeeded && group != null) (window.Winners ??= new(StringComparer.Ordinal)).Add(group);
                Trace(entry, succeeded ? "accepted" : "miss");
            }
            finally
            {
                context.Chain?.Leave();
                context.WindowDraws = null;
                context.Branch = null;
                if (counter != null) running.Remove(budgetKey);
                if (once != null) running.Remove(sourceKey);
                if (group != null) running.Remove(groupKey);
            }
        }

        void Trace(ActiveHookEntry entry, string result)
        {
            if (!recordEvents || context.IsPreview) return;
            context.State.AddMessage(new BattleTrace(BattleTraceKind.HookDecision, context.Unit.Id, context.Timing,
                [result, entry.Hook.WindowKey ?? "", entry.Hook.ExclusiveGroup ?? "", entry.Origin.ToString(),
                    entry.Provider?.Id ?? "", $"{entry.SourceSequence}:{entry.AffixOrder}"],
                context.State.CurrentExecutionScope)
            {
                Window = window?.Sequence is { } sequence ? new BattleWindowDecision(sequence,
                    context.State.CurrentAction == null ? null : context.State.ActionSerial,
                    context.State.HitNumber, context.State.ParentHit, entry.Hook.Priority,
                    context.Source?.Id, context.Target?.Id, context.WindowDraws?.ToArray() ?? [])
                {
                    Branch = context.Branch,
                    Chain = entry.Hook.EventRule?.Chain == null ? null : BattleEffectChain.Describe(context, entry),
                } : null,
            });
        }
    }

    private bool ExecuteEntry(BattleHookContext context, ActiveHookEntry entry)
    {
        var previousBuff = context.Buff;
        var previousProvider = context.Provider;
        try
        {
            context.Provider = entry.Provider;
            if (entry.Hook.Effects is [LethalGuardEffect { RequiredBuff: not null }])
                context.ActiveGuard = entry;
            if (entry.Origin is BuffAffixOrigin { Instance: { } instance })
            {
                // Buff application and removal describe the incoming/outgoing buff, not the observer.
                if (context.Timing is not (HookTiming.BeforeBuffApplied or HookTiming.OnBuffApplied or HookTiming.OnBuffRemoved))
                    context.Buff = instance;
            }
            else if (entry.Origin is BuffAffixOrigin buffOrigin)
                context.Buff = context.Unit.Buffs.FirstOrDefault(buff =>
                    buff.Definition.Id == buffOrigin.BuffId &&
                    buff.AppliedAtActionSerial == buffOrigin.AppliedAtActionSerial);
            return executor.TryExecute(context, entry.Hook);
        }
        finally
        {
            context.ActiveGuard = null;
            context.Buff = previousBuff;
            context.Provider = previousProvider;
        }
    }

    private static List<string> BuildHookLabels(List<ActiveHookEntry> hooks) =>
        hooks.Select(entry => entry.Hook.Effects.Count == 0
            ? entry.Hook.Timing.ToString()
            : $"{entry.Hook.Timing}:{string.Join('+', entry.Hook.Effects.Select(static effect => effect.GetType().Name
                .Replace("BattleHookEffectDefinition", string.Empty, StringComparison.Ordinal)
                .Replace("BattleEffectDefinition", string.Empty, StringComparison.Ordinal)))}")
            .ToList();

    private static int FindUnitOrder(BattleState state, BattleUnit unit)
    {
        for (var index = 0; index < state.Units.Count; index++)
            if (ReferenceEquals(state.Units[index], unit)) return index;
        return int.MaxValue;
    }
}
