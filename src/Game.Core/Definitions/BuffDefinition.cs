using Game.Core.Affix;

namespace Game.Core.Definitions;

public sealed record BuffDefinition: IAffixProvider
{
    public required string Id { get; init; }
    public required string Name  { get; init; }
    public string Description { get; init; } = "";
    public required bool IsDebuff { get; init; }
    public BuffRules? BuffRules { get; init; }
    public ProviderKind ProviderKind => ProviderKind.Buff;
    public IReadOnlyList<AffixDefinition> Affixes { get; init; } = [];
}
