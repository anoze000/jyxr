using Game.Core.Abstractions;
using Game.Core.Model;
using Game.Core.Model.Character;

namespace Game.Core.Persistence;

public sealed record SaveGame(
    int Version,
    AdventureStateRecord Adventure,
    IReadOnlyList<CharacterRecord> Characters,
    PartyRecord Party,
    InventoryRecord Inventory,
    ChestStateRecord? Chest,
    EquipmentInstanceFactoryRecord EquipmentInstanceFactory,
    CurrencyRecord Currency,
    ClockRecord Clock,
    LocationRecord Location,
    MapEventProgressRecord MapEventProgress,
    WorldTriggerStateRecord? WorldTriggerState = null,
    StoryStateRecord? StoryState = null,
    JournalRecord? Journal = null,
    ShopStateRecord? ShopState = null,
    SpecialBattleStateRecord? SpecialBattleState = null,
    MiniGameStateRecord? MiniGameState = null,
    long PlayTimeSeconds = 0)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<ModValueRecord>? ModValues { get; init; }

    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyDictionary<string,Guid>? Payments { get; init; }

    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public SeriesCheckpoint? Challenge { get; init; }

    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<Guid>? Rewards { get; init; }

    public const int MinSupportedVersion = 21;
    public const int CurrentVersion = 24;

    public static SaveGame Create(
        AdventureState adventure,
        Party party,
        Inventory inventory,
        ChestState chest,
        EquipmentInstanceFactory equipmentInstanceFactory,
        CurrencyState currency,
        ClockState clock,
        LocationState location,
        MapEventProgressState mapEventProgress,
        WorldTriggerState worldTriggerState,
        StoryState? storyState = null,
        JournalState? journal = null,
        ShopState? shopState = null,
        SpecialBattleState? specialBattleState = null,
        MiniGameState? miniGameState = null,
        long playTimeSeconds = 0)
    {
        ArgumentNullException.ThrowIfNull(adventure);
        ArgumentNullException.ThrowIfNull(party);
        ArgumentNullException.ThrowIfNull(inventory);
        ArgumentNullException.ThrowIfNull(chest);
        ArgumentNullException.ThrowIfNull(equipmentInstanceFactory);
        ArgumentNullException.ThrowIfNull(currency);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(location);
        ArgumentNullException.ThrowIfNull(mapEventProgress);
        ArgumentNullException.ThrowIfNull(worldTriggerState);
        ArgumentOutOfRangeException.ThrowIfNegative(playTimeSeconds);

        return new SaveGame(
            CurrentVersion,
            adventure.ToRecord(),
            party.GetAllCharacters().Select(CharacterMapper.ToRecord).ToList(),
            party.ToRecord(),
            InventoryMapper.ToRecord(inventory),
            chest.ToRecord(),
            equipmentInstanceFactory.ToRecord(),
            currency.ToRecord(),
            clock.ToRecord(),
            location.ToRecord(),
            mapEventProgress.ToRecord(),
            worldTriggerState.ToRecord(),
            (storyState ?? new StoryState()).ToRecord(),
            (journal ?? new JournalState()).ToRecord(),
            (shopState ?? new ShopState()).ToRecord(),
            (specialBattleState ?? new SpecialBattleState()).ToRecord(),
            (miniGameState ?? new MiniGameState()).ToRecord(),
            playTimeSeconds);
    }

    public AdventureState RestoreAdventureState() =>
        Game.Core.Model.AdventureState.Restore(Adventure);

    public IReadOnlyDictionary<string, CharacterInstance> RestoreCharacters(
        IContentRepository contentRepository,
        GameConfig? config = null)
    {
        return Characters
            .Select(record => CharacterMapper.FromRecord(record, contentRepository, config))
            .ToDictionary(character => character.Id, StringComparer.Ordinal);
    }

    public Party RestoreParty(IReadOnlyDictionary<string, CharacterInstance> characters) =>
        Game.Core.Model.Party.FromRecord(Party, characters);

    public Inventory RestoreInventory(IContentRepository contentRepository) =>
        InventoryMapper.FromRecord(Inventory, contentRepository);

    public ChestState RestoreChestState(IContentRepository contentRepository) =>
        ChestState.Restore(Chest, contentRepository);

    public EquipmentInstanceFactory RestoreEquipmentInstanceFactory()
    {
        // Older rounds retained the chest but reset the counter. Do not change any saved IDs.
        var next = EquipmentInstanceFactory.NextNumber;
        ArgumentOutOfRangeException.ThrowIfLessThan(next, 1);
        var ids = new HashSet<string>(StringComparer.Ordinal);
        var equipped = Characters.SelectMany(character => character.EquippedItems.Values);
        var stored = Inventory.Entries.Concat(Chest?.Inventory.Entries ?? [])
            .OfType<EquipmentInstanceInventoryEntryRecord>().Select(entry => entry.Equipment);
        foreach (var equipment in equipped.Concat(stored))
        {
            if (!ids.Add(equipment.Id))
                throw new InvalidDataException($"存档含重复装备编号：{equipment.Id}。");
            var prefix = equipment.EquipmentDefinitionId + "_";
            if (equipment.Id.StartsWith(prefix, StringComparison.Ordinal) &&
                long.TryParse(equipment.Id.AsSpan(prefix.Length), System.Globalization.NumberStyles.None,
                    System.Globalization.CultureInfo.InvariantCulture, out var number))
                next = Math.Max(next, checked(number + 1));
        }
        return Game.Core.Model.EquipmentInstanceFactory.Restore(next);
    }

    public CurrencyState RestoreCurrency() =>
        CurrencyState.Restore(Currency);

    public ClockState RestoreClock() =>
        ClockState.Restore(Clock);

    public LocationState RestoreLocation() =>
        LocationState.Restore(Location);

    public MapEventProgressState RestoreMapEventProgress() =>
        MapEventProgressState.Restore(MapEventProgress);

    public WorldTriggerState RestoreWorldTriggerState() =>
        Game.Core.Model.WorldTriggerState.Restore(WorldTriggerState);

    public ShopState RestoreShopState() =>
        Game.Core.Model.ShopState.Restore(ShopState);

    public StoryState RestoreStoryState() =>
        Game.Core.Model.StoryState.Restore(StoryState);

    public JournalState RestoreJournal() =>
        JournalState.Restore(Journal);

    public SpecialBattleState RestoreSpecialBattleState() =>
        Game.Core.Model.SpecialBattleState.Restore(SpecialBattleState);

    public MiniGameState RestoreMiniGameState() =>
        Game.Core.Model.MiniGameState.Restore(MiniGameState);
}
