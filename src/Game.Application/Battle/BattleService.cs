using Game.Core.Battle;

namespace Game.Application;

public sealed class BattleService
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

    public BattleState BuildBattleState(SpecialBattleRequest request) =>
        _stateFactory.BuildBattleState(request);

    public OrdinaryBattleVictorySettlement PreviewVictorySettlement(
        BattleState state,
        SpecialBattleRequest request) =>
        _settlementService.PreviewVictorySettlement(state, request);

    public void ApplyOrdinaryVictorySettlement(
        BattleState state,
        OrdinaryBattleVictorySettlement settlement) =>
        _settlementService.ApplyVictorySettlement(state, settlement);

    public void ApplyPlayerBattleCarryover(BattleState state) =>
        _carryoverService.ApplyPlayerBattleCarryover(state);

    // The engine already applied growth. Publish notifications only for live party instances.
    public void PublishGrowth(BattleState battle, IReadOnlyList<BattleMessage> messages)
    {
        var state = _session.State;
        HashSet<string>? changed = null;
        foreach (var message in messages)
        {
            if (message is not BattleFact { Kind: BattleFactKind.CharacterLeveledUp or BattleFactKind.SkillLeveledUp } fact ||
                battle.TryGetUnit(fact.UnitId) is not { } unit || unit.Team != _session.Config.BattlePlayerTeam ||
                !state.Party.TryGetCharacter(unit.Character.Id, out var character) ||
                !ReferenceEquals(character, unit.Character)) continue;

            (changed ??= []).Add(unit.Character.Id);
            if (fact.CharacterExperience is { } growth)
            {
                _session.Events.Publish(new CharacterLeveledUpEvent(
                    unit.Character.Id, growth.OldLevel, growth.NewLevel, PresentedInBattle: true));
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
        ArgumentNullException.ThrowIfNull(state);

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
