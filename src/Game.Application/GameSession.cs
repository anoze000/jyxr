using Game.Core.Abstractions;
using Game.Core.Model;

namespace Game.Application;

public sealed class GameSession
{
    public GameSession(
        GameState initialState,
        IContentRepository contentRepository,
        IDiagnosticLogger? logger = null,
        GameProfile? initialProfile = null,
        GameConfig? config = null,
        IRandomService? randomService = null,
        TimeProvider? timeProvider = null,
        Mods.ModCapabilities? capabilities = null)
        : this(initialState, contentRepository, NullRuntimeHost.Instance, logger, initialProfile, config, randomService: randomService, timeProvider: timeProvider, capabilities: capabilities)
    {
    }

    public GameSession(
        GameState initialState,
        IContentRepository contentRepository,
        Game.Core.Story.IRuntimeHost storyRuntimeHost,
        IDiagnosticLogger? logger = null,
        GameProfile? initialProfile = null,
        GameConfig? config = null,
        GameSettings? settings = null,
        IRandomService? randomService = null,
        TimeProvider? timeProvider = null,
        Mods.ModCapabilities? capabilities = null)
    {
        ArgumentNullException.ThrowIfNull(initialState);
        ArgumentNullException.ThrowIfNull(contentRepository);
        ArgumentNullException.ThrowIfNull(storyRuntimeHost);
        State = initialState;
        Capabilities = capabilities ?? Mods.ModCapabilities.Empty;
        History = new ReadingHistory(this, Capabilities.Enabled.Contains(Mods.ModCapabilities.ReadingHistory));
        if (Capabilities.LegendRolls.Count != 0)
        {
            var known = contentRepository.GetLegendSkills().Select(d => d.Id).ToHashSet(StringComparer.Ordinal);
            foreach (var id in Capabilities.LegendRolls.Keys)
                if (!known.Contains(id)) throw new InvalidDataException($"legendRolls 引用了不存在的奥义 {id}。");
        }
        Profile = initialProfile ?? new GameProfile();
        Config = config ?? new GameConfig();
        Settings = settings ?? new GameSettings();
        ContentRepository = contentRepository;
        Display = contentRepository.DataTexts.For("");
        DiagnosticLogger = logger ?? NullDiagnosticLogger.Instance;
        RandomService = randomService ?? SharedRandomService.Instance;
        GameExpressionSymbols.ValidateDynamicVariables(initialState, StoryExecutionContext.Empty);
        SkillMaxLevelPolicy = new SkillMaxLevelPolicy(this);
        CharacterResourceLimitPolicy = new CharacterResourceLimitPolicy(this);
        State.Party.BindGrowthLimit(CharacterResourceLimitPolicy.GetMaxHpMp, Config, () => State.Adventure.Round);
        StoryClock = timeProvider ?? TimeProvider.System;
        PlayTimeService = new PlayTimeService(this, timeProvider);
        Payments = new PaymentService(this);
        BattleRewards = new BattleRewardService(this);
        SaveGameService = new SaveGameService(this, DiagnosticLogger);
        Execution = new SessionExecutionService(this);
        ModState = new ModStateService(this);
        Conditions = new ReadingConditionService(this);
        Reminders = new TaskReminderService(this);
        ProfileService = new ProfileService(this, DiagnosticLogger);
        SessionFlowService = new SessionFlowService(this);
        PartyService = new PartyService(this);
        InventoryService = new InventoryService(this);
        ChestService = new ChestService(this);
        CharacterService = new CharacterService(this);
        ItemUseService = new ItemUseService(this);
        RewardGrantService = new RewardGrantService(this);
        ShopService = new ShopService(this);
        EquipmentRefinementService = new EquipmentRefinementService(this);
        BattleService = new BattleService(this);
        SpecialBattleService = new SpecialBattleService(this);
        MiniGameService = new MiniGameService(this);
        WorldTriggerService = new WorldTriggerService(this);
        MapService = new MapService(this);
        StoryTimeKeyExpirationService = new StoryTimeKeyExpirationService(this);
        StoryService = new StoryService(this, storyRuntimeHost);
    }

