using Game.Core.Model.Character;

namespace Game.Core.Model.Skills;

public sealed record SkillExperienceChange(
    SkillInstance Skill,
    int AddedExperience,
    int OldLevel,
    int NewLevel)
{
    public IReadOnlyList<int> RewardLevels { get; init; } = [];
    public bool LeveledUp => NewLevel > OldLevel;
}

public static class SkillExperienceProgression
{
    public const int DefaultMaxLevel = 20;

    public static int CalculateBattleUseExperience(CharacterInstance owner)
    {
        ArgumentNullException.ThrowIfNull(owner);

        var wuxing = Math.Floor(owner.GetStat(StatType.Wuxing));
        return checked(2 * (15 + (int)Math.Floor(wuxing / 2d) + (int)Math.Floor(wuxing / 30d)));
    }

    public static SkillExperienceChange? TryAddExperience(
        SkillInstance skill,
        int experience,
        int maxLevel, Abstractions.IRandomService? random = null)
    {
        ArgumentNullException.ThrowIfNull(skill);
        ArgumentOutOfRangeException.ThrowIfNegative(experience);
        ValidateMaxLevel(maxLevel);

        var progressSkill = NormalizeProgressionSkill(skill);
        if (progressSkill is null)
        {
            return null;
        }

        var addedExperience = ExperienceGainPolicy.Resolve(progressSkill.Owner, experience);
        if (progressSkill.Mastery is { } plan)
        {
            if (experience > 0)
            {
                if (plan.InsightDivisor > 0)
                    addedExperience = checked(addedExperience + (int)Math.Max(0,
                        Math.Floor(progressSkill.Owner.GetStat(StatType.Wuxing) / plan.InsightDivisor)));
                if (plan.Bonus != 0 && plan.Chance > 0 && (plan.Chance == 100 ||
                    (random ?? throw new InvalidOperationException("该曲线需要抽样服务。")).NextInt(0, 100) < plan.Chance))
                    addedExperience = checked(addedExperience + plan.Bonus);
            }
            return ApplyCurve(progressSkill, plan, addedExperience, Math.Min(maxLevel, plan.MaxLevel));
        }

        var oldLevel = progressSkill.Level;
        var effectiveMaxLevel = Math.Max(maxLevel, oldLevel);
        progressSkill.Exp = checked(progressSkill.Exp + addedExperience);
        while (progressSkill.Exp >= GetLevelUpExp(progressSkill))
        {
            if (progressSkill.Level < effectiveMaxLevel)
            {
                progressSkill.Exp -= GetLevelUpExp(progressSkill);
                progressSkill.Level += 1;
                continue;
            }

            progressSkill.Exp = GetLevelUpExp(progressSkill);
            break;
        }

        if (progressSkill.Level != oldLevel)
        {
            progressSkill.Owner.RebuildSnapshot();
        }

        return new SkillExperienceChange(progressSkill, addedExperience, oldLevel, progressSkill.Level);
    }

    private static SkillExperienceChange ApplyCurve(SkillInstance skill, Definitions.MasteryPlan plan,
        int amount, int limit)
    {
        var from = skill.Level;
        var target = from;
        var balance = (long)skill.Exp + amount;
        while (target < limit && balance >= plan.Cost(target))
        {
            balance -= plan.Cost(target);
            target++;
        }
        if (target >= limit)
            balance = plan.KeepAtCap ? Math.Min(balance, plan.Cost(target)) : 0;
        var rewards = Award(skill, target);
        skill.Exp = (int)balance;
        if (target != from)
        {
            skill.Level = target;
            skill.Owner.RebuildSnapshot();
        }
        return new(skill, amount, from, target) { RewardLevels = rewards };
    }

    internal static int[] Award(SkillInstance skill, int target)
    {
        if (skill.Mastery?.Points is not { Count: > 0 } points || target <= skill.Level) return [];
        var levels = points.Keys.Where(level => level > skill.Level && level <= target).Order().ToArray();
        if (levels.Length != 0) skill.Owner.GrantStatPoints(levels.Sum(level => points[level]));
        return levels;
    }

    public static SkillInstance? NormalizeProgressionSkill(SkillInstance skill)
    {
        ArgumentNullException.ThrowIfNull(skill);

        return skill switch
        {
            ExternalSkillInstance { LenderSkill: { } source } => source,
            ExternalSkillInstance or InternalSkillInstance => skill,
            FormSkillInstance formSkill => NormalizeProgressionSkill(formSkill.Parent),
            LegendSkillInstance legendSkill => NormalizeProgressionSkill(legendSkill.Parent),
            _ => null,
        };
    }

    public static int GetLevelUpExp(SkillInstance skill) =>
        skill switch
        {
            ExternalSkillInstance externalSkill => externalSkill.LevelUpExp,
            InternalSkillInstance internalSkill => internalSkill.LevelUpExp,
            _ => throw new NotSupportedException($"Skill '{skill.GetType().Name}' does not have experience progression."),
        };

    private static void ValidateMaxLevel(int maxLevel) => ArgumentOutOfRangeException.ThrowIfLessThan(maxLevel, 1);
}
