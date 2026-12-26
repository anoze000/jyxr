using Game.Expressions;

namespace Game.Content.Loading;

public sealed partial class JsonContentLoader
{
    private static void ValidateTableCall(CallExpressionSyntax call, CallSite entry,
        InMemoryContentRepository repository)
    {
        if (call.Name == "picked_key")
        {
            if (repository.TableReaders?.Contains(entry.ScriptId.Split('/')[0]) != true || call.Arguments.Count != 2)
                throw new ContentLoadException($"{entry}：picked_key 需要 data.tables 和两个参数。");
            return;
        }
        var (min, max) = call.Name switch
        {
            "table_value" or "table_null" => (3, 3),
            "table_row" or "table_tagged" => (2, 2),
            "table_count" => (2, 3),
            "flow_exchange" => (5, 10),
            "table_pick" => (4, 8),
            "table_exchange" or "table_formula" => (5, 6),
            "table_calculable" => (5, 5),
            "table_target" => (3, 4),
            "table_links" => (4, 4),
            _ => (0, 0),
        };
        if (min == 0) return;
        var location = $"{entry.ScriptId} 段「{entry.Id}」{call.Name}";
        if (repository.TableReaders?.Contains(entry.ScriptId.Split('/')[0]) != true)
            throw new ContentLoadException($"{location}：所属包须必选 data.tables。");
        var args = call.Arguments;
        if (args.Count < min || args.Count > max) throw new ContentLoadException($"{location}：参数数量不符。");
        if (call.Name == "table_pick" && args[2] is LiteralExpressionSyntax scope &&
            scope.Value.Text is not ("links" or "bag" or "members" or "followers" or "reserves" or "active" or "all" or "recall"))
            throw new ContentLoadException($"{location}：未知候选来源 {scope.Value}。");
        if (args[0] is not LiteralExpressionSyntax literal) return;
        if (literal.Value.Text is not { } key || !repository.Tables.Tables.TryGetValue(key, out var table))
            throw new ContentLoadException($"{location}：未声明分级表 {literal.Value}。");
        if (call.Name is "table_formula" or "table_calculable")
        {
            if (table.Formula == null) throw new ContentLoadException($"{location}：{key} 未声明公式。");
            if (args.Count == 6 && args[5] is LiteralExpressionSyntax step &&
                step.Value.Text is not ("" or "start") && !table.Formula.Steps.Any(s => s.Id == step.Value.Text))
                throw new ContentLoadException($"{location}：{key} 未声明步骤 {step.Value}。");
        }
        if (call.Name is "table_exchange" or "flow_exchange" && table.Recipe == null)
            throw new ContentLoadException($"{location}：{key} 未声明配方。");
        if (call.Name is "table_value" or "table_null" && args[1] is LiteralExpressionSyntax field &&
            (field.Value.Text is not { } name || !table.Fields.ContainsKey(name)))
            throw new ContentLoadException($"{location}：{key} 未声明列 {field.Value}。{table.Source}");
    }
}