    internal TimeProvider StoryClock { get; }
    public SessionEvents Events { get; } = new();
    public GameState State { get; private set; }
    public Mods.ModCapabilities Capabilities { get; }
    public GameProfile Profile { get; private set; }
    public GameConfig Config { get; }
    public GameSettings Settings { get; }
    public IContentRepository ContentRepository { get; }
    public Game.Core.Definitions.DataText Display { get; private set; }
    private string? _subtitleLocale;
    public string SubtitleLocale => _subtitleLocale ?? Display.Locale;
    public void SetSubtitleLanguage(string? locale)
    {
        if (IsRetired) throw new InvalidOperationException("会话已关闭。");
        _subtitleLocale = locale == null ? null : Core.Definitions.LanguageTag.Normalize(locale);
    }
    // Presentation changes invalidate gestures, not tickets, timers or save generations.
    public long DisplayRevision { get; private set; }
    public void SetDisplayLanguage(string locale)
    {
        if (IsRetired) throw new InvalidOperationException("会话已关闭。");
        if (Display.Locale == locale) return;
        Display = ContentRepository.DataTexts.For(locale);
        DisplayRevision++;
        Execution.RefreshChoice();
    }
    public IRandomService RandomService { get; }
    internal IDiagnosticLogger DiagnosticLogger { get; }
    public SkillMaxLevelPolicy SkillMaxLevelPolicy { get; }
    public CharacterResourceLimitPolicy CharacterResourceLimitPolicy { get; }
    public PlayTimeService PlayTimeService { get; }
    public SaveGameService SaveGameService { get; }
    public Core.RuleSampling Sampling { get; } = new();
    public ModStateService ModState { get; }
    public TaskReminderService Reminders { get; }
    public ReadingConditionService Conditions { get; }
    public ReadingHistory History { get; }
    public long Generation { get; private set; }
    public bool IsRetired { get; private set; }

    public void Retire()
    {
        if (IsRetired) return;
        Payments.Rollback();
        ModState.DiscardMemories();
        IsRetired = true;
        Generation++;
        History.Reset(Generation, IsRetired);
        ModState.CloseWindows();
        Execution.Reset();
    }

    public SessionExecutionService Execution { get; }
    public BattleRewardService BattleRewards { get; }
    public PaymentService Payments { get; }
    public ProfileService ProfileService { get; }
    public SessionFlowService SessionFlowService { get; }
    public PartyService PartyService { get; }
    public InventoryService InventoryService { get; }
    public ChestService ChestService { get; }
    public CharacterService CharacterService { get; }
    public ItemUseService ItemUseService { get; }
    public RewardGrantService RewardGrantService { get; }
    public ShopService ShopService { get; }
    public EquipmentRefinementService EquipmentRefinementService { get; }
    public BattleService BattleService { get; }
    public SpecialBattleService SpecialBattleService { get; }
    public MiniGameService MiniGameService { get; }
    public WorldTriggerService WorldTriggerService { get; }
    public MapService MapService { get; }
    public StoryTimeKeyExpirationService StoryTimeKeyExpirationService { get; }
    public StoryService StoryService { get; }

    public void ReplaceState(GameState state) => ReplaceState(state, stopPlayTime: false);

    internal void ReplaceState(GameState state, bool stopPlayTime, IReadOnlyList<Core.Persistence.ModValueRecord>? values = null)
    {
        ArgumentNullException.ThrowIfNull(state);
        GameExpressionSymbols.ValidateDynamicVariables(state, StoryExecutionContext.Empty);
        if (IsRetired) throw new InvalidOperationException("会话已关闭。");
        if ((Payments.Pending || ModState.HasPendingMemories) && !stopPlayTime)
            throw new InvalidOperationException("请在结算结束后再切换周目。");
        ModState.ReplaceSlot(values, state.Party);
        Payments.Rollback();
        Generation++;
        History.Reset(Generation, IsRetired);
        if (stopPlayTime)
        {
            PlayTimeService.Stop();
            PlayTimeService.ResetInterval();
        }
        State = state;
        State.Party.BindGrowthLimit(CharacterResourceLimitPolicy.GetMaxHpMp, Config, () => State.Adventure.Round);
        Execution.Reset();
    }

    public void ReplaceProfile(GameProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);
        if (Payments.Pending || ModState.HasPendingMemories) throw new InvalidOperationException("结算中不能更换档案。");
        Payments.Validate(State.PaymentSnapshot(), profile);
        State.Rewards.RequireSubsetOf(profile.Rewards);
        if (State.PendingChallenge is { } pending && profile.Rewards.Find(pending.ChallengeId) != null)
            throw new InvalidOperationException("本次挑战已经结算。");
        ModState.SetProfile(profile);
        Profile = profile;
    }

    private sealed class SharedRandomService : IRandomService
    {
        public static SharedRandomService Instance { get; } = new();
        public double NextDouble() => Random.Shared.NextDouble();
        public int NextInt(int minInclusive, int maxExclusive) => Random.Shared.Next(minInclusive, maxExclusive);
    }
}
