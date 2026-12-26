using Game.Core.Battle;

namespace Game.Core.Definitions;

public enum FeedbackSlot { Meter, Range, Log, Float }
public enum MeterSource { Hp, Mp, Rage, Gauge, BuffLevel, BuffTurns, State }

public sealed record FeedbackBinding(FeedbackSlot Slot, RuleText Text, string ModId,
    BattleFactKind? Event = null, string? Match = null, BattleFloatTextStyle? Style = null,
    MeterSource? Source = null, string? Key = null, int? Maximum = null, bool Tooltip = true)
{
    public bool Inspection { get; init; }
    public string Identity => $"{Slot}:{Event}:{Match}";
}

public sealed class BattleFeedbackCatalog
{
    private readonly Dictionary<(FeedbackSlot, BattleFactKind?, string?), FeedbackBinding> _bindings;

    public BattleFeedbackCatalog(IEnumerable<FeedbackBinding> entries) =>
        _bindings = entries.ToDictionary(entry => (entry.Slot, entry.Event, entry.Match));

    public static BattleFeedbackCatalog Empty { get; } = new([]);
    public bool Enabled => _bindings.Count != 0;
    public FeedbackBinding? Find(FeedbackSlot slot, BattleFactKind? kind = null, string? match = null) =>
        _bindings.GetValueOrDefault((slot, kind, match)) ??
        (match == null ? null : _bindings.GetValueOrDefault((slot, kind, null)));
}

// Range fields describe geometry only. Event fields always come from the individual receipt.
public sealed record FeedbackFields(FeedbackSlot Slot, BattleFactKind? Event)
{
    public bool Accepts(string field)
    {
        if (Slot == FeedbackSlot.Meter) return field is "name" or "value" or "max" or "percent";
        if (Slot == FeedbackSlot.Range) return field is "x" or "y" or "centers" or "cells" or "allies" or "enemies" or "target";
        if (field is "name" or "id" or "detail") return true;
        return Event switch
        {
            BattleFactKind.Damaged => field is "amount" or "source" or "skill" or "requested" or "incoming" or "dealt" or "critical" or "blocked",
            BattleFactKind.BuffApplied or BattleFactKind.BuffRemoved or BattleFactKind.BuffUnchanged =>
                field is "buff" or "level" or "turns" or "outcome" or "source",
            BattleFactKind.BuffReduced => field is "buff" or "level" or "turns" or "lostLevels" or "lostTurns",
            BattleFactKind.BuffResisted => field == "buff",
            BattleFactKind.DefeatPrevented or BattleFactKind.UnitRevived or BattleFactKind.DefeatDecision =>
                field is "before" or "after" or "source" or "incoming" or "spent" or "outcome",
            BattleFactKind.DamageAbsorbed => field is "pool" or "spent" or "prevented" or "remaining",
            BattleFactKind.DamageRouted => field is "assigned" or "actual" or "remaining",
            BattleFactKind.ResourceSettled => field is "resource" or "requested" or "paid" or "received" or "overflow" or "clipped",
            BattleFactKind.HpIntervened => field is "before" or "after" or "incoming" or "amount",
            BattleFactKind.Lifesteal => field == "amount",
            BattleFactKind.SkillCast => field is "skill" or "skillName",
            BattleFactKind.Healed or BattleFactKind.MpRecovered or BattleFactKind.MpDamaged or
                BattleFactKind.MpSpent or BattleFactKind.RageChanged or BattleFactKind.ActionGaugeChanged =>
                field is "amount" or "current",
            BattleFactKind.AbilityUsed => field is "ability" or "count",
            _ => false
        };
    }

    public static bool IsBuff(BattleFactKind? kind) => kind is BattleFactKind.BuffApplied or
        BattleFactKind.BuffRemoved or BattleFactKind.BuffUnchanged or BattleFactKind.BuffResisted or BattleFactKind.BuffReduced;
}
