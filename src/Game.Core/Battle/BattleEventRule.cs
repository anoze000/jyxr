using System.Text.Json;
using Game.Expressions;

namespace Game.Core.Battle;

public sealed record BattleStateField(string Scope, string Type, bool Writable);

public sealed record BattleStateOperand(string Key, string Op, JsonElement Value)
{
    internal ExpressionValue Literal() => Value.ValueKind switch
    {
        JsonValueKind.Number => ExpressionValue.FromNumber(Value.GetDouble()),
        JsonValueKind.String => ExpressionValue.FromString(Value.GetString()!),
        JsonValueKind.True or JsonValueKind.False => ExpressionValue.FromBoolean(Value.GetBoolean()),
        _ => throw new InvalidDataException($"战斗状态 {Key} 需要标量值。"),
    };

    internal ExpressionValue Result(ExpressionValue before)
    {
        var operand = Literal();
        return Op == "add" ? ExpressionValue.FromNumber(before.AsNumber(Key) + operand.Number) : operand;
    }

    internal bool Matches(ExpressionValue current)
    {
        var literal = Literal();
        return Op switch
        {
            "eq" => current == literal,
            "ne" => current != literal,
            "lt" => current.AsNumber(Key) < literal.Number,
            "le" => current.AsNumber(Key) <= literal.Number,
            "gt" => current.AsNumber(Key) > literal.Number,
            "ge" => current.AsNumber(Key) >= literal.Number,
            _ => throw new InvalidDataException($"战斗状态 {Key} 比较操作无效。"),
        };
    }

    internal void Validate(IReadOnlyDictionary<string, BattleStateField>? fields, string owner, bool write)
    {
        if (string.IsNullOrWhiteSpace(Key) || fields?.GetValueOrDefault(Key) is not { } field ||
            field.Scope is not ("battle" or "action" or "hit") || write && !field.Writable)
            throw new InvalidDataException($"{owner}：战斗状态 {Key} 未在本包声明或权限不符。");
        bool numeric = field.Type is "number" or "int";
        bool typeOk = field.Type switch
        {
            "int" => Value.ValueKind == JsonValueKind.Number && Value.TryGetInt32(out _),
            "number" => Value.ValueKind == JsonValueKind.Number && double.IsFinite(Value.GetDouble()),
            "text" => Value.ValueKind == JsonValueKind.String,
            "bool" => Value.ValueKind is JsonValueKind.True or JsonValueKind.False,
            _ => false,
        };
        bool opOk = write ? Op == "set" || numeric && Op == "add"
            : Op is "eq" or "ne" || numeric && Op is "lt" or "le" or "gt" or "ge";
        if (!typeOk || !opOk) throw new InvalidDataException($"{owner}：战斗状态 {Key}/{field.Type} 的 {Op} 操作或值无效。");
    }
}

public sealed record BattleEventRule(string Once = "source", bool LearnedOnly = false, string? UnlessBuff = null,
    BattleStateOperand? Test = null, BattleStateOperand? Write = null, BattleChainRule? Chain = null)
{
    public void ValidateFields(IReadOnlyDictionary<string, BattleStateField>? fields, string owner)
    {
        Test?.Validate(fields, owner, false);
        Write?.Validate(fields, owner, true);
    }
}

// Only a live battle lease may access a session. The engine never receives slot,
// profile or preference storage, nor the ability to replace a session.
public interface IBattleEventWindows : IBattleRuleWindows
{
    bool IsCurrent { get; }
    bool TryRead(string key, bool requireWriter, out ExpressionValue value);
    bool CanWrite(string key, ExpressionValue value);
    void Write(string key, ExpressionValue value);
}

public sealed record BattleWindowDraw(double Chance, double Sample)
{
    public double? LowerBound { get; init; }
}
public sealed record BattleBranchDecision(long Actual, int Minimum, string Outcome, IReadOnlyList<string> Recipients);
public sealed record BattleWindowDecision(long Event, long? Action, long? Hit, long? ParentHit,
    int Priority, string? Source, string? Target, IReadOnlyList<BattleWindowDraw> Draws)
{
    public BattleChainDecision? Chain { get; init; }
    public BattleBranchDecision? Branch { get; init; }
}
