using System.Collections.Frozen;
using Game.Core.Definitions;
using Game.Core.Model;

namespace Game.Content.Loading;

internal static partial class BattleModeLoader
{
    private sealed record Encounter(string[] Slots, Dictionary<string, Pool> Pools,
        bool Unique = false, int Retries = 0, bool DrawFixed = false);
    private sealed record Pool(Choice[] Templates, string? Fallback = null, Choice[]? Talents = null,
        int TalentCount = 0, bool AllowFewerTalents = false, int LevelBonus = 0,
        int SkillBonus = 0, Dictionary<StatType, int>? Stats = null);
    private sealed record Choice(string Id, int Weight = 1, string? Difficulty = null);

    private static BattleEncounter ParseEncounter(ModContentInput owner, string id, Encounter spec,
        InMemoryContentRepository repository)
    {
        if (!owner.EnableEncounter || !owner.EnableDeployment)
            throw Error(owner, $"{id} 的 encounter 需要本包必选 battle.modes 1.2。");
        if (spec.Retries is < 0 or > 64)
            throw Error(owner, $"{id} 重抽次数必须在 0～64 之间。");
        if (spec.Slots is not { Length: > 0 and <= BattleDeployment.Width * BattleDeployment.Height } ||
            spec.Pools is not { Count: > 0 })
            throw Error(owner, $"{id} 需要有效的随机位与候选池。");

        var pools = new Dictionary<string, EnemyPool>(StringComparer.Ordinal);
        foreach (var (key, pool) in spec.Pools)
        {
            if (!Valid(key) || pool == null || pool.Templates == null)
                throw Error(owner, $"{id} 候选池 {key} 缺少模板列表。");
            if (pool.Fallback != null && (!Valid(pool.Fallback) || !repository.Characters.ContainsKey(pool.Fallback)))
                throw Error(owner, $"{id}/{key} 未知回退模板 {pool.Fallback}。");
            if (pool.TalentCount is < 0 or > 64 || pool.TalentCount == 0 && pool.Talents is { Length: > 0 })
                throw Error(owner, $"{id}/{key} 天赋抽取数应为 0～64，提供天赋池时须大于零。");
            if (pool.LevelBonus < 0 || pool.SkillBonus < 0)
                throw Error(owner, $"{id}/{key} 等级强化不能是负值。");
            var stats = pool.Stats ?? [];
            foreach (var (stat, amount) in stats)
                if (!Enum.IsDefined(stat) || amount < 0)
                    throw Error(owner, $"{id}/{key} 属性强化 {stat} 无效。");

            var templates = Choices(pool.Templates, false);
            var talents = Choices(pool.Talents ?? [], true);
            foreach (var template in templates.Select(x => x.Id).Append(pool.Fallback).OfType<string>())
                foreach (var (stat, amount) in stats)
                    if ((long)repository.Characters[template].Stats.GetValueOrDefault(stat) + amount > int.MaxValue)
                        throw Error(owner, $"{id}/{key} 模板 {template} 的属性强化 {stat} 溢出。");
            pools.Add(key, new(key, templates, pool.Fallback, talents, pool.TalentCount, pool.AllowFewerTalents,
                pool.LevelBonus, pool.SkillBonus, stats.ToFrozenDictionary()));

            IReadOnlyList<EnemyChoice> Choices(Choice[] input, bool talent)
            {
                var choices = new List<EnemyChoice>(input.Length);
                long sum = 0;
                foreach (var item in input)
                {
                    if (item == null || !Valid(item.Id)) throw Error(owner, $"{id}/{key} 候选键无效。");
                    if (talent ? !repository.TryGetTalent(item.Id, out _) : !repository.Characters.ContainsKey(item.Id))
                        throw Error(owner, $"{id}/{key} 未知{(talent ? "天赋" : "人物模板")} {item.Id}。");
                    if (item.Weight < 0 || (sum += item.Weight) > int.MaxValue)
                        throw Error(owner, $"{id}/{key} 权重不能为负，总和不能超出整数范围。");
                    GameDifficulty? difficulty = item.Difficulty switch
                    {
                        null => null,
                        "normal" => GameDifficulty.Normal,
                        "hard" => GameDifficulty.Hard,
                        "crazy" => GameDifficulty.Crazy,
                        _ => throw Error(owner, $"{id}/{key} 候选难度无效：{item.Difficulty}。")
                    };
                    choices.Add(new(item.Id, item.Weight, difficulty));
                }
                return choices.AsReadOnly();
            }
        }
        var slots = new List<EnemyPool>(spec.Slots.Length);
        foreach (var key in spec.Slots)
        {
            if (!Valid(key) || !pools.TryGetValue(key, out var pool))
                throw Error(owner, $"{id} 未知候选池 {key}。");
            slots.Add(pool);
        }
        return new(slots.AsReadOnly(), spec.Unique, spec.Retries, spec.DrawFixed);
    }
}
