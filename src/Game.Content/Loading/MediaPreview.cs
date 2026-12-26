namespace Game.Content.Loading;

// Never install a local preview into the published index. A persistent portrait
// stores just its ID, so its normal lookup must reproduce the selected source.
public sealed class MediaPreview
{
    private readonly MediaIndex _index;
    private readonly IReadOnlyDictionary<string, MediaSource> _entries;

    internal MediaPreview(MediaIndex index, IReadOnlyDictionary<string, MediaSource> entries) =>
        (_index, _entries) = (index, entries);

    public MediaSource? Lookup(MediaIndex current, string key) =>
        ReferenceEquals(current, _index) ? _entries.GetValueOrDefault(key) : null;

    public bool CanApply(MediaIndex current, string key) =>
        Lookup(current, key) is { } local &&
        current.Resolve(MediaAssetKind.Texture, key).Source is { } active &&
        active.ModId == local.ModId && active.Path == local.Path;
}
