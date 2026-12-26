using Game.Core.Abstractions;
using Game.Core.Affix;
using Game.Core.Definitions;
using Game.Core.Definitions.Skills;
using Game.Core.Model;
using Game.Core.Model.Character;
using Game.Core.Model.Skills;

namespace Game.Core.Battle;

// Optional lifetime boundary for rule state. Pure previews never enter a write scope.
public interface IBattleRuleWindows
{
    IDisposable? EnterAction();
    IDisposable? EnterHit();
}

public sealed partial class BattleEngine
{
    internal const int TimelineTicksPerRound = BattleBuffInstance.TimelineTicksPerRound;
    private const double ActionGaugeThreshold = 100d;
    private const int DefaultBattleExperienceTeam = 1;
    private static readonly GrowTemplateDefinition EmptyGrowTemplate = new()
    {
        Id = CharacterExperienceProgression.DefaultGrowTemplateId,
        Name = CharacterExperienceProgression.DefaultGrowTemplateId,
    };

    internal IBattleRuleWindows? RuleWindows { get; }
    internal Func<SkillInstance,int> TrainingLimit { get; }

    private readonly IBattleDamageCalculator _damageCalculator;
    private readonly BattleDamageResolver _damageResolver;
    private readonly BattleBuffResolver _battleBuffResolver;
    private readonly BattleEffectExecutor _effectExecutor;
    private readonly BattleSkillExecutor _skillExecutor;
    private readonly BattleGrowthResolver _growthResolver;
    private readonly BattleRecoveryResolver _recoveryResolver;
    private readonly BattleHookExecutor _hookExecutor;
    private readonly BattleHookRunner _hookRunner;
    private readonly ILegendSkillResolver _legendSkillResolver;
    private readonly Func<string, IReadOnlyList<LegendSkillDefinition>> _legendSkillsProvider;
    private readonly IRandomService _random;

    public BattleEngine(
        IBattleDamageCalculator? damageCalculator = null,
        BattleHookExecutor? hookExecutor = null,
        IRandomService? random = null,
        Func<string, BuffDefinition>? buffResolver = null,
        ILegendSkillResolver? legendSkillResolver = null,
        Func<string, IReadOnlyList<LegendSkillDefinition>>? legendSkillsProvider = null,
        Func<SkillInstance, int>? skillMaxLevelResolver = null,
        Func<CharacterInstance, GrowTemplateDefinition>? characterGrowTemplateResolver = null,
        Func<CharacterInstance, int>? characterMaxLevelResolver = null,
        Func<BattleUnit, bool>? battleExperienceEligibilityResolver = null,
        IBattleRuleWindows? ruleWindows = null)
    {
        RuleWindows = ruleWindows;
        _damageCalculator = damageCalculator ?? new BattleDamageCalculator();
        _damageResolver = new BattleDamageResolver(this);
        _effectExecutor = new BattleEffectExecutor(this);
        _skillExecutor = new BattleSkillExecutor(this, _effectExecutor);
        _hookExecutor = hookExecutor ?? new BattleHookExecutor();
        _hookExecutor.EffectExecutor = _effectExecutor;
        _legendSkillResolver = legendSkillResolver ?? new LegendSkillResolver();
        _legendSkillsProvider = legendSkillsProvider ?? EmptyLegendSkillProvider;
        _random = random ?? SharedRandomService.Instance;
        _hookRunner = new BattleHookRunner(this, _hookExecutor, _random);
        _battleBuffResolver = new BattleBuffResolver(
            (state, timing, unit, configure) => TriggerHooks(state, timing, unit, configure),
            _random,
            buffResolver ?? MissingBuffResolver);
        TrainingLimit = skillMaxLevelResolver ?? DefaultSkillMaxLevelResolver;
        _growthResolver = new BattleGrowthResolver(
            TrainingLimit,
            characterGrowTemplateResolver ?? DefaultCharacterGrowTemplateResolver,
            characterMaxLevelResolver ?? DefaultCharacterMaxLevelResolver,
            battleExperienceEligibilityResolver ?? DefaultBattleExperienceEligibilityResolver, _random);
        _recoveryResolver = new BattleRecoveryResolver(
            (state, timing, unit, configure) => TriggerHooks(state, timing, unit, configure));
    }

    internal BattleRecoveryResolver RecoveryResolver => _recoveryResolver;

