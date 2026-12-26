using System.Collections.Frozen;
using System.Text.Json;
using Game.Core.Definitions;

namespace Game.Content.Loading;

internal static class ReadingButtonLoader
{
    internal sealed record Link(string Caller, string Target, IReadOnlySet<ReadingContext> Contexts, string At);

    internal static void Bind(IReadOnlyList<ModContentInput> inputs, InMemoryContentRepository repository,
        List<ContentOrigin> origins)
    {
        var buttons = new Dictionary<string, ReadingButton>(StringComparer.Ordinal);
        var flows = new Dictionary<string, ButtonFlow>(StringComparer.Ordinal);
        var links = new List<Link>();
        foreach (var input in inputs)
        {
            var file = Path.Combine(input.DataDirectoryPath, "reading-buttons.json");
            if (!File.Exists(file)) continue;
            var at = $"{input.ModId}/data/reading-buttons.json";
            if (input.ConditionSource is not { Buttons: true, RichText: true } source)
                throw new ContentLoadException($"{at} 须本包必选 ui.buttons 和 ui.rich-text 1.0。");
            try
            {
                using var document = JsonDocument.Parse(File.ReadAllText(file),
                    new JsonDocumentOptions { AllowDuplicateProperties = false });
                if (document.RootElement.ValueKind != JsonValueKind.Array) throw new FormatException("需要数组。");
                int i = 0;
                foreach (var row in document.RootElement.EnumerateArray())
                {
                    at = $"{input.ModId}/data/reading-buttons.json[{i}]";
                    var id = Key(Require(row, "id", at), at + ".id");
                    var key = input.ModId + ":" + id;
                    at += " " + key;
                    if (buttons.ContainsKey(key) || flows.ContainsKey(key)) throw new FormatException("重复的按钮或流程键。");
                    var contexts = ReadingConditionLoader.Contexts(
                        Require(row, "contexts", at).Deserialize<string[]>() ?? []).ToFrozenSet();
                    if (contexts.Contains(ReadingContext.History)) throw new FormatException("回看不能声明可执行按钮。");
                    var compiler = new Compiler(input.ModId, key, source, contexts, repository, links);
                    if (row.TryGetProperty("flow", out var flow))
                    {
                        Only(row, at, "id", "contexts", "flow");
                        flows.Add(key, new(key, contexts, compiler.Sequence(flow, at + ".flow")));
                        origins.Add(new("button-flow", key, "", input.ModId, file, "flow", i));
                    }
                    else
                    {
                        Only(row, at, "id", "contexts", "visible", "enabled", "label", "hint", "action");
                        buttons.Add(key, compiler.Button(row, at));
                        origins.Add(new("button", key, "", input.ModId, file, "button", i));
                    }
                    i++;
                }
            }
            catch (Exception e) when (e is IOException or JsonException or FormatException or ArgumentException)
            {
                throw new ContentLoadException($"{at}：{e.Message}", e);
            }
        }
        if (flows.Count + buttons.Count == 0) return;
        foreach (var link in links)
            if (!flows.TryGetValue(link.Target, out var target) || !link.Contexts.IsSubsetOf(target.Contexts))
                throw new ContentLoadException($"{link.At} 流程 {link.Target} 不存在或上下文不兼容。");
        var graph = links.ToLookup(l => l.Caller, StringComparer.Ordinal);
        var depth = new Dictionary<string, int>(StringComparer.Ordinal);
        var path = new HashSet<string>(StringComparer.Ordinal);
        foreach (var key in buttons.Keys.Concat(flows.Keys)) Visit(key);
        repository.ReadingButtons = new(buttons.Values, flows.Values);

        int Visit(string key)
        {
            if (depth.TryGetValue(key, out int known)) return known;
            path.Add(key);
            int height = 0;
            foreach (var edge in graph[key])
            {
                if (path.Contains(edge.Target) || path.Count > 12)
                    throw new ContentLoadException($"{edge.At} 具名流程循环或调用超过 12 层：{edge.Target}。");
                height = Math.Max(height, 1 + Visit(edge.Target));
                if (height > 12) throw new ContentLoadException($"{edge.At} 具名流程调用超过 12 层。");
            }
            path.Remove(key);
            return depth[key] = height;
        }
    }

