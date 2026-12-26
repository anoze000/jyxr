using System.Globalization;
using Game.Core.Abstractions;
using Game.Core.Battle;
using Game.Core.Definitions;
using Game.Core.Model;
using Game.Core.Model.Character;
using Game.Core.Model.Skills;

namespace Game.Application.Formatters;

public readonly record struct InfoIdentity(string Line, string Id, string? Source = null, string? Parent = null);
public sealed record InfoRow(InfoIdentity Identity, string Text, string Detail)
{
    public string? InspectionPackage { get; init; }
    public string? InspectionTitle { get; init; }
}

// Navigation keeps only value keys. No captured inventory entry or action is restored on load.
public sealed class InfoCursor
{
    public const int PageSize = 5;
    public int Index { get; private set; } = -1;
    public int Page => Index < 0 ? 0 : Index / PageSize + 1;
    public int Pages => (Rows.Count + PageSize - 1) / PageSize;
    public IReadOnlyList<InfoRow> Rows { get; private set; } = [];
    public InfoRow? Current => Index < 0 ? null : Rows[Index];
    public IEnumerable<InfoRow> Visible => Rows.Skip(Math.Max(0, Page - 1) * PageSize).Take(PageSize);

    public bool Replace(IReadOnlyList<InfoRow> rows)
    {
        if (Rows.SequenceEqual(rows)) return false;
        var prior = Current?.Identity;
        Rows = rows;
        Index = rows.Count == 0 ? -1 : Math.Clamp(Index, 0, rows.Count - 1);
        if (prior != null)
            for (int i = 0; i < rows.Count; i++)
                if (rows[i].Identity == prior) { Index = i; break; }
        return true;
    }

    public bool Select(InfoIdentity identity)
    {
        for (int i = Math.Max(0, Page - 1) * PageSize; i < Page * PageSize && i < Rows.Count; i++)
            if (Rows[i].Identity == identity) { Index = i; return true; }
        return false;
    }

    public bool Move(int delta)
    {
        if (delta is not (-1 or 1) || Page + delta < 1 || Page + delta > Pages) return false;
        Index = Math.Min(Index + delta * PageSize, Rows.Count - 1);
        return true;
    }
}

// One short-lived projection per refresh. Only immutable rows escape into the controls.
public sealed class InfoPanelFormatter(GameState state, IContentRepository content, RuleTextFormatter formatter, InfoPanelCatalog? catalog = null)
{
    private readonly InfoPanelCatalog _catalog = catalog ?? content.Panels;
    private readonly DataText _display = content.DataTexts.For(formatter.Locale);
    private sealed record Subject(string Id, string Name, int Level, Func<string, object?> Read,
        string? Source = null, string? Parent = null);

    public IReadOnlyList<InfoRow> Character(CharacterInstance character, BattleUnit? unit = null)
    {
        if (unit != null && !ReferenceEquals(unit.Character, character)) return [];
        return Render(InfoPage.Character, list => list switch
        {
            InfoList.Self => [Person(character, unit)],
            InfoList.Equipment => character.EquippedItems.OrderBy(e => e.Key)
                .Select(e => Gear(e.Value.Definition, e.Value, character, null)),
            InfoList.Skills => character.InspectSkills().Select(Art),
            InfoList.Talents => character.UnlockedTalents.Concat(character.CandidateTalents)
                .DistinctBy(t => t.Id).Select(t => new Subject(t.Id, _display.Name(t), 0, key => key switch
                {
                    "owner" => _display.Name(character),
                    "points" => t.Point,
                    "unlocked" => character.UnlockedTalents.Any(active => active.Id == t.Id),
                    "description" => _display.Description(t),
                    _ => null
                }, character.Id)),
            _ => []
        }, character);
    }

    // Only reveal the requested outgoing relation, and only between current party members.
    private IEnumerable<Subject> Relations(CharacterInstance? actor, string? kind)
    {
        if (kind == null || actor == null || !state.Party.TryGetMember(actor.Id, out var member) ||
            !ReferenceEquals(actor, member)) yield break;
        foreach (var target in state.Party.Members)
            if (state.Party.Related(actor.Id, kind, target.Id))
                yield return new(target.Id, _display.Name(target), target.Level,
                    key => key == "owner" ? _display.Name(actor) : null, actor.Id, kind);
    }

