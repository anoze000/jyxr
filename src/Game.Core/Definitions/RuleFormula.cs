namespace Game.Core.Definitions;

public readonly record struct RuleValues(double Original, double Current, double Actual);
public sealed record FormulaStep(string Id, string Op, double? Constant, string? Input);
public sealed record FormulaResult(double Value, IReadOnlyList<(string Step, double Value)> Trace);

public sealed record RuleFormula(string Start, IReadOnlyList<FormulaStep> Steps)
{
    internal static double Apply(string op, double x, double y, Func<string, Exception> error) =>
        op switch
        {
            "add" => x + y,
            "sub" => x - y,
            "mul" => x * y,
            "div" => y == 0 ? throw error("除数为零") : x / y,
            "min" => Math.Min(x, y),
            "max" => Math.Max(x, y),
            "trunc" => Math.Truncate(x),
            "floor" => Math.Floor(x),
            "ceil" => Math.Ceiling(x),
            "round" => Math.Round(x, MidpointRounding.AwayFromZero),
            _ => throw error("未知运算"),
        };

    public FormulaResult Evaluate(RuleTable table, int level, RuleValues values)
    {
        double Read(string input) => input switch
        {
            "original" => values.Original,
            "current" => values.Current,
            "actual" => values.Actual,
            _ when input.StartsWith("column:", StringComparison.Ordinal) =>
                table.Read(input[7..], level)?.AsNumber(input) ?? throw Error(input, "缺输入"),
            _ => throw Error(input, "未声明输入"),
        };
        InvalidOperationException Error(string where, string why) =>
            new($"ruleTable:{table.Id}/formula/{where}：{why}。{table.Source}");
        double Finite(double n, string id) => double.IsFinite(n) ? n : throw Error(id, "数值非有限");
        double x = Finite(Read(Start), Start);
        var trace = new List<(string, double)>(Steps.Count + 1) { ("start", x) };
        foreach (var step in Steps)
        {
            double y = Finite(step.Constant ?? (step.Input == null ? 0 : Read(step.Input)), step.Id);
            x = Finite(Apply(step.Op, x, y, reason => Error(step.Id, reason)), step.Id);
            trace.Add((step.Id, x));
        }
        return new(x, trace.AsReadOnly());
    }
}
