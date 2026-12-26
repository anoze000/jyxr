using Game.Core.Affix;

namespace Game.Core.Battle;

internal static class DamageRouting
{
    internal static (long, IReadOnlyList<BattleUnit>) Route(BattleHookContext context, RouteDamageEffect rule)
    {
        var owner = context.Unit;
        var before = context.DamageAmount!.Value;
        if (before < Math.Floor(owner.MaxHp * rule.Threshold)) return (0, []);
        bool Eligible(BattleUnit ally) => ally != owner && ally.IsAlive && ally.Team == owner.Team &&
            (!rule.KeepAlive || ally.Hp > 1);
        var allies = BattleUnitSelectorResolver.ResolveHook(context, rule.Target)
            .Where(Eligible).DistinctBy(unit => unit.Id).ToArray();
        if (allies.Length < rule.MinimumAllies) return (0, []);

        bool share = rule.Mode == "share";
        int count = allies.Length + (share ? 1 : 0);
        int pool = Math.Min(before, rule.Cap ?? before);
        int budget = (int)Math.Floor(pool * rule.Rate);
        int portion = share ? (int)Math.Floor((pool / count) * rule.Rate) : budget / count;
        int extra = budget - portion * count;
        int remaining = before - (share ? pool - portion : budget);
        if (rule.Remainder == "primary") remaining += extra;
        int first = rule.Remainder == "first" ? extra : 0;
        int discarded = before - remaining - portion * allies.Length - first;
        if (portion == 0 && first == 0) return (0, []);

        var parts = new List<DamageAllocation>();
        var recipients = new List<BattleUnit>();
        var spec = BattleDamageSpec.Secondary(share ? BattleDamageOrigin.Share : BattleDamageOrigin.Transfer);
        if (!rule.TriggerTaken) spec = spec with { Responses = BattleDamageResponse.None };
        for (var i = 0; i < allies.Length; i++)
        {
            var ally = allies[i];
            int planned = portion + (i == 0 ? first : 0);
            if (planned == 0) continue;
            // Freeze the order only. A withdrawn recipient cannot consume its share.
            if (!Eligible(ally) || !owner.IsAlive || context.Chain?.IsCurrent() == false ||
                !context.State.IsCastSourceCurrent() ||
                !BattleUnitSelectorResolver.ResolveHook(context, rule.Target).Contains(ally))
            {
                remaining += planned;
                continue;
            }
            int assigned = rule.KeepAlive ? Math.Min(ally.Hp - 1, planned) : planned;
            remaining += planned - assigned;
            var loss = context.Engine.ApplyDamage(context.State, context.Source!, ally, spec, context.Skill,
                assigned, context.IsCritical, context.Timing, owner.Id).ActualAmount;
            if (rule.IncludeInAttack) context.CreditTransferred(loss);
            parts.Add(new(ally.Id, assigned, loss));
            recipients.Add(ally);
        }
        if (parts.Count == 0) return (0, []);
        context.DamageAmount = remaining;
        context.State.AddMessage(new BattleFact(BattleFactKind.DamageRouted, owner.Id, context.Timing)
        {
            Route = new(rule.Mode, before, remaining, discarded, parts.AsReadOnly())
        });
        return (parts.Sum(p => (long)p.Actual), recipients);
    }

    internal static (long, IReadOnlyList<BattleUnit>) Absorb(BattleHookContext context, AbsorbDamageEffect rule)
    {
        var unit = context.Unit;
        int before = context.DamageAmount!.Value;
        int wanted = Math.Min((int)Math.Floor(before * rule.Rate), rule.Cap ?? before);
        bool shield = rule.BuffId != null;
        var pool = shield && context.Buff is { Definition.BuffRules.PerSource: true } own &&
            own.Definition.Id == rule.BuffId ? own : shield ? unit.TryGetBuff(rule.BuffId!) : null;
        int available = shield ? pool?.Level ?? 0 : unit.SpendableMp;
        double power = rule.ScaleByMaxMp ? Math.Floor(unit.MaxMp * rule.PerUnit) : rule.PerUnit;
        if (wanted == 0 || available <= 0 || power <= 0 ||
            !shield && unit.Mp <= unit.MaxMp * rule.AboveMpRatio) return (0, []);
        double price = wanted / power;
        int spent = (int)Math.Min(available, rule.CostRounding == "floor" ? Math.Floor(price) : Math.Ceiling(price));
        int prevented = price <= available ? wanted : (int)Math.Floor(available * power);
        if (prevented <= 0) return (0, []);
        context.DamageAmount = before - prevented;
        if (!shield) unit.SpendMp(spent);
        else if (spent != 0)
            context.Engine.BuffResolver.Reduce(context.State, unit, unit, rule.BuffId!, spent, 0, context.Timing, pool);
        context.State.AddMessage(new BattleFact(BattleFactKind.DamageAbsorbed, unit.Id, context.Timing)
        {
            Absorption = new(rule.BuffId ?? "mp", before, wanted, spent, prevented, before - prevented)
        });
        return (prevented, [unit]);
    }
}
