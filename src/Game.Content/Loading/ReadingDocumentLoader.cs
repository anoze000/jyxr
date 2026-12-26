using System.Collections.Frozen;
using System.Text.Json;
using Game.Core.Abstractions;
using Game.Core.Definitions;
using static Game.Content.Loading.ReadingButtonLoader;

namespace Game.Content.Loading;

internal static class ReadingDocumentLoader
{
    internal static void Bind(IReadOnlyList<ModContentInput> inputs, InMemoryContentRepository repository,
        IReadOnlyList<MediaBinding> media, List<ContentOrigin> origins)
    {
        var documents = new Dictionary<string, ReadingDocument>(StringComparer.Ordinal);
        var textures = media.Where(m => m.Kind == MediaAssetKind.Texture && m.Action == null)
            .ToDictionary(m => m.Key, StringComparer.Ordinal);
        foreach (var input in inputs)
        {
            string file = Path.Combine(input.DataDirectoryPath, "reading-documents.json");
            if (!File.Exists(file)) continue;
            string owner = input.ModId;
            string at = $"{owner}/data/reading-documents.json";
            if (input.ConditionSource is not { Documents: true, RichText: true } source)
                throw new ContentLoadException($"{at} 须本包必选 ui.documents 和 ui.rich-text。");
            try
            {
                using var json = JsonDocument.Parse(File.ReadAllText(file),
                    new JsonDocumentOptions { AllowDuplicateProperties = false });
                if (json.RootElement.ValueKind != JsonValueKind.Array || json.RootElement.GetArrayLength() is < 1 or > 256)
                    throw new FormatException("需要 1–256 份文卷。");
                int index = 0;
                foreach (var row in json.RootElement.EnumerateArray())
                {
                    at = $"{owner}/data/reading-documents.json[{index}]";
                    Only(row, at, "id", "contexts", "title", "blocks", "exits");
                    string key = owner + ":" + Key(Require(row, "id", at), at);
                    at += " " + key;
                    var contexts = ReadingConditionLoader.Contexts(Require(row, "contexts", at).Deserialize<string[]>() ?? [])
                        .ToFrozenSet();
                    if (contexts.Contains(ReadingContext.History)) throw new FormatException("回看只能使用历史副本。");
                    var compiler = new Compiler(owner, key, source, contexts, repository, []);
                    string title = compiler.Text(Require(row, "title", at), at + ".title");
                    var exits = new HashSet<string>(StringComparer.Ordinal);
                    if (row.TryGetProperty("exits", out var results))
                    {
                        if (results.ValueKind != JsonValueKind.Array || results.GetArrayLength() > 64 ||
                            contexts.Contains(ReadingContext.Title)) throw new FormatException("只有游戏内长文能声明最多 64 个剧情出口。");
                        foreach (var item in results.EnumerateArray())
                        {
                            var code = Key(item, "exits");
                            if (Reserved(code) || !exits.Add(code)) throw new FormatException($"重复或保留的出口 {code}。");
                        }
                    }
                    var blocks = Require(row, "blocks", at);
                    if (blocks.ValueKind != JsonValueKind.Array || blocks.GetArrayLength() is < 1 or > 128)
                        throw new FormatException("每卷需要 1–128 段。");
                    var parts = new List<DocumentBlock>();
                    var ids = new HashSet<string>(StringComparer.Ordinal);
                    var buttons = new HashSet<string>(StringComparer.Ordinal);
                    var reachable = new HashSet<string>(StringComparer.Ordinal);
                    foreach (var block in blocks.EnumerateArray())
                    {
                        string path = $"blocks[{parts.Count}]";
                        string id = Key(Require(block, "id", path), path);
                        if (!ids.Add(id)) throw new FormatException($"{path} 段键重复：{id}。");
                        string kind = Name(Require(block, "kind", path), path);
                        string? after = block.TryGetProperty("after", out var gate) ? Key(gate, path + ".after") : null;
                        if (after != null && (Reserved(after) || exits.Contains(after)))
                            throw new FormatException($"{path} after 不能使用保留结果或剧情出口。");
                        var read = new Compiler(owner, key, source, contexts, repository, []);
                        var visible = read.Guard(block, "visible", path);
                        string Text(string field) => read.Text(Require(block, field, path), path + "." + field);
                        if (kind == "reminder")
                        {
                            Only(block, path, "id", "kind", "reminder", "visible", "after");
                            string reference = read.Reference(Require(block, "reminder", path), path + ".reminder");
                            if (!source.TaskReminders || !contexts.SetEquals([ReadingContext.Game]) ||
                                !repository.TaskReminders.Entries.ContainsKey(reference))
                                throw new FormatException($"{path} 需要 ui.task-reminders 和 game 上下文的有效待办。");
                            parts.Add(new(id, DocumentKind.Reminder, null, null, null, null, after, visible, reference));
                            continue;
                        }
                        if (kind == "action")
                        {
                            Only(block, path, "id", "kind", "button");
                            string button = read.Reference(Require(block, "button", path), path + ".button");
                            if (!source.Buttons || !buttons.Add(button) ||
                                !repository.ReadingButtons.Entries.TryGetValue(button, out var definition) ||
                                !contexts.IsSubsetOf(definition.Contexts) ||
                                !definition.Inspection && definition.Hint is not ButtonChoice<ButtonHint?>.Literal { Value: null })
                                throw new FormatException($"{path} 按钮 {button} 需 ui.buttons、兼容上下文、每卷唯一；提示需要 ui.inspection。");
                            reachable.UnionWith(repository.ReadingButtons.ResultsFor(button, _ => false));
                            parts.Add(new(id, DocumentKind.Action, null, null, null, button, null, visible));
                            continue;
                        }
                        var type = kind switch
                        {
                            "paragraph" => DocumentKind.Paragraph, "quote" => DocumentKind.Quote,
                            "image" => DocumentKind.Illustration, "note" => DocumentKind.Note,
                            _ => throw new FormatException($"{path} 未知段落类型 {kind}。")
                        };
                        string? label = null, image = null;
                        if (type == DocumentKind.Note)
                        {
                            Only(block, path, "id", "kind", "visible", "after", "label", "text");
                            label = Text("label");
                        }
                        else if (type == DocumentKind.Illustration)
                        {
                            Only(block, path, "id", "kind", "visible", "after", "image", "text");
                            image = Name(Require(block, "image", path), path + ".image");
                            if (!input.EnableMediaIndex || !textures.TryGetValue(image, out var texture) ||
                                !source.CanRead(owner, texture.Owner))
                                throw new FormatException($"{path} 插图 {image} 需 media.index 及可直接引用的静态纹理。");
                        }
                        else Only(block, path, "id", "kind", "visible", "after", "text");
                        parts.Add(new(id, type, Text("text"), label, image, null, after, visible));
                    }
                    var outputs = parts.Select(b => b.After).OfType<string>().Concat(exits).ToHashSet(StringComparer.Ordinal);
                    reachable.RemoveWhere(Reserved);
                    if (!outputs.SetEquals(reachable))
                        throw new FormatException("按钮返回值与 after、exits 不对应：" +
                            string.Join("、", outputs.Except(reachable).Concat(reachable.Except(outputs))));
                    if (!documents.TryAdd(key, new(key, contexts, title, parts.AsReadOnly(), exits.ToFrozenSet(StringComparer.Ordinal))))
                        throw new FormatException("文卷键重复。");
                    origins.Add(new("reading-document", key, "", owner, file, "document", index++));
                }
            }
            catch (Exception error) when (error is FormatException or JsonException or IOException or InvalidOperationException or ArgumentException)
            {
                throw new ContentLoadException($"{at}：{error.Message}", error);
            }
        }
        repository.ReadingDocuments = new(documents.Values, repository.ConditionSources);
    }

    private static bool Reserved(string value) => value is "" or "completed" or "closed";
}
