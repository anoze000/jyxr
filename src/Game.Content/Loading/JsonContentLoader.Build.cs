using Game.Core.Definitions;
using Game.Core.Story;

namespace Game.Content.Loading;

public sealed partial class JsonContentLoader
{
    private static InMemoryContentRepository BuildRepository(
        ContentPackage package,
        IReadOnlyDictionary<string, StoryScript> storyScripts)
    {
        ArgumentNullException.ThrowIfNull(package);
        var repository = RegisterDefinitions(package, storyScripts);
        ResolveReferences(repository);
        return repository;
    }

    private static InMemoryContentRepository RegisterDefinitions(
        ContentPackage package, IReadOnlyDictionary<string, StoryScript> storyScripts) =>
        new()
        {
            Battles = IndexById(package.Battles, "Battle", static d => d.Id),
            ScopedBattleEffects = IndexById(package.ScopedBattleEffects, "ScopedBattleEffect", static d => d.Id),
            Characters = IndexById(package.Characters, "Character", static d => d.Id),
            ExternalSkills = IndexById(package.ExternalSkills, "ExternalSkill", static d => d.Id),
            GameTips = IndexById(package.GameTips, "GameTip", static d => d.Id),
            GrowTemplates = IndexById(package.GrowTemplates, "GrowTemplate", static d => d.Id),
            InternalSkills = IndexById(package.InternalSkills, "InternalSkill", static d => d.Id),
            LegendSkills = package.LegendSkills.ToList(),
            Maps = IndexById(package.Maps, "Map", static d => d.Id),
            WorldTriggers = package.WorldTriggers.ToList(),
            Resources = IndexById(package.Resources, "Resource", static d => d.Id),
            Sects = IndexOrderedById(package.Sects, "Sect", static d => d.Id),
            Shops = IndexById(package.Shops, "Shop", static d => d.Id),
            SpecialSkills = IndexById(package.SpecialSkills, "SpecialSkill", static d => d.Id),
            StoryScripts = new Dictionary<string, StoryScript>(storyScripts, StringComparer.Ordinal),
            StorySegments = BuildStorySegments(storyScripts),
            Items = IndexById(package.Items, "Item", static d => d.Id),
            ItemTags = IndexById(package.ItemTags, "ItemTag", static d => d.Id),
            EquipmentRandomAffixTables = package.RandomAffixTables.ToList(),
            Buffs = IndexById(package.Buffs, "Buff", static d => d.Id),
            Talents = IndexById(package.Talents, "Talent", static d => d.Id),
            Equipments = IndexById(package.Items.OfType<EquipmentDefinition>(), "Equipment", static d => d.Id),
            Towers = IndexById(package.Towers, "Tower", static d => d.Id),
        };

    private static void ResolveReferences(InMemoryContentRepository repository)
    {
        ValidateItemTags(repository);
        foreach (var item in repository.Items.Values)
        {
            item.ResolveTags(repository);
        }
        AffixReferenceResolver.Resolve(repository);

        foreach (var definition in repository.SpecialSkills.Values)
        {
            definition.Resolve(repository);
        }

        foreach (var definition in repository.ExternalSkills.Values)
        {
            definition.Resolve(repository);
        }

        foreach (var definition in repository.InternalSkills.Values)
        {
            definition.Resolve(repository);
        }

        foreach (var definition in repository.Characters.Values)
        {
            definition.Resolve(repository);
        }

        foreach (var definition in repository.LegendSkills)
        {
            definition.Resolve(repository);
        }
    }

    private static Dictionary<string, StorySegmentEntry> BuildStorySegments(
        IReadOnlyDictionary<string, StoryScript> storyScripts)
    {
        var segments = new Dictionary<string, StorySegmentEntry>(StringComparer.Ordinal);
        var allSegments = storyScripts
            .SelectMany(static entry => entry.Value.Segments)
            .ToList();
        var combinedScript = new StoryScript(allSegments);

        foreach (var (scriptId, script) in storyScripts)
        {
            foreach (var segment in script.Segments)
            {
                Ensure(segments.TryAdd(segment.Name, new StorySegmentEntry(segment.Name, scriptId, combinedScript, segment)),
                    $"Story segment '{segment.Name}' is duplicated.");
            }
        }

        return segments;
    }

    private static Dictionary<string, T> IndexById<T>(
        IEnumerable<T> definitions, string typeName, Func<T, string> getId) where T : class
    {
        return Index(definitions, new Dictionary<string, T>(StringComparer.Ordinal), typeName, getId);
    }

    private static OrderedDictionary<string, T> IndexOrderedById<T>(
        IEnumerable<T> definitions, string typeName, Func<T, string> getId) where T : class =>
        Index(definitions, new OrderedDictionary<string, T>(StringComparer.Ordinal), typeName, getId);

    private static TIndex Index<T, TIndex>(IEnumerable<T> definitions, TIndex index, string typeName, Func<T, string> getId)
        where T : class where TIndex : IDictionary<string, T>
    {
        foreach (var definition in definitions)
        {
            var id = definition is null ? null : getId(definition);
            Ensure(!string.IsNullOrWhiteSpace(id), $"{typeName} definition has empty id.");
            Ensure(index.TryAdd(id!, definition!), $"{typeName} '{id}' is duplicated.");
        }
        return index;
    }
}
