using Game.Core.Abstractions;
using Game.Core.Model;
using Game.Core.Persistence;

namespace Game.Application;

public sealed class SaveGameService
{
	private readonly GameSession _session;
	private readonly IDiagnosticLogger _logger;

	public SaveGameService(GameSession session, IDiagnosticLogger? logger = null)
	{
		_session = session;
		_logger = logger ?? NullDiagnosticLogger.Instance;
	}

	private GameState State => _session.State;
	private IContentRepository ContentRepository => _session.ContentRepository;

	public SaveGame CreateSave()
	{
		if (!_session.Execution.CanSave)
		{
			throw new InvalidOperationException("当前流程尚未回到可存档状态。");
		}
		return CaptureSave();
	}

	internal SaveGame CaptureSave()
	{
		_session.PlayTimeService.Checkpoint();
		var saveGame = SaveGame.Create(
			State.Adventure,
			State.Party,
			State.Inventory,
			State.Chest,
			State.EquipmentInstanceFactory,
			State.Currency,
			State.Clock,
			State.Location,
			State.MapEventProgress,
			State.WorldTriggers,
			State.Story,
			State.Journal,
			State.Shop,
			State.SpecialBattle,
			State.MiniGame,
			State.PlayTimeSeconds) with { ModValues = _session.ModState.Snapshot(), Payments = State.PaymentSnapshot(),
                Rewards = State.Rewards.Keys(), Challenge = State.PendingChallenge?.Copy() };
		_logger.Info($"Created save game with {saveGame.Characters.Count} character(s).");
		return saveGame;
	}

	public void LoadSave(SaveGame saveGame)
	{
		RestoreState(saveGame);
		_session.Events.Publish(new SaveLoadedEvent());
		_logger.Info($"Loaded save game with {saveGame.Characters.Count} character(s).");
	}

