using Game.Core.Affix;
using Game.Core.Model;

namespace Game.Core.Battle;

internal static class DefeatResolver
{
    // Check deterministic gates before any chance condition or attempt-specific draw.
    internal static bool Eligible(BattleHookContext context, LethalGuardEffect rule)
    {
        var unit = context.Unit;
        if (!context.State.RuleSettings.EnableDefeatRules || context.IsDefeatPrevented || unit.HasFallen ||
            rule.Origin != null && rule.Origin != context.DamageSpec.Origin ||
            rule.BlockedByBuff != null && unit.HasBuff(rule.BlockedByBuff)) return false;
        if (rule.RequiredBuff is { } required &&
            (!context.State.RuleSettings.EnableGuardRules || context.Timing != HookTiming.BeforeLethalDamage ||
             required.Definition is not { IsDebuff: false, Affixes.Count: 0,
                 BuffRules: { DamageImmunity.Count: > 0 } policy } ||
             policy.Blocked(unit, unit) != null || unit.HasBuff(required.BuffId) ||
             required.Duration > policy.MaxDuration || required.Level > policy.MaxLevel)) return false;
        bool post = context.Timing == HookTiming.BeforeDefeated;
        if (!post && (!context.DamageSpec.Allows(BattleDamageResponse.Reduce) ||
            context.Target != unit || !unit.IsAlive || context.DamageAmount < unit.Hp)) return false;
        int hp = post ? context.PreHitHp : unit.Hp;
        int max = post ? context.PreHitMaxHp : unit.MaxHp;
        if (!rule.MeetsLifeThreshold(hp, max)) return false;
        if (rule.HpRate is int rate && (long)unit.MaxHp * rate < 10000) return false;
        if (Cost(context, rule) > unit.SpendableMp) return false;
        int limit = LimitCost(unit, rule);
        if (limit > 0 && (rule.LimitCost == "hp" ? limit >= unit.MaxHp :
            limit > unit.MaxMp - unit.HeldMp)) return false;
        return true;
    }

    private static long Cost(BattleHookContext context, LethalGuardEffect rule) =>
        rule.MpCost + (long)rule.MpPerDamage * (context.IncomingDamageAmount ?? context.DamageAmount ?? 0);

    private static int LimitCost(BattleUnit unit, LethalGuardEffect rule) =>
        (int)((long)unit.MaxMp * rule.MaxMpRateCost / 10000);

    internal static bool Protect(BattleHookContext context, LethalGuardEffect rule)
    {
        var unit = context.Unit;
        var state = context.State;
        var timing = context.Timing;
        bool post = timing == HookTiming.BeforeDefeated;
        int incoming = context.IncomingDamageAmount ?? context.DamageAmount ?? 0;
        int before = unit.Hp;
        int cost = (int)Cost(context, rule);
        int limit = LimitCost(unit, rule);
        int wanted = rule.HpRate is int ratio ? (int)((long)unit.MaxHp * ratio / 10000) : rule.Hp ?? 1;
        if (wanted <= 0) return false;
        bool guaranteed = rule.FirstWithTalent != null && unit.GetAbilityUsageCount(rule.Id) == 0 &&
            unit.Character.HasCandidateTalent(rule.FirstWithTalent);
        if (!guaranteed && !context.Roll(rule.Chance)) return false;

        if (rule.RequiredBuff is { } grant &&
            !context.Engine.BuffResolver.Apply(state, unit, unit, grant.Definition!, grant.Level,
                grant.Duration, out _, timing, mode: "first", guard: context)) return false;

        if (!post)
        {
            context.ProtectedHp = Math.Min(unit.Hp, wanted);
            context.DamageAmount = unit.Hp - context.ProtectedHp.Value;
        }
        else if (rule.Mode == "write")
        {
            unit.WriteLife(wanted);
        }
        else if (context.Engine.RecoveryResolver.ApplyAndReport(
            state, unit, unit, BattleRecoveryKind.Hp, wanted, timing, rule.Id) <= 0)
            return false;

        // A compatibility write or death mark is observable, but earns no success rewards.
        bool success = !rule.Continue && !context.MarkedForDefeat;
        if (success)
        {
            context.IsDefeatPrevented = true;
            if (cost > 0) BattleResourceResolver.SpendMp(state, unit, cost, timing, rule.Id);
            if (limit > 0) unit.ChangeLimit(rule.LimitCost == "hp" ? StatType.MaxHp : StatType.MaxMp,
                -limit, permanent: false, scaleCurrent: false);
            if (rule.MpRate > 0)
                context.Engine.RecoveryResolver.ApplyAndReport(state, unit, unit, BattleRecoveryKind.Mp,
                    (int)((long)unit.MaxMp * rule.MpRate / 10000), timing, rule.Id);
            if (rule.Rage is int rage) BattleResourceResolver.SetRage(state, unit, rage, timing, rule.Id);
            if (rule.FirstWithTalent != null)
                BattleResourceResolver.RecordAbilityUsage(state, unit, timing, rule.Id);
        }
        state.AddMessage(new BattleFact(success ? BattleFactKind.DefeatPrevented : BattleFactKind.DefeatDecision,
            unit.Id, timing, detail: rule.Id)
        {
            Life = new(success ? rule.Mode : "continued", context.Source?.Id ?? unit.Id, unit.LifeGeneration,
                before, post ? unit.Hp : unit.Hp - context.DamageAmount!.Value, incoming,
                success ? cost : 0, success, context.MarkedForDefeat, LimitPaid: success ? limit : 0)
        });
        return success;
    }
}
