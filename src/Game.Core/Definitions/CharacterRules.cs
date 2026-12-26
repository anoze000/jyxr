using Game.Core.Battle;
using Game.Core.Definitions.Skills;
using Game.Core.Model;
using Game.Core.Model.Character;

namespace Game.Core.Definitions;

// Compiled per content repository. A source is read from live state, never written back as a base stat.
public sealed record RuleSource(string Kind, string Id = "", int Level = 1, string Form = "")
{
    public string? Match(CharacterInstance actor, BattleUnit? unit) => Kind switch
    {
        "actor" => actor.Id,
        "battle" => unit?.Id,
        "mark" when actor.HasMark(Id, true) => Id,
        "relation" => actor.ActiveRelation(Id),
        "companion" => actor.RuleParty?.ActiveCompanions(actor).FirstOrDefault(c => c.Definition.Companion?.Id == Id)?.Id,
        "talent" when actor.HasCandidateTalent(Id) => Id,
        "equipment" => actor.EquippedItems.Values.FirstOrDefault(x => x.Definition.Id == Id)?.Id,
        "internal" when actor.EquippedInternalSkillId == Id && actor.GetInternalSkillLevel(Id) >= Level &&
            (Form.Length == 0 || actor.InternalSkills.First(s => s.Id == Id).GetFormSkills()
                .Any(f => f.Id == Form && f.IsActive)) => Id,
        "external" when actor.ExternalSkills.Any(s => s.Id == Id && s.IsActive && s.Level >= Level &&
            (Form.Length == 0 || s.GetFormSkills().Any(f => f.Id == Form && f.IsActive))) => Id,
        "buff" when unit?.TryGetBuff(Id)?.Level >= Level => Id,
        _ => null
    };
}

public sealed record StatBinding(string Id, StatType Stat, RuleSource Source, RuleTable Table,
    int Order, bool BattleOnly, bool ScaleCurrent);

public sealed record MarkRule(string Id, string Group, string Book = "", int BookLimit = 0,
    int StoryLimit = 0, bool EnableBook = false, bool EnableFirst = true, bool Exclusive = false);

public sealed record DerivedRule(string Id, RuleSource Source, SpecialSkillDefinition Skill,
    int Level, string Group, int Priority);

public sealed class CharacterRules
{
    public CooldownClock? CooldownClock { get; init; }
    public IReadOnlyList<EarlyCooldown> EarlyCooldowns { get; init; } = [];
    public IReadOnlyDictionary<string, ImpactOpening> Openings { get; init; } = new Dictionary<string, ImpactOpening>();
    public IReadOnlyDictionary<string, SkillDamagePlan> DamagePlans { get; init; } = new Dictionary<string, SkillDamagePlan>();
    public IReadOnlyDictionary<string, SkillSpace> Spaces { get; init; } = new Dictionary<string, SkillSpace>();
    public IReadOnlyDictionary<string, SkillBudget> Budgets { get; init; } = new Dictionary<string, SkillBudget>();
    public IReadOnlyList<DerivedRule> Derived { get; init; } = [];
    public IReadOnlyDictionary<string, MarkRule> Marks { get; init; } = new Dictionary<string, MarkRule>();
    public required ILookup<StatType, StatBinding> Stats { get; init; }

    public bool ScaleOnEntry(CharacterInstance actor, StatType stat) =>
        Stats[stat].Any(rule => rule.ScaleCurrent &&
            (rule.Source.Kind == "battle" || rule.Source.Match(actor, null) != null));
}