    public IReadOnlyList<InfoRow> Equipment(EquipmentInstance item, CharacterInstance? holder = null)
    {
        var wearer = holder != null && ReferenceEquals(holder.GetEquipment(item.Definition.SlotType), item)
            ? holder : state.Party.GetAllCharacters().FirstOrDefault(actor =>
            ReferenceEquals(actor.GetEquipment(item.Definition.SlotType), item));
        if (wearer == null && !state.Inventory.Entries.OfType<EquipmentInstanceInventoryEntry>()
            .Any(entry => ReferenceEquals(entry.Equipment, item))) return [];
        return Render(InfoPage.Equipment, _ => [Gear(item.Definition, item, wearer, null)]);
    }

    public IReadOnlyList<InfoRow> Stack(StackInventoryEntry stack) =>
        stack.Item is EquipmentDefinition definition && state.Inventory.ContainsEntry(stack)
            ? Render(InfoPage.Equipment, _ => [Gear(definition, null, null, stack)]) : [];

    public IReadOnlyList<InfoRow> Item(StackInventoryEntry stack)
    {
        if (stack.IsEquipmentStack || !state.Inventory.ContainsEntry(stack)) return [];
        var item = stack.Item;
        return Render(InfoPage.Item, _ => [new(item.Id, _display.Name(item), 0, key => key switch
        {
            "quantity" => stack.Quantity,
            "description" => _display.Description(item),
            "package" => _catalog.Source("item", item.Id),
            _ => null
        }, $"stack:{stack.EntryNumber}")]);
    }

    public IReadOnlyList<InfoRow> Skill(SkillInstance skill) =>
        skill.Owner.InspectSkills().Contains(skill is LegendSkillInstance legend ? legend.Parent : skill)
            ? Render(InfoPage.Skill, _ => [Art(skill)]) : [];

    public IReadOnlyList<InfoRow> Journal() => Render(InfoPage.Journal, list => list switch
    {
        InfoList.Party => state.Party.Members.Select(member => Person(member, null)),
        InfoList.Bag => state.Inventory.Entries.Where(e => e.Definition is EquipmentDefinition).Select(e =>
            Gear((EquipmentDefinition)e.Definition, (e as EquipmentInstanceInventoryEntry)?.Equipment, null,
                e as StackInventoryEntry)),
        InfoList.Journal => state.Journal.Entries.Select((entry, i) => new Subject(i.ToString(CultureInfo.InvariantCulture),
            entry.Text, 0, key => key switch
            {
                "entry" => entry.Text,
                "number" => i + 1,
                "time" => ClockFormatter.FormatLogPrefix(ClockState.Restore(entry.Timestamp), _display),
                _ => JournalField(key)
            }, entry.Text, entry.Timestamp.ToString())),
        _ => [new("journal", "", 0, JournalField)]
    });

    private object? JournalField(string key) => key switch
    {
        "entries" => state.Journal.Entries.Count,
        "hasEntries" => state.Journal.Entries.Count > 0,
        "hasParty" => state.Party.Members.Count > 0,
        _ => null
    };

    public static string LocationName(GameState state, IContentRepository content, DataText display,
        MapLocationDefinition location, string fallback)
    {
        if (location.Name == null)
        {
            if (state.Party.TryGetCharacter(location.Id, out var actor)) return display.Name(actor);
            if (content.TryGetCharacter(location.Id, out var definition)) return display.Name(definition);
        }
        return display.Location(location, fallback);
    }

