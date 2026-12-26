using Game.Core.Definitions;
using Game.Core.Model;
using Game.Core.Model.Skills;

namespace Game.Core.Battle;

public sealed partial class BattleState
{
    private readonly List<BattleUnit> _units;
    private List<BattleMessage>? _commandMessages;
    private int _commandDepth;
    internal const int MaxEffectDepth = 64;
    internal bool AtEffectLimit => _effectDepth >= MaxEffectDepth;
    private int _effectDepth;
    private long _chainNode;
    internal long NextChainNode() => ++_chainNode;
    internal BattleEffectChain? Chain { get; set; }
    internal BattleCastSource? CastSource { get; private set; }
    private SkillInstance? _castSkill;
    private BattleUnit? _caster;
    private long _castGeneration;
    internal bool IsCastLifeCurrent => _caster == null || _caster.LifeGeneration == _castGeneration;

    internal GridPosition? CastCenter { get; private set; }

    internal IDisposable EnterCast(BattleUnit caster, SkillInstance selected, BattleCastSource source, GridPosition? center = null)
    {
        var frame = new CastFrame(this, _castSkill, CastSource, CastCenter, _caster, _castGeneration);
        _caster = caster;
        _castGeneration = caster.LifeGeneration;
        CastCenter = center;
        _castSkill = selected;
        CastSource = source;
        return frame;
    }

    internal bool IsCastSourceCurrent() => _castSkill == null ||
        IsCastLifeCurrent && _castSkill.IsActive && BattleEngine.HasSkillSource(_castSkill);

    private sealed class CastFrame(BattleState state, SkillInstance? skill, BattleCastSource? source, GridPosition? center,
        BattleUnit? caster, long generation) : IDisposable
    {
        public void Dispose()
        {
            state._caster = caster;
            state._castGeneration = generation;
            state._castSkill = skill;
            state.CastSource = source;
            state.CastCenter = center;
        }
    }
    private long _effectSequence;
    private long _nextEvent;
    private long _nextHit;
    internal long NextEvent() => ++_nextEvent;
    internal long? HitNumber { get; private set; }
    internal long? ParentHit { get; private set; }

    internal IDisposable BeginHit(IDisposable? lease)
    {
        var frame = new HitFrame(this, HitNumber, ParentHit, lease);
        ParentHit = HitNumber;
        HitNumber = ++_nextHit;
        return frame;
    }

    private sealed class HitFrame(BattleState state, long? previous, long? parent, IDisposable? lease) : IDisposable
    {
        public void Dispose()
        {
            state.HitNumber = previous;
            state.ParentHit = parent;
            lease?.Dispose();
        }
    }

    internal HashSet<(BattleUnit Target, string Id, string? Source)>? ApplyingBuffs;
    internal HashSet<HookAttempt> RunningHooks { get; } = [];

    public BattleState(
        BattleGrid grid,
        IEnumerable<BattleUnit> units,
        BattleRuleSettings? ruleSettings = null)
    {
        ArgumentNullException.ThrowIfNull(grid);
        ArgumentNullException.ThrowIfNull(units);

        Grid = grid;
        RuleSettings = ruleSettings ?? BattleRuleSettings.Neutral;
        _units = units.ToList();
        if (_units.Count == 0)
        {
            throw new ArgumentException("Battle must contain at least one unit.", nameof(units));
        }

        if (RuleSettings.EnableDefeatRules && _units.DistinctBy(u => u.Id).Count() != _units.Count)
            throw new InvalidOperationException("复起名册要求战场单位 ID 唯一。");

        foreach (var unit in _units)
        {
            if (!Grid.IsWalkable(unit.Position))
            {
                throw new InvalidOperationException($"Unit '{unit.Id}' starts on an invalid cell '{unit.Position}'.");
            }
        }

        var duplicatedPosition = _units
            .Where(static unit => unit.IsAlive)
            .GroupBy(static unit => unit.Position)
            .FirstOrDefault(static group => group.Count() > 1);
        if (duplicatedPosition is not null)
        {
            throw new InvalidOperationException($"Multiple units start on cell '{duplicatedPosition.Key}'.");
        }

        ScopedEffects = new ScopedBattleEffectRegistry();
        ProjectionResolver = new BattleEffectProjectionResolver(this);
        foreach (var unit in _units)
        {
            RegisterParticipant(unit);
            BindClock(unit);
            unit.BindProjectionResolver(ProjectionResolver);
        }
    }

