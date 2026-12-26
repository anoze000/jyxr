using System.Collections.Frozen;
using System.Text.Json;
using System.Text.Json.Serialization;
using Game.Core.Definitions;
using Game.Expressions;

namespace Game.Content.Loading;

internal static class ReadingConditionLoader
{
    private sealed record Row(string Id, string[] Contexts, JsonElement When);
    private sealed record Branch(string If, JsonElement Then);
    private sealed record Choice(string If, JsonElement Then, JsonElement Else, Branch[]? Elif = null);
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        AllowDuplicateProperties = false,
        RespectRequiredConstructorParameters = true
    };

    internal static void Bind(IReadOnlyList<ModContentInput> inputs, InMemoryContentRepository repository)
    {
        var sources = inputs.Where(i => i.ConditionSource != null)
            .ToDictionary(i => i.ModId, i => i.ConditionSource!, StringComparer.Ordinal);
        repository.ConditionSources = sources;
        foreach (var (owner, package) in sources)
        foreach (var entry in package.Memories)
        foreach (var actor in entry.Actors ?? [])
            if (!repository.TryGetCharacter(actor.Character, out _))
                throw new ContentLoadException($"{owner}:{entry.Key} 持久身份 {actor.Identity} 引用未知人物定义 {actor.Character}。");
        var entries = new Dictionary<string, ReadingCondition>(StringComparer.Ordinal);
        foreach (var input in inputs)
        {
            var file = Path.Combine(input.DataDirectoryPath, "conditions.json");
            if (!File.Exists(file)) continue;
            var at = $"{input.ModId}/{file}";
            if (input.ConditionSource is not { Required: true } source)
                throw new ContentLoadException($"{at} 需要本包必选 ui.conditions 1.0。");
            try
            {
                var rows = JsonSerializer.Deserialize<Row[]>(File.ReadAllText(file), Options)
                    ?? throw new FormatException("必须为数组。");
                for (int i = 0; i < rows.Length; i++)
                {
                    at = $"{input.ModId}/data/conditions.json[{i}]";
                    var row = rows[i] ?? throw new FormatException("空项。");
                    if (string.IsNullOrEmpty(row.Id) || row.Id.Split('.').Any(part => part.Length == 0 ||
                        part.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('_' or '-'))))
                        throw new FormatException($"条件 id 无效：{row.Id}。");
                    var key = input.ModId + ":" + row.Id;
                    at += $" {key}";
                    var contexts = Contexts(row.Contexts);
                    var compiler = new Compiler(input, source, contexts, repository);
                    if (!entries.TryAdd(key, compiler.Compile(key, row.When, at + ".when")))
                        throw new FormatException("同包条件重复。");
                }
            }
            catch (Exception e) when (e is FormatException or JsonException or ArgumentException or ExpressionException or IOException)
            {
                throw new ContentLoadException($"{at} {(e as JsonException)?.Path}：{e.Message}", e);
            }
        }
        ValidateReferences(entries);
        repository.ReadingConditions = entries.Count == 0 ? ReadingConditionCatalog.Empty : new(entries.Values);
    }

    internal static HashSet<ReadingContext> Contexts(string[] names)
    {
        var contexts = new HashSet<ReadingContext>();
        foreach (var name in names ?? [])
        {
            var context = name switch
            {
                "title" => ReadingContext.Title,
                "game" => ReadingContext.Game,
                "history" => ReadingContext.History,
                _ => throw new FormatException($"未知 contexts：{name}。")
            };
            if (!contexts.Add(context)) throw new FormatException($"重复 contexts：{name}。");
        }
        if (contexts.Count == 0) throw new FormatException("contexts 不能为空。");
        return contexts;
    }

    internal static void ValidateStoryCall(InMemoryContentRepository repository, string script, string id, CallExpressionSyntax call)
    {
        var mod = script.Split('/')[0];
        var at = $"{script}「{id}」condition";
        if (!repository.ConditionSources.TryGetValue(mod, out var source) || !source.Required)
            throw new ContentLoadException($"{at} 需要本包必选 ui.conditions。");
        if (call.Arguments is not [LiteralExpressionSyntax { Value.Kind: ExpressionValueKind.Text } literal])
            throw new ContentLoadException($"{at} 需要一个固定的 包名:条件键。");
        var key = literal.Value.Text!;
        if (!source.CanRead(mod, key.Split(':')[0]) ||
            !repository.ReadingConditions.Entries.TryGetValue(key, out var condition) ||
            !condition.Contexts.Contains(ReadingContext.Game))
            throw new ContentLoadException($"{at} 条件 {key} 未声明、缺少直接依赖或不适用于 game。");
    }

    internal static string ValidateMemory(InMemoryContentRepository repository, string mod,
        CallExpressionSyntax call, string at)
    {
        if (!repository.ConditionSources.TryGetValue(mod, out var source) || !source.ReadsMemories)
            throw new ContentLoadException($"{at} 需要本包必选 story.memories。");
        if (call.Arguments is not [LiteralExpressionSyntax { Value.Kind: ExpressionValueKind.Text } literal, var target] ||
            target is LiteralExpressionSyntax actor && (actor.Value.Kind != ExpressionValueKind.Text || string.IsNullOrWhiteSpace(actor.Value.Text)))
            throw new ContentLoadException($"{at} 需要固定的 包名:事件键 及人物实例键。");
        var key = literal.Value.Text!;
        var owner = key.Split(':')[0];
        if (!repository.ConditionSources.TryGetValue(owner, out var package) || !package.ReadsMemories ||
            !(call.Name == "npc_remembers" ? source.CanRead(mod, owner) : mod == owner) ||
            !package.Memories.Any(row => key == owner + ":" + row.Key))
            throw new ContentLoadException($"{at} 经历 {key} 未声明、缺少直接依赖或无权写入。");
        return key;
    }

    private static void ValidateReferences(Dictionary<string, ReadingCondition> entries)
    {
        var heights = new Dictionary<string, int>(StringComparer.Ordinal);
        var path = new List<string>();
        foreach (var row in entries.Values) Visit(row);

        int Visit(ReadingCondition row)
        {
            if (heights.TryGetValue(row.Key, out var known)) return known;
            if (path.Contains(row.Key))
                throw new ContentLoadException($"{row.Expression.SourceName} 条件循环：{string.Join(" → ", path)} → {row.Key}。");
            if (path.Count >= 64) throw new ContentLoadException($"{row.Key} 条件嵌套超过 64 层。");
            path.Add(row.Key);
            int height = 1;
            foreach (var link in row.Bindings.Values.Where(b => b.Source == ReadingSource.Condition))
            {
                if (!entries.TryGetValue(link.Key, out var target) || !row.Contexts.IsSubsetOf(target.Contexts))
                    throw new ContentLoadException($"{row.Expression.SourceName} 引用 {link.Key} 未声明或上下文不兼容。");
                height = Math.Max(height, 1 + Visit(target));
            }
            if (height > 64) throw new ContentLoadException($"{row.Key} 条件嵌套超过 64 层。");
            path.RemoveAt(path.Count - 1);
            return heights[row.Key] = height;
        }
    }

    // Lower typed reads into private symbols so the common analyzer checks both sides of
    // every branch. At runtime the evaluator can still skip the unused reads.
    internal sealed class Compiler(ModContentInput input, ReadingConditionSource source,
        IReadOnlySet<ReadingContext> contexts, InMemoryContentRepository repository)
    {
        private readonly ExpressionParser _parser = new();
        private readonly Dictionary<string, ReadingBinding> _symbols = new(StringComparer.Ordinal);
        private readonly Dictionary<(ReadingSource, string), ExpressionValueKind> _types = new();
        private bool GameOnly => contexts.SetEquals([ReadingContext.Game]);
        private bool History => contexts.Contains(ReadingContext.History);

        internal ReadingCondition Compile(string key, JsonElement value, string at)
        {
            var root = Parse(value, at);
            return new(key, contexts.ToFrozenSet(), new(value.GetRawText(), at, root),
                _symbols.ToFrozenDictionary(StringComparer.Ordinal));
        }

        // Templates share the exact same typed, read-only bindings as conditions.
        // They accept a single field, not commands or general script expressions.
        internal ReadingBinding Field(string expression, string at)
        {
            if (string.IsNullOrWhiteSpace(expression)) throw new FormatException($"{at} 缺少读取字段。");
            var syntax = _parser.ParseExpression(expression, at).Root;
            if (syntax is not (IdentifierExpressionSyntax or CallExpressionSyntax) ||
                BindReads(syntax, at) is not IdentifierExpressionSyntax symbol ||
                _symbols[symbol.Name] is not { Exists: false } field || field.Source == ReadingSource.Condition)
                throw new FormatException($"{at} 需要单个只读变量。");
            return field;
        }

        private ExpressionSyntax Parse(JsonElement value, string at)
        {
            if (value.ValueKind is JsonValueKind.True or JsonValueKind.False)
                return new LiteralExpressionSyntax(ExpressionValue.FromBoolean(value.GetBoolean()));
            if (value.ValueKind == JsonValueKind.String) return Boolean(value.GetString()!, at);
            if (value.ValueKind != JsonValueKind.Object)
                throw new FormatException($"{at} 需要布尔表达式或完整 if/then/elif/else。");
            var choice = value.Deserialize<Choice>(Options)!;
            var result = Parse(choice.Else, at + ".else");
            var branches = choice.Elif ?? [];
            if (branches.Length > 64) throw new FormatException($"{at} elif 过多。");
            for (int i = branches.Length - 1; i >= 0; i--)
            {
                var branch = branches[i] ?? throw new FormatException($"{at}.elif[{i}] 为空。");
                var field = $"{at}.elif[{i}]";
                result = new ConditionalExpressionSyntax(Boolean(branch.If, field + ".if"),
                    Parse(branch.Then, field + ".then"), result);
            }
            return new ConditionalExpressionSyntax(Boolean(choice.If, at + ".if"),
                Parse(choice.Then, at + ".then"), result);
        }

        private ExpressionSyntax Boolean(string expression, string at)
        {
            if (string.IsNullOrWhiteSpace(expression)) throw new FormatException($"{at} 缺少条件。");
            var root = BindReads(_parser.ParseExpression(expression, at).Root, at);
            var types = _symbols.ToDictionary(pair => pair.Key, pair => pair.Value.Kind, StringComparer.Ordinal);
            var errors = new ExpressionAnalyzer().Analyze(root, ReadingConditionCatalog.Functions, types, ExpressionValueKind.Boolean);
            if (errors.Count > 0) throw new FormatException($"{at} 第 {errors[0].Span.Column} 列：{errors[0].Message}");
            return root;
        }

        private ExpressionSyntax BindReads(ExpressionSyntax node, string at)
        {
            ExpressionSyntax Bind(ExpressionSyntax part) => BindReads(part, at);
            switch (node)
            {
                case LiteralExpressionSyntax: return node;
                case UnaryExpressionSyntax u: return u with { Operand = Bind(u.Operand) };
                case BinaryExpressionSyntax b: return b with { Left = Bind(b.Left), Right = Bind(b.Right) };
                case ConditionalExpressionSyntax c:
                    return c with { Condition = Bind(c.Condition), WhenTrue = Bind(c.WhenTrue), WhenFalse = Bind(c.WhenFalse) };
                case ListExpressionSyntax list: return list with { Items = list.Items.Select(Bind).ToArray() };
                case CallExpressionSyntax { Name: "floor" } math: return math with { Arguments = math.Arguments.Select(Bind).ToArray() };
                case CallExpressionSyntax { Name: "related" } link when GameOnly:
                    if (!input.EnableContext || link.Arguments.Count != 3 ||
                        link.Arguments.Any(a => a is not LiteralExpressionSyntax { Value.Kind: ExpressionValueKind.Text } text ||
                            string.IsNullOrWhiteSpace(text.Value.Text) || text.Value.Text.Trim() != text.Value.Text))
                        throw new FormatException($"{at} related 需要必选 rules.context 和三个固定文本键。");
                    var keys = link.Arguments.Cast<LiteralExpressionSyntax>().Select(a => a.Value.Text!).ToArray();
                    return Symbol(new ReadingBinding(ReadingSource.Relation, JsonSerializer.Serialize(keys), ExpressionValueKind.Boolean)
                        { Relation = (keys[0], keys[1], keys[2]) }, link.Span);
                case CallExpressionSyntax { Name: "npc_remembers" } memory when GameOnly:
                    var eventKey = ValidateMemory(repository, input.ModId, memory, at);
                    var target = memory.Arguments[1];
                    ReadingSource? from = null;
                    string actor;
                    if (target is LiteralExpressionSyntax literal) actor = literal.Value.Text!;
                    else if (target is CallExpressionSyntax { Name: "input_text" or "story_text" } &&
                             Bind(target) is IdentifierExpressionSyntax name)
                    {
                        var field = _symbols[name.Name];
                        from = field.Source;
                        actor = field.Key;
                    }
                    else throw new FormatException($"{at} 实例键须用固定文本、input_text 或 story_text。");
                    return Symbol(new ReadingBinding(ReadingSource.Memory, $"{eventKey}:{from}:{actor}", ExpressionValueKind.Boolean)
                        { Memory = (eventKey, actor, from) }, memory.Span);
                case CallExpressionSyntax call:
                    if (call.Arguments is not [LiteralExpressionSyntax { Value.Kind: ExpressionValueKind.Text } arg] ||
                        string.IsNullOrWhiteSpace(arg.Value.Text))
                        throw new FormatException($"{at} 不允许 {call.Name} 或缺少固定文本键。");
                    string key = arg.Value.Text;
                    if (!History && call.Name is "has_constant" or "constant_is_null" or "constant")
                    {
                        if (!input.EnableConstants) throw new FormatException($"{at} 常量 {key} 需要本包必选 data.constants。");
                        var known = repository.Constants.TryGetValue(key, out var constant);
                        if (call.Name != "constant")
                            return new LiteralExpressionSyntax(ExpressionValue.FromBoolean(
                                call.Name == "has_constant" ? known : known && constant!.Value == null), call.Span);
                        if (!known) throw new FormatException($"{at} 常量 {key} 未声明。");
                        var valueKind = constant!.Kind switch
                        {
                            ConstantKind.Boolean => ExpressionValueKind.Boolean,
                            ConstantKind.Text => ExpressionValueKind.Text,
                            _ => ExpressionValueKind.Number
                        };
                        return Symbol(new(ReadingSource.Constant, key, valueKind), call.Span);
                    }
                    return Symbol(Read(call.Name, key, at), call.Span);
                case IdentifierExpressionSyntax identifier:
                    var kind = identifier.Name switch
                    {
                        "is_title" or "is_game" or "is_history" => ExpressionValueKind.Boolean,
                        "typewriter" or "auto_save" when !History => ExpressionValueKind.Boolean,
                        "yuanbao" when !History => ExpressionValueKind.Number,
                        "difficulty" or "sect" or "current_map" or "current_time_slot" when GameOnly => ExpressionValueKind.Text,
                        "silver" or "round" or "morality" or "rank" or "elapsed_days" or "friend_count" when GameOnly => ExpressionValueKind.Number,
                        _ => throw new FormatException($"{at} 变量 {identifier.Name} 未声明或上下文不可用。")
                    };
                    return Symbol(new(ReadingSource.BuiltIn, identifier.Name, kind), identifier.Span);
                default: throw new FormatException($"{at} 不支持的表达式。");
            }
        }

        private IdentifierExpressionSyntax Symbol(ReadingBinding binding, SourceSpan span)
        {
            if (!binding.Exists)
            {
                var slot = (binding.Source, binding.Key);
                if (_types.TryGetValue(slot, out var type) && type != binding.Kind)
                    throw new FormatException($"{binding.Key} 输入类型冲突。");
                _types[slot] = binding.Kind;
            }
            string name = "__read" + _symbols.Count;
            _symbols.Add(name, binding);
            return new IdentifierExpressionSyntax(name, span);
        }

        private ReadingBinding Read(string name, string key, string at)
        {
            var owner = key.Split(':')[0];
            var boolean = ExpressionValueKind.Boolean;
            switch (name)
            {
                case "condition":
                    if (!source.CanRead(input.ModId, owner)) throw new FormatException($"{at} 缺少对 {owner} 的直接依赖。");
                    return new(ReadingSource.Condition, key, boolean);
                case "state_get" or "has_state" when !History:
                    if (!source.CanRead(input.ModId, owner) ||
                        !repository.ConditionSources.TryGetValue(owner, out var package) ||
                        !package.States.TryGetValue(key, out var state))
                        throw new FormatException($"{at} 状态 {key} 未声明或缺少直接依赖。");
                    if (!GameOnly && state.Scope is not ("profile" or "preference" or "session"))
                        throw new FormatException($"{at} 标题不能读取 {state.Scope} 状态 {key}。");
                    return new(ReadingSource.State, key, name == "has_state" ? boolean : state.Kind, name == "has_state");
                case "story_completed" when GameOnly:
                    if (!repository.TryGetStorySegment(key, out _)) throw new FormatException($"{at} 未知剧情 {key}。");
                    return new(ReadingSource.Completed, key, boolean);
                case "in_team" when GameOnly:
                    if (!repository.TryGetCharacter(key, out _)) throw new FormatException($"{at} 未知人物 {key}。");
                    return new(ReadingSource.InTeam, key, boolean);
                case "item_count" when GameOnly:
                    if (!repository.TryGetItem(key, out _)) throw new FormatException($"{at} 未知物品 {key}。");
                    return new(ReadingSource.ItemCount, key, ExpressionValueKind.Number);
                case "has_input": return new(ReadingSource.Input, key, boolean, true);
                case "input_bool": return new(ReadingSource.Input, key, boolean);
                case "input_number": return new(ReadingSource.Input, key, ExpressionValueKind.Number);
                case "input_text": return new(ReadingSource.Input, key, ExpressionValueKind.Text);
                case "has_var" or "story_number" or "story_bool" or "story_text" when GameOnly:
                    ExpressionSymbol.Validate(key);
                    return new(ReadingSource.Story, key, name switch
                    {
                        "story_number" => ExpressionValueKind.Number,
                        "story_text" => ExpressionValueKind.Text,
                        _ => boolean
                    }, name == "has_var");
                default: throw new FormatException($"{at} 函数 {name} 不在当前上下文的只读白名单中。");
            }
        }
    }
}
