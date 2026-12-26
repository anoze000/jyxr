using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Xml;
using System.Xml.Linq;

namespace Game.Tools.StoryXml;

// Offline only. Runtime story overrides always replace the entire segment.
internal static class SourceComposition
{
    private sealed record Input(string Kind, string File);
    private sealed record Plan(Input[] Sources, string Story = "error", string Resource = "error",
        string[]? ExternalStories = null);
    private sealed record Decision(string Kind, string Id, string File, int Index, string Action,
        int AddedActions, int DiscardedActions, int DiscardedResults, string[] DiscardedFields);

    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        AllowDuplicateProperties = false,
        RespectRequiredConstructorParameters = true,
        RespectNullableAnnotations = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        WriteIndented = true,
    };

    public static void Run(string planPath, string outputDirectory)
    {
        var output = Path.GetFullPath(outputDirectory);
        if (Directory.Exists(output) || File.Exists(output)) throw new IOException($"输出路径已存在：{output}");
        var root = Path.GetDirectoryName(Path.GetFullPath(planPath))!;
        var plan = JsonSerializer.Deserialize<Plan>(File.ReadAllText(planPath), Json)
            ?? throw new FormatException("缺少来源清单。");
        if (plan.Sources.Length == 0 || plan.Story is not ("error" or "first" or "last" or "appendActions")
            || plan.Resource is not ("error" or "first" or "last"))
            throw new FormatException("来源或裁决方式无效。");

        var stories = new OrderedDictionary<string, XElement>(StringComparer.Ordinal);
        var resources = new OrderedDictionary<string, JsonElement>(StringComparer.Ordinal);
        var history = new List<Decision>();
        var owners = new Dictionary<(string Kind, string Id), int>();
        foreach (var source in plan.Sources)
        {
            if (source is null || string.IsNullOrWhiteSpace(source.File)) throw new FormatException("缺少来源文件。");
            var path = Path.GetFullPath(source.File, root);
            var index = 0;
            if (source.Kind == "story")
            {
                using var reader = XmlReader.Create(path, new XmlReaderSettings
                {
                    DtdProcessing = DtdProcessing.Prohibit,
                    XmlResolver = null,
                });
                var doc = XDocument.Load(reader);
                if (doc.Root?.Name != "root") throw new FormatException($"{path} 需要 root 根元素。");
                foreach (var row in doc.Root.Elements("story"))
                {
                    var id = Required((string?)row.Attribute("name"), path, index);
                    var key = ("story", id);
                    var count = row.Elements("action").Count();
                    var action = "define";
                    if (stories.TryGetValue(id, out var previous))
                    {
                        var first = history[owners[key]];
                        action = plan.Story switch
                        {
                            "first" => "keepFirst",
                            "last" => "replace",
                            "appendActions" => (string?)previous.Attribute("allowAppend") switch
                            {
                                "true" => "appendActions",
                                "false" => "firstForbidsAppend",
                                _ => throw new FormatException($"{first.File}[{first.Index}] {id} 首段需要 allowAppend=true/false。"),
                            },
                            _ => throw Conflict(first, path, index),
                        };
                        if (action == "appendActions") previous.Add(row.Elements("action").Select(a => new XElement(a)));
                    }
                    var take = action is "define" or "replace";
                    var added = take || action == "appendActions" ? count : 0;
                    if (take)
                    {
                        if (action == "replace")
                        {
                            var prior = history[owners[key]];
                            history[owners[key]] = prior with
                            {
                                Action = "replaced", AddedActions = 0, DiscardedActions = prior.AddedActions,
                                DiscardedResults = previous!.Elements("result").Count(),
                                DiscardedFields = Fields(previous),
                            };
                        }
                        stories[id] = row;
                        owners[key] = history.Count;
                    }
                    history.Add(new("story", id, source.File, index++, action, added, count - added,
                        take ? 0 : row.Elements("result").Count(), take ? [] : Fields(row)));
                }
            }
            else if (source.Kind == "resource")
            {
                var rows = JsonSerializer.Deserialize<JsonElement[]>(File.ReadAllText(path), Json)
                    ?? throw new FormatException($"资源需要数组：{path}");
                foreach (var row in rows)
                {
                    var id = Required(row.ValueKind == JsonValueKind.Object && row.TryGetProperty("id", out var value)
                        && value.ValueKind == JsonValueKind.String ? value.GetString() : null, path, index);
                    var key = ("resource", id);
                    var action = "define";
                    if (resources.TryGetValue(id, out var previous))
                    {
                        var prior = history[owners[key]];
                        if (plan.Resource == "error") throw Conflict(prior, path, index);
                        action = plan.Resource == "first" ? "keepFirst" : "replace";
                        if (action == "replace")
                            history[owners[key]] = prior with { Action = "replaced", DiscardedFields = Properties(previous) };
                    }
                    if (action != "keepFirst")
                    {
                        resources[id] = row;
                        owners[key] = history.Count;
                    }
                    history.Add(new("resource", id, source.File, index++, action, 0, 0, 0,
                        action == "keepFirst" ? Properties(row) : []));
                }
            }
            else throw new FormatException($"未知来源类型：{source.Kind}");
        }

        var known = new HashSet<string>(plan.ExternalStories ?? [], StringComparer.Ordinal);
        known.UnionWith(stories.Keys);
        foreach (var (id, row) in stories)
        {
            foreach (var result in row.Elements("result"))
            {
                if (!string.Equals((string?)result.Attribute("type"), "story", StringComparison.OrdinalIgnoreCase)) continue;
                var target = ((string?)result.Attribute("value"))?.Trim();
                var owner = history[owners[("story", id)]];
                if (target is null || !known.Contains(target))
                    throw new FormatException($"{owner.File}[{owner.Index}] 段「{id}」引用缺失剧情「{target}」。");
            }
        }

        var combined = stories.Count == 0 ? null : LegacyStoryXmlConverter.Convert(
            new XElement("root", stories.Values).ToString(SaveOptions.DisableFormatting), planPath);
        var staging = Path.Combine(Path.GetDirectoryName(output)!, $".compose-{Guid.NewGuid():N}");
        Directory.CreateDirectory(staging);
        try
        {
            if (combined is not null) File.WriteAllText(Path.Combine(staging, "combined.story"), combined);
            if (resources.Count != 0)
                File.WriteAllText(Path.Combine(staging, "resources.json"), JsonSerializer.Serialize(resources.Values.ToArray(), Json));
            File.WriteAllText(Path.Combine(staging, "decisions.json"), JsonSerializer.Serialize(history, Json));
            Directory.Move(staging, output);
        }
        finally
        {
            if (Directory.Exists(staging))
            {
                foreach (var name in new[] { "combined.story", "resources.json", "decisions.json" })
                    File.Delete(Path.Combine(staging, name));
                Directory.Delete(staging);
            }
        }
    }

    private static string Required(string? id, string file, int index) =>
        !string.IsNullOrWhiteSpace(id) && id.Trim() == id ? id : throw new FormatException($"{file}[{index}] 无效键。");

    private static string[] Fields(XElement story) =>
        story.Attributes().Select(a => a.Name.ToString()).Where(name => name != "name").ToArray();

    private static string[] Properties(JsonElement definition) =>
        definition.EnumerateObject().Select(p => p.Name).Where(name => name != "id").ToArray();

    private static FormatException Conflict(Decision prior, string path, int index) =>
        new($"{prior.Kind}:{prior.Id} 重复：{prior.File}[{prior.Index}]、{path}[{index}]，请指定裁决方式。");
}
