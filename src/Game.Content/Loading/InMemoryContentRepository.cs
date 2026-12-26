using System.Diagnostics.CodeAnalysis;
using Game.Core.Abstractions;
using Game.Core.Definitions;
using Game.Core.Definitions.Skills;
using Game.Core.Story;

namespace Game.Content.Loading;

public sealed class InMemoryContentRepository : IContentRepository
{
	public ReadingConditionCatalog ReadingConditions { get; internal set; } = ReadingConditionCatalog.Empty;
	internal IReadOnlyDictionary<string, ReadingConditionSource> ConditionSources { get; set; } =
		new Dictionary<string, ReadingConditionSource>(StringComparer.Ordinal);
	public ReadingTextCatalog ReadingTexts { get; internal set; } = ReadingTextCatalog.Empty;
	public TaskReminderCatalog TaskReminders { get; internal set; } = TaskReminderCatalog.Empty;
	public EncounterCatalog Encounters { get; internal set; } = EncounterCatalog.Empty;
	public StoryPreviewCatalog StoryPreviews { get; internal set; } = StoryPreviewCatalog.Empty;
	public StoryOptionCatalog StoryOptions { get; internal set; } = StoryOptionCatalog.Empty;
	public ReadingDocumentCatalog ReadingDocuments { get; internal set; } = ReadingDocumentCatalog.Empty;
	public ReadingButtonCatalog ReadingButtons { get; internal set; } = ReadingButtonCatalog.Empty;
	public RuleTextCatalog Texts { get; internal set; } = RuleTextCatalog.Empty;
	public IReadOnlyList<LanguagePack> LanguagePacks { get; internal set; } = [];
	public GameLanguages? PrimaryLanguages { get; internal set; }
	public ILanguageCatalog? Languages { get; internal set; }
	public DataTextCatalog DataTexts { get; internal set; } = DataTextCatalog.Empty;
	public InfoPanelCatalog Panels { get; internal set; } = InfoPanelCatalog.Empty;
	public BattleFeedbackCatalog Feedback { get; internal set; } = BattleFeedbackCatalog.Empty;
	public BattleVisualCatalog Visuals { get; internal set; } = BattleVisualCatalog.Empty;
	public SoundCatalog Sounds { get; internal set; } = SoundCatalog.Empty;
	public PresentationTiming Timing { get; internal set; } = PresentationTiming.Default;
	public RuleCatalog Tables { get; internal set; } = RuleCatalog.Empty;
	internal IReadOnlyDictionary<string, Version>? FlowReaders { get; set; }
	internal IReadOnlySet<string>? ForgeReaders { get; set; }
    internal IReadOnlySet<string>? ForgeKeys { get; set; }
    internal IReadOnlySet<string>? MasteryReaders { get; set; }
    internal IReadOnlySet<string>? CompanionsReaders { get; set; }
    internal IReadOnlySet<string>? PaymentsReaders { get; set; }
    internal IReadOnlySet<string>? GrowthReaders { get; set; }
    internal IReadOnlySet<string>? FoundationMarks { get; set; }
    internal IReadOnlySet<string>? FoundationReaders { get; set; }
	internal IReadOnlySet<string>? ContextReaders { get; set; }
	internal IReadOnlySet<string>? PulseOwners { get; set; }
	internal IReadOnlySet<string>? TrainingOwners { get; set; }
	internal IReadOnlySet<string>? SkillRecordReaders { get; set; }
	internal IReadOnlySet<string>? TableReaders { get; set; }
	internal IReadOnlySet<string>? ConstantReaders { get; set; }
	public IReadOnlyDictionary<string, GameConstant> Constants { get; internal set; } =
		System.Collections.Frozen.FrozenDictionary<string, GameConstant>.Empty;
	internal IReadOnlySet<string>? BattleModeReaders { get; set; }
	internal IReadOnlySet<string>? DeploymentReaders { get; set; }
	internal IReadOnlySet<string>? EncounterReaders { get; set; }
	internal IReadOnlySet<string>? RewardReaders { get; set; }
	internal IReadOnlySet<string>? StatisticsReaders { get; set; }
	internal IReadOnlySet<string>? CarryReaders { get; set; }
	internal IReadOnlySet<string>? SeriesReaders { get; set; }
	internal IReadOnlySet<string>? CenterValueReaders { get; set; }
	internal IReadOnlySet<string>? StrategyReaders { get; set; }
	internal IReadOnlySet<string>? CandidateReaders { get; set; }
	internal IReadOnlySet<string>? ControlReaders { get; set; }
	internal IReadOnlySet<string>? ObjectiveReaders { get; set; }
	internal IReadOnlySet<string>? FieldReaders { get; set; }
	public IReadOnlyDictionary<string, BattleEntry> BattleEntries { get; internal set; } =
		System.Collections.Frozen.FrozenDictionary<string, BattleEntry>.Empty;
	public required Dictionary<string, BattleDefinition> Battles { get; init; }
	public required Dictionary<string, ScopedBattleEffectDefinition> ScopedBattleEffects { get; init; }
	public required Dictionary<string, CharacterDefinition> Characters { get; init; }
	public required Dictionary<string, ExternalSkillDefinition> ExternalSkills { get; init; }
	public required Dictionary<string, GameTipDefinition> GameTips { get; init; }
	public required Dictionary<string, GrowTemplateDefinition> GrowTemplates { get; init; }
	public required Dictionary<string, InternalSkillDefinition> InternalSkills { get; init; }
	public required Dictionary<string, MapDefinition> Maps { get; init; }
	public required List<WorldTriggerDefinition> WorldTriggers { get; init; }
	public required Dictionary<string, ResourceDefinition> Resources { get; init; }
	public required OrderedDictionary<string, SectDefinition> Sects { get; init; }
	public required Dictionary<string, ShopDefinition> Shops { get; init; }
	public required Dictionary<string, SpecialSkillDefinition> SpecialSkills { get; init; }
	public required Dictionary<string, StoryScript> StoryScripts { get; init; }
	public required Dictionary<string, StorySegmentEntry> StorySegments { get; init; }
	internal HashSet<string> DialogueKeys { get; } = new(StringComparer.Ordinal);
	public required Dictionary<string, ItemDefinition> Items { get; init; }
	public Dictionary<string, ItemTagDefinition> ItemTags { get; init; } = new(StringComparer.Ordinal);
	public required List<EquipmentRandomAffixTableDefinition> EquipmentRandomAffixTables { get; init; }
	public required Dictionary<string, BuffDefinition> Buffs { get; init; }
	public required Dictionary<string, TalentDefinition> Talents { get; init; }
	public required Dictionary<string, EquipmentDefinition> Equipments { get; init; }
	private IReadOnlyList<LegendSkillDefinition> _legendSkills = [];
	private Dictionary<string, IReadOnlyList<LegendSkillDefinition>> _legendSkillsByStartSkill = new(StringComparer.Ordinal);
	public required IReadOnlyList<LegendSkillDefinition> LegendSkills
	{
		get => _legendSkills;
		init
		{
			_legendSkills = Array.AsReadOnly(value.ToArray());
			_legendSkillsByStartSkill = _legendSkills
				.GroupBy(definition => definition.StartSkill, StringComparer.Ordinal)
				.ToDictionary(group => group.Key,
					group => (IReadOnlyList<LegendSkillDefinition>)Array.AsReadOnly(group.ToArray()),
					StringComparer.Ordinal);
		}
	}
	public required Dictionary<string, TowerDefinition> Towers { get; init; }

