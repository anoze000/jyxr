using System.Text.Json;
using Game.Core.Definitions;
using Game.Expressions;
using static Game.Content.Loading.ReadingButtonLoader;

namespace Game.Content.Loading;

internal static class StoryPreviewLoader
{
    internal static void Bind(IReadOnlyList<ModContentInput> inputs, InMemoryContentRepository repository,
        List<ContentOrigin> origins)
    {
        var entries = new List<(string, StoryPreview)>();
        foreach (var input in inputs)
        {
            var file = Path.Combine(input.DataDirectoryPath, "story-previews.json");
            if (!File.Exists(file)) continue;
            var owner = input.ModId;
            var at = owner + "/data/story-previews.json";
            if (input.ConditionSource is not { StoryPreviews: true, StoryOptions: true } source)
                throw new ContentLoadException($"{at} 需要本包必选 story.previews 和 story.options。");
            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(file),
                    new JsonDocumentOptions { AllowDuplicateProperties = false });
                if (doc.RootElement.ValueKind != JsonValueKind.Array) throw new FormatException("需要数组。");
                var seen = new HashSet<string>(StringComparer.Ordinal);
                int index = 0;
                foreach (var row in doc.RootElement.EnumerateArray())
                {
                    at = $"{owner}/data/story-previews.json[{index}]";
                    Only(row, at, "button", "action", "show");
                    var key = Name(Require(row, "button", at), at);
                    StoryOptionLoader.Check(repository, owner, key, at);
                    if (!seen.Add(key)) throw new FormatException($"重复选项 {key}。");
                    var c = new Compiler(owner, key, source, new HashSet<ReadingContext> { ReadingContext.Game }, repository, []);
                    var action = row.TryGetProperty("action", out var act)
                        ? ReadAction(act, at + ".action", c, input, repository, origins) : null;
                    var show = row.TryGetProperty("show", out var view) ? Display(view, at + ".show", c) : null;
                    if (show?.Reminders != null && (!source.TaskReminders || action == null))
                        throw new FormatException("show.reminders 需要本包必选 ui.task-reminders 和明确的 action。");
                    if (show?.Delivery != null && (show.Reminders == null ||
                        !repository.TaskReminders.Entries.ContainsKey(show.Delivery)))
                        throw new FormatException("show.delivery 必须指向已声明的待办，并显式配置 reminders。");
                    if (action == null && show == null) throw new FormatException("缺少 action 或 show。");
                    if (repository.ReadingButtons.Entries[key].Hint is not ButtonChoice<ButtonHint?>.Literal { Value: null })
                        throw new FormatException($"{key} 已有 hint，请将说明合并进 show.note。");
                    entries.Add((owner, new(key, action, show)));
                    origins.Add(new("story-preview", owner + "/" + key, "", owner, file, "preview", index++));
                }
            }
            catch (Exception e) when (e is FormatException or ArgumentException or JsonException or ExpressionException)
            {
                throw new ContentLoadException($"{at}：{e.Message}", e);
            }
        }
        repository.StoryPreviews = new(entries);
    }

    private static OptionAction ReadAction(JsonElement row, string at, Compiler c, ModContentInput input,
        InMemoryContentRepository repository, List<ContentOrigin> origins)
    {
        Only(row, at, "result", "exchange", "slots", "fee", "check", "successSilver", "failureSilver");
        var result = Name(Require(row, "result", at), at + ".result");
        ExpressionSymbol.Validate(result);
        PreviewExchange? exchange = null;
        PreviewCheck? check = null;
        if (row.TryGetProperty("exchange", out var order))
        {
            Only(order, at, "table", "level", "quantity", "actor", "once");
            var table = Name(Require(order, "table", at), at);
            var origin = origins.FirstOrDefault(o => o.Kind == "ruleTable" && o.Id == table);
            if (!input.EnableTables || !repository.Tables.Tables.TryGetValue(table, out var def) || def.Recipe == null ||
                origin == null || !input.ConditionSource!.CanRead(input.ModId, origin.ModId))
                throw new FormatException($"{table} 需要 data.tables 和本包或直接依赖的有效配方。");
            if (new[] { "fee", "check", "successSilver", "failureSilver" }.Any(k => row.TryGetProperty(k, out _)))
                throw new FormatException("配方自带收支，不能再附加费用或检定。");
            string Optional(string field) => order.TryGetProperty(field, out var prop) ? Name(prop, at) : "";
            int quantity = order.TryGetProperty("quantity", out var q) ? Number(q, at, int.MaxValue) : 1;
            if (quantity < 1 || def.Recipe.Mode == "clip" && quantity != 1)
                throw new FormatException("配方数量须为正数，clip 仅允许 1。");
            var once = Optional("once");
            if (once.Trim() != once) throw new FormatException("无效的一次键。");
            exchange = new(table, Amount(order, "level", 1), quantity, Optional("actor"), once);
        }
        if (row.TryGetProperty("check", out var test))
        {
            Only(test, at, "name", "chance", "condition");
            var name = Name(Require(test, "name", at), at);
            if (test.TryGetProperty("chance", out var percent) == test.TryGetProperty("condition", out var condition))
                throw new FormatException("检定必须二选一：chance 或 condition。");
            check = condition.ValueKind == JsonValueKind.Undefined
                ? new(name, c.Choice(percent, at + ".chance", (n, path) => Number(n, path, 100)), null)
                : new(name, null, c.Condition(condition, at + ".condition"));
        }
        else if (row.TryGetProperty("failureSilver", out _)) throw new FormatException("failureSilver 需要检定。");
        return new(result, exchange, Amount(row, "slots"), Amount(row, "fee"), check,
            Amount(row, "successSilver"), Amount(row, "failureSilver"));

        ButtonChoice<int> Amount(JsonElement obj, string key, int fallback = 0) =>
            obj.TryGetProperty(key, out var value)
                ? c.Choice(value, at + "." + key, (n, path) => Number(n, path, int.MaxValue))
                : new ButtonChoice<int>.Literal(fallback);
    }

    private static int Number(JsonElement node, string at, int max) =>
        node.ValueKind == JsonValueKind.Number && node.TryGetInt32(out int n) && n >= 0 && n <= max
            ? n : throw new FormatException($"{at} 需要 0～{max} 的整数。");

    private static PreviewDisplay Display(JsonElement row, string at, Compiler c)
    {
        Only(row, at, "visible", "cost", "time", "requirement", "check", "risk", "outcome", "note",
            "placement", "delayMs", "display", "reminders", "delivery");
        ButtonChoice<bool> Flag(string key) => c.Guard(row, key, at, false);
        var placement = (row.TryGetProperty("placement", out var place) ? Name(place, at) : "hover") switch
        {
            "hover" => PreviewPlacement.Hover, "inline" => PreviewPlacement.Inline, "both" => PreviewPlacement.Both,
            _ => throw new FormatException("placement 需要 hover、inline 或 both。")
        };
        var panel = (row.TryGetProperty("display", out var mode) ? Name(mode, at) : "bubble") switch
        {
            "bubble" => false, "panel" => true, _ => throw new FormatException("display 需要 bubble 或 panel。")
        };
        CheckDisclosure Detail(JsonElement node, string path) => Name(node, path) switch
        {
            "hidden" => CheckDisclosure.Hidden, "name" => CheckDisclosure.Name,
            "band" => CheckDisclosure.Band, "exact" => CheckDisclosure.Exact,
            _ => throw new FormatException("check 需要 hidden、name、band 或 exact。")
        };
        PreviewNote? Note(JsonElement node, string path)
        {
            if (node.ValueKind == JsonValueKind.Null) return null;
            if (node.ValueKind == JsonValueKind.String) return new(Name(node, path), null);
            Only(node, path, "text");
            return new(null, c.Text(Require(node, "text", path), path));
        }
        return new(c.Guard(row, "visible", at), Flag("cost"), Flag("time"), Flag("requirement"),
            row.TryGetProperty("check", out var check) ? c.Choice(check, at, Detail)
                : new ButtonChoice<CheckDisclosure>.Literal(CheckDisclosure.Hidden),
            Flag("risk"), Flag("outcome"), row.TryGetProperty("note", out var note)
                ? c.Choice<PreviewNote?>(note, at, Note) : new ButtonChoice<PreviewNote?>.Literal(null),
            placement, Compiler.Milliseconds(row, "delayMs", 500, at), panel)
        {
            Delivery = row.TryGetProperty("delivery", out var target) ? c.Reference(target, at + ".delivery") : null,
            Reminders = row.TryGetProperty("reminders", out _) ? Flag("reminders") : null
        };
    }
}
