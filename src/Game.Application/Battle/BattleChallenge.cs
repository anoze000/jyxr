using Game.Core.Battle;
using Game.Core.Definitions;
using Game.Core.Model.Character;

namespace Game.Application;

public sealed partial class BattleService
{
    private BattleChallenge? _challenge;
    public bool InChallenge => _challenge != null;

    public BattleChallenge BeginChallenge(string entryId)
    {
        if (_session.Execution.IsTerminal || _challenge != null)
            throw new InvalidOperationException("会话已结束或已有模式挑战。");
        if (!_session.Capabilities.Supports(Mods.ModCapabilities.BattleModes) ||
            !_session.ContentRepository.BattleEntries.TryGetValue(entryId, out var entry))
            throw new InvalidOperationException($"未启用或不存在的战斗入口：{entryId}。");
        if (entry.Rewards != null && !_session.Capabilities.UsesRewards)
            throw new InvalidOperationException("挑战奖励需要 battle.modes 1.11。");
        var run = new BattleChallenge(_session, entry, _session.ModState.Enter("challenge"));
        LastEnding = null;
        _session.State.SetBattleReport(null);
        _session.State.SetCurrentReward(null);
        return _challenge = run;
    }

    public BattleDeploymentPlan GetDeployment(BattleInstance instance)
    {
        var stage = _challenge?.CurrentStage;
        if (stage?.Deployment == null || !ReferenceEquals(stage.Instance, instance) || !stage.AcceptsSelection)
            throw new InvalidOperationException("已过期或未声明布阵的场次。");
        return stage.Deployment;
    }

    internal void CloseChallenge()
    {
        _challenge?.Dispose();
        LastEnding = null;
    }

    internal void Release(BattleChallenge challenge)
    {
        if (ReferenceEquals(_challenge, challenge)) _challenge = null;
    }

    private void RequireCurrent(BattleState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (_challenge == null && state.RuleSettings.Instance == null) return;
        if (!ReferenceEquals(_challenge?.CurrentStage?.State, state))
            throw new InvalidOperationException("战场已关闭或不属于当前模式场次。");
    }
}

// A challenge owns its original option. Only the battle window is renewed between stages.
public sealed partial class BattleChallenge : IDisposable
{
    private readonly GameSession _session;
    private readonly IDisposable? _window;
    private bool _closed;
    private int _stages;
    private Dictionary<CharacterInstance, int>? _retryHp;

    // Eligibility is provisional. Only an actual deployed unit receives HP; a cancelled draft changes nothing.
    internal int? RetryHp(CharacterInstance character) =>
        EntryHp(character) == 0 && _retryHp != null && _retryHp.TryGetValue(character, out int hp) ? hp : null;

    internal void PrepareRetry(Dictionary<CharacterInstance, int>? startingHp)
    {
        _retryHp = startingHp;
    }
    public Guid Id { get; private set; } = Guid.NewGuid();
    public BattleEntry Entry { get; }
    public BattleStage? CurrentStage { get; private set; }

    internal BattleChallenge(GameSession session, BattleEntry entry, IDisposable? window)
    {
        _session = session;
        Entry = entry;
        _window = window;
    }

    public BattleStage OpenStage() => OpenStage(Entry, null);

    internal BattleStage OpenStage(BattleEntry source, BattleSeriesPosition? position)
    {
        var entry = position == null ? Entry : source with { Id = Entry.Id, OptionId = Entry.OptionId,
            Statistics = Entry.Statistics, Rewards = Entry.Rewards };
        ObjectDisposedException.ThrowIf(_closed, this);
        if (CurrentStage != null || _session.Execution.IsTerminal)
            throw new InvalidOperationException("会话已结束或上一场尚未退出。");
        int next = checked(_stages + 1);
        var window = _session.ModState.Enter("battle");
        try
        {
            foreach (var (key, value) in entry.Parameters.InitialFields) _session.ModState.SetRule(key, value);
            var instance = new BattleInstance(Id, next, entry) { SeriesPosition = position };
            CurrentStage = new BattleStage(this, instance, window, _session);
            _stages = next;
            return CurrentStage;
        }
        catch
        {
            window?.Dispose();
            throw;
        }
    }

