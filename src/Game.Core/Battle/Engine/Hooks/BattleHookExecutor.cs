using Game.Core;
using Game.Core.Affix;

namespace Game.Core.Battle;

public sealed class BattleHookExecutor
{
    internal BattleEffectExecutor? EffectExecutor { get; set; }

    public void Execute(BattleHookContext context, HookAffix hook) => TryExecute(context, hook);

    internal bool TryExecute(BattleHookContext context, HookAffix hook)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(hook);

        if (hook.Timing != context.Timing)
        {
            throw new InvalidOperationException(
                $"Hook timing '{hook.Timing}' does not match context timing '{context.Timing}'.");
        }

        if (context.IsPreview)
            BattleHookPreviewPolicy.EnsureSafe(hook);
        string? countKey = null;
        if (hook.Continuation is { Limit: not null } limited)
        {
            countKey = limited.UsageKey();
            if (limited.RemainingUses(context.Unit) == 0) return false;
        }
        var chain = context.Chain;
        if (hook.EventRule?.Chain != null && chain == null)
            throw new InvalidOperationException("A chained effect requires an active hook window.");
        if (hook.Effects is [LethalGuardEffect guard] && !DefeatResolver.Eligible(context, guard))
            return false;
        if (hook.Conditions.Any(condition => !BattleHookEvaluator.Evaluate(context, condition)))
        {
            return false;
        }

        if (hook.EventRule?.UnlessBuff is { } absent && context.Unit.HasBuff(absent)) return false;

        if (hook.Continuation is { } branch)
        {
            branch.Validate(hook);
            if (context.IsDefeatPrevented && context.IsLethalWindow) return false;
            var (actual, targets) = Apply(hook.Effects[0], "main");
            if (chain?.IsCurrent() == false) return false;
            if (context.IsLethalWindow)
                actual = context.IsDefeatPrevented ? 1 : 0;
            var success = actual >= branch.Minimum;
            if (success && chain == null && countKey != null)
                BattleResourceResolver.RecordAbilityUsage(context.State, context.Unit, hook.Timing, countKey);
            bool zero = actual == 0 && branch.OnZero != null;
            var nextEffects = success ? branch.OnSuccess : zero ? branch.OnZero! : branch.OnMiss;
            if (context.WindowDraws != null)
                context.Branch = new BattleBranchDecision(actual, branch.Minimum,
                    success ? "success" : zero ? "zero" : "miss", targets.Select(unit => unit.Id).ToArray());
            foreach (var next in nextEffects)
            {
                if (!context.IsHitCurrent) break;
                Apply(next, success ? "success" : zero ? "zero" : "miss");
                if (chain?.IsCurrent() == false) return false;
            }
            if (!success) return false;
        }
        else
        {
            foreach (var effect in hook.Effects)
            {
                if (!context.IsHitCurrent || context.IsDefeatPrevented && context.IsLethalWindow) break;
                Apply(effect, "list");
                if (chain?.IsCurrent() == false) return false;
            }
        }

        (long Delivered, IReadOnlyList<BattleUnit> Targets) Apply(BattleEffectDefinition effect, string stage)
        {
            if (!BattleEffectTimingPolicy.Supports(context.Timing, effect))
            {
                throw new InvalidOperationException(
                    $"Effect '{effect.GetType().Name}' cannot execute at timing '{context.Timing}'.");
            }

            using var effectScope = context.State.EnterEffect($"hook:{hook.Timing}:{effect.GetType().Name}");
            var result = (EffectExecutor ?? throw new InvalidOperationException(
                "Battle hook executor is not attached to a battle engine."))
                .ExecuteHook(context, effect);
            chain?.Record(stage, result.Delivered, result.Targets);
            return result;
        }

        if (hook.Effects is [LethalGuardEffect { Continue: true }]) return false;
        if (context.IsLethalWindow && !context.IsDefeatPrevented &&
            (hook.Effects is [LethalGuardEffect or MarkDefeatEffect] || hook.EventRule != null || hook.Conditions.Any(static condition => condition is
                BattleConditionGroup or BattleUnitCountCondition or BattleSuccessCountCondition)))
            return false;
        if (chain == null) RequestFeedback(context, hook);
        return !context.IsLethalWindow || context.IsDefeatPrevented;
    }

    // The runner still holds the shared counter lock here. A failed window write must not spend a use.
    internal static void CommitChain(BattleHookContext context, HookAffix hook)
    {
        if (hook.Continuation is { Limit: not null } limited)
            BattleResourceResolver.RecordAbilityUsage(context.State, context.Unit, hook.Timing,
                limited.UsageKey());
        RequestFeedback(context, hook);
    }

    private static void RequestFeedback(BattleHookContext context, HookAffix hook)
    {
        TryRequestFloatText(context, hook.FloatText);
        TryRequestSpeech(context, hook.Speech);
    }

    private static void TryRequestFloatText(BattleHookContext context, BattleFloatTextDefinition? floatText)
    {
        if (floatText is null)
        {
            return;
        }

        var target = floatText.Target switch
        {
            BattleFloatTextTarget.Owner => context.Unit,
            BattleFloatTextTarget.Source => context.Source,
            BattleFloatTextTarget.Target => context.Target,
            _ => throw new ArgumentOutOfRangeException(nameof(floatText), floatText.Target, null),
        };
        var text = BattleCueTextFormatter.Format(floatText.Text, context.Unit, context.Source, context.Target);
        if (target is not null && !string.IsNullOrWhiteSpace(text))
        {
            context.RequestFloatText(target, text, floatText.Style);
        }
    }

    private static void TryRequestSpeech(BattleHookContext context, BattleSpeechDefinition? speech)
    {
        if (speech is null)
        {
            return;
        }

        var speaker = ResolveSpeaker(context, speech.Speaker);
        var line = BattleSpeechRuntime.TryPickLine(speech, context.Random);
        line = BattleCueTextFormatter.Format(line, context.Unit, context.Source, context.Target);
        BattleSpeechRuntime.TryEmit(context.State, speaker, line, context.Timing);
    }

    private static BattleUnit? ResolveSpeaker(BattleHookContext context, BattleSpeechSpeaker speaker) =>
        speaker switch
        {
            BattleSpeechSpeaker.Owner => context.Unit,
            BattleSpeechSpeaker.Source => context.Source,
            BattleSpeechSpeaker.Target => context.Target,
            _ => throw new ArgumentOutOfRangeException(nameof(speaker), speaker, null),
        };
}
