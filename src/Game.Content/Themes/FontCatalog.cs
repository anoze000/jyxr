using System.Text.Json;
using System.Text.Json.Serialization;
using Game.Content.Loading;
using Game.Core.Definitions;

namespace Game.Content.Themes;

public sealed record FontFace(string Id, string Owner, string File, IReadOnlyList<string> Fallbacks,
    string Location, bool Expose, string? Problem, string? Digest)
{
    // Keep bounded source snapshots; a later disk edit must not leak into a live session.
    internal byte[]? Snapshot { get; init; }
    public byte[]? CopyBytes() => Snapshot?.ToArray();
}

public sealed record FontRoute(string Use, string Locale, string Target, string Font, string Owner, string Location);

/// <summary>One catalog per successful loadout. IDs, not internal family names, select a face.</summary>
public sealed class FontCatalog
{
    public const string Base = "builtin.readable";
    public static FontCatalog Empty { get; } = new(false, [], []);
    public bool PortableDefault { get; }
    public IReadOnlyList<FontFace> Faces { get; }
    public IReadOnlyList<FontRoute> Routes { get; }
    private readonly Dictionary<(string Use, string Locale, string Target), FontRoute> _routes = [];
    private readonly Dictionary<string, FontFace> _faces = new(StringComparer.Ordinal);
    private readonly Dictionary<string, IReadOnlyList<string>> _chains = new(StringComparer.Ordinal);

    private FontCatalog(bool portable, List<FontFace> faces, List<FontRoute> routes)
    {
        PortableDefault = portable;
        Faces = faces.AsReadOnly();
        Routes = routes.AsReadOnly();
        foreach (var face in faces) _faces[face.Id] = face;
        foreach (var route in routes) _routes[(route.Use, route.Locale, route.Target)] = route;
        foreach (var id in _faces.Keys) Expand(id, []);
        foreach (var route in _routes.Values)
            if (route.Font != Base && !_faces.ContainsKey(route.Font))
                throw new ContentLoadException($"{route.Location} 未注册字体 {route.Font}。");
    }

    public FontFace? Find(string id) => _faces.GetValueOrDefault(id);
    public bool IsPublic(string alias) => alias.StartsWith("font:", StringComparison.Ordinal) &&
        Find(alias[5..]) is { Expose: true, Problem: null };

    // Apply local rules before generic ones; locale fallback is scoped to each selector.
    public FontRoute? Match(string use, string? language, string? target = null)
    {
        string tag = LanguageTag.TryNormalize(language) ?? "";
        foreach (var scope in Scopes(target))
        {
            for (var current = tag; ; current = current switch
                {
                    "zh-TW" or "zh-HK" or "zh-MO" => "zh-Hant",
                    "zh-CN" or "zh-SG" => "zh-Hans",
                    _ => LanguageTag.Parent(current)
                })
            {
                if (_routes.TryGetValue((use, current, scope), out var value)) return value;
                if (current == "") break;
            }
        }
        return null;
    }

    private static IEnumerable<string> Scopes(string? target)
    {
        if (!string.IsNullOrEmpty(target))
        {
            yield return target;
            int split = target.IndexOfAny(['.', ':']);
            if (split > 0) yield return target[..split];
        }
        yield return "";
    }

    public IReadOnlyList<string> Chain(string id) => id == Base ? [Base] : _chains[id];

    private IReadOnlyList<string> Expand(string id, List<string> stack)
    {
        if (id == Base) return [Base];
        if (_chains.TryGetValue(id, out var cached)) return cached;
        if (stack.Contains(id) || stack.Count >= 16)
            throw new ContentLoadException($"字体回退循环或超过 16 层：{string.Join(" → ", stack.Append(id))}。");
        stack.Add(id);
        var result = new List<string> { id };
        var face = _faces[id];
        foreach (var next in face.Fallbacks)
        {
            if (next != Base && !_faces.ContainsKey(next))
                throw new ContentLoadException($"{face.Location} 未注册备用字体 {next}。");
            foreach (var item in Expand(next, stack))
                if (!result.Contains(item)) result.Add(item);
            if (result.Count > 16)
                throw new ContentLoadException($"{face.Location} 展开后超过 16 个字体。");
        }
        stack.RemoveAt(stack.Count - 1);
        return _chains[id] = result.AsReadOnly();
    }

