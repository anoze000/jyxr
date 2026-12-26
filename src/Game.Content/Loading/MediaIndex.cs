using Game.Core.Abstractions;
using Game.Content.Themes;
using Game.Core.Definitions;

namespace Game.Content.Loading;

public sealed record MediaSource(string AssetPath, string Path, string? ModId, int Candidate, bool Imported);
public sealed record MediaSelection(MediaAssetKind Kind, string Key, string? DeclaredBy, MediaSource? Source,
    string? Diagnostic, bool Required = false, string? Action = null, string? Direction = null,
    int Frame = 0, int Milliseconds = 0, int AnchorX = 0, int AnchorY = 0, string? Locale = null);

// One index belongs to one assembled repository. Imported resources share Godot's mounted namespace.
public sealed class MediaIndex
{
    private readonly ExternalMediaCatalog _external;
    private readonly IContentRepository _repository;
    private readonly Func<string, bool> _imported;
    private readonly Dictionary<(MediaAssetKind, string), MediaSelection> _items = [];
    private readonly Dictionary<(MediaAssetKind, string), Dictionary<string, MediaSelection>> _localized = [];
    private readonly Dictionary<(string, string, string), IReadOnlyList<MediaSelection>> _sequences = [];

    internal MediaIndex(IContentRepository repository, ExternalMediaCatalog external,
        IReadOnlyList<MediaBinding> bindings, Func<string, bool> imported,
        Func<MediaAssetKind, string, bool>? readable, ThemeResourceCatalog themes, FontCatalog fonts)
    {
        _repository = repository;
        _external = external;
        _imported = imported;
        var results = new List<MediaSelection>();
        var checkedPaths = new Dictionary<(MediaAssetKind, string), bool>();
        bool CanRead(MediaAssetKind kind, string path)
        {
            if (readable == null) return true;
            if (!checkedPaths.TryGetValue((kind, path), out var ok))
                checkedPaths[(kind, path)] = ok = readable(kind, path);
            return ok;
        }
        foreach (var binding in bindings)
        {
            var selection = Select(binding, CanRead);
            if (selection.Source == null && binding.Required)
                throw new ContentLoadException($"必需媒体不可用：{selection.Diagnostic}");
            results.Add(selection);
            if (binding.Action == null) _items.Add((binding.Kind, binding.Key), selection);
            if (binding.Locales == null) continue;
            var variants = new Dictionary<string, MediaSelection>(StringComparer.Ordinal);
            foreach (var (tag, paths) in binding.Locales)
            {
                var variant = Select(binding with
                {
                    Location = $"{binding.Location}.locales.{tag}", Paths = paths, Required = false
                }, CanRead) with { Locale = tag };
                results.Add(variant);
                if (variant.Source != null) variants.Add(tag, variant);
            }
            _localized.Add((binding.Kind, binding.Key), variants);
        }
        foreach (var group in results.Where(r => r.Frame != 0).GroupBy(r => (r.Key, r.Action!, r.Direction!)))
            _sequences.Add(group.Key, Array.AsReadOnly(group.ToArray()));
        Entries = results.AsReadOnly();
        Themes = themes;
        Fonts = fonts;
        Themes.ValidateRequired(this);
        VoiceLanguages = Array.AsReadOnly(results.Where(e => e.Kind == MediaAssetKind.Audio && repository.Sounds.VoiceKeys.Contains(e.Key) &&
            e.Locale != null && e.Source != null).Select(e => e.Locale!).Distinct().Order(StringComparer.Ordinal).ToArray());
    }

    public IReadOnlyList<MediaSelection> Entries { get; }
    public ThemeResourceCatalog Themes { get; }
    public FontCatalog Fonts { get; }
    public IReadOnlyList<string> VoiceLanguages { get; }
    public bool HasVariants(MediaAssetKind kind, string key) => _localized.ContainsKey((kind, key));

    public IReadOnlyList<MediaSelection> Frames(string key, string action, string direction) =>
        _sequences.GetValueOrDefault((key, action, direction)) ?? [];

    // A preview registers just these keys. No global fallback, mount, source or failure cache.
    public MediaPreview PreviewTextures(string modId, IEnumerable<string> keys)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(modId);
        var entries = new Dictionary<string, MediaSource>(StringComparer.Ordinal);
        foreach (var key in keys.Distinct(StringComparer.Ordinal))
        {
            if (string.IsNullOrWhiteSpace(key) || key.Trim() != key) continue;
            var reference = MediaReferenceResolver.Resolve(key, MediaAssetKind.Texture, _repository);
            if (!reference.IsSuccess) continue;
            var paths = MediaReferenceResolver.GetCandidateAssetPaths(reference.AssetPath!, MediaAssetKind.Texture);
            foreach (var hit in _external.Find(paths, modId))
            {
                entries.Add(key, new(hit.AssetPath, hit.Path.Replace('\\', '/'), hit.ModId, 0, false));
                break;
            }
        }
        return new MediaPreview(this, entries);
    }

    public MediaSelection Resolve(MediaAssetKind kind, string reference, string? locale = null)
    {
        var key = reference.Trim();
        if (locale != null && _localized.TryGetValue((kind, key), out var variants))
            for (var tag = LanguageTag.TryNormalize(locale) ?? ""; tag.Length != 0; tag = LanguageTag.Parent(tag))
                if (variants.TryGetValue(tag, out var hit)) return hit;
        if (_items.TryGetValue((kind, key), out var entry)) return entry;
        var result = MediaReferenceResolver.Resolve(key, kind, _repository);
        return result.IsSuccess
            ? Select(new(kind, key, false, "", key, [result.AssetPath!]), null)
            : new(kind, key, null, null, result.Error);
    }

    private MediaSelection Select(MediaBinding binding, Func<MediaAssetKind, string, bool>? readable)
    {
        var failures = new List<string>();
        MediaSource? source = null;
        for (var i = 0; i < binding.Paths.Length && source == null; i++)
        {
            var candidates = MediaReferenceResolver.GetCandidateAssetPaths(binding.Paths[i], binding.Kind);
            foreach (var match in _external.Find(candidates))
            {
                var path = match.Path.Replace('\\', '/');
                if (readable == null || readable(binding.Kind, path))
                {
                    source = new(match.AssetPath, path, match.ModId, i, false);
                    break;
                }
                failures.Add($"{match.ModId}/{match.AssetPath} 无法解码");
            }
            if (source != null) break;
            foreach (var asset in candidates)
            {
                var path = "res://assets/" + asset;
                if (!_imported(path)) continue;
                if (readable == null || readable(binding.Kind, path))
                {
                    source = new(asset, path, null, i, true);
                    break;
                }
                failures.Add($"{path} 类型不符或无法解码");
            }
            if (source == null) failures.Add($"缺失 {string.Join(", ", candidates)}");
        }

        string? message = null;
        if (failures.Count > 0)
        {
            var slot = binding.Frame == 0 ? "" : $"/{binding.Action}/{binding.Direction} 第 {binding.Frame} 帧";
            var fate = source == null ? "无可用来源" : $"采用 {(source.Imported ? source.Path : source.ModId + "/" + source.AssetPath)}";
            message = $"{binding.Location} {binding.Kind}:{binding.Key}{slot}：{string.Join("；", failures)}；{fate}。";
        }
        return new(binding.Kind, binding.Key, binding.Owner.Length > 0 ? binding.Owner : null, source,
            message, binding.Required, binding.Action, binding.Direction, binding.Frame, binding.Milliseconds,
            binding.AnchorX, binding.AnchorY);
    }
}
