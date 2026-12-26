using System.Text.Json;

namespace Game.Content.Themes;

public enum ThemeScope { Game, Launcher }

/// <summary>Single immutable contract for authoring tools, validation and the UI adapter.</summary>
public static class ThemeCatalog
{
    public static JsonElement Document { get; } = Load();
    public static string Version => Document.GetProperty("version").GetString()!;
    public static JsonElement Cascade => Document.GetProperty("cascade");
    public static bool IsFlag(string key) => Cascade.GetProperty("flags").EnumerateArray().Any(x => x.ValueEquals(key));

    internal static bool ValidId(string? id) => !string.IsNullOrEmpty(id) &&
        id.Length <= Document.GetProperty("document").GetProperty("idMaxLength").GetInt32() &&
        id.Split('.').All(part => part.Length != 0 &&
            part.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_'));

    private static JsonElement Load()
    {
        using var stream = typeof(ThemeCatalog).Assembly.GetManifestResourceStream("Game.Content.Themes.catalog.json")!;
        using var catalog = JsonDocument.Parse(stream, new JsonDocumentOptions { AllowDuplicateProperties = false });
        return catalog.RootElement.Clone();
    }

    public static string ScopeName(ThemeScope scope) => scope switch
    {
        ThemeScope.Game => "game",
        ThemeScope.Launcher => "launcher",
        _ => throw new ArgumentOutOfRangeException(nameof(scope))
    };

    private static bool Find(string section, string id, ThemeScope scope, out JsonElement item)
    {
        var name = ScopeName(scope);
        if (Document.GetProperty(section).TryGetProperty(id, out var entry) &&
            entry.GetProperty("scope").GetString() is string owner && (owner == "shared" || owner == name))
        {
            item = entry;
            return true;
        }
        item = default;
        return false;
    }

    public static bool TryTarget(string id, ThemeScope scope, out JsonElement target) =>
        Find("targets", id, scope, out target);

    public static bool TryResource(string alias, ThemeScope scope, string type, out string? source)
    {
        if (Find("resources", alias, scope, out var item) && item.GetProperty("type").GetString() == type)
        {
            source = item.GetProperty("source").GetString();
            return true;
        }
        source = null;
        return false;
    }

    public static JsonElement States(JsonElement target) =>
        Document.GetProperty("profiles").GetProperty(target.GetProperty("profile").GetString()!);

    internal static string? InvalidValue(ThemeScope scope, string parameter, JsonElement value)
    {
        var rule = Document.GetProperty("parameters").GetProperty(parameter);
        var type = rule.GetProperty("type").GetString();
        var text = value.ValueKind == JsonValueKind.String ? value.GetString() : null;
        switch (type)
        {
            case "integer":
                int min = rule.GetProperty("min").GetInt32(), max = rule.GetProperty("max").GetInt32();
                return value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out var n) && n >= min && n <= max
                    ? null : $"应为 {min}～{max} 的整数";
            case "color":
                return text is { Length: 7 or 9 } && text[0] == '#' && text.Skip(1).All(char.IsAsciiHexDigit)
                    ? null : "应为 #RRGGBB 或 #RRGGBBAA 颜色";
            case "texture":
            case "font":
                return text != null && TryResource(text, scope, type, out _)
                    ? null : $"仅允许 {ScopeName(scope)} 已公开的 {type} 别名；新资源须经主游戏或 MOD 装配";
            default:
                throw new InvalidDataException($"主题目录中未定义的参数类型：{type}");
        }
    }
}