    internal BattleBuffResolver BuffResolver => _battleBuffResolver;

    private static BattleCommandFailureReason? ValidateActingUnit(
        BattleState state,
        string unitId,
        bool requireMainActionAvailable)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(unitId);

        if (state.CommandsClosed) return BattleCommandFailureReason.BattleEnded;
        if (state.CurrentAction is null)
        {
            return BattleCommandFailureReason.NoUnitActing;
        }

        if (!string.Equals(state.CurrentAction.ActingUnitId, unitId, StringComparison.Ordinal))
        {
            return BattleCommandFailureReason.WrongActingUnit;
        }

        if (requireMainActionAvailable && state.CurrentAction.HasCommittedMainAction)
        {
            return BattleCommandFailureReason.MainActionCommitted;
        }

        return null;
    }

    private void EndActionCore(BattleState state, BattleUnit unit, bool committedMainAction)
    {
        var context = state.CurrentAction;
        if (context is null || context.ActingUnitId != unit.Id)
        {
            throw new InvalidOperationException($"Unit '{unit.Id}' is not acting.");
        }

        context.HasCommittedMainAction = committedMainAction;
        try
        {
            // A returning caster has its own gauge and status lifetime. Close the old action only.
            if (state.IsCastLifeCurrent) TriggerHooks(state, HookTiming.AfterActionEnd, unit);
            if (state.IsCastLifeCurrent)
            {
                var remainder = state.ControlRemainder(unit, ActionGaugeThreshold);
                AdvanceBuffTimelines(state, unit, "actionEnd");
                unit.ActionGauge = remainder ?? Math.Max(0, unit.ActionGauge - ActionGaugeThreshold);
            }
        }
        finally { state.CurrentAction = null; }

        AddMessage(state, new BattleFact(BattleFactKind.ActionEnded, unit.Id));
    }

    private static void UpdateFacingByMovement(BattleUnit unit, List<GridPosition> path)
    {
        if (path.Count == 0)
        {
            return;
        }

        UpdateFacingByTarget(unit, path[^1]);
    }

    private static void UpdateFacingByTarget(BattleUnit unit, GridPosition target)
    {
        if (target.X < unit.Position.X)
        {
            unit.Facing = BattleFacing.Left;
        }
        else if (target.X > unit.Position.X)
        {
            unit.Facing = BattleFacing.Right;
        }
    }

    internal static void AddMessage(BattleState state, BattleMessage message) => state.AddMessage(message);

    internal IRandomService RandomService => _random;

    private sealed class SharedRandomService : IRandomService
    {
        public static SharedRandomService Instance { get; } = new();

        public double NextDouble() => System.Random.Shared.NextDouble();

        public int NextInt(int minInclusive, int maxExclusive) => System.Random.Shared.Next(minInclusive, maxExclusive);
    }

    private static BuffDefinition MissingBuffResolver(string buffId) =>
        throw new InvalidOperationException($"Battle engine cannot resolve buff '{buffId}'.");

    private IReadOnlyList<LegendSkillDefinition> AllowedLegends(BattleUnit unit, SkillInstance skill)
    {
        var choices = _legendSkillsProvider(skill.Id);
        if (!unit.HasFieldModifiers || choices.Count == 0) return choices;
        return choices.Where(x => !unit.FieldDisables(x.Id, skill.SourceSkillId)).ToArray();
    }

    private static IReadOnlyList<LegendSkillDefinition> EmptyLegendSkillProvider(string startSkillId) => [];

    private static GrowTemplateDefinition DefaultCharacterGrowTemplateResolver(CharacterInstance _) => EmptyGrowTemplate;

    private static int DefaultCharacterMaxLevelResolver(CharacterInstance _) => CharacterLevelProgression.DefaultMaxLevel;

    private static bool DefaultBattleExperienceEligibilityResolver(BattleUnit unit) => unit.Team == DefaultBattleExperienceTeam;

    private static int DefaultSkillMaxLevelResolver(SkillInstance skill) =>
        skill switch
        {
            FormSkillInstance formSkill => DefaultSkillMaxLevelResolver(formSkill.Parent),
            LegendSkillInstance legendSkill => DefaultSkillMaxLevelResolver(legendSkill.Parent),
            ExternalSkillInstance or InternalSkillInstance => SkillExperienceProgression.DefaultMaxLevel,
            _ => skill.Level,
        };
}
