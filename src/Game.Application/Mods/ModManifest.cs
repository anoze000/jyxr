using System.Globalization;
using System.Text.Json.Serialization;

namespace Game.Application.Mods;

public enum ModType
{
    [JsonStringEnumMemberName("game")]
    Game,

    [JsonStringEnumMemberName("addon")]
    Addon,
}

public enum SaveImpact
{
    [JsonStringEnumMemberName("none")]
    None = 0,

    [JsonStringEnumMemberName("gameplay")]
    Gameplay = 1,

    [JsonStringEnumMemberName("structural")]
    Structural = 2,
}

public sealed record ModManifest(
    string Id,
    string Name,
    string Version,
    ModType Type,
    SaveImpact SaveImpact,
    string? Date = null,
    string? Description = null,
    string? Author = null,
    IReadOnlyList<string>? Packs = null,
    IReadOnlyList<string>? Assemblies = null,
    string? MinClientVersion = null,
    IReadOnlyList<string>? Dependencies = null)
{
    public const string FileName = "mod.json";
    public const string DataDirectoryName = "data";

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    [JsonPropertyName("saves")]
    public SavePolicy? Saves { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    [JsonPropertyName("nameKey")]
    public string? NameKey { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    [JsonPropertyName("descriptionKey")]
    public string? DescriptionKey { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<ModCapabilityRequest>? Capabilities { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyDictionary<string, string>? DependencyVersions { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<ModStateDeclaration>? States { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyList<Core.Definitions.NpcMemoryDeclaration>? NpcMemories { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public IReadOnlyDictionary<string, Core.RollPolicy>? LegendRolls { get; init; }

    [JsonIgnore]
    public IReadOnlyList<string> ResolvedPacks => NormalizeRelativePaths(Packs);

    [JsonIgnore]
    public IReadOnlyList<string> ResolvedAssemblies => NormalizeRelativePaths(Assemblies);

    [JsonIgnore]
    public IReadOnlyList<string> ResolvedDependencies =>
        Dependencies is null
            ? []
            : Dependencies
                .Select(static id => id?.Trim())
                .Where(static id => !string.IsNullOrWhiteSpace(id))
                .Select(static id => id!)
                .ToArray();

    // Only a game can designate official addons. Title presentation is opt-in for both types.
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    [JsonPropertyName("officialAddons")]
    public IReadOnlyList<string>? OfficialAddons { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    [JsonPropertyName("titleMenu")]
    public IReadOnlyList<TitleMenuEntry>? TitleMenu { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    [JsonPropertyName("titleNavigation")]
    public TitleNavigation? TitleNavigation { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    [JsonPropertyName("titleStyle")]
    public TitleStyle? TitleStyle { get; init; }

    private void ValidateLauncher()
    {
        if (Type != ModType.Game && OfficialAddons != null)
            throw new InvalidOperationException($"「{Id}」只有主游戏可指定 officialAddons。");
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var id in OfficialAddons ?? [])
        {
            EnsureStableId(id, "officialAddons");
            if (id == Id || !seen.Add(id))
                throw new InvalidOperationException($"「{Id}」官方扩展编号重复或引用自身：{id}。");
        }
        TitleStyle?.Validate(Id);
        TitleNavigation?.Validate(this);
        if (TitleMenu is null) return;
        seen.Clear();
        foreach (var item in TitleMenu)
        {
            if (item == null || item.Action is not ("start" or "load" or "music" or "gallery" or "settings" or "mods")
                || !seen.Add(item.Action) || string.IsNullOrWhiteSpace(item.Label)
                || item.Label.Length > 14 || item.Label.Any(char.IsControl))
                throw new InvalidOperationException($"「{Id}」titleMenu 包含未知或重复操作、空标题或过长标题。");
            if (item.Action == "gallery"
                ? item.Images is not { Count: > 0 } || item.Images.Any(string.IsNullOrWhiteSpace)
                : item.Images is not null)
                throw new InvalidOperationException($"「{Id}」仅 gallery 需要非空图片键数组 images。");
        }
        if (!seen.Contains("start") || !seen.Contains("load"))
            throw new InvalidOperationException($"「{Id}」标题菜单必须保留启程和读档（start、load）。");
    }

    public void Validate()
    {
        EnsureStableId(Id, nameof(Id));
        EnsureRequired(Name, nameof(Name));
        EnsureRequired(Version, nameof(Version));
        EnsureDate(Date, nameof(Date));
        if (!Enum.IsDefined(Type))
            throw new InvalidOperationException($"Mod '{Id}' has invalid type '{Type}'.");
        if (!Enum.IsDefined(SaveImpact))
        {
            throw new InvalidOperationException($"Mod manifest field '{nameof(SaveImpact)}' is invalid: {SaveImpact}.");
        }

        if (Dependencies is null)
        {
            throw new InvalidOperationException($"Mod manifest field '{nameof(Dependencies)}' is required.");
        }

        if (Type == ModType.Game && SaveImpact != SaveImpact.Structural)
        {
            throw new InvalidOperationException($"Game mod '{Id}' must declare structural save impact.");
        }

        _ = ResolvedPacks;
        _ = ResolvedAssemblies;
        ModCapabilities.ValidateDeclarations(this);
        if (NameKey != null || DescriptionKey != null)
        {
            if (Capabilities?.Any(r => r is { Id: ModCapabilities.Languages, Optional: false }) != true ||
                DescriptionKey != null && string.IsNullOrWhiteSpace(Description))
                throw new InvalidOperationException($"{Id}: 包名与简介翻译须有明文原值及必选 text.languages。");
            try
            {
                foreach (var key in new[] { NameKey, DescriptionKey })
                    if (key != null && Game.Core.Definitions.LanguageLine.ReadKey(key + ":") != key)
                        throw new FormatException();
            }
            catch (FormatException error)
            {
                throw new InvalidOperationException($"{Id}: 清单显示键无效。", error);
            }
        }
        ValidateDependencies();
        ValidateLauncher();
    }

    internal void ValidateDependencies()
    {
        if (Dependencies?.Any(string.IsNullOrWhiteSpace) == true)
            throw new InvalidOperationException($"Mod '{Id}' has an empty dependencies entry.");
        if (Type == ModType.Game && Dependencies is { Count: > 0 })
            throw new InvalidOperationException($"主包「{Id}」必须最先加载，dependencies 必须为空。");
        var dependencies = new HashSet<string>(StringComparer.Ordinal);
        foreach (var dependencyId in ResolvedDependencies)
        {
            EnsureStableId(dependencyId, nameof(Dependencies));
            if (string.Equals(dependencyId, Id, StringComparison.Ordinal))
            {
                throw new InvalidOperationException($"Mod '{Id}' cannot depend on itself.");
            }

            if (!dependencies.Add(dependencyId))
            {
                throw new InvalidOperationException($"Mod '{Id}' declares dependency '{dependencyId}' more than once.");
            }
        }

        if (DependencyVersions is not { } pins) return;
        foreach (var (id, version) in pins)
            if (!dependencies.Contains(id) || string.IsNullOrWhiteSpace(version))
                throw new InvalidOperationException($"Mod '{Id}' dependencyVersions.{id} 必须引用直接依赖并指定非空版本。");
    }

    private static string[] NormalizeRelativePaths(IReadOnlyList<string>? paths) =>
        paths is null
            ? []
            : paths.Select(path => NormalizeRelativePath(path, ""))
                .Where(path => path.Length > 0)
                .ToArray();

    private static string NormalizeRelativePath(string? path, string fallback)
    {
        var normalized = string.IsNullOrWhiteSpace(path)
            ? fallback
            : path.Trim().Replace('\\', '/').Trim('/');
        if (string.IsNullOrWhiteSpace(normalized))
        {
            return string.Empty;
        }

        if (Path.IsPathRooted(normalized) ||
            normalized.StartsWith("res://", StringComparison.Ordinal) ||
            normalized.StartsWith("user://", StringComparison.Ordinal) ||
            normalized.Split('/').Any(static part => part == ".."))
        {
            throw new InvalidOperationException($"Mod manifest path must be relative and stay inside the mod directory: {path}");
        }

        return normalized;
    }

    private static void EnsureRequired(string? value, string fieldName)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new InvalidOperationException($"Mod manifest field '{fieldName}' is required.");
        }
    }

    private static void EnsureDate(string? value, string fieldName)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return;
        }

        if (!DateOnly.TryParseExact(
                value.Trim(),
                "yyyy-MM-dd",
                CultureInfo.InvariantCulture,
                DateTimeStyles.None,
                out _))
        {
            throw new InvalidOperationException($"Mod manifest field '{fieldName}' must use yyyy-MM-dd format.");
        }
    }

    private static void EnsureStableId(string? value, string fieldName)
    {
        EnsureRequired(value, fieldName);
        if (value!.Any(static c => !(char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.')))
        {
            throw new InvalidOperationException(
                $"Mod manifest field '{fieldName}' must contain only ASCII letters, digits, '-', '_' or '.'.");
        }
    }
}

public sealed record TitleMenuEntry(
    [property: JsonPropertyName("action")] string Action,
    [property: JsonPropertyName("label")] string Label,
    [property: JsonPropertyName("images"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<string>? Images = null);
