using Game.Core.Affix;

namespace Game.Content.Loading;

// The provider catalog is shared by ordinary and scoped effects. Skill sources wrap
// the same definitions with extra level/equipment constraints.
internal static class AffixReferenceResolver
{
    public static void Resolve(InMemoryContentRepository repository)
    {
        var providers = repository.Talents.Values.Cast<IAffixProvider>()
            .Concat(repository.Buffs.Values)
            .Concat(repository.Equipments.Values)
            .Concat(repository.ScopedBattleEffects.Values);
        foreach (var provider in providers)
        {
            foreach (var affix in provider.Affixes)
            {
                if (affix is null) throw new InvalidOperationException($"{provider.ProviderKind} contains an empty affix.");
                affix.Resolve(repository);
            }
        }

        foreach (var skill in repository.ExternalSkills.Values)
            ResolveSkills(skill.Affixes, $"ExternalSkill '{skill.Id}'");
        foreach (var skill in repository.InternalSkills.Values)
            ResolveSkills(skill.Affixes, $"InternalSkill '{skill.Id}'");

        void ResolveSkills(IReadOnlyList<SkillAffixDefinition> affixes, string owner)
        {
            foreach (var affix in affixes)
            {
                if (affix?.Effect is null) throw new InvalidOperationException($"{owner} has skill affix without effect.");
                affix.Effect.Resolve(repository);
            }
        }
    }
}
