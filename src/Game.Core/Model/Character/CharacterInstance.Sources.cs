using Game.Core.Definitions;
using Game.Core.Model.Skills;
using Game.Core.Persistence;

namespace Game.Core.Model.Character;

public sealed partial class CharacterInstance
{
    internal Party? RuleParty { get; set; }
    private Dictionary<string, bool>? _marks;
    private Dictionary<(string Rule, string Origin), SpecialSkillInstance>? _derived;

    internal string? ActiveRelation(string kind) => RuleParty is { } party && party.ContainsMember(Id)
        ? party.Members.FirstOrDefault(target => party.Related(Id, kind, target.Id))?.Id : null;

    public bool HasMark(string key, bool activeOnly = false) =>
        _marks != null && _marks.TryGetValue(key, out bool active) && (!activeOnly || active);

    public int MarkCount(string group) => _marks?.Keys.Count(id => Definition.Rules!.Marks[id].Group == group) ?? 0;

    internal IReadOnlyList<CharacterMarkRecord>? SaveMarks() => _marks?.OrderBy(x => x.Key, StringComparer.Ordinal)
        .Select(x => new CharacterMarkRecord(x.Key, x.Value)).ToArray();

    internal void RestoreMarks(IReadOnlyList<CharacterMarkRecord>? records)
    {
        if (records is not { Count: > 0 }) return;
        var groups = new HashSet<string>(StringComparer.Ordinal);
        foreach (var row in records)
        {
            if (row == null || string.IsNullOrEmpty(row.Id) || Definition.Rules == null ||
                !Definition.Rules.Marks.TryGetValue(row.Id, out var rule) ||
                row.Active && rule.Exclusive && !groups.Add(rule.Group) ||
                !(_marks ??= new(StringComparer.Ordinal)).TryAdd(row.Id, row.Active))
                throw new InvalidDataException($"{Id} 的标记缺失、重复或互斥冲突：{row?.Id}。");
        }

        // A mark's cap applies at grant time. Check that some grant order could produce this save.
        foreach (var group in records.Select(r => Definition.Rules!.Marks[r.Id]).GroupBy(r => r.Group))
        {
            var limits = group.Select(r => Math.Max(r.BookLimit, r.StoryLimit)).Order();
            if (limits.Where((limit, index) => limit <= index).Any())
                throw new InvalidDataException($"{Id} 的标记组 {group.Key} 超出授予上限。");
        }
    }

    public string AwardMark(string key, string route, Inventory bag)
    {
        if (Definition.Rules == null || !Definition.Rules.Marks.TryGetValue(key, out var rule)) return "missing";
        if (HasMark(key)) return "owned";
        int count = MarkCount(rule.Group);
        int limit = route switch { "book" => rule.BookLimit, "story" => rule.StoryLimit, _ => 0 };
        if (limit == 0) return "forbidden";
        if (count >= limit) return "limit";
        if (route == "book")
        {
            var stack = bag.Entries.OfType<StackInventoryEntry>().SingleOrDefault(x => x.Definition.Id == rule.Book);
            if (stack == null) return "material";
            bag.RemoveItem(stack.Definition);
        }
        (_marks ??= new(StringComparer.Ordinal)).Add(key, false);
        if (route == "book" ? rule.EnableBook : count == 0 && rule.EnableFirst)
            SetMark(key, true);
        return "applied";
    }

    public string SetMark(string key, bool active)
    {
        if (!HasMark(key)) return "missing";
        if (_marks![key] == active) return "unchanged";
        var rule = Definition.Rules!.Marks[key];
        if (active && rule.Exclusive)
            foreach (var id in _marks.Keys.Where(id => Definition.Rules.Marks[id].Group == rule.Group).ToArray())
                _marks[id] = false;
        _marks[key] = active;
        ClampBattleResources();
        return "applied";
    }

    private void RevokeEquipmentSource(string id)
    {
        if (_derived == null) return;
        foreach (var rule in Definition.Rules!.Derived.Where(r => r.Source.Kind == "equipment"))
            _derived.Remove((rule.Id, id));
    }

    private IEnumerable<SpecialSkillInstance> DerivedSkills()
    {
        var groups = new HashSet<string>(StringComparer.Ordinal);
        foreach (var rule in Definition.Rules!.Derived)
        {
            if (rule.Source.Match(this, null) is not { } origin || rule.Group != "" && !groups.Add(rule.Group))
                continue;
            _derived ??= new();
            if (!_derived.TryGetValue((rule.Id, origin), out var instance))
            {
                instance = new(rule.Skill, this, true)
                {
                    Level = rule.Level,
                    DerivedKey = $"rule:{rule.Id.Length}:{rule.Id}:{origin.Length}:{origin}:{rule.Skill.Id}"
                };
                _derived.Add((rule.Id, origin), instance);
            }
            yield return instance;
        }
    }
}
