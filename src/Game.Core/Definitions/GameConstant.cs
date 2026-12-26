using Game.Expressions;

namespace Game.Core.Definitions;

public enum ConstantKind { Integer, Number, Boolean, Text }

public sealed record GameConstant(ConstantKind Kind, ExpressionValue? Value, string Source, bool UsedDefault);