    internal bool OwnsSettlement(BattleSettlementReference key) =>
        !_closed && CurrentStage == null && key.Stage == _stages && key == _winningStage;

    private BattleSettlementReference? _winningStage;
    internal void ConfirmVictory(BattleStage stage)
    {
        if (_closed || !ReferenceEquals(CurrentStage, stage) || stage.State == null)
            throw new InvalidOperationException("胜利场次已失效。");
        var instance = stage.Instance;
        _winningStage = new(Id, instance.Stage, Entry.Id, Entry.OptionId, instance.Entry.BattleId,
            instance.SeriesPosition?.SourceEntryId ?? Entry.Id);
    }

    internal void Release(BattleStage stage)
    {
        if (ReferenceEquals(CurrentStage, stage)) CurrentStage = null;
    }

    public void Dispose()
    {
        if (_closed) return;
        _closed = true;
        CurrentStage?.Dispose();
        _window?.Dispose();
        _session.BattleService.Release(this);
    }
}

public sealed partial class BattleStage : IDisposable
{
    private readonly BattleChallenge _owner;
    private readonly IDisposable? _window;
    private bool _claimed;
    public BattleInstance Instance { get; }
    internal BattleState? State { get; private set; }
    internal void ConfirmVictory() => _owner.ConfirmVictory(this);
    internal StoryRequestTicket? Ticket { get; set; }
    internal Dictionary<CharacterInstance, int>? StartingHp { get; private set; }
    internal bool IsDown(CharacterInstance actor) => _owner.EntryHp(actor) == 0 && _owner.RetryHp(actor) == null;
    internal IReadOnlySet<string>? LockedRoster => _owner.LockedRoster;
    private int? RetryHp(CharacterInstance character) => _owner.RetryHp(character);

    public BattleDeploymentPlan? Deployment { get; }
    internal bool AcceptsSelection => !_claimed && ReferenceEquals(_owner.CurrentStage, this);

    internal BattleStage(BattleChallenge owner, BattleInstance instance, IDisposable? window, GameSession session)
    {
        _owner = owner;
        Instance = instance;
        _window = window;
        if (instance.Entry.Parameters.Deployment is { } policy)
            Deployment = new BattleDeploymentPlan(session, this, policy);
    }

    internal BattleState Build(BattleStateFactory factory, SpecialBattleRequest request)
    {
        if (_claimed) throw new InvalidOperationException("本场已建场，不能重复提交。");
        try
        {
            BattleDefinition? layout = null;
            if (Deployment != null && request is OrdinaryBattleRequest ordinary)
            {
                var ids = ordinary.SelectedCharacterIds.ToArray();
                layout = Deployment.Resolve(ids);
                request = ordinary with { SelectedCharacterIds = ids };
            }
            _claimed = true;
            State = factory.BuildBattleState(request, layout);
            if (Instance.SeriesPosition != null) _owner.ApplyCarry(this, State);
            if (_owner.Entry.Series?.RestoreOnRetry == true)
            {
                StartingHp = [];
                foreach (var unit in State.Units)
                {
                    var actor = unit.Character;
                    if (unit.Team != State.RuleSettings.PlayerTeam || Deployment?.Members.Contains(actor) != true)
                        continue;
                    if (unit.Hp == 0 && RetryHp(actor) is int hp) unit.RestoreHp(hp);
                    if (unit.IsAlive) StartingHp[actor] = unit.Hp;
                }
                _owner.PrepareRetry(null);
            }
            return State;
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    public void Dispose()
    {
        if (State != null && Instance.SeriesPosition != null) _owner.ClearCarry(this, State);
        State?.CloseStage();
        State?.CloseField();
        State = null;
        _window?.Dispose();
        _owner.Release(this);
    }
}