    public IReadOnlyList<InfoRow> Map(MapObjectState location, string name, int slots)
    {
        if (!location.IsCurrent(state)) return [];
        var active = location.IsAvailable(state) ? location.Event : null;
        var description = _display.Description(location.Location, active);
        name = LocationName(state, content, _display, location.Location, name);
        if (active == null) slots = 0;
        return Render(InfoPage.Map, _ => [new(location.Location.Id, name, 0, key => key switch
        {
            "description" => description,
            "hasDescription" => !string.IsNullOrWhiteSpace(description),
            "event" => active?.Id,
            "available" => active != null,
            "slots" => slots,
            "hours" => slots * 2L,
            "hasTravel" => slots > 0,
            "travel" => FormatTravel(slots, _display),
            "package" => _catalog.Source("map", location.MapId),
            _ => null
        })]);
    }

    public static string FormatTravel(int slots, DataText display = default)
    {
        int days = slots / ClockState.TimeSlotsPerDay, rest = slots % ClockState.TimeSlotsPerDay;
        return days == 0 ? display.Ui("travel.hours", rest) : rest == 0 ? display.Ui("travel.days", days)
            : display.Ui("travel.both", days, rest);
    }

    private Subject Person(CharacterInstance actor, BattleUnit? unit) =>
        new(actor.Id, _display.Name(actor), actor.Level, key =>
        {
            if (key.StartsWith("base.", StringComparison.Ordinal) || key.StartsWith("sources.", StringComparison.Ordinal))
            {
                var stat = Enum.Parse<StatType>(key[(key.IndexOf('.') + 1)..]);
                var report = unit?.ExplainStat(stat) ?? actor.ExplainStat(stat);
                if (key.StartsWith("base.", StringComparison.Ordinal)) return report.Base;
                return report.Contributions.Count == 0 ? _display.Ui("origin.base") : string.Join("；", report.Contributions.Select(c =>
                    FormattableString.Invariant($"{c.Rule}（{c.Source}）{c.Before:0.##} → {c.After:0.##}")));
            }
            return key switch
            {
                "inBattle" => unit != null,
                "experience" => actor.Experience,
                "points" => actor.UnspentStatPoints,
                "hasEquipment" => actor.EquippedItems.Count > 0,
                "equipmentCount" => actor.EquippedItems.Count,
                "hasSkills" => actor.InspectSkills().Any(),
                "skillCount" => actor.InspectSkills().Count(),
                "package" => _catalog.Source("character", actor.Definition.Id),
                _ => RuleTextFormatter.Common(key, _display.Name(actor), actor, unit, _display)
            };
        });

    private Subject Gear(EquipmentDefinition definition, EquipmentInstance? item,
        CharacterInstance? owner, StackInventoryEntry? stack) =>
        new(item?.Id ?? definition.Id, _display.Name(definition), definition.Level, key => key switch
        {
            "package" => _catalog.Source("item", definition.Id),
            "instance" => item?.Id,
            "quantity" => stack?.Quantity ?? 1,
            "single" => item != null,
            "source" => owner != null ? _display.Name(owner) : (stack != null ? _display.Ui("origin.stack") : _display.Ui("origin.instance")),
            "owner" => owner == null ? null : _display.Name(owner),
            "equipped" => owner != null,
            "slot" => definition.SlotType switch
            {
                EquipmentSlotType.Weapon => _display.Ui("origin.weapon"), EquipmentSlotType.Armor => _display.Ui("origin.armor"), _ => _display.Ui("origin.accessory")
            },
            "enhanced" => item?.Rank > 0,
            "rank" => item?.Rank ?? 0,
            "affixes" => item?.ExtraAffixes.Count ?? 0,
            "practice" => item?.PracticeExperience,
            "grantsSkill" => item?.GrantedSkill != null,
            "grant" => item?.GrantedSkill is { } grant ? _display.Name(grant) : null,
            "grantLevel" => item?.GrantedSkill != null ? item.GrantedLevel : null,
            "description" => _display.Description(definition),
            _ => null
        }, stack != null ? $"stack:{stack.EntryNumber}" : "instance", definition.Id);

