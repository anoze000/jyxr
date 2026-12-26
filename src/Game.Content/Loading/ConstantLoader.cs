using System.Collections.Frozen;
using System.Text.Json.Nodes;
using Game.Core.Definitions;
using Game.Expressions;

namespace Game.Content.Loading;

// Resolve only final definitions: a patch may supply a required value or replace its source.
internal sealed class ConstantLoader(
    IReadOnlyDictionary<string, JsonObject> definitions,
    IEnumerable<ContentOrigin> origins)
{
    private readonly ILookup<string, ContentOrigin> _sources = origins
        .Where(static item => item.Kind == "constant").ToLookup(static item => item.Id!, StringComparer.Ordinal);
    private readonly Dictionary<string, GameConstant> _resolved = new(StringComparer.Ordinal);
    private readonly List<string> _active = [];
    private readonly Dictionary<string, int> _depth = new(StringComparer.Ordinal);
    private const int MaxDepth = 64;

    public FrozenDictionary<string, GameConstant> Build()
    {
        foreach (var id in definitions.Keys) Resolve(id);
        return _resolved.ToFrozenDictionary(StringComparer.Ordinal);
    }

    private ContentOrigin Source(string id, string field)
    {
        var writes = _sources[id];
        return writes.LastOrDefault(s => s.Path == "" || s.Path == "/" + field ||
            s.Path.StartsWith("/" + field + "/", StringComparison.Ordinal)) ?? writes.Last();
    }

    private ContentLoadException Error(string id, string field, string message)
    {
        var source = Source(id, field);
        var type = Source(id, "type");
        var typeHint = source.Description == type.Description ? "" : $" 类型来源：{type.Description}。";
        return new ContentLoadException($"constant:{id}/{field} — {source.Description}: {message}{typeHint}");
    }

    private GameConstant Resolve(string id)
    {
        if (_resolved.TryGetValue(id, out var found)) return found;
        if (_active.Contains(id))
            throw Error(id, "value", $"常量循环引用：{string.Join(" → ", _active)} → {id}。");
        if (_active.Count >= MaxDepth) throw Error(id, "value", $"常量引用超过 {MaxDepth} 层。");
        var depth = 1;
        _active.Add(id);
        var definition = definitions[id];
        if (id.Trim() != id) throw Error(id, "id", "常量键的首尾不能包含空白。");
        foreach (var (field, _) in definition)
            if (field is not ("id" or "type" or "nullable" or "value" or "default" or "min" or "max"))
                throw Error(id, field, "未知常量字段。");

        var type = definition["type"] is JsonValue t && t.TryGetValue<string>(out var name) ? name : null;
        var kind = type switch
        {
            "integer" => ConstantKind.Integer,
            "number" => ConstantKind.Number,
            "boolean" => ConstantKind.Boolean,
            "text" => ConstantKind.Text,
            _ => throw Error(id, "type", "类型必须为 integer、number、boolean 或 text。"),
        };
        var nullable = false;
        if (definition.TryGetPropertyValue("nullable", out var nullableNode) &&
            (nullableNode is not JsonValue flag || !flag.TryGetValue(out nullable)))
            throw Error(id, "nullable", "必须为布尔值。");

        double? Bound(string field)
        {
            if (!definition.TryGetPropertyValue(field, out var node)) return null;
            if (kind is not (ConstantKind.Integer or ConstantKind.Number) || node is not JsonValue value ||
                !value.TryGetValue<double>(out var number) || !double.IsFinite(number) ||
                kind == ConstantKind.Integer && !value.TryGetValue<int>(out _))
                throw Error(id, field, "界限必须与数值类型一致。");
            return number;
        }
        var min = Bound("min");
        var max = Bound("max");
        if (min > max) throw Error(id, "min", "下限不能大于上限。");

        ExpressionValue? Read(string field, JsonNode? node)
        {
            if (node is null)
            {
                if (!nullable) throw Error(id, field, "未允许空值。");
                return null;
            }
            if (node is JsonObject alias && alias.Count == 1 && alias["ref"] is JsonValue reference &&
                reference.TryGetValue<string>(out var target))
            {
                if (!definitions.ContainsKey(target)) throw Error(id, field, $"引用的常量「{target}」不存在。");
                var other = Resolve(target);
                // Cached targets must count toward the same limit regardless of source order.
                depth = Math.Max(depth, 1 + _depth[target]);
                if (depth > MaxDepth) throw Error(id, field, $"常量引用超过 {MaxDepth} 层。");
                if (kind != other.Kind || other.Value is null && !nullable)
                    throw Error(id, field, $"与引用的常量「{target}」类型或可空性不符。来源：{other.Source}");
                return other.Value;
            }
            if (node is JsonValue value)
            {
                switch (kind)
                {
                    case ConstantKind.Boolean when value.TryGetValue<bool>(out var flagValue):
                        return ExpressionValue.FromBoolean(flagValue);
                    case ConstantKind.Text when value.TryGetValue<string>(out var text):
                        return ExpressionValue.FromString(text);
                    case ConstantKind.Integer when value.TryGetValue<int>(out var integer):
                        return ExpressionValue.FromNumber(integer);
                    case ConstantKind.Number when value.TryGetValue<double>(out var number) && double.IsFinite(number):
                        return ExpressionValue.FromNumber(number);
                }
            }
            throw Error(id, field, $"需要 {type} 类型，不能用缺省值掩盖类型错误。");
        }

        ExpressionValue? CheckedValue(string field, JsonNode? node)
        {
            var value = Read(field, node);
            if (value is { Kind: ExpressionValueKind.Number } numeric &&
                (numeric.AsNumber(id) < min || numeric.AsNumber(id) > max))
                throw Error(id, field, "数值超出允许范围。");
            return value;
        }

        var hasDefault = definition.TryGetPropertyValue("default", out var defaultNode);
        var fallback = hasDefault ? CheckedValue("default", defaultNode) : null;
        var provided = definition.TryGetPropertyValue("value", out var node);
        if (!provided && !hasDefault)
            throw Error(id, "value", "缺少必需值，且未声明 default。");
        var actual = provided ? CheckedValue("value", node) : fallback;
        var source = Source(id, provided ? "value" : "default");
        var result = new GameConstant(kind, actual, source.Description, !provided);
        _resolved.Add(id, result);
        _depth.Add(id, depth);
        _active.RemoveAt(_active.Count - 1);
        return result;
    }
}
