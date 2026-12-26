using Game.Core.Definitions;

namespace Game.Application;

internal sealed class TableQueries(GameSession session)
{
    private RuleCatalog Catalog => session.ContentRepository.Tables;

    [ExpressionFunction("table_formula")]
    public double Formula(string table, int level, double original, double current, double actual, string step = "")
    {
        var result = Catalog.Get(table).Calculate(level, new(original, current, actual));
        return step.Length == 0 ? result.Value : result.Trace.Single(p => p.Step == step).Value;
    }

    [ExpressionFunction("table_calculable")]
    public bool Calculable(string table, int level, double original, double current, double actual)
    {
        var definition = Catalog.Get(table);
        try { definition.Calculate(level, new(original, current, actual)); return true; }
        catch (InvalidOperationException) { return false; }
    }

    [ExpressionFunction("table_value")]
    public ExpressionValue Value(string table, string field, int level) =>
        Catalog.Get(table).Read(field, level) ?? throw new InvalidOperationException($"空值 {table}/{field}，请先判断 table_null。");

    [ExpressionFunction("table_null")]
    public bool IsNull(string table, string field, int level) => Catalog.Get(table).Read(field, level) is null;

    [ExpressionFunction("table_row")]
    public string Row(string table, int level) => Catalog.Get(table).Row(level)?.Id ?? "";

    [ExpressionFunction("table_count")]
    public int Count(string table, int level, string group = "") => Catalog.Get(table).At(level, group).Count();

    [ExpressionFunction("table_target")]
    public string Target(string table, int level, int index, string group = "") =>
        Catalog.Get(table).At(level, group).ElementAtOrDefault(index)?.Target ?? "";

    [ExpressionFunction("table_tagged")]
    public bool Tagged(string table, string tag) => Catalog.Get(table).Tags.Contains(tag);

    [ExpressionFunction("picked_key")]
    public string PickedKey(IReadOnlyList<ExpressionValue> keys, int index) =>
        (uint)index < (uint)keys.Count ? keys[index].AsString("picked_key") : "";

    [ExpressionFunction("table_links")]
    public bool Links(string table, string kind, string target, int level) =>
        Catalog.Get(table).At(level).Any(link => link.Kind == kind && link.Target == target);
}
