using Game.Core.Definitions.Skills;
using Game.Core.Model;
using Game.Core.Model.Character;
using Game.Core.Model.Skills;

namespace Game.Core.Definitions;

// Only final, assembled objects are keys. In particular, two equal records in two maps
// or two identical anonymous affixes are NOT interchangeable.
public sealed class DataTextCatalog
{
    public static DataTextCatalog Empty { get; } = new([]);
    private readonly Dictionary<object, Dictionary<string, RuleTextBinding>> _objects =
        new(ReferenceEqualityComparer.Instance);

    public DataTextCatalog(IEnumerable<(object Owner, string Field, RuleTextBinding Text)> entries)
    {
        foreach (var (owner, field, text) in entries)
        {
            if (!_objects.TryGetValue(owner, out var fields))
                _objects.Add(owner, fields = new(StringComparer.Ordinal));
            fields.Add(field, text);
            Count++;
        }
    }

    public int Count { get; }
    public IEnumerable<RuleTextBinding> Bindings => _objects.Values.SelectMany(fields => fields.Values);
    public RuleTextBinding? Find(object owner, string field) =>
        _objects.GetValueOrDefault(owner)?.GetValueOrDefault(field);

    public DataText For(string locale) => new(this, locale);
}

// A projection belongs to one render/session. It never changes a definition or a logical name.
public readonly struct DataText(DataTextCatalog catalog, string locale)
{
    public string Locale => locale ?? "";
    // This projection is also used for short-lived HUD and battle rows.
    private readonly bool _traditional = locale switch
    {
        null or "" or "zh-Hans" or "en" => false,
        "zh-Hant" => true,
        _ => LanguageTag.TryNormalize(locale) is { } tag &&
            (tag == "zh-Hant" || tag.StartsWith("zh-Hant-", StringComparison.Ordinal))
    };

    public string Ui(string key, params object?[] args) => InterfaceText.Get(_traditional, key, args);

    public string Stat(StatType stat) => Ui($"stat.{stat.ToString().ToLowerInvariant()}");

    public string Read(object owner, string field, string original)
    {
        if (catalog?.Find(owner, field) is not { } binding) return original;
        return binding.Catalog.Resolve(binding.Target, binding.Key, locale, binding.Original,
            slot: binding.Slot).Value ?? original;
    }

    public string Name(CharacterInstance actor) =>
        actor.BattleNameSource is { } slot ? Read(slot, "name", actor.Name).Trim() :
        actor.UsesDefinitionName ? Read(actor.Definition, "name", actor.Name) : actor.Name;

    public string Name(SkillInstance skill) => skill switch
    {
        ExternalSkillInstance { LenderSkill: { } lender } loan =>
            Ui("common.borrow", Name(loan.Definition), Name(lender.Owner)),
        _ => Read(Source(skill), "name", skill.Name)
    };

    private static object Source(SkillInstance skill) => skill switch
    {
        ExternalSkillInstance s => s.Definition,
        InternalSkillInstance s => s.Definition,
        FormSkillInstance s => s.Definition,
        SpecialSkillInstance s => s.Definition,
        LegendSkillInstance s => s.Definition,
        _ => skill
    };

    public string Description(SkillInstance skill) => skill is LegendSkillInstance legend
        ? Description(legend.Parent) : Read(Source(skill), "description", skill.Description);

    public string Name(CharacterDefinition d) => Read(d, "name", d.Name);
    public string Name(GrowTemplateDefinition d) => Read(d, "name", d.Name);
    public string Name(ItemDefinition d) => Read(d, "name", d.Name);
    public string Name(ItemTagDefinition d) => Read(d, "name", d.Name);
    public string Name(BuffDefinition d) => Read(d, "name", d.Name);
    public string Name(TalentDefinition d) => Read(d, "name", d.Name);
    public string Name(SectDefinition d) => Read(d, "name", d.Name);
    public string Name(ShopDefinition d) => Read(d, "name", d.Name);
    public string Name(BattleDefinition d) => Read(d, "name", d.Name);
    public string Name(TowerDefinition d) => Read(d, "name", d.Name);
    public string Name(TowerStageDefinition d) => Read(d, "name", d.Name);
    public string Name(MapDefinition d) => Read(d, "name", d.Name);
    public string Name(ExternalSkillDefinition d) => Read(d, "name", d.Name);
    public string Name(InternalSkillDefinition d) => Read(d, "name", d.Name);
    public string Name(SpecialSkillDefinition d) => Read(d, "name", d.Name);
    public string Name(LegendSkillDefinition d) => Read(d, "name", d.Name);
    public string Name(FormSkillDefinition d) => Read(d, "name", d.Name);
    public string Description(ItemDefinition d) => Read(d, "description", d.Description);
    public string Description(TalentDefinition d) => Read(d, "description", d.Description);
    public string Description(BuffDefinition d) => Read(d, "description", d.Description);
    public string Description(SectDefinition d) => Read(d, "description", d.Description);
    public string Description(MapDefinition d) => Read(d, "description", d.Description ?? "");
    public string Description(MapLocationDefinition d, MapEventDefinition? active) =>
        !string.IsNullOrWhiteSpace(active?.Description) ? Read(active, "description", active.Description)
            : Read(d, "description", d.Description ?? "");
    public string Location(MapLocationDefinition d, string fallback) =>
        d.Name == null ? Read(d, "displayName", fallback) : Read(d, "name", d.Name);
    public string Resource(ResourceDefinition d) => Read(d, "value", d.Value);
    public string Tip(GameTipDefinition d) => Read(d, "text", d.Text);

    public IReadOnlyList<string> SectList(SectDefinition sect, string field, IReadOnlyList<string> values)
    {
        var result = new string[values.Count];
        for (int i = 0; i < values.Count; i++) result[i] = Read(sect, $"{field}/{i}", values[i]);
        return result;
    }
}