	public BattleDefinition GetBattle(string id) => Battles[id];
	public bool TryGetBattle(string id, [NotNullWhen(true)] out BattleDefinition? definition) =>
		Battles.TryGetValue(id, out definition);
	public IReadOnlyCollection<BattleDefinition> GetBattles() => Battles.Values;
	public ScopedBattleEffectDefinition GetScopedBattleEffect(string id) => ScopedBattleEffects[id];
	public bool TryGetScopedBattleEffect(string id, [NotNullWhen(true)] out ScopedBattleEffectDefinition? definition) =>
		ScopedBattleEffects.TryGetValue(id, out definition);
	public IReadOnlyCollection<ScopedBattleEffectDefinition> GetScopedBattleEffects() => ScopedBattleEffects.Values;

	public CharacterDefinition GetCharacter(string id) => Characters[id];
	public bool TryGetCharacter(string id, [NotNullWhen(true)] out CharacterDefinition? definition) =>
		Characters.TryGetValue(id, out definition);
	public IReadOnlyCollection<CharacterDefinition> GetCharacters() => Characters.Values;
	public IReadOnlyCollection<ItemDefinition> GetItems() => Items.Values;
	public IReadOnlyCollection<ItemTagDefinition> GetItemTags() => ItemTags.Values;
	public ItemTagDefinition GetItemTag(string id) => ItemTags[id];
	public bool TryGetItemTag(string id, [NotNullWhen(true)] out ItemTagDefinition? definition) =>
		ItemTags.TryGetValue(id, out definition);

	public ExternalSkillDefinition GetExternalSkill(string id) => ExternalSkills[id];
	public bool TryGetExternalSkill(string id, [NotNullWhen(true)] out ExternalSkillDefinition? definition) =>
		ExternalSkills.TryGetValue(id, out definition);
	public IReadOnlyCollection<ExternalSkillDefinition> GetExternalSkills() => ExternalSkills.Values;

