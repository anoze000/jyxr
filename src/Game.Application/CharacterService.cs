using Game.Core.Abstractions;
using Game.Core.Definitions;
using Game.Core.Definitions.Skills;
using Game.Core.Model;
using Game.Core.Model.Character;
using Game.Core.Model.Skills;

namespace Game.Application;

public sealed partial class CharacterService
{
    private readonly GameSession _session;

    public CharacterService(GameSession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        _session = session;
    }

    private GameState State => _session.State;
    private IContentRepository ContentRepository => _session.ContentRepository;
    private GameConfig Config => _session.Config;
    private SkillMaxLevelPolicy SkillMaxLevelPolicy => _session.SkillMaxLevelPolicy;
    private CharacterResourceLimitPolicy CharacterResourceLimitPolicy => _session.CharacterResourceLimitPolicy;

    public void RenameCharacter(string characterId, string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        var character = GetPartyMember(characterId);
        character.Name = name;
        PublishCharacterChanged(character);
    }

    public void SetCharacterPortrait(string characterId, string portrait)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(portrait);
        var character = GetPartyMember(characterId);
        character.Portrait = portrait;
        PublishCharacterChanged(character);
    }

    public void SetCharacterModel(string characterId, string model)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(model);
        var character = GetPartyMember(characterId);
        character.Model = model;
        PublishCharacterChanged(character);
    }

    public void SetGrowTemplate(string characterId, string growTemplateId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(growTemplateId);
        var character = GetPartyMember(characterId);
        if (character.Growth is { } plan)
        {
            if (!ContentRepository.TryGetGrowTemplate(growTemplateId, out _))
                throw new InvalidOperationException("未知成长模板。");
            if (plan.RejectOverflow && Capacity(character, growTemplateId).Overflow)
                throw new InvalidOperationException("切换模板会超过武学容量。");
        }
        character.GrowTemplateId = growTemplateId;
        if (character.Growth != null && Capacity(character).Overflow)
        {
            PublishToastAndCharacterChanged(character, _session.Display.Ui("narrative.capacity"));
            return;
        }
        PublishCharacterChanged(character);
    }

    public void SetBattleAiType(string characterId, BattleAiType aiType)
    {
        var character = GetPartyMember(characterId);
        if (character.AiType == aiType)
        {
            return;
        }

        character.SetAiType(aiType);
        PublishCharacterChanged(character);
    }

    public void ReplaceBaseStats(string characterId, IReadOnlyDictionary<StatType, int> stats)
    {
        ArgumentNullException.ThrowIfNull(stats);
        var character = GetPartyMember(characterId);
        character.BaseStats.Clear();
        foreach (var (statType, value) in stats)
        {
            if (value < 0)
            {
                throw new InvalidOperationException($"Base stat '{statType}' cannot be less than zero.");
            }

            if (value > 0)
            {
                character.BaseStats[statType] = value;
            }
        }

        // character.RebuildSnapshot();
        PublishCharacterChanged(character);
    }

    public void AddBaseStat(string characterId, string statName, int value)
    {
        var character = GetPartyMember(characterId);
        var statType = StatCatalog.Parse(statName);
        int before = character.GetBaseStat(statType);
        character.AddBaseStat(statType, value);
        if (CharacterResourceLimitPolicy.IsBaseResourceStat(statType))
        {
            CharacterResourceLimitPolicy.ClampBaseResourceStat(character, statType);
            character.ClampBattleResources();
        }

        int actual = value;
        if (_session.History.Enabled)
        {
            int after = character.GetBaseStat(statType);
            _session.History.Change($"{_session.Display.Name(character)} · {_session.Display.Stat(statType)}", before, after, value);
            actual = after - before;
        }
        PublishToastAndCharacterChanged(character, $"{_session.Display.Name(character)} {_session.Display.Stat(statType)} {actual:+0;-0;0}");
    }

    public void ScaleStats(string characterId, double ratio)
    {
        if (ratio is < 0 or > 1)
        {
            throw new ArgumentOutOfRangeException(nameof(ratio), "Stat scale must be between 0 and 1.");
        }

        var character = GetPartyMember(characterId);

        var prior = _session.History.Enabled
            ? StatCatalog.MinusMaxPointsStats.ToDictionary(stat => stat, stat => character.GetBaseStat(stat))
            : null;
        foreach (var statType in StatCatalog.MinusMaxPointsStats)
        {
            var currentValue = character.GetBaseStat(statType);
            var targetValue = (int)(currentValue * ratio);
            var delta = targetValue - currentValue;
            if (delta != 0)
            {
                character.AddBaseStat(statType, delta);
            }
        }
        CharacterResourceLimitPolicy.ClampBaseResourceStats(character);
        character.ClampBattleResources();

        var currentPoints = character.UnspentStatPoints;
        var targetPoints = (int)(currentPoints * ratio);
        if (targetPoints != currentPoints)
        {
            character.SetUnspentStatPoints(targetPoints);
        }
        if (prior != null)
        {
            foreach (var (stat, old) in prior)
                if (old != character.GetBaseStat(stat))
                    _session.History.Change($"{_session.Display.Name(character)} · {_session.Display.Stat(stat)}", old, character.GetBaseStat(stat));
            if (currentPoints != character.UnspentStatPoints)
                _session.History.Change($"{_session.Display.Name(character)} · {_session.Display.Ui("narrative.free_points")}", currentPoints, character.UnspentStatPoints);
        }
        PublishToastAndCharacterChanged(character, _session.Display.Ui("narrative.scale", _session.Display.Name(character), $"{ratio:P0}"));
    }

    public void AllocateStat(string characterId, StatType statType, int points = 1)
    {
        var character = GetPartyMember(characterId);
        character.AllocateStat(statType, points);
        PublishCharacterChanged(character);
    }

    public void GrantStatPoints(string characterId, int points)
    {
        var character = GetPartyMember(characterId);
        int before = character.UnspentStatPoints;
        character.GrantStatPoints(points);
        if (_session.History.Enabled)
            _session.History.Change($"{_session.Display.Name(character)} · {_session.Display.Ui("narrative.free_points")}", before, character.UnspentStatPoints, points);
        PublishToastAndCharacterChanged(character, _session.Display.Ui("narrative.add_points", _session.Display.Name(character), points));
    }

    public void TrainSkill(string actor, string kind, string id, int amount)
    {
        var skill = MasteryQueries.Find(_session, actor, kind, id);
        ArgumentOutOfRangeException.ThrowIfNegative(amount);
        if (amount == 0) return;
        SkillExperienceProgression.TryAddExperience(skill, amount, SkillMaxLevelPolicy.GetMaxLevel(skill), _session.RandomService);
        PublishCharacterChanged(skill.Owner);
    }

    public void GainExperience(string characterId, int experience)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(experience);
        if (experience == 0)
        {
            return;
        }

        var character = GetPartyMember(characterId);
        var change = CharacterExperienceProgression.TryAddExperience(
            character,
            experience,
            Config.MaxLevel,
            () => ResolveGrowTemplate(character), companionTemplate: ResolveGrowTemplate);
        foreach (var share in change.Shared)
        {
            if (share.LeveledUp)
            {
                CharacterResourceLimitPolicy.ClampBaseResourceStats(share.Character);
                share.Character.ClampBattleResources();
                _session.Events.Publish(new CharacterLeveledUpEvent(share.Character.Id,share.OldLevel,share.NewLevel));
            }
            PublishCharacterChanged(share.Character);
        }
        if (change.LeveledUp)
        {
            CharacterResourceLimitPolicy.ClampBaseResourceStats(character);
            character.ClampBattleResources();

            _session.Events.Publish(new CharacterLeveledUpEvent(character.Id, change.OldLevel, change.NewLevel));
        }

        PublishCharacterChanged(character);
    }

    public void LevelUp(string characterId, int levels = 1)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(levels);

        var character = GetPartyMember(characterId);
        if (character.Level >= Config.MaxLevel)
        {
            return;
        }

        if (character.Growth is { } plan)
        {
            int goal = (int)Math.Min((long)character.Level + levels, Math.Min(plan.MaxLevel, Config.MaxLevel));
            if (goal > character.Level) GainExperience(characterId, Math.Max(0, plan.Minimum(goal) - character.Experience));
            return;
        }
        var targetLevel = Math.Min(character.Level + levels, Config.MaxLevel);
        if (targetLevel <= character.Level)
        {
            return;
        }

        var currentLevelStartExperience = CharacterLevelProgression.GetTotalExperienceRequiredForLevel(character.Level);
        var requiredTotalExperience = CharacterLevelProgression.GetTotalExperienceRequiredForLevel(targetLevel);
        GainExperience(characterId, requiredTotalExperience - currentLevelStartExperience);
    }

    public void LearnAny(string characterId, string targetId, int level = 1)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(level);
        var character = GetPartyMember(characterId);
        switch (ResolveLearnableKind(targetId, "learn"))
        {
            case LearnableKind.External: GrantExternalSkill(character, targetId, level); break;
            case LearnableKind.Internal: GrantInternalSkill(character, targetId, level); break;
            case LearnableKind.Special: LearnSpecialSkill(character, targetId); break;
            case LearnableKind.Talent: LearnTalent(character, targetId); break;
        }
    }

    public void LearnExternalSkill(string characterId, string skillId, int level = 1)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(level);
        GrantExternalSkill(GetPartyMember(characterId), skillId, level);
    }

    public void LearnInternalSkill(string characterId, string skillId, int level = 1)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(level);
        GrantInternalSkill(GetPartyMember(characterId), skillId, level);
    }

    public void LearnSpecialSkill(string characterId, string skillId) =>
        LearnSpecialSkill(GetPartyMember(characterId), skillId);

    public void LearnTalent(string characterId, string talentId) =>
        LearnTalent(GetPartyMember(characterId), talentId);

    public void GrantExternalSkill(CharacterInstance character, string skillId, int level = 1)
    {
        ArgumentNullException.ThrowIfNull(character);
        var externalSkill = ContentRepository.GetExternalSkill(skillId);
        ApplyGrantedExternalSkill(character, externalSkill, ResolveAbsoluteSkillLevel(level));
    }

    public void StudyExternalSkillFromBook(CharacterInstance character, string skillId, int level = 1)
    {
        ArgumentNullException.ThrowIfNull(character);
        var externalSkill = ContentRepository.GetExternalSkill(skillId);
        if (character.GetExternalSkillLevel(externalSkill.Id) is null &&
            character.GetExternalSkills().Count >= Capacity(character).External)
        {
            throw new InvalidOperationException("External skill count limit reached.");
        }

        ApplyGrantedExternalSkill(character, externalSkill, ResolveExternalSkillMaxLevel(externalSkill, level));
    }

    public void GrantInternalSkill(CharacterInstance character, string skillId, int level = 1)
    {
        ArgumentNullException.ThrowIfNull(character);
        var internalSkill = ContentRepository.GetInternalSkill(skillId);
        ApplyGrantedInternalSkill(character, internalSkill, ResolveAbsoluteSkillLevel(level));
    }

    public void StudyInternalSkillFromBook(CharacterInstance character, string skillId, int level = 1)
    {
        ArgumentNullException.ThrowIfNull(character);
        var internalSkill = ContentRepository.GetInternalSkill(skillId);
        if (character.GetInternalSkillLevel(internalSkill.Id) is null &&
            character.GetInternalSkills().Count >= Capacity(character).Internal)
        {
            throw new InvalidOperationException("Internal skill count limit reached.");
        }

        ApplyGrantedInternalSkill(character, internalSkill, ResolveInternalSkillMaxLevel(internalSkill, level));
    }

    public void UpgradeExternalSkillLevel(string characterId, string skillId, int levels)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(levels);
        var character = GetPartyMember(characterId);
        var definition = ContentRepository.GetExternalSkill(skillId);
        CheckRoom(character, skillId, false);
        PublishSkillUpgradeResult(
            character,
            character.UpgradeExternalSkillLevel(definition, levels, Math.Min(definition.Mastery?.MaxLevel ?? int.MaxValue, ResolveAbsoluteSkillMaxLevel())),
            _session.Display.Ui("narrative.external"));
    }

    public void UpgradeInternalSkillLevel(string characterId, string skillId, int levels)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(levels);
        var character = GetPartyMember(characterId);
        var definition = ContentRepository.GetInternalSkill(skillId);
        CheckRoom(character, skillId, true);
        PublishSkillUpgradeResult(
            character,
            character.UpgradeInternalSkillLevel(definition, levels, Math.Min(definition.Mastery?.MaxLevel ?? int.MaxValue, ResolveAbsoluteSkillMaxLevel())),
            _session.Display.Ui("narrative.internal"));
    }

    public void UpgradeSkillLevel(string characterId, string skillId, int levels = 1)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(levels);
        if (ContentRepository.TryGetExternalSkill(skillId, out _))
        {
            UpgradeExternalSkillLevel(characterId, skillId, levels);
            return;
        }

        if (ContentRepository.TryGetInternalSkill(skillId, out _))
        {
            UpgradeInternalSkillLevel(characterId, skillId, levels);
            return;
        }

        throw new InvalidOperationException($"Unknown levelable skill '{skillId}'.");
    }

    public void LearnTalent(CharacterInstance character, string talentId)
    {
        ArgumentNullException.ThrowIfNull(character);
        if (character.LearnTalent(ContentRepository.GetTalent(talentId)))
        {
            PublishToastAndCharacterChanged(
                character,
                _session.Display.Ui("narrative.talent", _session.Display.Name(character),
                    _session.Display.Read(ContentRepository.GetTalent(talentId), "name", talentId)),
                ToastTone.Important);
        }
    }

    public int GetTalentPointCapacity(CharacterInstance character)
    {
        ArgumentNullException.ThrowIfNull(character);
        return CharacterTalentPointCalculator.CalculateCapacity(character, ResolveGrowTemplate(character));
    }

    public static int GetSpentTalentPoints(CharacterInstance character)
    {
        ArgumentNullException.ThrowIfNull(character);
        return CharacterTalentPointCalculator.CalculateSpentPoints(character);
    }

    public void LearnSpecialSkill(CharacterInstance character, string specialSkillId)
    {
        ArgumentNullException.ThrowIfNull(character);
        if (character.LearnSpecialSkill(ContentRepository.GetSpecialSkill(specialSkillId)))
        {
            PublishToastAndCharacterChanged(
                character,
                _session.Display.Ui("narrative.special", _session.Display.Name(character),
                    _session.Display.Read(ContentRepository.GetSpecialSkill(specialSkillId), "name", specialSkillId)),
                ToastTone.Important);
        }
    }

    // 主动遗忘只接受当前名册持有的技能实例。剧情 remove 仍可强制卸下并移除内功。
    public bool CanForgetSkill(SkillInstance skill)
    {
        var owner = skill.Owner;
        return State.Party.TryGetCharacter(owner.Id, out var character) && ReferenceEquals(owner, character)
            && skill switch
            {
                ExternalSkillInstance external => owner.GetExternalSkills().Contains(external),
                InternalSkillInstance { IsEquipped: false } inner => owner.GetInternalSkills().Contains(inner),
                SpecialSkillInstance special => owner.GetSpecialSkills().Contains(special),
                _ => false,
            };
    }

    public IEnumerable<SkillInstance> GetForgettableSkills(CharacterInstance character) =>
        character.GetSpecialSkills().Cast<SkillInstance>()
            .Concat(character.GetExternalSkills())
            .Concat(character.GetInternalSkills())
            .Where(CanForgetSkill);

    public bool TryForgetSkill(SkillInstance skill)
    {
        if (!CanForgetSkill(skill)) return false;

        switch (skill)
        {
            case ExternalSkillInstance: RemoveExternalSkill(skill.Owner, skill.Id); break;
            case InternalSkillInstance: RemoveInternalSkill(skill.Owner, skill.Id); break;
            case SpecialSkillInstance: RemoveSpecialSkill(skill.Owner, skill.Id); break;
            default: return false;
        }
        return true;
    }

    public void RemoveAny(string characterId, string targetId)
    {
        var character = GetPartyMember(characterId);
        switch (ResolveLearnableKind(targetId, "remove"))
        {
            case LearnableKind.External: RemoveExternalSkill(character, targetId); break;
            case LearnableKind.Internal: RemoveInternalSkill(character, targetId); break;
            case LearnableKind.Special: RemoveSpecialSkill(character, targetId); break;
            case LearnableKind.Talent: RemoveTalent(character, targetId); break;
        }
    }

    public void RemoveExternalSkill(string characterId, string skillId) =>
        RemoveExternalSkill(GetPartyMember(characterId), skillId);

    public void RemoveInternalSkill(string characterId, string skillId) =>
        RemoveInternalSkill(GetPartyMember(characterId), skillId);

    public void RemoveSpecialSkill(string characterId, string skillId) =>
        RemoveSpecialSkill(GetPartyMember(characterId), skillId);

    public void RemoveTalent(string characterId, string talentId) =>
        RemoveTalent(GetPartyMember(characterId), talentId);

    public void RemoveExternalSkill(CharacterInstance character, string skillId)
    {
        ArgumentNullException.ThrowIfNull(character);
        ContentRepository.GetExternalSkill(skillId);
        if (!character.RemoveExternalSkill(skillId)) return;

        PublishToastAndCharacterChanged(character, _session.Display.Ui("narrative.remove_external", _session.Display.Name(character),
                _session.Display.Read(ContentRepository.GetExternalSkill(skillId), "name", skillId)));
    }

    public void RemoveInternalSkill(CharacterInstance character, string skillId)
    {
        ArgumentNullException.ThrowIfNull(character);
        ContentRepository.GetInternalSkill(skillId);
        if (!character.RemoveInternalSkill(skillId)) return;

        PublishToastAndCharacterChanged(character, _session.Display.Ui("narrative.remove_internal", _session.Display.Name(character),
                _session.Display.Read(ContentRepository.GetInternalSkill(skillId), "name", skillId)));
    }

    public void RemoveTalent(CharacterInstance character, string talentId)
    {
        ArgumentNullException.ThrowIfNull(character);

        ContentRepository.GetTalent(talentId);
        if (!character.RemoveTalent(talentId)) return;

        PublishToastAndCharacterChanged(character, _session.Display.Ui("narrative.remove_talent", _session.Display.Name(character),
                _session.Display.Read(ContentRepository.GetTalent(talentId), "name", talentId)));
    }

    public void RemoveSpecialSkill(CharacterInstance character, string specialSkillId)
    {
        ArgumentNullException.ThrowIfNull(character);

        ContentRepository.GetSpecialSkill(specialSkillId);
        if (!character.RemoveSpecialSkill(specialSkillId)) return;

        PublishToastAndCharacterChanged(character, _session.Display.Ui("narrative.remove_special", _session.Display.Name(character),
                _session.Display.Read(ContentRepository.GetSpecialSkill(specialSkillId), "name", specialSkillId)));
    }

    public void SetExternalSkillActive(string characterId, string skillId, bool isActive)
    {
        var character = GetPartyMember(characterId);
        if (!character.SetExternalSkillActive(skillId, isActive))
        {
            return;
        }

        PublishCharacterChanged(character);
    }

    public void SetSpecialSkillActive(string characterId, string skillId, bool isActive)
    {
        var character = GetPartyMember(characterId);
        if (!character.SetSpecialSkillActive(skillId, isActive))
        {
            return;
        }

        PublishCharacterChanged(character);
    }

    public void SetFormSkillActive(string characterId, string sourceSkillId, string formSkillId, bool isActive)
    {
        var character = GetPartyMember(characterId);
        if (!character.SetFormSkillActive(sourceSkillId, formSkillId, isActive))
        {
            return;
        }

        PublishCharacterChanged(character);
    }

    public void EquipInternalSkill(string characterId, string skillId)
    {
        var character = GetPartyMember(characterId);
        if (!character.EquipInternalSkill(skillId))
        {
            return;
        }

        PublishCharacterChanged(character);
    }

    private void PublishSkillUpgradeResult<TSkill>(
        CharacterInstance character,
        SkillLevelChange<TSkill> change,
        string skillKind)
        where TSkill : SkillInstance
    {
        if (!change.Created && change.NewLevel == change.OldLevel)
        {
            return;
        }

        var message = change.Created
            ? _session.Display.Ui("narrative.learn", _session.Display.Name(character), skillKind, _session.Display.Name(change.Skill), change.NewLevel)
            : $"{_session.Display.Name(character)} {skillKind}【{_session.Display.Name(change.Skill)}】 +{change.NewLevel - change.OldLevel}";
        PublishToastAndCharacterChanged(
            character,
            message,
            change.Created ? ToastTone.Important : ToastTone.Normal);
    }

    private void ApplyGrantedExternalSkill(CharacterInstance character, ExternalSkillDefinition externalSkill, int level)
    {
        level = Math.Min(level, externalSkill.Mastery?.MaxLevel ?? int.MaxValue);
        if (character.GetExternalSkillLevel(externalSkill.Id) is int currentLevel &&
            currentLevel >= level)
        {
            return;
        }

        CheckRoom(character, externalSkill.Id, false);
        character.SetExternalSkillState(externalSkill, level, 0, true);
        PublishToastAndCharacterChanged(
            character,
            _session.Display.Ui("narrative.learn", _session.Display.Name(character), _session.Display.Ui("narrative.external"), _session.Display.Name(externalSkill), level),
            ToastTone.Important);
    }

    private void ApplyGrantedInternalSkill(CharacterInstance character, InternalSkillDefinition internalSkill, int level)
    {
        level = Math.Min(level, internalSkill.Mastery?.MaxLevel ?? int.MaxValue);
        if (character.GetInternalSkillLevel(internalSkill.Id) is int currentLevel &&
            currentLevel >= level)
        {
            return;
        }

        CheckRoom(character, internalSkill.Id, true);
        character.SetInternalSkillState(internalSkill, level, 0);
        PublishToastAndCharacterChanged(
            character,
            _session.Display.Ui("narrative.learn", _session.Display.Name(character), _session.Display.Ui("narrative.internal"), _session.Display.Name(internalSkill), level),
            ToastTone.Important);
    }

    private int ResolveExternalSkillMaxLevel(ExternalSkillDefinition externalSkill, int level) =>
        Math.Min(level, SkillMaxLevelPolicy.GetMaxLevel(externalSkill));

    private int ResolveInternalSkillMaxLevel(InternalSkillDefinition internalSkill, int level) =>
        Math.Min(level, SkillMaxLevelPolicy.GetMaxLevel(internalSkill));

    private int ResolveAbsoluteSkillLevel(int level)
    {
        return Math.Min(level, ResolveAbsoluteSkillMaxLevel());
    }

    private int ResolveAbsoluteSkillMaxLevel()
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(Config.AbsoluteSkillMaxLevel, 1);
        return Config.AbsoluteSkillMaxLevel;
    }

    private void PublishToastAndCharacterChanged(
        CharacterInstance character,
        string message,
        ToastTone tone = ToastTone.Normal)
    {
        _session.Events.Publish(new ToastRequestedEvent(message, tone));
        PublishCharacterChanged(character);
    }

    private void PublishCharacterChanged(CharacterInstance character) =>
        _session.Events.Publish(new CharacterChangedEvent(character.Id));

    private CharacterInstance GetPartyMember(string characterId)
    {
        if (State.Party.TryGetMember(characterId, out var character))
        {
            return character;
        }

        throw new InvalidOperationException($"Party member '{characterId}' does not exist.");
    }

    private LearnableKind ResolveLearnableKind(string targetId, string commandName)
    {
        if (ContentRepository.TryGetExternalSkill(targetId, out _)) return LearnableKind.External;
        if (ContentRepository.TryGetInternalSkill(targetId, out _)) return LearnableKind.Internal;
        if (ContentRepository.TryGetSpecialSkill(targetId, out _)) return LearnableKind.Special;
        if (ContentRepository.TryGetTalent(targetId, out _)) return LearnableKind.Talent;
        throw new InvalidOperationException($"Command '{commandName}' references unknown skill or talent '{targetId}'.");
    }

    private GrowTemplateDefinition ResolveGrowTemplate(CharacterInstance character)
    {
        ArgumentNullException.ThrowIfNull(character);
        var growTemplateId = character.GrowTemplateId ?? CharacterExperienceProgression.DefaultGrowTemplateId;
        return ContentRepository.GetGrowTemplate(growTemplateId);
    }

    private enum LearnableKind
    {
        External,
        Internal,
        Special,
        Talent,
    }
}