	internal void RestoreState(SaveGame saveGame)
	{
		ArgumentNullException.ThrowIfNull(saveGame);
		if (saveGame.Version is < SaveGame.MinSupportedVersion or > SaveGame.CurrentVersion)
		{
			throw new InvalidDataException($"无法读取存档版本 {saveGame.Version}。");
		}

		if (saveGame.Party.ReserveGroups is { Count: > 0 } &&
		    !_session.Capabilities.Enabled.Contains(Mods.ModCapabilities.PartyTransfer))
			throw new InvalidDataException("该存档包含带装暂离成员，请先启用 party.transfer 所属的内容包。");

		if (saveGame.Party.Companions is { Count: > 0 } &&
            !_session.Capabilities.Enabled.Contains(Mods.ModCapabilities.Companions))
            throw new InvalidDataException("存档含主从记录，需要 party.companions。");

        if (!_session.Capabilities.Enabled.Contains(Mods.ModCapabilities.Mastery) &&
            (saveGame.Characters.Any(c => c.ExternalSkills.Any(x => x.Mastery != null) ||
                c.InternalSkills.Any(x => x.Mastery != null) || c.EquippedItems.Values.Any(e => e.Practice != null)) ||
             saveGame.Inventory.Entries.Concat(saveGame.Chest?.Inventory.Entries ?? [])
                .OfType<EquipmentInstanceInventoryEntryRecord>().Any(e => e.Equipment.Practice != null)))
            throw new InvalidDataException("存档含武学曲线或研习记录，需要 skill.mastery。");

        if (!_session.Capabilities.Enabled.Contains(Mods.ModCapabilities.Forge) &&
		    (saveGame.Characters.Any(c => c.EquippedItems.Values.Any(e => e.UpgradeId != null)) ||
		     saveGame.Inventory.Entries.Concat(saveGame.Chest?.Inventory.Entries ?? [])
			     .OfType<EquipmentInstanceInventoryEntryRecord>().Any(e => e.Equipment.UpgradeId != null)))
			throw new InvalidDataException("存档含升阶装备，需要 equipment.crafting。");

		if (!_session.Capabilities.Enabled.Contains(Mods.ModCapabilities.SkillSources) &&
		    (saveGame.Characters.Any(c => c.EquippedItems.Values.Any(e => e.GrantedSkill != null)) ||
		     saveGame.Inventory.Entries.Concat(saveGame.Chest?.Inventory.Entries ?? [])
		        .OfType<EquipmentInstanceInventoryEntryRecord>().Any(e => e.Equipment.GrantedSkill != null)))
			throw new InvalidDataException("存档含借招装备，需启用 skill.sources。");

		if (!_session.Capabilities.Enabled.Contains(Mods.ModCapabilities.RuleContext) &&
		    (saveGame.MapEventProgress.Shared is { Count: > 0 } || saveGame.Party.Relations is { Count: > 0 } ||
		     saveGame.StoryState?.TimeKeys?.Any(t => t.LimitSlots.HasValue) == true))
			throw new InvalidDataException("该存档含扩展事件、关系或时辰期限，需要 rules.context。");

		if (saveGame.Characters.Any(c => c.Growth != null) &&
		    !_session.Capabilities.Enabled.Contains(Mods.ModCapabilities.Growth))
			throw new InvalidDataException("该存档含成长记录，需要 rules.growth。");

		if (saveGame.Characters.Any(c => c.Marks is { Count: > 0 }) &&
		    !_session.Capabilities.Enabled.Contains(Mods.ModCapabilities.Foundation))
			throw new InvalidDataException("该存档含角色标记，需要 rules.foundation。");

		if (saveGame.StoryState?.Exchanges is { Count: > 0 } &&
		    !_session.Capabilities.Enabled.Contains(Mods.ModCapabilities.RuleTables))
			throw new InvalidDataException("该存档含结算凭据，需要 data.tables。");

		if (saveGame.StoryState?.ResourceChanges is { Count: > 0 } &&
		    !_session.Capabilities.Supports(Mods.ModCapabilities.StoryFlow, "1.1"))
			throw new InvalidDataException("该存档含单项收支凭据，需要 story.flow 1.1。");

		var adventure = saveGame.RestoreAdventureState();
		var characters = saveGame.RestoreCharacters(ContentRepository, _session.Config);
		var party = saveGame.RestoreParty(characters);
		var inventory = saveGame.RestoreInventory(ContentRepository);
		var chest = saveGame.RestoreChestState(ContentRepository);
		var equipmentInstanceFactory = saveGame.RestoreEquipmentInstanceFactory();
		var currency = saveGame.RestoreCurrency();
		var clock = saveGame.RestoreClock();
		var location = saveGame.RestoreLocation();
		var mapEventProgress = saveGame.RestoreMapEventProgress();
		var story = saveGame.RestoreStoryState();
		story.Encounters.Validate(ContentRepository.Encounters, StoryTimeKeyExpirationService.GetTotalTimeSlots(clock));
		if (story.Tasks.Count != 0 && !_session.Capabilities.Enabled.Contains(Mods.ModCapabilities.StoryFlow))
			throw new InvalidDataException("该存档包含任务续接记录，需要 story.flow。");
		foreach (var task in story.Tasks.Where(t => t.Status == "waiting"))
		{
			if (!ContentRepository.TryGetStorySegment(task.Target, out _) ||
			    task.Deadline != null && !ContentRepository.TryGetStorySegment(task.Deadline.TargetStoryId, out _))
				throw new InvalidDataException($"任务 {task.Key}/{task.Stage} 引用了不存在的续接或超时剧情。");
		}
		foreach (var timer in story.TimeKeys.Values)
			if (timer.LimitSlots.HasValue && timer.TargetStoryId.Length != 0 &&
			    !ContentRepository.TryGetStorySegment(timer.TargetStoryId, out _))
				throw new InvalidDataException($"期限 {timer.Key} 引用了不存在的剧情 {timer.TargetStoryId}。");
		var worldTriggers = saveGame.RestoreWorldTriggerState();
		var shop = saveGame.RestoreShopState();
		var journal = saveGame.RestoreJournal();
		var specialBattle = saveGame.RestoreSpecialBattleState();
		var miniGame = saveGame.RestoreMiniGameState();
		var state = new GameState();
        _session.Payments.Validate(saveGame.Payments, _session.Profile);
        _session.BattleRewards.Restore(state, saveGame.Rewards, _session.Profile);
        if (saveGame.Payments != null)
            foreach (var (key, stamp) in saveGame.Payments) state.RecordPayment(key,stamp);
		state.SetAdventure(adventure);
		state.SetParty(party);
        if (saveGame.Challenge is { } checkpoint)
        {
            SeriesCursor.Check(_session, checkpoint, party);
            state.SetPendingChallenge(checkpoint.Copy());
        }
		state.SetInventory(inventory);
		state.SetChest(chest);
		state.SetEquipmentInstanceFactory(equipmentInstanceFactory);
		state.SetCurrency(currency);
		state.SetClock(clock);
		state.SetLocation(location);
		state.SetMapEventProgress(mapEventProgress);
		state.SetWorldTriggers(worldTriggers);
		state.SetShop(shop);
		state.SetStory(story);
		state.SetJournal(journal);
		state.SetSpecialBattle(specialBattle);
		state.SetMiniGame(miniGame);
		state.SetPlayTimeSeconds(saveGame.PlayTimeSeconds);
		_session.ReplaceState(state, stopPlayTime: true, saveGame.ModValues);
		_session.ProfileService.RecordRoundReached(adventure.Round);
	}
}
