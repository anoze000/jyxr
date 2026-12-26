namespace Game.Core.Model;

public sealed class GameState
{
    private Dictionary<string,Guid>? _payments;
    public IReadOnlyDictionary<string,Guid>? PaymentSnapshot() =>
        _payments is { Count: > 0 } ? new Dictionary<string,Guid>(_payments,StringComparer.Ordinal) : null;
    public void RecordPayment(string key, Guid stamp) => (_payments ??= new(StringComparer.Ordinal)).Add(key, stamp);
    public void ForgetPayment(string key) => _payments?.Remove(key);

    public Persistence.RewardLedger Rewards { get; } = new();

    public long PlayTimeSeconds { get; private set; }

    public AdventureState Adventure { get; private set; } = new();

    public Persistence.BattleRewardRecord? CurrentReward { get; private set; }
    public void SetCurrentReward(Persistence.BattleRewardRecord? row) => CurrentReward = row;

    public Battle.BattleReport? LastBattleReport { get; private set; }
    public void SetBattleReport(Battle.BattleReport? report) => LastBattleReport = report;

    public Persistence.SeriesCheckpoint? PendingChallenge { get; private set; }
    public void SetPendingChallenge(Persistence.SeriesCheckpoint? checkpoint) => PendingChallenge = checkpoint;

    public Party Party { get; private set; } = new();

    public Inventory Inventory { get; private set; } = new();

    public ChestState Chest { get; private set; } = new();

    public EquipmentInstanceFactory EquipmentInstanceFactory { get; private set; } = new();

    public CurrencyState Currency { get; private set; } = new();

    public ClockState Clock { get; private set; } = new();

    public LocationState Location { get; private set; } = new();

    public MapEventProgressState MapEventProgress { get; private set; } = new();

    public WorldTriggerState WorldTriggers { get; private set; } = new();

    public ShopState Shop { get; private set; } = new();

    public StoryState Story { get; private set; } = new();

    public JournalState Journal { get; private set; } = new();

    public SpecialBattleState SpecialBattle { get; private set; } = new();

    public MiniGameState MiniGame { get; private set; } = new();

    public void SetPlayTimeSeconds(long seconds)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(seconds);
        PlayTimeSeconds = seconds;
    }

    public void AddPlayTimeSeconds(long seconds)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(seconds);
        PlayTimeSeconds = checked(PlayTimeSeconds + seconds);
    }

    public void SetAdventure(AdventureState adventure) => Adventure = adventure;

    public void SetParty(Party party) => Party = party;

    public void SetInventory(Inventory inventory) => Inventory = inventory;

    public void SetChest(ChestState chest) => Chest = chest;

    public void SetEquipmentInstanceFactory(EquipmentInstanceFactory equipmentInstanceFactory) =>
        EquipmentInstanceFactory = equipmentInstanceFactory;

    public void SetCurrency(CurrencyState currency) => Currency = currency;

    public void SetClock(ClockState clock) => Clock = clock;

    public void SetLocation(LocationState location) => Location = location;

    public void SetMapEventProgress(MapEventProgressState mapEventProgress) => MapEventProgress = mapEventProgress;

    public void SetWorldTriggers(WorldTriggerState worldTriggers) => WorldTriggers = worldTriggers;

    public void SetShop(ShopState shop) => Shop = shop;

    public void SetStory(StoryState story) => Story = story;

    public void SetJournal(JournalState journal) => Journal = journal;

    public void SetSpecialBattle(SpecialBattleState specialBattle) => SpecialBattle = specialBattle;

    public void SetMiniGame(MiniGameState miniGame) => MiniGame = miniGame;
}
