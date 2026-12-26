using System.Collections.Frozen;
using System.Text.Json.Nodes;
using Game.Core.Definitions;
using Game.Expressions;

namespace Game.Content.Loading;

internal sealed class RuleTableLoader(
    IReadOnlyDictionary<string, JsonObject> definitions,
    IReadOnlyDictionary<string, GameConstant> constants,
    IEnumerable<ContentOrigin> origins,
    Func<string, string, bool> exists)
{
    private readonly ILookup<(string, string?), ContentOrigin> _history = origins.ToLookup(o => (o.Kind, o.Id));
    private const int MaxDepth = 32;

    public RuleCatalog Build()
    {
        var catalog = new RuleCatalog(definitions.Select(pair => Compile(pair.Key, pair.Value)));
        var depths = new Dictionary<string, int>(StringComparer.Ordinal);
        var chain = new List<string>();
        int Visit(string id)
        {
            if (depths.TryGetValue(id, out var known)) return known;
            if (chain.Contains(id) || chain.Count >= MaxDepth)
                throw new ContentLoadException($"ruleTable 派生循环或超过 {MaxDepth} 层：{string.Join(" → ", chain)} → {id}。{catalog.Get(id).Source}");
            chain.Add(id);
            int depth = 1;
            foreach (var link in catalog.Get(id).Links.Where(l => l.Kind == "ruleTable"))
            {
                depth = Math.Max(depth, 1 + Visit(link.Target));
                if (depth > MaxDepth) throw new ContentLoadException($"{id}/{link.Id} 派生层数超过 {MaxDepth}。{link.Source}");
            }
            chain.RemoveAt(chain.Count - 1);
            return depths[id] = depth;
        }
        foreach (var id in definitions.Keys) Visit(id);
        return catalog;
    }

    private RuleTable Compile(string id, JsonObject input)
    {
        var history = _history[("ruleTable", id)];
        string Source(string path) => history.Last(o => o.Path.Length == 0 || path == o.Path ||
            path.StartsWith(o.Path + "/", StringComparison.Ordinal)).Description;
        ContentLoadException Error(string path, string reason) =>
            new($"ruleTable:{id}{path} — {Source(path)}：{reason}");
        void Fields(JsonObject obj, string path, params string[] names)
        {
            foreach (var (name, _) in obj)
                if (!names.Contains(name)) throw Error(path + "/" + name, "未知字段。");
        }
        T Read<T>(JsonObject obj, string field, string path, T fallback)
        {
            if (!obj.TryGetPropertyValue(field, out var raw)) return fallback;
            return raw is JsonValue v && v.TryGetValue<T>(out var value) && value is not null
                ? value : throw Error(path + "/" + field, $"需要 {typeof(T).Name}。");
        }
        string Key(string key, string path) => string.IsNullOrWhiteSpace(key) || key.Trim() != key ||
            key.Contains('/') || key.Contains('~') ? throw Error(path, "需要非空稳定键，不能有首尾空白、/ 或 ~。") : key;
        JsonObject Map(JsonObject obj, string field, string path) =>
            !obj.TryGetPropertyValue(field, out var value) ? new JsonObject() :
                value as JsonObject ?? throw Error(path + "/" + field, "需要对象。");
        JsonArray ArrayField(string name) => !input.TryGetPropertyValue(name, out var node) ? [] :
            node as JsonArray ?? throw Error("/" + name, "需要数组。");
        IEnumerable<(JsonObject Obj, string Key, string Path)> Entries(string field)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var node in ArrayField(field))
            {
                if (node is not JsonObject obj) throw Error("/" + field, "条目必须为对象。");
                var key = Key(Read(obj, "id", "/" + field, ""), "/" + field + "/id");
                string path = "/" + field + "/@" + key;
                if (!seen.Add(key)) throw Error(path, "条目键重复。");
                yield return (obj, key, path);
            }
        }
        (int From, int To) Interval(JsonObject obj, string path)
        {
            long low = Read(obj, "from", path, 0);
            long high = Read(obj, "to", path, int.MaxValue);
            if (low < 0 || high < 0) throw Error(path, "等级不能为负数。");
            if (!Read(obj, "includeFrom", path, true)) low++;
            if (!Read(obj, "includeTo", path, true)) high--;
            if (low > high) throw Error(path, "空区间或上下限倒置。");
            return ((int)low, (int)high);
        }

        Key(id, "/id");
        Fields(input, "", "id", "tags", "columns", "base", "rows", "links", "recipe", "formula");
        var tags = new HashSet<string>(StringComparer.Ordinal);
        foreach (var tag in ArrayField("tags"))
            if (tag is not JsonValue t || !t.TryGetValue<string>(out var text) || !tags.Add(Key(text, "/tags")))
                throw Error("/tags", "标签无效或重复。");

        ExpressionValue? Scalar(JsonNode? node, RuleField column, string path)
        {
            ExpressionValue? value = null;
            if (node is JsonObject alias && alias.Count == 1 && alias["ref"] is JsonValue reference &&
                reference.TryGetValue<string>(out var target))
            {
                if (!constants.TryGetValue(target, out var constant) || constant.Kind != column.Kind)
                    throw Error(path, $"常量 {target} 不存在或类型不符。{constant?.Source}");
                value = constant.Value;
            }
            else if (node is JsonValue scalar)
            {
                value = column.Kind switch
                {
                    ConstantKind.Integer when scalar.TryGetValue<int>(out var i) => ExpressionValue.FromNumber(i),
                    ConstantKind.Number when scalar.TryGetValue<double>(out var n) && double.IsFinite(n) => ExpressionValue.FromNumber(n),
                    ConstantKind.Text when scalar.TryGetValue<string>(out var s) => ExpressionValue.FromString(s),
                    ConstantKind.Boolean when scalar.TryGetValue<bool>(out var b) => ExpressionValue.FromBoolean(b),
                    _ => throw Error(path, $"需要 {column.Kind}。"),
                };
            }
            else if (node is not null) throw Error(path, "无效的字段值或常量引用。");
            if (value is null && !column.Nullable) throw Error(path, "该列不接受 null。");
            if (value is { Kind: ExpressionValueKind.Number } number && (number.Number < column.Min || number.Number > column.Max))
                throw Error(path, "值超出该列允许的区间。");
            return value;
        }

        var columns = new Dictionary<string, RuleField>(StringComparer.Ordinal);
        foreach (var (name, node) in Map(input, "columns", ""))
        {
            string path = "/columns/" + Key(name, "/columns");
            if (node is not JsonObject obj) throw Error(path, "缺列定义。");
            Fields(obj, path, "type", "default", "nullable", "min", "max", "inheritZero");
            var kind = Read(obj, "type", path, "") switch
            {
                "integer" => ConstantKind.Integer,
                "number" => ConstantKind.Number,
                "boolean" => ConstantKind.Boolean,
                "text" => ConstantKind.Text,
                _ => throw Error(path + "/type", "未知列类型。"),
            };
            bool numeric = kind is ConstantKind.Integer or ConstantKind.Number;
            double? Bound(string key)
            {
                if (!obj.ContainsKey(key)) return null;
                var n = Read(obj, key, path, 0d);
                if (!numeric || !double.IsFinite(n) || kind == ConstantKind.Integer &&
                    (!double.IsInteger(n) || n is < int.MinValue or > int.MaxValue))
                    throw Error(path + "/" + key, "数值界限与列类型不符。");
                return n;
            }
            var column = new RuleField(kind, Read(obj, "nullable", path, false), Read(obj, "inheritZero", path, false),
                null, Bound("min"), Bound("max"));
            if (column.Min > column.Max || column.InheritZero && !numeric) throw Error(path, "列区间或零值策略无效。");
            if (!obj.ContainsKey("default")) throw Error(path + "/default", "必须声明缺省值。");
            columns.Add(name, column with { Default = Scalar(obj["default"], column, path + "/default") });
        }

        FrozenDictionary<string, ExpressionValue?> Values(JsonObject values, string path) =>
            values.ToFrozenDictionary(p => p.Key, p => columns.TryGetValue(p.Key, out var field)
                ? Scalar(p.Value, field, path + "/" + p.Key)
                : throw Error(path + "/" + p.Key, "未声明的列。"), StringComparer.Ordinal);
        var rows = new List<RuleTier>();
        foreach (var (obj, key, path) in Entries("rows"))
        {
            Fields(obj, path, "id", "from", "to", "includeFrom", "includeTo", "priority", "values");
            var (from, to) = Interval(obj, path);
            rows.Add(new(key, from, to, Read(obj, "priority", path, 0), Values(Map(obj, "values", path), path + "/values")));
        }
        foreach (var ordered in rows.GroupBy(r => r.Priority))
        {
            RuleTier? last = null;
            foreach (var row in ordered.OrderBy(r => r.From))
            {
                if (last is not null && row.From <= last.To)
                    throw Error("/rows/@" + row.Id, $"与 {last.Id} 在同优先级重叠。");
                last = row;
            }
        }

        var links = new List<RuleLink>();
        foreach (var (obj, key, path) in Entries("links"))
        {
            Fields(obj, path, "id", "kind", "target", "order", "weight", "label", "group", "from", "to", "includeFrom", "includeTo");
            var kind = Read(obj, "kind", path, "");
            var target = Read(obj, "target", path, "");
            if (string.IsNullOrWhiteSpace(target) || !exists(kind, target))
            {
                var deleted = _history[(kind, target)].LastOrDefault(o => o.Path == "" && o.Operation == "remove");
                throw Error(path + "/target", $"缺少 {kind}:{target}。" + (deleted is null ? "" : "删除来源：" + deleted.Description));
            }
            var (from, to) = Interval(obj, path);
            var weight = Read(obj, "weight", path, 1);
            if (weight < 0) throw Error(path + "/weight", "权重必须非负。");
            links.Add(new(key, kind, target, Read(obj, "order", path, 0), weight, Read(obj, "label", path, target),
                from, to, Read(obj, "group", path, ""), Source(path + "/target")));
        }
        var baseValues = Values(Map(input, "base", ""), "/base");
        ExchangeRecipe? recipe = null;
        if (input.ContainsKey("recipe"))
        {
            var spec = Map(input, "recipe", "");
            Fields(spec, "/recipe", "material", "product", "mode");
            string Item(string field)
            {
                string key = Read(spec, field, "/recipe", "");
                if (key != "" && !exists("item", key)) throw Error("/recipe/" + field, $"未找到物品 {key}。");
                return key;
            }
            recipe = new(Item("material"), Item("product"), Read(spec, "mode", "/recipe", "batch"));
            if (recipe.Mode is not ("batch" or "each" or "clip") ||
                recipe.Material != "" && recipe.Material == recipe.Product)
                throw Error("/recipe", "需要 batch、each 或 clip，且原料和产物不能相同。");
            foreach (string key in new[] { "hp", "mp", "silver", "cost", "yield" })
            {
                if (!columns.TryGetValue(key, out var field)) continue;
                if (field.Kind != ConstantKind.Integer || field.Nullable ||
                    field.Default!.Value.Number < 0 ||
                    rows.Any(r => r.Values.TryGetValue(key, out var v) && v!.Value.Number < 0) ||
                    baseValues.TryGetValue(key, out var main) && main!.Value.Number < 0)
                    throw Error("/columns/" + key, "配方数值必须为非负、不可空整数。");
            }
            if (recipe.Material == "" && columns.ContainsKey("cost") ||
                recipe.Product == "" && columns.ContainsKey("yield"))
                throw Error("/recipe", "费用或产出列需要对应物品。");
        }
        RuleFormula? formula = null;
        if (input.ContainsKey("formula"))
        {
            var spec = Map(input, "formula", "");
            Fields(spec, "/formula", "start", "steps");
            string Input(string name, string path)
            {
                if (name is "original" or "current" or "actual" ||
                    name.StartsWith("column:", StringComparison.Ordinal) &&
                    columns.TryGetValue(name[7..], out var column) && column.Kind is ConstantKind.Integer or ConstantKind.Number)
                    return name;
                throw Error(path, $"未知或非数值输入 {name}。");
            }
            var start = Input(Read(spec, "start", "/formula", ""), "/formula/start");
            if (spec["steps"] is not JsonArray { Count: >= 1 and <= 32 } operations)
                throw Error("/formula/steps", "需要 1 至 32 步。");
            var ids = new HashSet<string>(StringComparer.Ordinal) { "start" };
            var steps = new List<FormulaStep>();
            foreach (var raw in operations)
            {
                if (raw is not JsonObject step) throw Error("/formula/steps", "需要步骤对象。");
                var key = Key(Read(step, "id", "/formula/steps", ""), "/formula/steps/id");
                string path = "/formula/steps/@" + key;
                if (!ids.Add(key)) throw Error(path, "步骤键重复。");
                Fields(step, path, "id", "op", "value", "input");
                var op = Read(step, "op", path, "");
                int args = op switch
                {
                    "add" or "sub" or "mul" or "div" or "min" or "max" => 1,
                    "floor" or "ceil" or "trunc" or "round" => 0,
                    _ => throw Error(path, "未知运算。"),
                };
                if (step.Count != 2 + args) throw Error(path, "运算参数不符。");
                double? value = step.ContainsKey("value") ? Read(step, "value", path, 0d) : null;
                if (value is double n && (!double.IsFinite(n) || op == "div" && n == 0))
                    throw Error(path, "非有限常数或除数为零。");
                string? source = step.ContainsKey("input") ? Input(Read(step, "input", path, ""), path) : null;
                steps.Add(new(key, op, value, source));
            }
            formula = new(start, steps.AsReadOnly());
        }
        return new RuleTable(id, tags.ToFrozenSet(StringComparer.Ordinal), columns.ToFrozenDictionary(StringComparer.Ordinal),
            baseValues, rows.OrderByDescending(r => r.Priority).ToList().AsReadOnly(),
            links.OrderBy(l => l.Order).ToList().AsReadOnly(), Source("")) { Recipe = recipe, Formula = formula };
    }
}
