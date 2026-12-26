using Game.Core.Definitions;
using static Game.Content.Loading.ProgressionLoader;

namespace Game.Content.Loading;

internal static class MasteryLoader
{
    private sealed record Lesson(string Id, string Equipment, string Kind, string Skill,
        int Cost, int Limit, int Percent = 100);

    public static void Bind(IReadOnlyList<ModContentInput> inputs, InMemoryContentRepository repo)
    {
        repo.MasteryReaders = inputs.Where(x => x.EnableMastery).Select(x => x.ModId).ToHashSet(StringComparer.Ordinal);
        var ids = new Dictionary<string,string>(StringComparer.Ordinal);
        foreach (var input in inputs)
        foreach (var plan in Read<MasteryPlan>(input, "mastery.json", input.EnableMastery, "skill.mastery"))
        {
            ContentLoadException Error(string reason) => new($"{input.ModId}/mastery.json/{plan.Id}：{reason}。");
            if (!Key(plan.Id) || !Key(plan.Skill) || plan.Costs is not { Length: > 0 and <= 1000 } ||
                plan.Costs.Any(x => x <= 0) || plan.CastBase is < 0 || plan.InsightDivisor < 0 ||
                plan.Bonus < 0 || plan.Chance is < 0 or > 100 ||
                plan.Points?.Any(x => x.Key < 2 || x.Key > plan.MaxLevel || x.Value < 1) == true ||
                plan.Points?.Values.Sum(x => (long)x) > int.MaxValue)
                throw Error("升级费用、奖励或加成无效");
            if (!ids.TryAdd(plan.Id, input.ModId)) throw Error($"方案与 {ids[plan.Id]} 重复");
            if (plan.Kind == "external" && repo.ExternalSkills.TryGetValue(plan.Skill, out var outer))
            {
                if (outer.Mastery != null) throw Error($"外功已由 {ids[outer.Mastery.Id]} 配置");
                outer.BindMastery(plan);
            }
            else if (plan.Kind == "internal" && repo.InternalSkills.TryGetValue(plan.Skill, out var inner))
            {
                if (inner.Mastery != null) throw Error($"内功已由 {ids[inner.Mastery.Id]} 配置");
                inner.BindMastery(plan);
            }
            else throw Error($"未知武学 {plan.Kind}/{plan.Skill}");
        }
        if (ids.Count != 0)
            foreach (var actor in repo.Characters.Values)
                if (actor.ExternalSkills.Any(s => s.Level > s.Skill.Mastery?.MaxLevel) ||
                    actor.InternalSkills.Any(s => s.Level > s.Skill.Mastery?.MaxLevel))
                    throw new ContentLoadException($"{actor.Id} 的初始武学超过曲线上限。");
        foreach (var input in inputs)
        foreach (var row in Read<Lesson>(input, "practice.json", input.EnableMastery, "skill.mastery"))
        {
            var outer = row.Kind == "external" && Key(row.Skill) ? repo.ExternalSkills.GetValueOrDefault(row.Skill) : null;
            var inner = row.Kind == "internal" && Key(row.Skill) ? repo.InternalSkills.GetValueOrDefault(row.Skill) : null;
            if (!Key(row.Id) || !ids.TryAdd(row.Id,input.ModId) || !Key(row.Equipment) ||
                repo.Items.GetValueOrDefault(row.Equipment) is not EquipmentDefinition gear || gear.Practice != null ||
                row.Cost < 1 || row.Percent is < 1 or > 10000 || row.Limit < 1 ||
                row.Limit > ((outer?.Mastery ?? inner?.Mastery)?.MaxLevel ?? 0))
                throw new ContentLoadException($"{input.ModId}/practice.json/{row.Id}：装备、曲线、上限、倍率或重复键无效。");
            gear.BindPractice(new(row.Id,row.Cost,row.Limit,row.Percent,outer,inner));
        }
    }
}
