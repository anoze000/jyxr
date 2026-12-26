using System.Collections.Frozen;
using Game.Core.Definitions;
using Game.Core.Model;

namespace Game.Content.Loading;

internal static partial class BattleModeLoader
{
    private sealed record FieldSpec(string Initial, Dictionary<string, ModifierSpec[]> Phases,
        ModifierSpec[]? Always = null, EventSpec[]? Events = null);
    private sealed record ModifierSpec(string Target, Dictionary<StatType, int>? Stats = null,
        string[]? DisabledSkills = null, string[]? DisabledSources = null);
    private sealed record EventSpec(string Id, string When, string? Watch = null, int? Value = null,
        int Limit = 1, string? From = null, string? To = null, AidSpec[]? Reinforcements = null);
    private sealed record AidSpec(string Template, int Team, GridPosition[] Positions, int? Facing = null);

    private static BattleFieldRules ParseField(ModContentInput owner, string id, FieldSpec spec,
        InMemoryContentRepository repository)
    {
        ContentLoadException Issue(string reason) => Error(owner, $"{id}/field：{reason}");
        if (!Valid(spec.Initial) || spec.Phases == null || !spec.Phases.ContainsKey(spec.Initial))
            throw Issue($"缺少初始阶段 {spec.Initial}。");
        bool Selector(string? key) => key != null && (key == "boss" ||
            key.StartsWith("member:", StringComparison.Ordinal) && Valid(key[7..]) ||
            key.StartsWith("character:", StringComparison.Ordinal) && Valid(key[10..]) &&
            repository.Characters.ContainsKey(key[10..]));
        bool Source(string key) => repository.ExternalSkills.ContainsKey(key) ||
            repository.InternalSkills.ContainsKey(key) || repository.SpecialSkills.ContainsKey(key);
        bool KnownSkill(string key) => Source(key) || repository.LegendSkills.Any(s => s.Id == key) ||
            repository.ExternalSkills.Values.Any(s => s.FormSkills.Any(f => f.Id == key)) ||
            repository.InternalSkills.Values.Any(s => s.FormSkills.Any(f => f.Id == key));

        IReadOnlyList<FieldModifier> Modifiers(string phase, ModifierSpec[]? rows)
        {
            if (rows == null || !Valid(phase)) throw Issue($"阶段键或修正列表无效：{phase}。");
            var result = new List<FieldModifier>();
            foreach (var row in rows)
            {
                if (row == null || row.Target is not ("all" or "team:1" or "team:2") && !Selector(row.Target))
                    throw Issue($"{phase} 修正目标无效：{row?.Target}。");
                var stats = row.Stats ?? [];
                var skills = row.DisabledSkills ?? [];
                var sources = row.DisabledSources ?? [];
                if (stats.Count + skills.Length + sources.Length == 0 || stats.Keys.Any(k => !Enum.IsDefined(k)))
                    throw Issue($"{phase} 属性或禁用项无效。");
                foreach (var key in skills)
                    if (!Valid(key) || !KnownSkill(key)) throw Issue($"{phase} 未知技能 {key}。");
                foreach (var key in sources)
                    if (!Valid(key) || !Source(key)) throw Issue($"{phase} 未知母招 {key}。");
                result.Add(new(row.Target, stats.ToFrozenDictionary(), skills.ToFrozenSet(StringComparer.Ordinal),
                    sources.ToFrozenSet(StringComparer.Ordinal)));
            }
            return result.AsReadOnly();
        }

        var phases = spec.Phases.ToFrozenDictionary(p => p.Key, p => Modifiers(p.Key, p.Value), StringComparer.Ordinal);
        var keys = new HashSet<string>(StringComparer.Ordinal);
        var events = new List<FieldEvent>();
        foreach (var e in spec.Events ?? [])
        {
            if (e == null || !Valid(e.Id) || !keys.Add(e.Id)) throw Issue($"事件键无效或重复：{e?.Id}。");
            if (e.Limit is < 1 or > 64 || e.From != null && !phases.ContainsKey(e.From) ||
                e.To != null && !phases.ContainsKey(e.To) || e.To == null && e.Reinforcements is not { Length: > 0 })
                throw Issue($"{e.Id} 事件限次、阶段或动作无效。");
            var trigger = e.When switch
            {
                "start" when e.Watch == null && e.Value == null && e.Limit == 1 => FieldTrigger.Start,
                "tick" when e.Watch == null && e.Value is > 0 => FieldTrigger.Tick,
                "belowHp" when Selector(e.Watch) && e.Value is >= 1 and <= 10000 => FieldTrigger.BelowHp,
                "defeated" when Selector(e.Watch) && e.Value == null => FieldTrigger.Defeated,
                _ => throw Issue($"{e.Id} 触发类型、观察对象或阈值无效。")
            };
            var reinforcements = new List<FieldReinforcement>();
            foreach (var aid in e.Reinforcements ?? [])
            {
                if (aid == null || !Valid(aid.Template) ||
                    !repository.Characters.TryGetValue(aid.Template, out var template))
                    throw Issue($"{e.Id} 未知援军模板 {aid?.Template}。");
                if (aid.Team is not (1 or 2) || aid.Facing is not (null or 0 or 1) ||
                    aid.Positions is not { Length: > 0 and <= BattleDeployment.Width * BattleDeployment.Height } ||
                    aid.Positions.Any(p => !BattleDeployment.OnBoard(p)) ||
                    aid.Positions.Distinct().Count() != aid.Positions.Length)
                    throw Issue($"{e.Id} 援军阵营、朝向或候选格无效。");
                reinforcements.Add(new(template, aid.Team, aid.Facing ?? (aid.Team == 1 ? 1 : 0),
                    Array.AsReadOnly(aid.Positions)));
            }
            events.Add(new(e.Id, trigger, e.Watch, e.Value ?? 0, e.Limit, e.From, e.To, reinforcements.AsReadOnly()));
        }
        return new(spec.Initial, Modifiers("always", spec.Always ?? []), phases, events.AsReadOnly());
    }
}
