using System.Text.Json;
using System.Text.Json.Serialization;
using Game.Core.Definitions;
using Game.Core.Model;
using Game.Expressions;

namespace Game.Content.Loading;

internal static class EncounterLoader
{
    private sealed record Row(string Id, string Fallback, EncounterCandidate[] Candidates);
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        AllowDuplicateProperties = false,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        RespectRequiredConstructorParameters = true
    };

    internal static void Bind(IReadOnlyList<ModContentInput> inputs, InMemoryContentRepository repository)
    {
        var pools = new Dictionary<string, EncounterPool>(StringComparer.Ordinal);
        foreach (var input in inputs)
        {
            string owner = input.ModId;
            var file = Path.Combine(input.DataDirectoryPath, "encounters.json");
            if (!File.Exists(file)) continue;
            var at = $"{owner}/data/encounters.json";
            if (input.ConditionSource is not { Encounters: true } source)
                throw new ContentLoadException($"{at} 需要本包必选 story.encounters 1.0。");
            try
            {
                var rows = JsonSerializer.Deserialize<Row[]>(File.ReadAllText(file), Options);
                if (rows is not { Length: >= 1 and <= 256 })
                    throw new FormatException("每包须有 1 至 256 个池。");
                for (var i = 0; i < rows.Length; i++)
                {
                    at = $"{owner}/data/encounters.json[{i}]";
                    var row = rows[i];
                    if (row == null || !EncounterCatalog.ValidKey(row.Id) || !EncounterCatalog.ValidKey(row.Fallback) ||
                        row.Candidates is not { Length: <= 256 })
                        throw new FormatException("须有有效池键、回退键及不超过 256 项的候选数组。");
                    var key = owner + ":" + row.Id;
                    var ids = new HashSet<string>(StringComparer.Ordinal) { row.Fallback };
                    long total = 0;
                    foreach (var c in row.Candidates)
                    {
                        if (c == null || !EncounterCatalog.ValidKey(c.Id) || !ids.Add(c.Id) || c.Weight < 0 ||
                            c.CooldownSlots < 0 || c.Limit is <= 0 || (total += c.Weight) > int.MaxValue)
                            throw new FormatException($"{key} 的候选 {c?.Id} 键无效、重复或权重、冷却、限次越界。");
                        if (c.When != null && (!source.Required || !source.CanRead(owner, c.When.Split(':')[0]) ||
                            !repository.ReadingConditions.Entries.TryGetValue(c.When, out var condition) ||
                            !condition.Contexts.Contains(ReadingContext.Game)))
                            throw new FormatException($"{key}/{c.Id} 的条件 {c.When} 需要 ui.conditions、直接依赖及 game 上下文。");
                    }
                    if (!pools.TryAdd(key, new(key, row.Fallback, Array.AsReadOnly(row.Candidates))))
                        throw new FormatException($"重复见闻池 {key}。");
                }
            }
            catch (Exception ex) when (ex is JsonException or IOException or FormatException)
            {
                throw new ContentLoadException($"{at}：{ex.Message}", ex);
            }
        }
        repository.Encounters = new(pools.Values, inputs.Select(i => i.ModId));
    }

    internal static void ValidateCall(InMemoryContentRepository repository, string mod, CallExpressionSyntax call, string at)
    {
        var read = call.Name is "encounter_result" or "encounter_count";
        var args = call.Arguments;
        if (!repository.ConditionSources.TryGetValue(mod, out var source) || !source.Encounters ||
            args.Count != (read ? 2 : 3) || args[0] is not LiteralExpressionSyntax { Value.Kind: ExpressionValueKind.Text } id ||
            !repository.Encounters.Entries.TryGetValue(id.Value.Text!, out var pool) ||
            !(read ? source.CanRead(mod, pool.Key.Split(':')[0]) : pool.Key.StartsWith(mod + ":", StringComparison.Ordinal)))
            throw new ContentLoadException($"{at} 需要必选 story.encounters，正确参数和有权访问的固定池键。");
        if (call.Name == "encounter_count")
        {
            if (args[1] is not LiteralExpressionSyntax candidate || !pool.Candidates.Any(c => candidate.Value.Text == c.Id))
                throw new ContentLoadException($"{at} 需要池内的候选键。");
            return;
        }
        if (args[1] is not IdentifierExpressionSyntax &&
            (args[1] is not LiteralExpressionSyntax literal || !EncounterLedger.ValidTrigger(literal.Value.Text)))
            throw new ContentLoadException($"{at} 触发编号应为非空文本或已保存的文本变量。");
        if (read) return;
        if (args[2] is not LiteralExpressionSyntax { Value.Kind: ExpressionValueKind.Text } result)
            throw new ContentLoadException($"{at} 结果名须为固定文本。");
        try { ExpressionSymbol.Validate(result.Value.Text!); }
        catch (ArgumentException ex) { throw new ContentLoadException($"{at}：{ex.Message}", ex); }
    }
}
