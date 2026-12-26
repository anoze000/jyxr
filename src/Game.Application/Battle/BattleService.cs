using Game.Core.Battle;

namespace Game.Application;

public sealed partial class BattleService
{
    private readonly GameSession _session;
    private readonly BattleStateFactory _stateFactory;
    private readonly BattleSettlementService _settlementService;
    private readonly BattleCarryoverService _carryoverService;

    public BattleService(GameSession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        _session = session;
        var zhenlongqijuFactory = new ZhenlongqijuBattleFactory(session);
        var characterFactory = new ProceduralBattleCharacterFactory(session);
        _stateFactory = new BattleStateFactory(session, characterFactory, zhenlongqijuFactory);
        _settlementService = new BattleSettlementService(session, zhenlongqijuFactory);
        _carryoverService = new BattleCarryoverService(session);
    }

    public BattleState BuildBattleState(SpecialBattleRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request is OrdinaryBattleRequest { Instance: { } instance })
        {
            var stage = _challenge?.CurrentStage;
            if (stage == null || !ReferenceEquals(stage.Instance, instance) || instance.Entry.BattleId != request.BattleId)
                throw new InvalidOperationException("建场请求与当前模式场次不符。");
            return stage.Build(_stateFactory, request);
        }
        if (_challenge != null) throw new InvalidOperationException("模式挑战期间不能混用普通战斗请求。");
        return _stateFactory.BuildBattleState(request);
    }

    public OrdinaryBattleVictorySettlement PreviewVictorySettlement(
        BattleState state,
        SpecialBattleRequest request)
    {
        RequireCurrent(state);
        var instance = state.RuleSettings.Instance;
        if (!ReferenceEquals(instance, (request as OrdinaryBattleRequest)?.Instance) ||
            instance != null && request.BattleId != instance.Entry.BattleId)
            throw new InvalidOperationException("战果请求与建场来源不符。");
        RequireObjectiveWin(state);
        return _settlementService.PreviewVictorySettlement(state, request);
    }

    public void ApplyOrdinaryVictorySettlement(
        BattleState state,
        OrdinaryBattleVictorySettlement settlement)
    {
        RequireCurrent(state);
        RequireObjectiveWin(state);
        _settlementService.ApplyVictorySettlement(state, settlement);
    }

    private static void RequireObjectiveWin(BattleState state)
    {
        if (state.RuleSettings.Instance?.Entry.Rewards != null)
            throw new InvalidOperationException("奖励由挑战入口统一结算。");
        if ((state.Objectives != null || state.Decision?.Cause == BattleEndCause.Surrender) &&
            state.Decision?.Outcome.WinningTeam != state.RuleSettings.PlayerTeam)
            throw new InvalidOperationException("本场未判定为我方胜利。");
    }

    public void ApplyPlayerBattleCarryover(BattleState state)
    {
        RequireCurrent(state);
        _carryoverService.ApplyPlayerBattleCarryover(state);
    }

    // The engine already applied growth. Publish notifications only for live party instances.
    public void PublishGrowth(BattleState battle, IReadOnlyList<BattleMessage> messages)
    {
        RequireCurrent(battle);
        var state = _session.State;
        HashSet<string>? changed = null;
        foreach (var message in messages)
        {
            if (message is not BattleFact { Kind: BattleFactKind.CharacterLeveledUp or BattleFactKind.SkillLeveledUp } fact ||
                battle.TryGetUnit(fact.UnitId) is not { } unit || unit.Team != _session.Config.BattlePlayerTeam ||
                !state.Party.TryGetCharacter(unit.Character.Id, out var character) ||
                !ReferenceEquals(character, unit.Character)) continue;

            var learner = fact.SkillExperience?.LearningCharacterId ??
                fact.CharacterExperience?.CharacterId ?? unit.Character.Id;
            if (!state.Party.ContainsCharacter(learner)) continue;
            (changed ??= []).Add(learner);
            if (fact.CharacterExperience is { } growth)
            {
                _session.Events.Publish(new CharacterLeveledUpEvent(
                    learner, growth.OldLevel, growth.NewLevel, PresentedInBattle: true));
                if (state != _session.State) return;
            }
        }

        if (changed is null) return;
        foreach (var id in changed)
        {
            _session.Events.Publish(new CharacterChangedEvent(id));
            if (state != _session.State) return;
        }
    }

    public void RecordDefeatedEnemies(BattleState state)
    {
        RequireCurrent(state);

        var defeatedEnemyCount = state.Units.Count(unit =>
            unit.Team != _session.Config.BattlePlayerTeam &&
            !unit.IsAlive);
        if (defeatedEnemyCount > 0)
        {
            _session.ProfileService.AddKills(defeatedEnemyCount);
        }
    }

    public void RestorePartyBattleResources() =>
        _carryoverService.RestorePartyBattleResources();
}