	public GameTipDefinition GetGameTip(string id) => GameTips[id];
	public bool TryGetGameTip(string id, [NotNullWhen(true)] out GameTipDefinition? definition) =>
		GameTips.TryGetValue(id, out definition);

	public GrowTemplateDefinition GetGrowTemplate(string id) => GrowTemplates[id];
	public bool TryGetGrowTemplate(string id, [NotNullWhen(true)] out GrowTemplateDefinition? definition) =>
		GrowTemplates.TryGetValue(id, out definition);

	public InternalSkillDefinition GetInternalSkill(string id) => InternalSkills[id];
	public bool TryGetInternalSkill(string id, [NotNullWhen(true)] out InternalSkillDefinition? definition) =>
		InternalSkills.TryGetValue(id, out definition);
	public IReadOnlyCollection<InternalSkillDefinition> GetInternalSkills() => InternalSkills.Values;

	public MapDefinition GetMap(string id) => Maps[id];
	public bool TryGetMap(string id, [NotNullWhen(true)] out MapDefinition? definition) =>
		Maps.TryGetValue(id, out definition);

	public IReadOnlyList<WorldTriggerDefinition> GetWorldTriggers() => WorldTriggers;

	public ResourceDefinition GetResource(string id) => Resources[id];
	public bool TryGetResource(string id, [NotNullWhen(true)] out ResourceDefinition? definition) =>
		Resources.TryGetValue(id, out definition);

	public SectDefinition GetSect(string id) => Sects[id];
	public bool TryGetSect(string id, [NotNullWhen(true)] out SectDefinition? definition) =>
		Sects.TryGetValue(id, out definition);

	public ShopDefinition GetShop(string id) => Shops[id];
	public bool TryGetShop(string id, [NotNullWhen(true)] out ShopDefinition? definition) =>
		Shops.TryGetValue(id, out definition);

	public SpecialSkillDefinition GetSpecialSkill(string id) => SpecialSkills[id];
	public bool TryGetSpecialSkill(string id, [NotNullWhen(true)] out SpecialSkillDefinition? definition) =>
		SpecialSkills.TryGetValue(id, out definition);

	public StoryScript GetStoryScript(string id) => StoryScripts[id];
	public bool TryGetStoryScript(string id, [NotNullWhen(true)] out StoryScript? script) =>
		StoryScripts.TryGetValue(id, out script);

	public StorySegmentEntry GetStorySegment(string id) => StorySegments[id];
	public bool TryGetStorySegment(string id, [NotNullWhen(true)] out StorySegmentEntry? entry) =>
		StorySegments.TryGetValue(id, out entry);

	public ItemDefinition GetItem(string id) => Items[id];
	public bool TryGetItem(string id, [NotNullWhen(true)] out ItemDefinition? definition) =>
		Items.TryGetValue(id, out definition);

	public BuffDefinition GetBuff(string id) => Buffs[id];
	public bool TryGetBuff(string id, [NotNullWhen(true)] out BuffDefinition? definition) =>
		Buffs.TryGetValue(id, out definition);

	public TalentDefinition GetTalent(string id) => Talents[id];
	public bool TryGetTalent(string id, [NotNullWhen(true)] out TalentDefinition? definition) =>
		Talents.TryGetValue(id, out definition);

	public EquipmentDefinition GetEquipment(string id) => Equipments[id];
	public bool TryGetEquipment(string id, [NotNullWhen(true)] out EquipmentDefinition? definition) =>
		Equipments.TryGetValue(id, out definition);
	public IReadOnlyList<EquipmentRandomAffixTableDefinition> GetEquipmentRandomAffixTables() => EquipmentRandomAffixTables;

	public IReadOnlyList<LegendSkillDefinition> GetLegendSkills() => LegendSkills;
	public IReadOnlyList<LegendSkillDefinition> GetLegendSkillsFor(string startSkillId) =>
		_legendSkillsByStartSkill.GetValueOrDefault(startSkillId) ?? Array.Empty<LegendSkillDefinition>();
	public IReadOnlyList<ResourceDefinition> GetResourcesByGroup(string group)
	{
		ArgumentException.ThrowIfNullOrWhiteSpace(group);

		return Resources.Values
			.Where(resource => string.Equals(resource.Group, group, StringComparison.Ordinal))
			.ToList();
	}

	public TowerDefinition GetTower(string id) => Towers[id];
	public bool TryGetTower(string id, [NotNullWhen(true)] out TowerDefinition? definition) =>
		Towers.TryGetValue(id, out definition);
	public IReadOnlyCollection<TowerDefinition> GetTowers() => Towers.Values;
}
