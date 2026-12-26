using Game.Core.Definitions;

namespace Game.Application;

internal sealed class ConstantQueryFunctions(IReadOnlyDictionary<string, GameConstant> constants)
{
    [ExpressionFunction("has_constant")]
    public bool HasConstant(string id) => constants.ContainsKey(id);

    [ExpressionFunction("constant_is_null")]
    public bool IsNull(string id) => constants.TryGetValue(id, out var entry) && entry.Value is null;

    [ExpressionFunction("constant_int")]
    public int Integer(string id, int fallback = 0) =>
        Read(id, ConstantKind.Integer)?.AsInt32(id) ?? fallback;

    [ExpressionFunction("constant_number")]
    public double Number(string id, double fallback = 0) =>
        Read(id, ConstantKind.Number)?.AsNumber(id) ?? fallback;

    [ExpressionFunction("constant_bool")]
    public bool Boolean(string id, bool fallback = false) =>
        Read(id, ConstantKind.Boolean)?.AsBoolean(id) ?? fallback;

    [ExpressionFunction("constant_text")]
    public string Text(string id, string fallback = "") =>
        Read(id, ConstantKind.Text)?.AsString(id) ?? fallback;

    private ExpressionValue? Read(string id, ConstantKind expected)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        if (!constants.TryGetValue(id, out var entry)) return null;
        if (entry.Kind != expected)
            throw new InvalidOperationException($"常量「{id}」声明为 {entry.Kind}，不能按 {expected} 读取。{entry.Source}");
        return entry.Value ?? throw new InvalidOperationException($"常量「{id}」为空，请先判断 constant_is_null。{entry.Source}");
    }
}