    public BattleGrid Grid { get; }

    public BattleRuleSettings RuleSettings { get; }

    public ScopedBattleEffectRegistry ScopedEffects { get; }

    public BattleEffectProjectionResolver ProjectionResolver { get; }

    public IReadOnlyList<BattleUnit> Units => _units;

    private BattleActionContext? _currentAction;
    public BattleActionContext? CurrentAction
    {
        get => _currentAction;
        internal set
        {
            if (value == _currentAction) return;
            _currentAction?.Window?.Dispose();
            _currentAction = value;
        }
    }

    public long Tick { get; internal set; }

    public long ActionSerial { get; internal set; }

    public bool HasStarted { get; internal set; }

    public BattleExecutionScope? CurrentExecutionScope { get; private set; }

    public BattleUnit GetUnit(string unitId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(unitId);
        return _units.First(unit => string.Equals(unit.Id, unitId, StringComparison.Ordinal));
    }

    public BattleUnit? TryGetUnit(string unitId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(unitId);
        return _units.FirstOrDefault(unit => string.Equals(unit.Id, unitId, StringComparison.Ordinal));
    }

    public BattleUnit? GetUnitAt(GridPosition position, string? ignoredUnitId = null) =>
        _units.FirstOrDefault(unit =>
            unit.IsAlive &&
            unit.Position == position &&
            !string.Equals(unit.Id, ignoredUnitId, StringComparison.Ordinal));

    public bool IsOccupied(GridPosition position, string? ignoredUnitId = null) =>
        GetUnitAt(position, ignoredUnitId) is not null;

    public bool TryChangeTeam(string unitId, int team)
    {
        if (CommandsClosed || TryGetUnit(unitId) is not { IsAlive: true } unit || unit.Team == team) return false;
        unit.Team = team;
        Field?.Apply(this, unit);
        return true;
    }

    public static bool AreEnemies(BattleUnit first, BattleUnit second) => first.Team != second.Team;

    public IReadOnlyList<BattleUnit> GetLivingUnits() =>
        _units.Where(static unit => unit.IsAlive).ToList();

    internal void AddMessage(BattleMessage message)
    {
        if (_commandMessages is null)
        {
            throw new InvalidOperationException("Battle messages can only be emitted while a command is executing.");
        }

        if (message is BattleFact fact && Chain is { } chain)
            message = fact with { Chain = new(chain.Root, chain.Node, CurrentExecutionScope?.Sequence, HitNumber, ParentHit) };
        _commandMessages.Add(message);
    }

    internal BattleCommandScope BeginCommand()
    {
        _commandMessages ??= [];
        _commandDepth++;
        return new BattleCommandScope(this, _commandMessages.Count);
    }

    internal sealed class BattleCommandScope(BattleState state, int startIndex) : IDisposable
    {
        private bool _disposed;

        private bool _completed;

        public IReadOnlyList<BattleMessage> Commit(ObjectiveCheck at = ObjectiveCheck.ActionEnd)
        {
            state.FinishBatch(at);
            return Complete();
        }

        // A normal rejection is a completed command: the player may retry within this action.
        public IReadOnlyList<BattleMessage> Complete()
        {
            var messages = state._commandMessages?.Skip(startIndex).ToArray() ?? [];
            _completed = true;
            return messages;
        }

        public void Dispose()
        {
            if (_disposed) return;
            if (!_completed && state.CurrentAction?.Window != null) state.CurrentAction = null;
            state._commandDepth--;
            if (state._commandDepth == 0) state._commandMessages = null;
            _disposed = true;
        }
    }

    internal IDisposable EnterEffect(string ruleSource)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(ruleSource);
        if (AtEffectLimit)
        {
            throw new InvalidOperationException($"Battle effect chain exceeded maximum depth '{MaxEffectDepth}'.");
        }

        var parent = CurrentExecutionScope;
        _effectDepth++;
        CurrentExecutionScope = new BattleExecutionScope(
            ++_effectSequence,
            parent?.Sequence,
            _effectDepth,
            ruleSource);
        return new EffectScope(this, parent);
    }

    private sealed class EffectScope(BattleState state, BattleExecutionScope? parent) : IDisposable
    {
        private bool _disposed;

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            state._effectDepth--;
            state.CurrentExecutionScope = parent;
            _disposed = true;
        }
    }
}
