using Game.Core.Affix;
using Game.Core.Definitions;
using Game.Core.Model.Skills;

namespace Game.Core.Battle;

public enum SkillChargePoint { Cast, Hit, Success, EachHit }

// Use the selected skill's own level-adjusted size, not a temporary targeting projection.
public sealed record SkillPowerCost(double Scale, double Exponent = 1, bool MultiplySize = false, int Minimum = 0)
{
    public bool IsValid() => double.IsFinite(Scale) && Scale >= 0 && double.IsFinite(Exponent) &&
        Exponent > 0 && Minimum >= 0;

    internal int Calculate(SkillInstance skill)
    {
        var power = skill.Power;
        if (!IsValid() || !double.IsFinite(power) || power < 0)
            throw new InvalidOperationException($"{skill.Id} 威力费用参数无效。");
        double amount = Math.Pow(power, Exponent) * Scale * (MultiplySize ? skill.ImpactSize : 1);
        if (!double.IsFinite(amount) || amount < 0 || amount > int.MaxValue)
            throw new InvalidOperationException($"{skill.Id} 威力费用超出范围。");
        return Math.Max(Minimum, (int)amount);
    }
}

// Owned by the selected source, even when the action resolves to a different legend.
public sealed record SkillBudget(string Id, string Group, int? BaseCooldown, int Reduction, int CategoryReduction,
    int DecayEvery, int? Limit, string Counter, bool CountFree, RuleTable? MpTable,
    SkillChargePoint ChargeAt = SkillChargePoint.Cast, SkillPowerCost? PowerCost = null)
{
    internal static SkillBudget? For(SkillInstance skill) =>
        skill.Owner.Definition.Rules?.Budgets.GetValueOrDefault(skill.Id);

    public string UsageKey(SkillInstance skill) => Counter.Length > 0
        ? $"skill:shared:{Counter}" : $"skill:source:{skill.SelectionKey}";

    internal int Price(SkillInstance skill, int initial, int current)
    {
        if (MpTable == null) return current;
        var value = MpTable.Calculate(skill.Level, new(initial, current, (double)current - initial)).Value;
        if (value is < 0 or > int.MaxValue)
            throw new InvalidOperationException($"{Id} 消耗超出范围：{value}。");
        return (int)Math.Floor(value);
    }

    private bool Counts(int mp, int rage) => Limit != null && (CountFree || mp > 0 || rage > 0);

    internal bool Exhausted(BattleUnit unit, SkillInstance skill, int mp, int rage) =>
        Counts(mp, rage) && unit.GetAbilityUsageCount(UsageKey(skill)) >= Limit;

    internal void Count(BattleState state, BattleUnit unit, SkillInstance skill, int mp, int rage, HookTiming? timing)
    {
        if (Counts(mp, rage))
            BattleResourceResolver.RecordAbilityUsage(state, unit, timing, UsageKey(skill));
    }

    internal int NextCooldown(SkillInstance skill)
    {
        var delta = Math.Max(0L, (long)(BaseCooldown ?? skill.Cooldown) - Reduction - CategoryReduction);
        return (int)Math.Min(int.MaxValue, skill.CurrentCooldown + delta);
    }

    public void ApplyCooldown(BattleUnit unit, SkillInstance skill) => ApplyCooldown(unit, skill, null);

    internal void ApplyCooldown(BattleUnit unit, SkillInstance skill, List<SkillCooldownChange>? changes,
        BattleState? projection = null)
    {
        if (!ReferenceEquals(unit.Character, skill.Owner) || !ReferenceEquals(For(skill), this))
            throw new InvalidOperationException("冷却来源不属于当前角色或招式。");
        int value = NextCooldown(skill);
        changes?.Add(new(skill.SelectionKey, skill.CurrentCooldown, value));
        if (projection == null) skill.CurrentCooldown = value;
        else projection.ProjectedCooldown = value;
        if (Group.Length == 0 || value == 0) return;
        foreach (var peer in BattleSkillCatalog.CollectSelectableSkills(unit))
        {
            if (peer.Id == skill.Id || peer.Name == skill.Name || For(peer)?.Group != Group) continue;
            int before = projection?.ReadCooldown(unit, peer) ?? peer.CurrentCooldown;
            if (before >= value) continue;
            changes?.Add(new(peer.SelectionKey, before, value));
            if (projection == null) peer.CurrentCooldown = value;
            else projection.ProjectPeerCooldown(peer, value);
        }
    }

    internal static void Recover(SkillInstance skill, long round)
    {
        if (skill.CurrentCooldown <= 0) return;
        var period = For(skill)?.DecayEvery ?? 1;
        if (period > 0 && round % period == 0) skill.CurrentCooldown--;
    }
}