    private Subject Art(SkillInstance skill)
    {
        var special = skill as SpecialSkillInstance;
        var loan = skill.Loan?.LenderSkill;
        var origin = special?.SourceEquipmentId ?? special?.DerivedKey ?? loan?.Owner.Id;
        var parent = skill is FormSkillInstance form ? form.Parent : skill is LegendSkillInstance legend ? legend.Parent : null;
        var kind = skill.SourceKind switch
        {
            SkillSourceKind.External => "externalSkill", SkillSourceKind.Internal => "internalSkill", _ => "specialSkill"
        };
        var source = special?.SourceEquipmentId is string gearId
            ? skill.Owner.EquippedItems.Values.FirstOrDefault(e => e.Id == gearId) is { } gear ? _display.Name(gear.Definition) : _display.Ui("origin.equipment")
            : special?.DerivedKey != null ? _display.Ui("origin.derived") : loan != null ? _display.Name(loan.Owner) : parent != null ? _display.Name(parent) : _display.Ui("origin.self");
        return new(skill.Id, _display.Name(skill), skill.Level, key => key switch
        {
            "package" => _catalog.Source(kind, parent?.Id ?? skill.Id),
            "owner" => _display.Name(skill.Owner),
            "source" => source,
            "sourceId" => origin ?? parent?.Id ?? skill.Owner.Id,
            "kind" => skill.SkillKind switch
            {
                SkillKind.External => _display.Ui("effect.external"), SkillKind.Internal => _display.Ui("effect.internal"), SkillKind.Form => _display.Ui("origin.form"),
                SkillKind.Special => _display.Ui("origin.special"), _ => _display.Ui("origin.legend")
            },
            "borrowed" => loan != null,
            "granted" => special?.SourceEquipmentId != null,
            "derived" => special?.DerivedKey != null,
            "active" => skill.IsActive,
            "experience" => skill.Exp,
            "cooldown" => skill.CurrentCooldown,
            "baseMp" => skill.MpCost,
            "rageCost" => skill.RageCost,
            "description"  => _display.Description(skill),
            _ => null
        }, skill.SelectionKey, $"{kind}:{skill.SkillKind}:{parent?.Id}");
    }

    private IReadOnlyList<InfoRow> Render(InfoPage page, Func<InfoList, IEnumerable<Subject>> subjects,
        CharacterInstance? actor = null)
    {
        var rows = new List<InfoRow>();
        var lists = new Dictionary<(InfoList, string?), Subject[]>();
        foreach (var line in _catalog.Lines(page))
        {
            var key = (line.List, line.Relation);
            if (!lists.TryGetValue(key, out var items))
                lists.Add(key, items = (line.List == InfoList.Relations
                    ? Relations(actor, line.Relation) : subjects(line.List)).ToArray());
            IEnumerable<Subject> sorted = line.Sort switch
            {
                InfoSort.Level => items.OrderByDescending(item => item.Level),
                InfoSort.Name => items.OrderBy(item => item.Name, StringComparer.Ordinal),
                InfoSort.Reverse => items.Reverse(),
                _ => items
            };
            foreach (var item in sorted)
            {
                object? Read(string key) => key switch
                {
                    "id" => item.Id,
                    "name" => item.Name,
                    "level" => item.Level,
                    "silver" => state.Currency.Silver,
                    "members" => state.Party.Members.Count,
                    "date" => ClockFormatter.FormatDateTime(state.Clock, _display),
                    "map" => content.TryGetMap(state.Location.CurrentMapId, out var map) ? _display.Name(map) : null,
                    _ => item.Read(key)
                };
                if (line.When is { } when)
                {
                    bool invert = when.StartsWith('!');
                    if (Read(invert ? when[1..] : when) is not bool value || value == invert) continue;
                }
                var label = formatter.Line(line.Text, Read);
                if (string.IsNullOrWhiteSpace(label)) continue;
                string? detail = line.Detail == null ? null : formatter.Line(line.Detail, Read);
                rows.Add(new(new(line.Key, item.Id, item.Source, item.Parent), label, detail ?? label)
                { InspectionPackage = line.Inspection ? line.ModId : null, InspectionTitle = line.Inspection ? item.Name : null });
            }
        }
        return rows.AsReadOnly();
    }
}
