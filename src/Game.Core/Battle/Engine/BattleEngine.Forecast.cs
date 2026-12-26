using Game.Core.Abstractions;
using Game.Core.Model;
using Game.Core.Model.Skills;

namespace Game.Core.Battle;

// Contains values only. No live unit, action, skill, random source or lease escapes.
public sealed record ProjectedBuff(string Id, string Source, int Level, int Turns);
public sealed record ProjectedUnit(string Id, int Team, GridPosition Position, int Hp, int Mp,
    long Generation, bool Alive, IReadOnlyList<ProjectedBuff> Buffs, IReadOnlyDictionary<string, int> Uses);
public sealed record CastForecast(string? Unavailable, BattleCommandFailureReason? Failure,
    IReadOnlyList<ProjectedUnit> Units, IReadOnlyList<BattleFact> Facts,
    IReadOnlyList<SkillPaymentDecision> Payments, int Cooldown, bool RagePending)
{
    public bool Resolved => Unavailable == null && Failure == null;
    internal static CastForecast Unknown(string reason) => new(reason, null, [], [], [], 0, false);
}

// Event windows, including nested hit fields, are owned by the current session.
public interface IForecastWindows
{
    IBattleEventWindows? ForkForForecast();
}

internal sealed class ForecastBoundary(string reason) : Exception(reason);

// Probability already handles 0 and 1. Any genuine draw makes the result uncertain.
internal sealed class ForecastRandom : IRandomService
{
    public double NextDouble() => throw new ForecastBoundary("random");
    public int NextInt(int minInclusive, int maxExclusive) => throw new ForecastBoundary("random");
}

public sealed partial class BattleState
{
    internal bool IsForecast { get; private init; }
    private HashSet<BattleUnit>? _pendingRage;
    internal bool RagePending => _pendingRage?.Count > 0;
    internal void DeferRage(BattleUnit unit) => (_pendingRage ??= []).Add(unit);

    internal void RequireKnownRage(BattleUnit unit)
    {
        if (_pendingRage?.Contains(unit) == true) throw new ForecastBoundary("rage");
    }
    internal int ProjectedCooldown { get; set; }

    internal BattleState ForecastField(BattleUnit source, GridPosition position, int cooldown)
    {
        var copy = new BattleState(Grid, Units.Select(u => u.ForecastCopy(u == source ? position : u.Position)), RuleSettings)
        {
            IsForecast = true, HasStarted = HasStarted, Tick = Tick, ActionSerial = ActionSerial,
            _fallSequence = _fallSequence, _fallen = _fallen?.ToList(), _retiring = _retiring == null ? null : [.. _retiring],
            _effectSequence = _effectSequence, _chainNode = _chainNode, _nextHit = _nextHit, _nextEvent = _nextEvent,
            ProjectedCooldown = cooldown
        };
        copy.Field = Field?.Copy();
        ScopedEffects.CopyTo(copy);
        copy.CurrentAction = new BattleActionContext(copy.GetUnit(source.Id));
        return copy;
    }
}

public sealed partial class BattleEngine
{
    // Forecast an active action, after movement and before growth and action-end processing.
    public CastForecast PreviewCast(BattleState state, string unitId, SkillInstance skill, GridPosition center)
    {
        ArgumentNullException.ThrowIfNull(state);
        ArgumentNullException.ThrowIfNull(skill);
        if (!state.RuleSettings.EnableGuardRules) return CastForecast.Unknown("disabled");
        if (_damageCalculator is not BattleDamageCalculator) return CastForecast.Unknown("calculator");
        if (ValidateActingUnit(state, unitId, true) is { } failure)
            return new(null, failure, [], [], [], 0, false);
        if (_legendSkillResolver is not LegendSkillResolver resolver ||
            resolver.Preview(AllowedLegends(state.GetUnit(unitId), skill), skill).Count != 0)
            return CastForecast.Unknown("legend");
        var actor = state.GetUnit(unitId);
        return Forecast(state, actor, skill, actor.Position, center, RuleWindows);
    }

    internal static CastForecast Forecast(BattleState state, BattleUnit actor, SkillInstance skill,
        GridPosition position, GridPosition center, IBattleRuleWindows? windows)
    {
        if (!state.RuleSettings.EnableGuardRules) return CastForecast.Unknown("disabled");
        if (skill is SpecialSkillInstance || skill.Loan != null) return CastForecast.Unknown("skill");
        if (state.CastSource != null || state.RunningHooks.Count != 0 || state.CurrentExecutionScope != null ||
            state.Chain != null || !actor.IsAlive || !state.Grid.IsWalkable(position) ||
            state.IsOccupied(position, actor.Id)) return CastForecast.Unknown("busy");
        var fields = (windows as IForecastWindows)?.ForkForForecast();
        if (windows is IBattleEventWindows && fields == null) return CastForecast.Unknown("window");
        try
        {
            var field = state.ForecastField(actor, position, skill.CurrentCooldown);
            var random = new ForecastRandom();
            var engine = new BattleEngine(new BattleDamageCalculator(random), random: random, ruleWindows: fields);
            var command = engine.CastSkill(field, actor.Id, skill, center);
            if (!command.Success) return new(null, command.Failure!.Reason, [], [], [], skill.CurrentCooldown, false);
            var units = field.Units.Select(u => new ProjectedUnit(u.Id, u.Team, u.Position, u.Hp, u.Mp,
                u.LifeGeneration, u.IsAlive, u.ActiveBuffs.Select(b => new ProjectedBuff(b.Definition.Id,
                    b.SourceUnitId, b.Level, b.RemainingTurns)).ToArray(), new Dictionary<string, int>(u.AbilityUsageCounts))).ToArray();
            return new(null, null, units, command.Messages.OfType<BattleFact>().ToArray(),
                command.Messages.OfType<BattleTrace>().Select(t => t.Payment).OfType<SkillPaymentDecision>().ToArray(),
                field.ProjectedCooldown, field.RagePending);
        }
        catch (ForecastBoundary stop) { return CastForecast.Unknown(stop.Message); }
    }
}
