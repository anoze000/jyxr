using Game.Core.Affix;
using Game.Core.Battle;

namespace Game.Core.Model.Character;

public sealed record StatContribution(string Rule, string Source, double Before, double After,
    IReadOnlyList<(string Step, double Value)> Steps)
{
    public double Delta => After - Before;
}

public sealed record StatReport(int Base, double Effective, IReadOnlyList<StatContribution> Contributions);

public sealed partial class CharacterInstance
{
    public StatReport ExplainStat(StatType stat) => ExplainStat(stat, Projection.Affixes, null);

    internal StatReport ExplainStat(StatType stat, AffixProjection projection, BattleUnit? unit)
    {
        var changes = new List<StatContribution>();
        return new(GetBaseStat(stat), ProjectStat(stat, projection, unit, changes), changes.AsReadOnly());
    }

    internal double ProjectStat(StatType stat, AffixProjection projection, BattleUnit? unit,
        List<StatContribution>? changes)
    {
        int original = GetBaseStat(stat);
        double current = GetBucket(projection.StatModifierBuckets, stat).Evaluate(original);
        if (changes != null && current != original)
            changes.Add(new("affixes", Id, original, current, []));
        if (Definition.Rules is not { } rules) return unit?.WithBattleLimit(stat, current, changes) ?? current;
        foreach (var rule in rules.Stats[stat])
        {
            if (rule.BattleOnly && unit == null) continue;
            var source = rule.Source.Match(this, unit);
            if (source == null) continue;
            var result = rule.Table.Calculate(Level, new(original, current, current - original));
            if (result.Value is < int.MinValue or > int.MaxValue ||
                stat == StatType.MaxHp && result.Value < 1 || stat == StatType.MaxMp && result.Value < 0)
                throw new InvalidOperationException($"{rule.Id} 的 {stat} 结果越界：{result.Value}。");
            changes?.Add(new(rule.Id, source, current, result.Value, result.Trace));
            current = result.Value;
        }
        return unit?.WithBattleLimit(stat, current, changes) ?? current;
    }
}
