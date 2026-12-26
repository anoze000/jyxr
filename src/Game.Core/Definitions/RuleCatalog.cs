using System.Collections.Frozen;
using Game.Expressions;

namespace Game.Core.Definitions;

public sealed record RuleField(ConstantKind Kind, bool Nullable, bool InheritZero,
    ExpressionValue? Default, double? Min, double? Max);

public sealed record RuleTier(string Id, int From, int To, int Priority,
    IReadOnlyDictionary<string, ExpressionValue?> Values);

public sealed record RuleLink(string Id, string Kind, string Target, int Order, int Weight, string Label,
    int From, int To, string Group, string Source);

public sealed record ExchangeRecipe(string Material, string Product, string Mode);

public sealed record RuleTable(string Id, IReadOnlySet<string> Tags, IReadOnlyDictionary<string, RuleField> Fields,
    IReadOnlyDictionary<string, ExpressionValue?> Base, IReadOnlyList<RuleTier> Rows,
    IReadOnlyList<RuleLink> Links, string Source)
{
    public RuleFormula? Formula { get; init; }

    public FormulaResult Calculate(int level, RuleValues values) =>
        (Formula ?? throw new InvalidOperationException($"{Id} 未声明公式。")).Evaluate(this, level, values);

    public ExchangeRecipe? Recipe { get; init; }

    public RuleTier? Row(int level) => Rows.FirstOrDefault(row => row.From <= level && level <= row.To);

    public ExpressionValue? Read(string field, int level)
    {
        if (!Fields.TryGetValue(field, out var column))
            throw new InvalidOperationException($"ruleTable:{Id} 未声明列 {field}。{Source}");
        if (Row(level) is { } row && row.Values.TryGetValue(field, out var value) &&
            !(column.InheritZero && value is { Kind: ExpressionValueKind.Number, Number: 0 }))
            return value;
        return Base.TryGetValue(field, out var main) ? main : column.Default;
    }

    public IEnumerable<RuleLink> At(int level, string group = "") =>
        Links.Where(link => level >= link.From && level <= link.To && (group.Length == 0 || group == link.Group));
}

public sealed class RuleCatalog
{
    public static RuleCatalog Empty { get; } = new([]);
    private readonly ILookup<(string Kind, string Target), (string Table, RuleLink Link)> _references;
    private readonly ILookup<string, string> _tags;
    public IReadOnlyDictionary<string, RuleTable> Tables { get; }

    public RuleCatalog(IEnumerable<RuleTable> tables)
    {
        var ordered = tables.OrderBy(t => t.Id, StringComparer.Ordinal).ToArray();
        Tables = ordered.ToFrozenDictionary(t => t.Id, StringComparer.Ordinal);
        _references = ordered.SelectMany(t => t.Links.Select(link => (Table: t.Id, Link: link)))
            .ToLookup(pair => (pair.Link.Kind, pair.Link.Target));
        _tags = ordered.SelectMany(t => t.Tags.Select(tag => (tag, t.Id)))
            .ToLookup(entry => entry.tag, entry => entry.Id, StringComparer.Ordinal);
    }

    public RuleTable Get(string id) => Tables.TryGetValue(id, out var table) ? table :
        throw new InvalidOperationException($"未声明分级表 {id}。");
    public IEnumerable<string> Tagged(string tag) => _tags[tag];
    public IEnumerable<(string Table, RuleLink Link)> References(string kind, string target) =>
        _references[(kind, target)];
}
