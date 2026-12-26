using System.Collections.Frozen;
using Game.Core.Model;

namespace Game.Core.Definitions;

public enum InfoPage { Character, Equipment, Skill, Journal, Map, Item }
public enum InfoList { Self, Equipment, Skills, Party, Bag, Journal, Talents, Relations }
public enum InfoSort { Natural, Name, Level, Reverse }

public sealed record InfoLine(string Key, InfoPage Page, InfoList List, int Order, InfoSort Sort,
    string? When, RuleText Text, RuleText? Detail, string ModId)
{
    public bool Inspection { get; init; }
    public string? Relation { get; init; }
    public static InfoPage Subject(InfoPage page, InfoList list) => (page, list) switch
    {
        (_, InfoList.Self) => page,
        (InfoPage.Character, InfoList.Equipment) or (InfoPage.Journal, InfoList.Bag) => InfoPage.Equipment,
        (InfoPage.Character, InfoList.Skills) => InfoPage.Skill,
        (InfoPage.Character, InfoList.Talents or InfoList.Relations) => InfoPage.Character,
        (InfoPage.Journal, InfoList.Party) => InfoPage.Character,
        (InfoPage.Journal, InfoList.Journal) => InfoPage.Journal,
        _ => throw new FormatException($"{page} 不支持列表 {list}。")
    };

    public static bool Accepts(InfoPage page, InfoList list, string key, bool condition)
    {
        var subject = Subject(page, list);
        if (list == InfoList.Relations)
            return !condition && key is "name" or "id" or "owner" or "level";
        if (list == InfoList.Talents)
            return condition ? key == "unlocked" : key is "name" or "id" or "owner" or "points" or "description";
        if (subject == InfoPage.Item)
            return !condition && key is "name" or "id" or "quantity" or "description" or "package" or "silver" or "date" or "map" or "members";
        if (condition) return subject switch
        {
            InfoPage.Character => key is "hasEquipment" or "hasSkills" or "inBattle",
            InfoPage.Equipment => key is "equipped" or "single" or "enhanced" or "grantsSkill",
            InfoPage.Skill => key is "active" or "borrowed" or "granted" or "derived",
            InfoPage.Journal => key is "hasEntries" or "hasParty",
            InfoPage.Map => key is "available" or "hasTravel" or "hasDescription",
            _ => false
        };
        if (key is "map" or "date" or "silver" or "members") return true;
        if (subject == InfoPage.Journal)
            return key == "entries" || list == InfoList.Journal && key is "entry" or "time" or "number";
        if (key is "name" or "id" or "package") return true;
        if (key == "level" && subject != InfoPage.Map) return true;
        return subject switch
        {
            InfoPage.Character => key is "hp" or "mp" or "maxHp" or "maxMp" or "hpPercent" or
                "experience" or "points" or "equipmentCount" or "skillCount" || StatKey(key),
            InfoPage.Equipment => key is "owner" or "source" or "instance" or "quantity" or "slot" or
                "rank" or "affixes" or "practice" or "grant" or "grantLevel" or "description",
            InfoPage.Skill => key is "owner" or "source" or "sourceId" or "kind" or "experience" or
                "cooldown" or "baseMp" or "rageCost" or "description",
            InfoPage.Map => key is "description" or "event" or "slots" or "hours" or "travel",
            _ => false
        };
    }

    private static bool StatKey(string key)
    {
        int dot = key.IndexOf('.');
        return dot > 0 && key[..dot] is "stat" or "base" or "sources" &&
            Enum.TryParse<StatType>(key[(dot + 1)..], out var stat) && Enum.GetName(stat) == key[(dot + 1)..];
    }
}

public sealed class InfoPanelCatalog
{
    public static InfoPanelCatalog Empty { get; } = new([]);
    private readonly FrozenDictionary<InfoPage, IReadOnlyList<InfoLine>> _pages;
    private readonly FrozenDictionary<(string Kind, string Id), string> _sources;

    public InfoPanelCatalog(IEnumerable<InfoLine> lines,
        IEnumerable<(string Kind, string Id, string Package)>? sources = null)
    {
        _pages = lines.GroupBy(line => line.Page).ToFrozenDictionary(group => group.Key,
            group => (IReadOnlyList<InfoLine>)Array.AsReadOnly(group.OrderBy(x => x.Order).ToArray()));
        _sources = (sources ?? []).GroupBy(s => (s.Kind, s.Id)).ToFrozenDictionary(g => g.Key,
            g => string.Join(" → ", g.Select(s => s.Package).Distinct(StringComparer.Ordinal)));
    }

    public bool Has(InfoPage page) => _pages.ContainsKey(page);
    public IReadOnlyList<InfoLine> Lines(InfoPage page) => _pages.GetValueOrDefault(page) ?? [];
    public string? Source(string kind, string id) => _sources.GetValueOrDefault((kind, id));
}
