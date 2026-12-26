using System.Text.Json;
using System.Text.Json.Serialization;
using Game.Core.Definitions;

namespace Game.Content.Loading;

internal static class InfoPanelLoader
{
    private sealed record Entry(string Page, string Key, string Text, int Order = 0,
        string List = "self", string Sort = "natural", string? When = null, string? Detail = null,
        Dictionary<string, string>? Locales = null, Dictionary<string, string>? DetailLocales = null, string? Relation = null);

    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        AllowDuplicateProperties = false
    };

    internal static InfoPanelCatalog Read(IReadOnlyList<ModContentInput> inputs,
        List<ContentOrigin> origins, List<ContentLoadWarning> warnings)
    {
        var lines = new Dictionary<string, InfoLine>(StringComparer.Ordinal);
        foreach (var input in inputs)
        {
            var path = Path.Combine(input.DataDirectoryPath, "info-panels.json");
            if (!File.Exists(path)) continue;
            string at = $"{input.ModId}/{path}";
            if (!input.EnableInfoPanels) throw new ContentLoadException($"{at} 需要本包必选 ui.panels 1.0。");
            try
            {
                var entries = JsonSerializer.Deserialize<Entry[]>(File.ReadAllText(path), Options);
                if (entries is not { Length: > 0 and <= 256 }) throw new FormatException("每包须有 1–256 条信息行。");
                for (int i = 0; i < entries.Length; i++)
                {
                    at = $"{input.ModId}/{path}[{i}]";
                    var row = entries[i] ?? throw new FormatException("空行。");
                    var line = Compile(row, input.ModId) with { Inspection = input.ConditionSource?.Inspection == true };
                    string key = $"{row.Page}:{row.Key}";
                    if (lines.TryGetValue(key, out var old))
                    {
                        if (old.ModId == input.ModId) throw new FormatException($"重复信息行 {key}。");
                        warnings.Add(new(key, old.ModId, input.ModId, $"{at} 整行替换 {key}。"));
                    }
                    lines[key] = line;
                    origins.Add(new("panel", key, "", input.ModId, path, "row", i));
                }
            }
            catch (Exception ex) when (ex is JsonException or FormatException or IOException)
            {
                throw new ContentLoadException($"{at} {(ex as JsonException)?.Path}: {ex.Message}", ex);
            }
        }
        if (lines.Count == 0) return InfoPanelCatalog.Empty;
        return new(lines.Values, origins.Where(o => o.Id != null &&
            o.Kind is "character" or "item" or "externalSkill" or "internalSkill" or "specialSkill" or "map")
            .Select(o => (o.Kind, o.Id!, o.ModId)));
    }

    private static T Parse<T>(string value) where T : struct, Enum =>
        Enum.TryParse<T>(value, true, out var parsed) && Enum.GetName(parsed) is { } name &&
        value == JsonNamingPolicy.CamelCase.ConvertName(name) ? parsed :
        throw new FormatException($"未知 {typeof(T).Name}：{value}。");

    private static InfoLine Compile(Entry row, string mod)
    {
        if (string.IsNullOrWhiteSpace(row.Key) || row.Key.Length > 80 ||
            row.Key.Any(c => char.IsControl(c) || char.IsWhiteSpace(c) || c == ':'))
            throw new FormatException("行键须为 1–80 个字符，不能含空白、控制字符或冒号。");
        var page = Parse<InfoPage>(row.Page);
        var list = Parse<InfoList>(row.List);
        var sort = Parse<InfoSort>(row.Sort);
        var subject = InfoLine.Subject(page, list);
        if (list == InfoList.Relations
            ? string.IsNullOrWhiteSpace(row.Relation) || row.Relation.Trim() != row.Relation ||
                row.Relation.Length > 80 || row.Relation.Any(char.IsControl)
            : row.Relation != null)
            throw new FormatException("仅人物关系列表需要指定一个有效的 relation。");
        if (list == InfoList.Self && sort != InfoSort.Natural ||
            list == InfoList.Talents && sort == InfoSort.Level ||
            subject == InfoPage.Journal && sort is InfoSort.Name or InfoSort.Level)
            throw new FormatException("此列表不支持指定排序。");
        if (row.When is { } when && !InfoLine.Accepts(page, list, when.StartsWith('!') ? when[1..] : when, true))
            throw new FormatException($"不支持条件 {when}。");
        if (row.Detail == null && row.DetailLocales != null || page == InfoPage.Map && row.Detail != null)
            throw new FormatException("详情译文需要详情正文，地图悬停仅支持正文。");
        RuleText Template(string value, Dictionary<string,string>? locales) =>
            new(TextSlot.Panel, row.Key, value, locales, page: page, list: list);
        return new(row.Key, page, list, row.Order, sort, row.When, Template(row.Text, row.Locales),
            row.Detail == null ? null : Template(row.Detail, row.DetailLocales), mod) { Relation = row.Relation };
    }
}