    private sealed record Book(string Version, Face[]? Faces = null, Route[]? Routes = null);
    private sealed record Face(string Id, string File, string[]? Fallbacks = null, bool Expose = false);
    private sealed record Route(string Use, string Font, string? Locale = null, string? Target = null);
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase, MaxDepth = 8,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow, AllowDuplicateProperties = false,
        RespectRequiredConstructorParameters = true, RespectNullableAnnotations = true
    };

    private static Book Read(string path)
    {
        try
        {
            using var stream = File.OpenRead(path);
            if (stream.Length > 256 * 1024) throw new ContentLoadException($"{path} 超过 256 KiB。");
            var book = JsonSerializer.Deserialize<Book>(stream, Options);
            if (book?.Version != "1.0" || book.Faces?.Length > 64 || book.Routes?.Length > 256 ||
                (book.Faces?.Length ?? 0) + (book.Routes?.Length ?? 0) == 0)
                throw new ContentLoadException($"{path} 需要 1.0 版、非空、最多 64 份字体及 256 条用途。");
            return book;
        }
        catch (JsonException ex) { throw new ContentLoadException($"{path} {ex.Path}: {ex.Message}", ex); }
    }

    internal static FontCatalog Load(IReadOnlyList<ModContentInput> inputs, List<ContentOrigin> origins,
        List<ContentLoadWarning> warnings)
    {
        var sources = new List<FontFace>();
        var routes = new List<FontRoute>();
        var previous = new Dictionary<(string, string), string>();
        var payloads = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        long budget = 128L * 1024 * 1024;
        foreach (var input in inputs)
        {
            string path = Path.Combine(input.DataDirectoryPath, "fonts.json");
            if (!File.Exists(path)) continue;
            if (!input.EnableFonts) throw new ContentLoadException($"{path} 须本包必选 ui.fonts 1.0。");
            var book = Read(path);
            void Record(string kind, string id, int index, string at)
            {
                if (previous.TryGetValue((kind, id), out var before))
                {
                    if (before == input.ModId) throw new ContentLoadException($"{at} 同包重复：{id}。");
                    warnings.Add(new(id, before, input.ModId, $"{at} 字体覆盖 {id}：{before} → {input.ModId}。"));
                }
                previous[(kind, id)] = input.ModId;
                origins.Add(new(kind, id, "", input.ModId, path, "font", index));
            }

            int i = 0;
            foreach (var face in book.Faces ?? [])
            {
                string at = $"{path}.faces[{i}]";
                if (face == null || !ThemeCatalog.ValidId(face.Id) || face.Id.StartsWith("builtin.", StringComparison.Ordinal))
                    throw new ContentLoadException($"{at} 字体 ID 无效或保留。");
                var fallback = face.Fallbacks ?? [];
                if (fallback.Length > 15 || fallback.Any(id => !ThemeCatalog.ValidId(id)) ||
                    fallback.Distinct().Count() != fallback.Length)
                    throw new ContentLoadException($"{at}.fallbacks 最多 15 个不同的字体 ID。");
                Record("font", face.Id, i++, at);
                var file = FontPath(input.ModDirectoryPath, face.File, at);
                byte[]? data = null;
                string? problem = null;
                try
                {
                    if (!payloads.TryGetValue(file, out data))
                    {
                        using var stream = File.OpenRead(file);
                        if (stream.Length is < 12 or > 32 * 1024 * 1024)
                            throw new InvalidDataException("大小不在 12 字节～32 MiB 之间");
                        if (stream.Length > budget) throw new ContentLoadException($"{at} 组合字体总量超过 128 MiB。");
                        var bytes = new byte[stream.Length];
                        stream.ReadExactly(bytes);
                        if (!ValidContainer(bytes)) throw new InvalidDataException("TTF／OTF 字体表无效");
                        budget -= bytes.Length;
                        data = payloads[file] = bytes;
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
                {
                    problem = $"{at} {face.Id} {file} 不可用，按序补字：{ex.Message}";
                    warnings.Add(new(face.Id, input.ModId, input.ModId, problem));
                }
                sources.Add(new(face.Id, input.ModId, file, Array.AsReadOnly(fallback), at, face.Expose, problem,
                    data == null ? null : Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(data))) { Snapshot = data });
            }

            i = 0;
            foreach (var route in book.Routes ?? [])
            {
                string at = $"{path}.routes[{i}]";
                if (route == null || route.Use is not ("body" or "title" or "dialogue" or "option" or "hint"
                        or "document" or "skill" or "number") || !ThemeCatalog.ValidId(route.Font))
                    throw new ContentLoadException($"{at} 用途或字体 ID 无效。");
                string locale = route.Locale == null ? "" : LanguageTag.TryNormalize(route.Locale)
                    ?? throw new ContentLoadException($"{at}.locale 语言无效。");
                if (route.Target != null && !ThemeCatalog.TryTarget(route.Target, ThemeScope.Game, out _))
                    throw new ContentLoadException($"{at}.target 非游戏目标：{route.Target}。");
                Record("fontRoute", $"{route.Target}/{route.Use}/{locale}", i++, at);
                routes.Add(new(route.Use, locale, route.Target ?? "", route.Font, input.ModId, at));
            }
        }
        return new(inputs[0].EnableFonts, sources, routes);
    }

    private static string FontPath(string root, string file, string at)
    {
        // Only a leaf under this package's assets/fonts. No mount or shared search path.
        if (string.IsNullOrWhiteSpace(file) || file.Length > 160 || file != file.Trim() ||
            file.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || file.IndexOfAny(['/', '\\', ':']) >= 0 ||
            Path.GetExtension(file).ToLowerInvariant() is not (".ttf" or ".otf"))
            throw new ContentLoadException($"{at}.file 需要 assets/fonts 下的 TTF／OTF 文件名。");
        string current = root;
        foreach (string part in new[] { "assets", "fonts", file })
        {
            current = Path.Combine(current, part);
            if ((File.Exists(current) || Directory.Exists(current)) &&
                File.GetAttributes(current).HasFlag(FileAttributes.ReparsePoint))
                throw new ContentLoadException($"{at}.file 不支持重定向：{current}。");
        }
        return current;
    }

    private static bool ValidContainer(byte[] bytes)
    {
        uint U32(int i) => System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(i));
        if (U32(0) is not (0x00010000 or 0x4F54544F)) return false;
        int tables = System.Buffers.Binary.BinaryPrimitives.ReadUInt16BigEndian(bytes.AsSpan(4));
        if (tables is < 4 or > 256 || 12 + tables * 16 > bytes.Length) return false;
        var tags = new HashSet<uint>();
        for (int i = 12; i < 12 + tables * 16; i += 16)
            if (!tags.Add(U32(i)) || (long)U32(i + 8) + U32(i + 12) > bytes.Length) return false;
        return tags.Contains(0x636D6170) && tags.Contains(0x68656164) && tags.Contains(0x6D617870) &&
            (tags.Contains(0x676C7966) || tags.Contains(0x43464620) || tags.Contains(0x43464632));
    }
}
