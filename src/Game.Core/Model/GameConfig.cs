namespace Game.Core.Model;

public sealed class GameConfig
{
	public string MainMenuMusic { get; init; } = string.Empty;
	public string MainMenuBackground { get; init; } = string.Empty;
	public double RoundEnemyAttackAddRatio { get; init; } = 0.1d;
	public double RoundEnemyDefenceAddRatio { get; init; } = 0.08d;
	public double RoundEnemyHpAddRatio { get; init; } = 0.15d;
	public double RoundEnemyMpAddRatio { get; init; } = 0.15d;
	public int RoundsPerMaxSkillLevelIncrease { get; init; } = 2;
	public int RoundsPerNpcSkillLevelIncrease { get; init; } = 2;
	public int DefaultMaxBattleSpTime { get; init; } = 3000;
	public bool ConsoleEnabled { get; init; } = true;
	public int ChestBaseCapacity { get; init; } = 16;
	public int ChestPerRoundCapacity { get; init; } = 6;
	public int MaxExternalSkillCount { get; init; } = 12;
	public int MaxInternalSkillCount { get; init; } = 8;
	public int MaxAttribute { get; init; } = 300;
	public int MiniGameMaxAttribute { get; init; } = 70;
	public ItemRequirementStatSource ItemRequirementStatSource { get; init; } = ItemRequirementStatSource.Final;
	public bool MaximizeNewPartyCharacterSkills { get; init; } = true;
	public bool IgnoreSkillBookLevelLimit { get; init; }
	public int BaseExternalSkillMaxLevel { get; init; } = 10;
	public int BaseInternalSkillMaxLevel { get; init; } = 10;
	public int AbsoluteSkillMaxLevel { get; init; } = 20;
	public int MaxHpMp { get; init; } = 10000;
	public int MaxHpMpPerRound { get; init; } = 1000;
	public int MaxLevel { get; init; } = 30;
	public int BattlePlayerTeam { get; init; } = 1;
	public double BattleGoldDropChance { get; init; } = 0.005d;
	public double OrdinaryBattleDropChance { get; init; } = 0.1d;
	public double HardModeCanzhangDropRate { get; init; } = 0.015d;
	public double CrazyModeCanzhangDropRate { get; init; } = 0.03d;
	public double CrazyModeCanzhangDropRatePerRound { get; init; } = 0.005d;
	public double CanzhangMaxHardSkill { get; init; } = 8d;
	public double CanzhangMaxHardInternalSkill { get; init; } = 8d;
	public double CanzhangDropRateInternalRate { get; init; } = 2d;
	public List<EquipmentRandomAffixCountWeight> EquipmentRandomAffixCountWeights { get; init; } = [];
	public string InitialStorySegmentId { get; init; } = string.Empty;
	public List<string> SelectablePortraitIds { get; init; } = [];

	public List<string> RandomBattleMusics { get; init; } = [];
	public List<string> EnemyRandomTalentIds { get; init; } = [];
	public List<string> EnemyRandomTalentCrazy1Ids { get; init; } = [];
	public List<string> EnemyRandomTalentCrazy2Ids { get; init; } = [];
	public List<string> EnemyRandomTalentCrazy3Ids { get; init; } = [];
	public List<string> LegendFemaleVoiceSfxIds { get; init; } = [];
	public List<string> LegendMaleVoiceSfxIds { get; init; } = [];
	public List<string> LegendEffectSfxIds { get; init; } = [];
	public List<string> ZhenlongWeaponRewardIds { get; init; } = [];
	public List<string> ZhenlongArmorRewardIds { get; init; } = [];
	public List<string> ZhenlongAccessoryRewardIds { get; init; } = [];
	public List<string> RandomSoldierTemplateIds { get; init; } = [];

	public string LightnessTrainer { get; init; } = "教习";
	public string StrengthTrainer { get; init; } = "教习";
	public HashSet<string> UniqueTrainingRewardIds { get; init; } = new(StringComparer.Ordinal);
	public List<string> StrengthTrainingItemIds { get; init; } = [];
	public List<LightnessTrainingRewardTier> LightnessTrainingRewards { get; init; } = [];

	public List<string> InitialPartyCharacterIds { get; init; } = ["主角"];
}

public sealed record LightnessTrainingRewardTier(
	int MinSeconds, int? MaxSeconds, IReadOnlyList<string> ItemIds, string Dialogue)
{
	public bool Contains(int seconds) => seconds >= MinSeconds && (MaxSeconds is null || seconds <= MaxSeconds.Value);
}

public sealed record EquipmentRandomAffixCountWeight(int Count, int Weight);

public enum ItemRequirementStatSource
{
	Final,
	Base,
}
