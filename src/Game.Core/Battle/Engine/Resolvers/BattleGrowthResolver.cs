using Game.Core.Definitions;
using Game.Core.Model.Character;
using Game.Core.Model.Skills;

namespace Game.Core.Battle;

internal sealed class BattleGrowthResolver(
    Func<SkillInstance, int> skillMaxLevelResolver,
    Func<CharacterInstance, GrowTemplateDefinition> characterGrowTemplateResolver,
    Func<CharacterInstance, int> characterMaxLevelResolver,
    Func<BattleUnit, bool> eligibilityResolver, Abstractions.IRandomService random)
{
    private const int SkillCastCharacterExperience = 3;

    public void ApplySkillUseGrowth(BattleState state, BattleUnit unit, SkillInstance usedSkill)
    {
        if (!eligibilityResolver(unit)) return;

        var experience = SkillExperienceProgression.CalculateBattleUseExperience(unit.Character);
        var progressedSkills = new HashSet<SkillInstance>(ReferenceEqualityComparer.Instance);
        var lender = usedSkill.Loan?.LenderSkill?.Owner;
        var plan = lender?.Definition.Companion;
        int Amount(CharacterInstance actor)
        {
            if (plan?.CastBase is not { } basis) return ReferenceEquals(actor,unit.Character)
                ? experience : SkillExperienceProgression.CalculateBattleUseExperience(actor);
            return checked(basis + (plan.InsightDivisor == 0 ? 0 :
                (int)Math.Max(0,Math.Floor(actor.GetStat(Model.StatType.Wuxing) / plan.InsightDivisor))));
        }
        var castExperience = Amount(unit.Character);
        ApplySkillExperience(state, unit, usedSkill, castExperience, progressedSkills);

        if (lender != null && plan?.TrainInner == true &&
            lender.InternalSkills.FirstOrDefault(s => s.IsEquipped) is { } inner)
            ApplySkillExperience(state, unit, inner, Amount(lender), progressedSkills);

        var equippedInternalSkill = unit.Character.GetInternalSkills()
            .FirstOrDefault(static skill => skill.IsEquipped);
        if (equippedInternalSkill is not null)
        {
            ApplySkillExperience(state, unit, equippedInternalSkill, castExperience, progressedSkills);
        }

        ApplyCharacterExperience(state, unit);
    }

    private void ApplySkillExperience(
        BattleState state,
        BattleUnit unit,
        SkillInstance skill,
        int experience,
        HashSet<SkillInstance> progressedSkills)
    {
        if (SkillExperienceProgression.NormalizeProgressionSkill(skill) is not { } progressSkill ||
            !progressedSkills.Add(progressSkill)) return;

        var change = SkillExperienceProgression.TryAddExperience(
            progressSkill, progressSkill.Mastery?.CastBase ?? experience, skillMaxLevelResolver(progressSkill), random);
        if (change is not { LeveledUp: true }) return;

        if (!ReferenceEquals(progressSkill.Owner,unit.Character))
            state.Units.FirstOrDefault(x => ReferenceEquals(x.Character,progressSkill.Owner))?.ClampResourcesToLimits();
        unit.ClampResourcesToLimits();
        BattleEngine.AddMessage(state, new BattleFact(
            BattleFactKind.SkillLeveledUp,
            unit.Id,
            skillExperience: new BattleSkillExperienceEvent(
                progressSkill.Id,
                ReferenceEquals(progressSkill.Owner,unit.Character) ? progressSkill.Name : $"{progressSkill.Owner.Name}·{progressSkill.Name}",
                progressSkill.SkillKind,
                change.AddedExperience,
                change.OldLevel,
                change.NewLevel) { LearningCharacterId = ReferenceEquals(progressSkill.Owner,unit.Character) ? null : progressSkill.Owner.Id }));
    }

    private void ApplyCharacterExperience(BattleState state, BattleUnit unit)
    {
        var change = CharacterExperienceProgression.TryAddExperience(
            unit.Character,
            SkillCastCharacterExperience,
            characterMaxLevelResolver(unit.Character),
            () => characterGrowTemplateResolver(unit.Character), inBattle: true,
            companionTemplate: characterGrowTemplateResolver);
        foreach (var share in change.Shared.Where(x => x.LeveledUp))
        {
            var other = state.Units.FirstOrDefault(x => ReferenceEquals(x.Character,share.Character));
            other?.ClampResourcesToLimits();
            if (other is { IsAlive: true } && share.Character.Definition.Companion?.RestoreOnLevel == true)
            {
                other.RestoreHp(other.MaxHp - other.Hp);
                other.RestoreMp(other.MaxMp - other.Mp);
            }
            BattleEngine.AddMessage(state,new BattleFact(BattleFactKind.CharacterLeveledUp, other?.Id ?? unit.Id,
                characterExperience: new BattleCharacterExperienceEvent(share.Character.Id,share.Character.Name,
                    share.AddedExperience,share.OldLevel,share.NewLevel)));
        }
        foreach (var lesson in change.Practice.Where(p => p.NewLevel > p.OldLevel))
        {
            unit.ClampResourcesToLimits();
            BattleEngine.AddMessage(state, new BattleFact(BattleFactKind.SkillLeveledUp, unit.Id,
                skillExperience: new BattleSkillExperienceEvent(lesson.Skill.Id, lesson.Skill.Name,
                    lesson.Skill.SkillKind, lesson.Added, lesson.OldLevel, lesson.NewLevel)));
        }
        if (!change.LeveledUp) return;

        unit.ClampResourcesToLimits();
        BattleEngine.AddMessage(state, new BattleFact(
            BattleFactKind.CharacterLeveledUp,
            unit.Id,
            characterExperience: new BattleCharacterExperienceEvent(
                unit.Character.Id,
                unit.Character.Name,
                change.AddedExperience,
                change.OldLevel,
                change.NewLevel)));
    }
}
