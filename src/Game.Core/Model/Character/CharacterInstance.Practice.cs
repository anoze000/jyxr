using Game.Core.Model.Skills;

namespace Game.Core.Model.Character;

public sealed record PracticeChange(string EquipmentId, SkillInstance Skill, int Added, int OldLevel, int NewLevel);

public sealed partial class CharacterInstance
{
    internal IReadOnlyList<PracticeChange> PracticeEquipped(int raw, bool inBattle)
    {
        if (raw == 0 || EquippedItems.Count == 0) return [];
        List<PracticeChange>? changes = null;
        foreach (var gear in EquippedItems.Values)
        {
            if (gear.Definition.Practice is not { } plan) continue;
            var config = RuleParty?.GrowthConfig ?? new GameConfig();
            var cap = Growth?.Capacity(GrowTemplateId, RuleParty?.GrowthRound ?? 1);
            var outer = plan.External != null;
            var capacity = outer ? cap?.External ?? config.MaxExternalSkillCount : cap?.Internal ?? config.MaxInternalSkillCount;
            var count = outer ? ExternalSkills.Count : InternalSkills.Count;
            var current = (outer ? GetExternalSkillLevel(plan.Skill) : GetInternalSkillLevel(plan.Skill)) ?? 0;
            var limit = Math.Min(plan.Limit, config.AbsoluteSkillMaxLevel);
            if (count > capacity || current == 0 && count == capacity || current >= limit && !inBattle) continue;
            var amount = (int)Math.Min(int.MaxValue, (long)raw * plan.Percent / 100);
            var balance = gear.PracticeExperience + (long)amount;
            var target = Math.Max(current, (int)Math.Min(limit, current + balance / plan.Cost));
            if (target > current)
            {
                if (outer) UpgradeExternalSkillLevel(plan.External!, target - current, limit);
                else UpgradeInternalSkillLevel(plan.Internal!, target - current, limit);
            }
            if (current < limit)
                gear.PracticeExperience = target >= limit ? 0 : (int)(balance % plan.Cost);
            if (target == 0) continue;
            SkillInstance skill = outer ? ExternalSkills.Single(x => x.Id == plan.Skill)
                : InternalSkills.Single(x => x.Id == plan.Skill);
            (changes ??= []).Add(new(gear.Id, skill, current >= limit ? 0 : amount, current, target));
        }
        return changes ?? [];
    }
}
