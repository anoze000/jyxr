using System.Text.Json;
using System.Text.Json.Serialization;
using Game.Core.Abstractions;
using Game.Core.Definitions;

namespace Game.Content.Loading;

internal sealed record MediaBinding(MediaAssetKind Kind, string Key, bool Required, string Owner,
    string Location, string[] Paths, string? Action = null, string? Direction = null,
    int Frame = 0, int Milliseconds = 0, int AnchorX = 0, int AnchorY = 0,
    IReadOnlyDictionary<string, string[]>? Locales = null);

internal static class MediaIndexLoader
{
    private sealed record Entry(string Kind, string Key, bool Required = false,
        string[]? Fallback = null, string? Action = null, string? Direction = null, Frame[]? Frames = null,
        Dictionary<string, string>? Locales = null);

    private sealed record Frame(string Image, int Ms, string[]? Fallback = null, int X = 0, int Y = 0);

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        AllowDuplicateProperties = false,
    };

    internal static IReadOnlyList<MediaBinding> Read(IReadOnlyList<ModContentInput> inputs,
        IContentRepository repository, List<ContentOrigin> origins, List<ContentLoadWarning> warnings)
    {
        var entries = new Dictionary<(MediaAssetKind Kind, string Key, string? Action, string? Direction), MediaBinding[]>();
        foreach (var input in inputs)
        {
            var file = Path.Combine(input.DataDirectoryPath, "media-index.json");
            if (!File.Exists(file)) continue;
            if (!input.EnableMediaIndex)
                throw new ContentLoadException($"{input.ModId}/{file} 须本包必选 media.index 1.0。");
            Entry[] rows;
            try
            {
                rows = JsonSerializer.Deserialize<Entry[]>(File.ReadAllText(file), Options)
                    ?? throw new ContentLoadException($"{file} 必须为数组。");
            }
            catch (JsonException ex)
            {
                throw new ContentLoadException($"{input.ModId}/{file} {ex.Path}: {ex.Message}", ex);
            }

            for (var i = 0; i < rows.Length; i++)
            {
                var location = $"{input.ModId}/{file}[{i}]";
                var item = rows[i] ?? throw new ContentLoadException($"{location} 不能为 null。");
                CheckKey(item.Key, location);
                var kind = item.Kind switch
                {
                    "texture" or "frames" => MediaAssetKind.Texture,
                    "audio" => MediaAssetKind.Audio,
                    "video" => MediaAssetKind.Video,
                    "combatant" => MediaAssetKind.Combatant,
                    "skill" => MediaAssetKind.Skill,
                    _ => throw new ContentLoadException($"{location}.kind 媒体用途未知：{item.Kind}。"),
                };
                MediaBinding[] bindings;
                Dictionary<string, string[]>? variants = null;
                if (item.Locales != null)
                {
                    if (!input.EnableMediaLocales || item.Kind is not ("texture" or "audio") ||
                        item.Locales.Count is < 1 or > 64)
                        throw new ContentLoadException($"{location}.locales 仅用于本包必选 media.index 1.1 的 texture/audio，须有 1–64 项。");
                    variants = new(StringComparer.Ordinal);
                    foreach (var (raw, reference) in item.Locales)
                    {
                        var at = $"{location}.locales.{raw}";
                        if (LanguageTag.TryNormalize(raw) is not { } tag ||
                            !variants.TryAdd(tag, Paths(kind, reference, null, at, repository)))
                            throw new ContentLoadException($"{at} 语言标识无效或重复。");
                    }
                }
                if (item.Kind == "frames")
                {
                    CheckKey(item.Action, location + ".action");
                    CheckKey(item.Direction, location + ".direction");
                    if (item.Key.Contains('/') || item.Action!.Contains('/') || item.Direction!.Contains('/'))
                        throw new ContentLoadException($"{location} 帧序列的键、动作与方向不得包含 /。");
                    if (item.Frames is not { Length: > 0 and <= 4096 } frames || item.Fallback != null)
                        throw new ContentLoadException($"{location}.frames 需要 1–4096 帧，备用图请写在各帧内。");
                    bindings = new MediaBinding[frames.Length];
                    for (var n = 0; n < frames.Length; n++)
                    {
                        var at = $"{location}.frames[{n}]";
                        var frame = frames[n];
                        if (frame == null || frame.Ms is < 1 or > 60000)
                            throw new ContentLoadException($"{at}.ms 必须为 1–60000。");
                        bindings[n] = new(kind, item.Key, item.Required, input.ModId, at,
                            Paths(kind, frame.Image, frame.Fallback, at, repository), item.Action, item.Direction,
                            n + 1, frame.Ms, frame.X, frame.Y);
                    }
                }
                else
                {
                    if (item.Frames != null || item.Action != null || item.Direction != null)
                        throw new ContentLoadException($"{location} 仅 frames 可以声明动作、方向与帧。");
                    bindings = [new(kind, item.Key, item.Required, input.ModId, location,
                        Paths(kind, item.Key, item.Fallback, location, repository), Locales: variants)];
                }
                var id = (kind, item.Key, item.Action, item.Direction);
                var target = $"{item.Kind}:{item.Key}" + (item.Action == null ? "" : $"/{item.Action}/{item.Direction}");
                if (entries.TryGetValue(id, out var earlier))
                {
                    var previous = earlier[0];
                    if (previous.Owner == input.ModId || previous.Required && !item.Required)
                        throw new ContentLoadException($"{target} 不允许同包重复或降级必需项：{previous.Location} → {location}。");
                    warnings.Add(new(target, previous.Owner, input.ModId,
                        $"{target} 整项替换：{previous.Location} → {location}。"));
                }
                entries[id] = bindings;
                origins.Add(new("media", target, "", input.ModId, file, "index", i));
            }
        }
        return entries.Values.SelectMany(group => group).ToArray();
    }

    private static void CheckKey(string? value, string at)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Trim() != value || value.Any(char.IsControl))
            throw new ContentLoadException($"{at} 媒体键不得为空或带有首尾空白和控制字符。");
    }

    private static string[] Paths(MediaAssetKind kind, string reference, string[]? fallback, string at,
        IContentRepository repository)
    {
        if (fallback is { Length: > 16 })
            throw new ContentLoadException($"{at} 备用候选超过 16 个。");
        var paths = new List<string>();
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var candidate in new[] { reference }.Concat(fallback ?? []))
        {
            CheckKey(candidate, at);
            var resolved = MediaReferenceResolver.Resolve(candidate, kind, repository);
            if (!resolved.IsSuccess)
                throw new ContentLoadException($"{at} {candidate}: {resolved.Error}");
            if (!seen.Add(resolved.AssetPath!))
                throw new ContentLoadException($"{at} 媒体候选重复：{candidate}。");
            paths.Add(resolved.AssetPath!);
        }
        return paths.ToArray();
    }
}
