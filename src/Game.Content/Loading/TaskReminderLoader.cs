using System.Text.Json;
using Game.Core.Definitions;
using static Game.Content.Loading.ReadingButtonLoader;

namespace Game.Content.Loading;

internal static class TaskReminderLoader
{
    internal static void Bind(IReadOnlyList<ModContentInput> inputs, InMemoryContentRepository repository,
        List<ContentOrigin> origins)
    {
        var rows = new Dictionary<string, TaskReminder>(StringComparer.Ordinal);
        var owned = new HashSet<(string Task, string Stage, string Target)>();
        foreach (var input in inputs)
        {
            var file = Path.Combine(input.DataDirectoryPath, "task-reminders.json");
            if (!File.Exists(file)) continue;
            string owner = input.ModId;
            string at = owner + "/data/task-reminders.json";
            if (input.ConditionSource is not { TaskReminders: true, RichText: true } source || input.RequiredStoryFlow == null)
                throw new ContentLoadException($"{at} 需要本包必选 ui.task-reminders、ui.rich-text 和 story.flow。");
            try
            {
                using var json = JsonDocument.Parse(File.ReadAllText(file),
                    new JsonDocumentOptions { AllowDuplicateProperties = false });
                if (json.RootElement.ValueKind != JsonValueKind.Array || json.RootElement.GetArrayLength() is < 1 or > 256)
                    throw new FormatException("每包需要 1～256 条待办。");
                int index = 0;
                foreach (var row in json.RootElement.EnumerateArray())
                {
                    at = $"{owner}/data/task-reminders.json[{index}]";
                    Only(row, at, "id", "task", "stage", "target", "title", "detail", "visible", "priority",
                        "urgentSlots", "deliverySlots", "map", "location");
                    string key = owner + ":" + Key(Require(row, "id", at), at);
                    at += " " + key;
                    string Field(string name)
                    {
                        string value = Name(Require(row, name, at), at + "." + name);
                        return value.Trim() == value ? value : throw new FormatException($"{name} 含首尾空白。");
                    }
                    int Slots(string name, int fallback) => !row.TryGetProperty(name, out var part) ? fallback :
                        part.ValueKind == JsonValueKind.Number && part.TryGetInt32(out int n) && n >= 0 ? n :
                        throw new FormatException($"{name} 需要非负整数。");
                    var task = Field("task");
                    var stage = Field("stage");
                    var target = Field("target");
                    if (!repository.TryGetStorySegment(target, out var entry) || entry.ScriptId.Split('/')[0] != owner)
                        throw new FormatException($"续接段 {target} 须由本包提供。");
                    if (!owned.Add((task, stage, target))) throw new FormatException("任务、阶段、续接段重复。");
                    var c = new Compiler(owner, key, source, new HashSet<ReadingContext> { ReadingContext.Game }, repository, []);
                    var title = c.Text(Require(row, "title", at), at + ".title");
                    var detail = row.TryGetProperty("detail", out var body) ? c.Text(body, at + ".detail") : null;
                    var priority = row.TryGetProperty("priority", out var p)
                        ? c.Choice(p, at + ".priority", (n, path) =>
                            n.ValueKind == JsonValueKind.Number && n.TryGetInt32(out int value) ? value :
                            throw new FormatException($"{path} 需要整数。"))
                        : new ButtonChoice<int>.Literal(0);
                    var map = row.TryGetProperty("map", out _) ? Field("map") : null;
                    var location = row.TryGetProperty("location", out _) ? Field("location") : null;
                    if ((map == null) != (location == null) || map != null &&
                        (!repository.TryGetMap(map, out var area) || !area.Locations.Any(l => l.Id == location)))
                        throw new FormatException("map 和 location 需要成对指定真实地点。");
                    if (!rows.TryAdd(key, new(key, task, stage, target, title, detail, c.Guard(row, "visible", at),
                        priority, Slots("urgentSlots", 2), Slots("deliverySlots", 0), map, location)
                        { InspectionPackage = source.Inspection ? owner : null }))
                        throw new FormatException("重复的待办键。");
                    origins.Add(new("task-reminder", key, "", owner, file, "reminder", index++));
                }
            }
            catch (Exception e) when (e is JsonException or FormatException or IOException or InvalidOperationException or ArgumentException)
            {
                throw new ContentLoadException($"{at}：{e.Message}", e);
            }
        }
        repository.TaskReminders = new(rows.Values);
    }
}
