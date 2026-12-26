using System.Collections.Frozen;
using Game.Core.Abstractions;
using Game.Core.Battle;
using Game.Core.Definitions;
using Game.Core.Model;
using Game.Core.Model.Character;

namespace Game.Application;

internal sealed class BattleStateFactory
{
    private const int GridWidth = BattleDeployment.Width;
    private const int GridHeight = BattleDeployment.Height;
    private readonly GameSession _session;
    private readonly ProceduralBattleCharacterFactory _characterFactory;
    private readonly ZhenlongqijuBattleFactory _zhenlongqijuFactory;

    public BattleStateFactory(
        GameSession session,
        ProceduralBattleCharacterFactory characterFactory,
        ZhenlongqijuBattleFactory zhenlongqijuFactory)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(characterFactory);
        ArgumentNullException.ThrowIfNull(zhenlongqijuFactory);
        _session = session;
        _characterFactory = characterFactory;
        _zhenlongqijuFactory = zhenlongqijuFactory;
    }

    private GameState State => _session.State;
    private IContentRepository ContentRepository => _session.ContentRepository;
    private int PlayerTeam => _session.Config.BattlePlayerTeam;
    private GameConfig Config => _session.Config;

    public BattleState BuildBattleState(SpecialBattleRequest request, BattleDefinition? layout = null)
    {
        ArgumentNullException.ThrowIfNull(request);

        var battle = layout ?? ContentRepository.GetBattle(request.BattleId);
        return request switch
        {
            OrdinaryBattleRequest ordinary => BuildBattleState(battle, ordinary.SelectedCharacterIds, ordinary.Instance),
            ArenaBattleRequest arena => BuildArenaBattleState(battle, arena.SelectedCharacterIds, arena.HardLevel),
            ZhenlongqijuBattleRequest zhenlongqiju => BuildZhenlongqijuBattleState(
                battle,
                zhenlongqiju.SelectedCharacterIds,
                zhenlongqiju.Level),
            _ => throw new InvalidOperationException(
                $"Unsupported special battle request type '{request.GetType().Name}'."),
        };
    }

    private BattleState BuildArenaBattleState(
        BattleDefinition battle,
        IReadOnlyList<string> selectedCharacterIds,
        int hardLevel)
    {
        ArgumentNullException.ThrowIfNull(battle);
        ArgumentNullException.ThrowIfNull(selectedCharacterIds);
        ArgumentOutOfRangeException.ThrowIfLessThan(hardLevel, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(hardLevel, 6);

        var battleDifficulty = State.Adventure.Difficulty;
        return BuildBattleStateCore(
            battle,
            selectedCharacterIds,
            (participant, index, slotCharacters, tempFactory) =>
                participant.Team == PlayerTeam
                    ? ResolveParticipantCharacter(participant, index, slotCharacters, tempFactory, battleDifficulty)
                    : _characterFactory.CreateArenaOpponentCharacter(hardLevel, index, tempFactory),
            (_, index, tempFactory) =>
                _characterFactory.CreateArenaOpponentCharacter(hardLevel, index + battle.Participants.Count, tempFactory),
            (character, _) => _characterFactory.ApplyNpcRoundPowerUp(character),
            CreateBattleRuleSettings(battleDifficulty, enableRoundEnemyAttackDefenceScaling: true));
    }

    private BattleState BuildZhenlongqijuBattleState(
        BattleDefinition battle,
        IReadOnlyList<string> selectedCharacterIds,
        int level)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(level);

        const GameDifficulty battleDifficulty = GameDifficulty.Crazy;
        return BuildBattleStateCore(
            battle,
            selectedCharacterIds,
            (participant, index, slotCharacters, tempFactory) =>
                ResolveParticipantCharacter(participant, index, slotCharacters, tempFactory, battleDifficulty),
            (participant, index, tempFactory) =>
                _characterFactory.CreateRandomParticipantCharacter(participant, index, tempFactory, battleDifficulty),
            (character, tempFactory) => _zhenlongqijuFactory.PowerUpEnemy(character, level, tempFactory),
            CreateBattleRuleSettings(battleDifficulty, enableRoundEnemyAttackDefenceScaling: false));
    }

    private BattleState BuildBattleState(BattleDefinition battle, IReadOnlyList<string> selectedCharacterIds,
        BattleInstance? instance)
    {
        ArgumentNullException.ThrowIfNull(battle);
        ArgumentNullException.ThrowIfNull(selectedCharacterIds);

        var settings = instance?.Entry.Parameters;
        var battleDifficulty = settings?.Difficulty ?? State.Adventure.Difficulty;
        var generator = settings?.Encounter is { } encounter
            ? new BattleEncounterGenerator(_session, battle, encounter, battleDifficulty) : null;
        var rules = CreateBattleRuleSettings(battleDifficulty, settings?.RoundScaling ?? true, instance);
        return BuildBattleStateCore(
            battle,
            selectedCharacterIds,
            (participant, index, slotCharacters, tempFactory) =>
                ResolveParticipantCharacter(participant, index, slotCharacters, tempFactory, battleDifficulty,
                    formalOnly: settings?.Deployment != null, authoredEncounter: generator != null),
            (participant, index, tempFactory) =>
                generator?.Create(participant, index, tempFactory) ??
                _characterFactory.CreateRandomParticipantCharacter(participant, index, tempFactory, battleDifficulty),
            (character, _) =>
            {
                if (settings?.RoundScaling != false) _characterFactory.ApplyNpcRoundPowerUp(character);
            },
            generator == null ? rules : rules with { EnemyOrigins = generator.Origins });
    }

    private BattleState BuildBattleStateCore(
        BattleDefinition battle,
        IReadOnlyList<string> selectedCharacterIds,
        Func<BattleParticipantDefinition, int, IReadOnlyList<CharacterInstance?>, EquipmentInstanceFactory, CharacterInstance?> participantResolver,
        Func<BattleRandomParticipantDefinition, int, EquipmentInstanceFactory, CharacterInstance> randomParticipantResolver,
        Action<CharacterInstance, EquipmentInstanceFactory> npcCharacterProcessor,
        BattleRuleSettings ruleSettings)
    {
        ArgumentNullException.ThrowIfNull(battle);
        ArgumentNullException.ThrowIfNull(selectedCharacterIds);
        ArgumentNullException.ThrowIfNull(participantResolver);
        ArgumentNullException.ThrowIfNull(randomParticipantResolver);
        ArgumentNullException.ThrowIfNull(npcCharacterProcessor);

        var units = new List<BattleUnit>();
        var tempFactory = new EquipmentInstanceFactory();
        var slotCharacters = selectedCharacterIds
            .Select(ResolvePartyCharacter)
            .ToArray();

        foreach (var (participant, index) in battle.Participants.Select(static (participant, index) => (participant, index)))
        {
            var character = participantResolver(participant, index, slotCharacters, tempFactory);
            if (character is null)
            {
                continue;
            }

            if (!IsPartyCharacterInstance(character))
            {
                npcCharacterProcessor(character, tempFactory);
            }

            units.Add(CreateUnit(
                $"participant_{index}_{character.Id}",
                character,
                participant.Team,
                participant.Position,
                participant.Facing));
        }

        foreach (var (participant, index) in battle.RandomParticipants.Select(static (participant, index) => (participant, index)))
        {
            var character = randomParticipantResolver(participant, index, tempFactory);
            npcCharacterProcessor(character, tempFactory);
            units.Add(CreateUnit(
                $"random_{index}_{character.Id}",
                character,
                participant.Team,
                participant.Position,
                participant.Facing));
        }

        if (ruleSettings.Instance?.Entry.Statistics != null ||
            ruleSettings.Instance?.Entry.Parameters is { Field: not null } or { Objectives: not null } or
            { Control: not null } or { Candidates: not null } or { Exchange: not null } or { Adaptation: not null })
            ruleSettings = ruleSettings with
            {
                NextFieldEquipmentNumber = tempFactory.NextNumber,
                DeployedMemberUnits = units.Where(u => IsPartyCharacterInstance(u.Character))
                    .Select(u => u.Id).ToFrozenSet(StringComparer.Ordinal)
            };
        var state = new BattleState(new BattleGrid(GridWidth, GridHeight), units, ruleSettings);
        if (ruleSettings.Instance?.Entry.Parameters is { } parameters &&
            (parameters.Exchange != null || parameters.Strategy?.Any(row => row.Quotes != null) == true))
        {
            var owner = State;
            state.BindEconomy(owner, () => !_session.IsRetired && ReferenceEquals(owner, State));
        }
        if (!state.Units.Any(unit => unit.Team == PlayerTeam))
        {
            throw new InvalidOperationException($"Battle '{battle.Id}' must contain at least one player team unit.");
        }

        return state;
    }

    private CharacterInstance? ResolveParticipantCharacter(
        BattleParticipantDefinition participant,
        int index,
        IReadOnlyList<CharacterInstance?> slotCharacters,
        EquipmentInstanceFactory tempFactory,
        GameDifficulty battleDifficulty,
        bool formalOnly = false, bool authoredEncounter = false)
    {
        if (!string.IsNullOrWhiteSpace(participant.CharacterId))
        {
            if (participant.Team == PlayerTeam &&
                (!formalOnly || State.Party.ContainsMember(participant.CharacterId)) &&
                State.Party.TryGetCharacter(participant.CharacterId, out var partyCharacter))
            {
                return partyCharacter;
            }

            var definition = ContentRepository.GetCharacter(participant.CharacterId);
            var character = CharacterMapper.CreateInitial(
                $"battle_{index}_{definition.Id}",
                definition,
                tempFactory);
            if (participant.Team != PlayerTeam && !authoredEncounter)
            {
                _characterFactory.ApplyDifficultyRandomTalents(character, battleDifficulty);
                character.RebuildSnapshot();
            }

            return character;
        }

        if (participant.PartyIndex is not { } partyIndex ||
            partyIndex < 0 ||
            partyIndex >= slotCharacters.Count)
        {
            return null;
        }

        return slotCharacters[partyIndex];
    }

    private bool IsPartyCharacterInstance(CharacterInstance character) =>
        State.Party.GetAllCharacters().Any(partyCharacter => ReferenceEquals(partyCharacter, character));

    private BattleRuleSettings CreateBattleRuleSettings(
        GameDifficulty battleDifficulty,
        bool enableRoundEnemyAttackDefenceScaling, BattleInstance? instance = null)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(State.Adventure.Round, 1);
        ArgumentOutOfRangeException.ThrowIfNegative(Config.RoundEnemyAttackAddRatio);
        ArgumentOutOfRangeException.ThrowIfNegative(Config.RoundEnemyDefenceAddRatio);

        return new BattleRuleSettings
        {
            Instance = instance,
            EnableGuardRules = _session.Capabilities.UsesGuardRules,
            EnableDefeatRules = _session.Capabilities.UsesDefeatRules,
            Difficulty = battleDifficulty,
            Round = State.Adventure.Round,
            PlayerTeam = PlayerTeam,
            RoundEnemyAttackAddRatio = Config.RoundEnemyAttackAddRatio,
            RoundEnemyDefenceAddRatio = Config.RoundEnemyDefenceAddRatio,
            EnableRoundEnemyAttackDefenceScaling = enableRoundEnemyAttackDefenceScaling,
            EnableDifficultyDamageScaling = true,
            EnableDifficultyItemCooldownRules = true,
        };
    }

    private CharacterInstance? ResolvePartyCharacter(string characterId) =>
        State.Party.TryGetCharacter(characterId, out var character) ? character : null;

    private static BattleUnit CreateUnit(
        string id,
        CharacterInstance character,
        int team,
        GridPosition position,
        int facing) =>
        new(
            id,
            character,
            team,
            position,
            facing <= 0 ? BattleFacing.Left : BattleFacing.Right,
            hp: character.CurrentHp,
            mp: character.CurrentMp,
            rage: character.CurrentRage);
}
