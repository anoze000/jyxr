using System.Text.Json;
using System.Text.Json.Serialization;
using Game.Content.Loading;

namespace Game.Content.Themes;

public enum ThemeMode { Free, Limited, Forced }
public sealed record ThemePolicy(string Default, ThemeMode Mode, IReadOnlyList<string> Allowed)
{
    public const string Original = "original";
    public static ThemePolicy Free { get; } = new(Original, ThemeMode.Free, []);
    public bool Permits(string key) => Mode switch
    {
        ThemeMode.Free => true,
        ThemeMode.Limited => Allowed.Contains(key, StringComparer.Ordinal),
        _ => key == Default
    };
}

public sealed record ThemeOffer(string Key, string? Owner, SimpleTheme? Style = null, string? Layout = null);
public sealed class ThemeUnavailableException(string key)
    : InvalidOperationException($"主题 {key} 缺失或不兼容，请修复主游戏或启用所需扩展。")
{
    public string Key { get; } = key;
}

// Package order determines resource/page overlays. A personal selection identifies a particular provider.
public sealed class ThemeOffers
{
    private sealed record PolicyRow(string Default, string? Mode = null, string[]? Allowed = null);
    private sealed record FileRow(string Version, PolicyRow? Policy = null, JsonElement[]? Themes = null);
    private sealed record Source(string Key, string Owner, JsonElement Data, string Location);
    private readonly List<Source> _sources = [];
    public ThemePolicy Policy { get; private set; } = ThemePolicy.Free;
    public static ThemeOffers Empty { get; } = new();

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        AllowDuplicateProperties = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        RespectRequiredConstructorParameters = true,
        RespectNullableAnnotations = true,
        MaxDepth = 24
    };

    internal static ThemeOffers Read(IReadOnlyList<ModContentInput> inputs, List<ContentOrigin> origins)
    {
        var result = new ThemeOffers();
        for (int i = 0; i < inputs.Count; i++)
        {
            var input = inputs[i];
            var path = Path.Combine(input.DataDirectoryPath, "ui-theme-selection.json");
            if (!File.Exists(path)) continue;
            if (!input.EnableThemeSelection)
                throw new ContentLoadException($"{path} 需本包必选 ui.theme-selection 1.0。");
            try
            {
                using var stream = File.OpenRead(path);
                if (stream.Length > 2 * 1024 * 1024) throw new FormatException("超过 2 MiB。");
                var row = JsonSerializer.Deserialize<FileRow>(stream, Options);
                if (row is not { Version: "1.0" } || row.Policy == null && row.Themes == null)
                    throw new FormatException("需要版本 1.0 和 policy 或 themes。");
                if (row.Policy is { } policy)
                {
                    if (i != 0) throw new FormatException("只有主游戏可以声明 policy。");
                    result.Policy = Parse(policy);
                    origins.Add(new("theme-policy", input.ModId, "", input.ModId, path, "policy", 0));
                }
                if (row.Themes == null) continue;
                if (row.Themes.Length is < 1 or > 128) throw new FormatException("需要 1～128 个参数主题。");
                var names = new HashSet<string>(StringComparer.Ordinal);
                for (int n = 0; n < row.Themes.Length; n++)
                {
                    var doc = row.Themes[n];
                    string at = $"{path}.themes[{n}]";
                    if (doc.ValueKind != JsonValueKind.Object || !doc.TryGetProperty("id", out var id) ||
                        id.ValueKind != JsonValueKind.String || !ThemeCatalog.ValidId(id.GetString()) || !names.Add(id.GetString()!))
                        throw new FormatException($"{at} 需要同包唯一的主题 ID。");
                    if (input.ThemeParameterVersion == null ||
                        doc.TryGetProperty("version", out var v) && v.ValueKind == JsonValueKind.String &&
                        v.ValueEquals("1.1") && input.ThemeParameterVersion < new Version(1, 1))
                        throw new FormatException($"{at} 须必选对应版本的 ui.theme-parameters。");
                    var key = $"simple:{input.ModId}:{id.GetString()}";
                    result._sources.Add(new(key, input.ModId, doc, at));
                    origins.Add(new("theme-selection", key, "", input.ModId, path, "simple", n));
                }
            }
            catch (Exception e) when (e is JsonException or FormatException or IOException)
            {
                throw new ContentLoadException($"{path}：{e.Message}", e);
            }
        }
        return result;
    }

    private static ThemePolicy Parse(PolicyRow row)
    {
        static bool Valid(string? key) => key == ThemePolicy.Original ||
            key?.Split(':') is ["simple" or "advanced", { Length: > 0 } owner, var id] &&
            owner.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.') && ThemeCatalog.ValidId(id);
        if (!Valid(row.Default)) throw new FormatException("policy.default 必须明确指定 original 或包内主题。");
        var mode = row.Mode switch
        {
            null => row.Default.StartsWith("advanced:", StringComparison.Ordinal) ? ThemeMode.Forced : ThemeMode.Free,
            "free" => ThemeMode.Free, "limited" => ThemeMode.Limited, "forced" => ThemeMode.Forced,
            _ => throw new FormatException("未知 policy.mode。")
        };
        if (mode == ThemeMode.Limited
            ? row.Allowed is not { Length: >= 1 and <= 256 } list || !list.Contains(row.Default) ||
                list.Any(k => !Valid(k)) || list.Distinct(StringComparer.Ordinal).Count() != list.Length
            : row.Allowed != null)
            throw new FormatException("只有 limited 要求 allowed，须包含默认值、不得重复且至多 256 项。");
        return new(row.Default, mode, Array.AsReadOnly(row.Allowed ?? []));
    }

    // Cross-package aliases can only be checked against the completely assembled media index.
    public ThemeChoices Assemble(MediaIndex media, string? userDirectory = null)
    {
        var result = new ThemeChoices(Policy, ThemeScope.Game, media);
        foreach (var source in _sources)
            result.AddSimple(source.Key, source.Owner, importer => importer.Import(
                System.Text.Encoding.UTF8.GetBytes(source.Data.GetRawText()), source.Location));
        foreach (var theme in media.Themes.Ids)
        {
            var owners = media.Themes.Sources.Where(s => s.Id == theme).Select(s => s.Owner)
                .Concat(media.Themes.Pages.Where(p => p.Theme == theme).Select(p => p.Owner)).Distinct();
            foreach (string owner in owners)
                result.Add(new($"advanced:{owner}:{theme}", owner, Layout: theme));
        }
        if (userDirectory != null) result.AddLocal(userDirectory);
        return result;
    }
}
