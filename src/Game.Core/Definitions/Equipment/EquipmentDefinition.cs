using Game.Core.Affix;
using Game.Core.Model;

namespace Game.Core.Definitions;

public sealed record EquipmentDefinition : ItemDefinition, IAffixProvider
{
    [System.Text.Json.Serialization.JsonIgnore]
    public IReadOnlyList<ForgeRecipe> Recipes { get; private set; } = [];
    public void BindRecipes(IReadOnlyList<ForgeRecipe> recipes) => Recipes = recipes;

    [System.Text.Json.Serialization.JsonIgnore]
    public PracticePlan? Practice { get; private set; }
    public void BindPractice(PracticePlan plan) => Practice = plan;

    public required EquipmentSlotType SlotType { get; init; }
    public IReadOnlyList<AffixDefinition> Affixes { get; init; } = [];
    public ProviderKind ProviderKind { get; } = ProviderKind.Equipment;
}
