using System.Collections.Frozen;
using Game.Content.Loading;

namespace Game.Content.Themes;

// A declaration layer, a media-index declaration and the file supplier can be three different packages.
public sealed record ThemeSource(string Id, string Owner, string Version, string Origin, int Order,
    IReadOnlyList<string> Dependencies, string Location);

public sealed record ThemeResource(string Theme, string Slot, string Owner, string Kind, string Key,
    bool Required, bool ContainsText, IReadOnlyList<int> Borders, string? Action, string? Direction,
    bool Loop, string Location, bool Expose);

public sealed class ThemeResourceCatalog
{
    public static ThemeResourceCatalog Empty { get; } = new([], []);
    private readonly FrozenDictionary<(string Theme, string Slot), IReadOnlyList<ThemeResource>> _history;
    public IReadOnlyList<string> Ids { get; }
    public IReadOnlyList<ThemeSource> Sources { get; }
    public IReadOnlyList<ThemeResource> Resources { get; }
    public IReadOnlyDictionary<string, ThemeResource> PublicTextures { get; }
    public IReadOnlyDictionary<string, ThemeResource> PublicSounds { get; }

    public IReadOnlyList<PageLayout> Pages { get; }
    public PageLayout? Page(string theme, string page) =>
        Pages.LastOrDefault(p => p.Theme == theme && p.Page == page);

    internal ThemeResourceCatalog(List<ThemeSource> sources, List<ThemeResource> entries, List<PageLayout>? pages = null)
    {
        Sources = sources.AsReadOnly();
        Pages = (pages ?? []).AsReadOnly();
        Ids = Array.AsReadOnly(sources.Select(s => s.Id).Concat(Pages.Select(p => p.Theme)).Distinct(StringComparer.Ordinal).ToArray());
        var groups = entries.GroupBy(e => (e.Theme, e.Slot)).ToArray();
        _history = groups.ToFrozenDictionary(g => g.Key, g => (IReadOnlyList<ThemeResource>)Array.AsReadOnly(g.ToArray()));
        Resources = Array.AsReadOnly(groups.Select(g => g.Last()).ToArray());
        PublicTextures = Resources.Where(r => r.Expose && r.Kind is "image" or "icon")
            .ToFrozenDictionary(r => $"theme:{r.Theme}:{r.Slot}", StringComparer.Ordinal);
        PublicSounds = Resources.Where(r => r.Expose && r.Kind == "sound")
            .ToFrozenDictionary(r => $"theme:{r.Theme}:{r.Slot}", StringComparer.Ordinal);
    }

    public IReadOnlyList<ThemeResource> History(string theme, string slot) =>
        _history.GetValueOrDefault((theme, slot)) ?? [];

    public ThemeResource? Find(string theme, string slot) =>
        _history.TryGetValue((theme, slot), out var rows) ? rows[^1] : null;

    internal void ValidateRequired(MediaIndex media)
    {
        foreach (var item in Resources)
        {
            if (!item.Required) continue;
            if (item.Kind == "animation")
            {
                foreach (var frame in media.Frames(item.Key, item.Action!, item.Direction!))
                    Require(item, frame);
            }
            else
                Require(item, media.Resolve(item.Kind == "sound" ? MediaAssetKind.Audio : MediaAssetKind.Texture, item.Key));
        }

        static void Require(ThemeResource slot, MediaSelection hit)
        {
            if (hit.Source == null)
                throw new ContentLoadException($"{slot.Location} 必需主题资源 {slot.Key} 不可用：{hit.Diagnostic}");
        }
    }
}
