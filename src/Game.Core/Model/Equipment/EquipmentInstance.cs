using Game.Core.Affix;
using Game.Core.Definitions;

namespace Game.Core.Model;

public sealed class EquipmentInstance : IAffixProvider
{
    private readonly List<AffixDefinition> _extraAffixes;

    public EquipmentInstance(
        string id,
        EquipmentDefinition definition,
        IReadOnlyList<AffixDefinition>? extraAffixes = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        ArgumentNullException.ThrowIfNull(definition);

        Id = id;
        Definition = definition;
        _extraAffixes = extraAffixes?.ToList() ?? [];
    }

    public string Id { get; }

    public int PracticeExperience { get; internal set; }
    public EquipmentDefinition Definition { get; }

    public IReadOnlyList<AffixDefinition> ExtraAffixes => _extraAffixes;

    public ProviderKind ProviderKind { get; } = ProviderKind.Equipment;

    public IReadOnlyList<AffixDefinition> Affixes => Rank == 0 ? Definition.Affixes.Concat(ExtraAffixes).ToList()
        : [.. Definition.Affixes, .. RankBonuses, .. ExtraAffixes];
    public IReadOnlyList<AffixDefinition> RankBonuses { get; private set; } = [];
    public int Rank { get; private set; }
    public string? UpgradeId { get; private set; }

    internal void RestoreUpgrade(string? id)
    {
        if (id == null) return;
        var recipe = Definition.Recipes.SingleOrDefault(r => r.Id == id && r.Mode == "upgrade")
            ?? throw new InvalidDataException($"{Id} 的升阶配方缺失：{id}。");
        Rank = recipe.FromRank + 1;
        RankBonuses = recipe.Bonuses();
        UpgradeId = id;
    }

    public void Upgrade(ForgeRecipe recipe)
    {
        if (recipe.Mode != "upgrade" || Rank != recipe.FromRank ||
            !Definition.Recipes.Any(r => ReferenceEquals(recipe,r)))
            throw new InvalidOperationException("装备或升阶条件已变化。");
        RestoreUpgrade(recipe.Id);
        Revision++;
    }

    public Definitions.Skills.SpecialSkillDefinition? GrantedSkill { get; private set; }
    public long Revision { get; private set; }
    public int GrantedLevel { get; private set; }

    public void GrantSkill(Definitions.Skills.SpecialSkillDefinition skill, int level)
    {
        ArgumentNullException.ThrowIfNull(skill);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(level);
        if (GrantedSkill is not null) throw new InvalidOperationException($"装备 {Id} 已有借招来源。");
        GrantedSkill = skill;
        GrantedLevel = level;
        Revision++;
    }

    public bool HasInstanceLevelDifferences => Definition.Practice != null || Rank > 0 || ExtraAffixes.Count > 0 || GrantedSkill is not null;

    public IReadOnlyList<AffixDefinition> GetActiveAffixes() => Affixes;

    public void ReplaceExtraAffixes(IEnumerable<AffixDefinition> affixes)
    {
        ArgumentNullException.ThrowIfNull(affixes);

        var replacement = affixes.ToList();
        _extraAffixes.Clear();
        _extraAffixes.AddRange(replacement);
        Revision++;
    }
}
