using Game.Core.Abstractions;
using Game.Core.Definitions;
using Game.Core.Model;

namespace Game.Presentation.Hero;

public sealed record FavorabilityView(string TargetId, string DisplayName, int Value);

public static class HeroFavorabilityPresenter
{
    public static IReadOnlyList<FavorabilityView> Build(
        AdventureState adventure,
        Party party,
        IContentRepository contentRepository,
        DataText display = default)
    {
        ArgumentNullException.ThrowIfNull(adventure);
        ArgumentNullException.ThrowIfNull(party);
        ArgumentNullException.ThrowIfNull(contentRepository);

        return adventure.FavorabilityByTarget.Keys
            .OrderBy(static targetId => targetId, StringComparer.Ordinal)
            .Select(targetId => new FavorabilityView(targetId,
                ResolveDisplayName(targetId, party, contentRepository, display), adventure.GetFavorability(targetId)))
            .ToList();
    }

    private static string ResolveDisplayName(
        string targetId,
        Party party,
        IContentRepository contentRepository,
        DataText display)
    {
        if (party.TryGetCharacter(targetId, out var character))
        {
            return display.Name(character);
        }

        return contentRepository.TryGetCharacter(targetId, out var definition)
            ? display.Name(definition)
            : targetId;
    }
}
