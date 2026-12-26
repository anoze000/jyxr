using Game.Core.Affix;

namespace Game.Core.Battle;

internal static class BattleResourceResolver
{
    public static int AddRage(
        BattleState state,
        BattleUnit target,
        int value,
        HookTiming? timing = null,
        string? detailSource = null)
    {
        state.RequireKnownRage(target);
        var before = target.Rage;
        target.AddRage(value);
        var actual = target.Rage - before;
        state.AddMessage(new BattleFact(
            BattleFactKind.RageChanged,
            target.Id,
            timing,
            detail: BattleFact.FormatAmount(actual, detailSource),
            resource: new BattleResourceChange(actual, target.Rage)));
        return actual;
    }

    public static int SetRage(
        BattleState state,
        BattleUnit target,
        int value,
        HookTiming? timing = null,
        string? detailSource = null)
    {
        state.RequireKnownRage(target);
        var before = target.Rage;
        target.SetRage(value);
        var actual = target.Rage - before;
        state.AddMessage(new BattleFact(
            BattleFactKind.RageChanged,
            target.Id,
            timing,
            detail: BattleFact.FormatAmount(actual, detailSource),
            resource: new BattleResourceChange(actual, target.Rage, detailSource)));
        return actual;
    }

    public static void SpendMp(BattleState state, BattleUnit target, int amount, HookTiming? timing, string abilityId)
    {
        target.SpendMp(amount);
        state.AddMessage(new BattleFact(BattleFactKind.MpSpent, target.Id, timing,
            detail: abilityId, resource: new BattleResourceChange(-amount, target.Mp, abilityId)));
    }

    public static void RecordAbilityUsage(BattleState state, BattleUnit target, HookTiming? timing, string abilityId)
    {
        var count = target.RecordAbilityUsage(abilityId);
        state.AddMessage(new BattleFact(BattleFactKind.AbilityUsed, target.Id, timing,
            detail: abilityId, abilityUsage: new BattleAbilityUsage(abilityId, count)));
    }

    public static double AddActionGauge(
        BattleState state,
        BattleUnit target,
        int value,
        HookTiming? timing = null)
    {
        var before = target.ActionGauge;
        target.SetActionGauge(Math.Max(0d, before + value));
        var actual = target.ActionGauge - before;
        state.AddMessage(new BattleFact(
            BattleFactKind.ActionGaugeChanged,
            target.Id,
            timing,
            detail: actual.ToString(System.Globalization.CultureInfo.InvariantCulture)));
        return actual;
    }

    public static void SetActionGauge(BattleUnit target, int value) => target.SetActionGauge(value);

    public static int DamageMp(BattleState state, BattleUnit target, int value, HookTiming? timing = null, string? detail = null)
    {
        var actual = target.DamageMp(value);
        state.AddMessage(new BattleFact(BattleFactKind.MpDamaged, target.Id, timing, detail: detail ?? BattleFact.FormatAmount(actual),
            resource: new BattleResourceChange(-actual, target.Mp)));
        return actual;
    }
}
