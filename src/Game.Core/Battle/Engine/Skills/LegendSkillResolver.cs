using Game.Core.Abstractions;
using Game.Core.Affix;
using Game.Core.Definitions.Skills;
using Game.Core.Model;
using Game.Core.Model.Character;
using Game.Core.Model.Skills;
using Game.Core;

namespace Game.Core.Battle;

public interface ILegendSkillResolver
{
    SkillInstance Resolve(
        IReadOnlyList<LegendSkillDefinition> definitions,
        SkillInstance baseSkill,
        IRandomService random);
}

public sealed class LegendSkillResolver : ILegendSkillResolver
{
    private readonly IReadOnlyDictionary<string, RollPolicy>? _policies;
    private readonly RuleSampling? _sampling;

    public LegendSkillResolver() { }

    public LegendSkillResolver(IReadOnlyDictionary<string, RollPolicy> policies, RuleSampling sampling)
    {
        _policies = policies;
        _sampling = sampling;
    }

    public IReadOnlyList<LegendSkillDefinition> Preview(IReadOnlyList<LegendSkillDefinition> definitions, SkillInstance skill) =>
        definitions.OrderByDescending(d => d.Priority)
            .Where(d => Matches(d, skill) && (_policies?.GetValueOrDefault(d.Id)?.AfterRoll == true ||
                MeetsConditions(d, skill))).ToArray();

    public SkillInstance Resolve(
        IReadOnlyList<LegendSkillDefinition> definitions,
        SkillInstance baseSkill,
        IRandomService random)
    {
        ArgumentNullException.ThrowIfNull(definitions);
        ArgumentNullException.ThrowIfNull(baseSkill);
        ArgumentNullException.ThrowIfNull(random);

        // Stable ties preserve authored order and the original sequence of rolls.
        foreach (var definition in definitions.Count > 1
                     ? definitions.OrderByDescending(static d => d.Priority).AsEnumerable()
                     : definitions)
        {
            if (!Matches(definition, baseSkill)) continue;
            var policy = _policies?.GetValueOrDefault(definition.Id);
            if (policy?.AfterRoll != true && !MeetsConditions(definition, baseSkill)) continue;
            var chance = ResolveTriggerChance(definition, baseSkill.Owner);
            var hit = policy is null ? Probability.RollChance(random, chance) :
                _sampling!.Roll(random, definition.Id, chance, policy);
            if (hit && (policy?.AfterRoll != true || MeetsConditions(definition, baseSkill)))
                return new LegendSkillInstance(definition, baseSkill);
        }

        return baseSkill;
    }

    private static bool Matches(LegendSkillDefinition definition, SkillInstance skill) =>
        string.Equals(definition.StartSkill, skill.Id, StringComparison.Ordinal) && skill.Level >= definition.RequiredLevel;

    private static bool MeetsConditions(LegendSkillDefinition definition, SkillInstance skill) =>
        definition.Conditions.All(condition => IsConditionSatisfied(skill.Owner, condition));

    private static double ResolveTriggerChance(LegendSkillDefinition definition, CharacterInstance owner)
    {
        var wuxingMultiplier = 1d + owner.GetStat(StatType.Wuxing) / 150d * 0.2d;
        var chanceMultiplier = owner.GetLegendChanceValue(definition.Id, wuxingMultiplier);
        chanceMultiplier += owner.Projection.Affixes.LegendChanceBonus;

        var chance = definition.Probability * chanceMultiplier;
        return Math.Clamp(chance, 0d, 1d);
    }

    private static bool IsConditionSatisfied(CharacterInstance owner, LegendSkillConditionDefinition condition) =>
        condition switch
        {
            RequiredExternalSkillLevelLegendConditionDefinition externalSkill =>
                owner.GetExternalSkills().Any(skill =>
                    string.Equals(skill.Id, externalSkill.TargetId, StringComparison.Ordinal) &&
                    skill.Level >= externalSkill.Level),
            RequiredInternalSkillLevelLegendConditionDefinition internalSkill =>
                owner.GetInternalSkills().Any(skill =>
                    string.Equals(skill.Id, internalSkill.TargetId, StringComparison.Ordinal) &&
                    skill.Level >= internalSkill.Level),
            RequiredSpecialSkillLegendConditionDefinition specialSkill =>
                owner.GetBattleSpecialSkills().Any(skill =>
                    string.Equals(skill.Id, specialSkill.TargetId, StringComparison.Ordinal)),
            RequiredTalentLegendConditionDefinition talent =>
                owner.HasCandidateTalent(talent.TargetId),
            _ => throw new NotSupportedException($"Unsupported legend skill condition '{condition.GetType().Name}'.")
        };
}