    internal static void Only(JsonElement obj, string at, params string[] fields)
    {
        if (obj.ValueKind != JsonValueKind.Object) throw new FormatException($"{at} 需要对象。");
        foreach (var p in obj.EnumerateObject())
            if (!fields.Contains(p.Name)) throw new FormatException($"{at} 未知字段 {p.Name}。");
    }

    internal static JsonElement Require(JsonElement obj, string field, string at) =>
        obj.ValueKind == JsonValueKind.Object && obj.TryGetProperty(field, out var value)
            ? value : throw new FormatException($"{at}.{field} 缺失。");

    internal static string Name(JsonElement value, string at) =>
        value.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(value.GetString())
            ? value.GetString()! : throw new FormatException($"{at} 需要固定文本键。");

    private static bool Valid(string value) => value.Split('.').All(
        p => p.Length > 0 && p.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-'));

    internal static string Key(JsonElement value, string at)
    {
        var key = Name(value, at);
        return Valid(key) ? key : throw new FormatException($"{at} 无效键 {key}。");
    }

    internal sealed class Compiler(string owner, string key, ReadingConditionSource source,
        IReadOnlySet<ReadingContext> contexts, InMemoryContentRepository repository, List<Link> links)
    {
        private int _count;

        internal string Reference(JsonElement value, string at)
        {
            var target = Name(value, at);
            if (target.Split(':') is not [var package, var name] || !Valid(name) || !source.CanRead(owner, package))
                throw new FormatException($"{at} {target} 须为 包名:稳定键，跨包须有直接依赖。");
            return target;
        }

        internal string Text(JsonElement value, string at)
        {
            var target = Reference(value, at);
            if (!repository.ReadingTexts.Entries.TryGetValue(target, out var line) || !contexts.IsSubsetOf(line.Contexts))
                throw new FormatException($"{at} 文本 {target} 不存在或上下文不兼容。");
            return target;
        }

        internal string Condition(JsonElement value, string at)
        {
            var target = Reference(value, at);
            if (!source.Required || !repository.ReadingConditions.Entries.TryGetValue(target, out var condition) ||
                !contexts.IsSubsetOf(condition.Contexts))
                throw new FormatException($"{at} 条件 {target} 需要 ui.conditions、有效定义及兼容的上下文。");
            return target;
        }

        private void Limit(string at, int level)
        {
            if (++_count > 256 || level > 12) throw new FormatException($"{at} 每项至多 256 个节点、12 层嵌套。");
        }

        internal ButtonChoice<T> Choice<T>(JsonElement value, string at, Func<JsonElement, string, T> read, int level = 0)
        {
            Limit(at, level);
            if (value.ValueKind != JsonValueKind.Object || !value.TryGetProperty("if", out var condition))
                return new ButtonChoice<T>.Literal(read(value, at));
            Only(value, at, "if", "then", "else");
            return new ButtonChoice<T>.Branch(Condition(condition, at + ".if"),
                Choice(Require(value, "then", at), at + ".then", read, level + 1),
                Choice(Require(value, "else", at), at + ".else", read, level + 1));
        }

        internal ButtonChoice<bool> Guard(JsonElement row, string field, string at, bool fallback = true)
        {
            if (!row.TryGetProperty(field, out var node)) return new ButtonChoice<bool>.Literal(fallback);
            return ConditionChoice(node, at + "." + field, 0);
        }

        private ButtonChoice<bool> ConditionChoice(JsonElement node, string at, int depth)
        {
            Limit(at, depth);
            if (node.ValueKind is JsonValueKind.True or JsonValueKind.False)
                return new ButtonChoice<bool>.Literal(node.GetBoolean());
            if (node.ValueKind == JsonValueKind.String)
                return new ButtonChoice<bool>.Branch(Condition(node, at), new ButtonChoice<bool>.Literal(true),
                    new ButtonChoice<bool>.Literal(false));
            Only(node, at, "if", "then", "else");
            return new ButtonChoice<bool>.Branch(Condition(Require(node, "if", at), at + ".if"),
                ConditionChoice(Require(node, "then", at), at + ".then", depth + 1),
                ConditionChoice(Require(node, "else", at), at + ".else", depth + 1));
        }

        internal static int Milliseconds(JsonElement obj, string field, int fallback, string at)
        {
            if (!obj.TryGetProperty(field, out var value)) return fallback;
            return value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out int ms) && ms is >= 0 and <= 600000
                ? ms : throw new FormatException($"{at}.{field} 需要 0–600000 整数毫秒。");
        }

        internal ButtonHint? Hint(JsonElement node, string at)
        {
            if (node.ValueKind == JsonValueKind.Null) return null;
            Only(node, at, "text", "trigger", "delayMs", "display");
            var trigger = (node.TryGetProperty("trigger", out var mode) ? Name(mode, at) : "hover") switch
            {
                "hover" => ButtonHintTrigger.Hover, "click" => ButtonHintTrigger.Click, "both" => ButtonHintTrigger.Both,
                _ => throw new FormatException($"{at}.trigger 无效。")
            };
            var panel = (node.TryGetProperty("display", out var display) ? Name(display, at) : "bubble") switch
            {
                "bubble" => false, "panel" => true, _ => throw new FormatException($"{at}.display 无效。")
            };
            return new(Text(Require(node, "text", at), at + ".text"), trigger, Milliseconds(node, "delayMs", 500, at), panel);
        }

        internal ReadingButton Button(JsonElement row, string at) => new(key, contexts,
            Guard(row, "visible", at), Guard(row, "enabled", at),
            Choice(Require(row, "label", at), at + ".label", Text),
            row.TryGetProperty("hint", out var hint) ? Choice(hint, at + ".hint", Hint) : new ButtonChoice<ButtonHint?>.Literal(null),
            Sequence(Require(row, "action", at), at + ".action"), source.Inspection);

        internal ButtonSequence Sequence(JsonElement node, string at, int level = 0)
        {
            if (node.ValueKind != JsonValueKind.Array || node.GetArrayLength() == 0)
                throw new FormatException($"{at} 需要非空动作数组。");
            var steps = new List<ButtonStep>();
            foreach (var part in node.EnumerateArray())
            {
                var field = $"{at}[{steps.Count}]";
                Limit(field, level);
                if (part.ValueKind != JsonValueKind.Object || steps.LastOrDefault() is ButtonStep.Return)
                    throw new FormatException($"{field} 需要可到达的动作对象。");
                ButtonSequence Child(string name) => Sequence(Require(part, name, field), field + "." + name, level + 1);
                if (part.TryGetProperty("if", out var condition))
                {
                    Only(part, field, "if", "then", "else");
                    steps.Add(new ButtonStep.Branch(Condition(condition, field + ".if"), Child("then"), Child("else")));
                }
                else if (part.TryGetProperty("ask", out var ask))
                {
                    Only(part, field, "ask", "yes", "no", "timeoutMs");
                    steps.Add(new ButtonStep.Ask(Text(ask, field + ".ask"), Child("yes"), Child("no"),
                        Milliseconds(part, "timeoutMs", 0, field)));
                }
                else if (part.TryGetProperty("show", out var show))
                {
                    Only(part, field, "show");
                    steps.Add(new ButtonStep.Show(Text(show, field + ".show")));
                }
                else if (part.TryGetProperty("return", out var result))
                {
                    Only(part, field, "return");
                    steps.Add(new ButtonStep.Return(Key(result, field + ".return")));
                }
                else
                {
                    bool call = part.TryGetProperty("call", out var target);
                    Only(part, field, call ? "call" : "submit", "on");
                    var routes = new Dictionary<string, ButtonSequence>(StringComparer.Ordinal);
                    if (part.TryGetProperty("on", out var branches))
                    {
                        if (branches.ValueKind != JsonValueKind.Object) throw new FormatException($"{field}.on 需要结果表。");
                        foreach (var item in branches.EnumerateObject())
                        {
                            if (!Valid(item.Name)) throw new FormatException($"{field}.on 无效结果键 {item.Name}。");
                            routes.Add(item.Name, Sequence(item.Value, field + ".on." + item.Name, level + 1));
                        }
                    }
                    var on = routes.ToFrozenDictionary(StringComparer.Ordinal);
                    if (call)
                    {
                        var flow = Reference(target, field + ".call");
                        links.Add(new(key, flow, contexts, field + ".call"));
                        steps.Add(new ButtonStep.Call(flow, on));
                    }
                    else
                    {
                        var command = Key(Require(part, "submit", field), field + ".submit");
                        steps.Add(new ButtonStep.Submit(owner + ":" + command, on));
                    }
                }
            }
            return new(steps.AsReadOnly());
        }
    }
}
