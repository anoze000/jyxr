using Game.Core.Definitions;

namespace Game.Core.Affix;

public sealed class ResolvedAffixSet
{
    public ResolvedAffixSet(IReadOnlyList<AffixDefinition> affixes, IReadOnlySet<TalentDefinition> candidateTalents)
    {
        ArgumentNullException.ThrowIfNull(affixes);
        ArgumentNullException.ThrowIfNull(candidateTalents);

        Affixes = affixes;
        CandidateTalents = candidateTalents;
    }

    public IReadOnlyList<AffixDefinition> Affixes { get; }

    public IReadOnlySet<TalentDefinition> CandidateTalents { get; }
}
