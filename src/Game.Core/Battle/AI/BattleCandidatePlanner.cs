using Game.Core.Definitions;
using Game.Core.Model;

namespace Game.Core.Battle;

public sealed partial class BattleState
{
    public BattleCandidateRules? Candidates => RuleSettings.Instance?.Entry.Parameters.Candidates;
}

public static class BattleCandidatePlanner
{
    public static bool Supports(ItemDefinition item) => item.UseEffects.All(effect => effect is
        AddHpItemUseEffectDefinition or AddMpItemUseEffectDefinition or AddHpPercentItemUseEffectDefinition or
        AddMpPercentItemUseEffectDefinition or AddRageItemUseEffectDefinition or AddBuffItemUseEffectDefinition or
        DetoxifyItemUseEffectDefinition { Values.Count: >= 2 });

    internal static bool CanUseBag(BattleState state, BattleUnit actor) =>
        actor.Team == state.RuleSettings.PlayerTeam && actor.AiType is BattleAiType.Basic or BattleAiType.Training &&
        state.RuleSettings.DeployedMemberUnits?.Contains(actor.Id) == true;

    internal static IEnumerable<BattleTurnCandidate> ItemsAt(BattleEngine engine, BattleState state,
        BattleUnit actor, BattleAiEvaluationContext preview, GridPosition landing, int cost, int distance,
        IReadOnlyList<StackInventoryEntry> items, BattleMainActionPlan? requested,
        BattleStrategyScorer? scorer, BattleMedicineValue? medicine)
    {
        foreach (var entry in items)
        {
            var item = entry.Definition;
            foreach (var center in BattleItemTargeting.Centers(state, actor, item, landing))
            {
                if (requested != null && center != requested.TargetPosition) continue;
                var cells = BattleItemTargeting.Coverage(state, item, landing, center, preview.FacingAt(landing));
                var eligible = cells.Select(p => preview.Occupant(landing, p)).OfType<BattleUnit>()
                    .Where(u => BattleItemTargeting.CheckRecipient(state, actor, u, item, landing) == null);
                var targets = (item.Access?.Area?.Policy.Repeat == true ? eligible : eligible.Distinct()).ToArray();
                var values = scorer == null ? null : new BattleTargetValues();
                double utility = targets.Sum(target => Value(engine, actor, target, item, values, medicine));
                if (utility <= 0) continue;
                var turn = new BattleTurnPlan(actor.Id, landing, BattleMainActionPlan.UseItem(entry.EntryNumber, center))
                {
                    Snapshot = new(state, actor, landing, preview.Occupant(landing, center), targets, item: entry)
                };
                var candidate = new BattleTurnCandidate(turn, utility, 0, 0, 0, 0, 0, distance, cost);
                if (scorer != null) candidate = scorer.Evaluate(candidate, values);
                if (candidate.Plan.Assessment is not { WorthUsing: false }) yield return candidate;
            }
        }
    }

    private static double Value(BattleEngine engine, BattleUnit source, BattleUnit target, ItemDefinition item,
        BattleTargetValues? values, BattleMedicineValue? medicine)
    {
        long hp = 0, mp = 0, rage = 0;
        double value = 0;
        foreach (var effect in item.UseEffects)
            switch (effect)
            {
                case AddHpItemUseEffectDefinition h: hp += h.Value; break;
                case AddHpPercentItemUseEffectDefinition h: hp += (long)target.MaxHp * h.Value / 100; break;
                case AddMpItemUseEffectDefinition m: mp += m.Value; break;
                case AddMpPercentItemUseEffectDefinition m: mp += (long)target.MaxMp * m.Value / 100; break;
                case AddRageItemUseEffectDefinition r: rage += r.Value; break;
                case AddBuffItemUseEffectDefinition b when medicine != null:
                    if (!target.HasBuff(b.BuffId)) value += target.MaxHp * medicine.NewBuff;
                    break;
                case AddBuffItemUseEffectDefinition b:
                    value += BattleAiUtility.ApplyBuff(target, engine.BuffResolver.Resolve(b.BuffId),
                        b.Level, b.Duration, 1, source);
                    break;
                case DetoxifyItemUseEffectDefinition d when target.HasBuff(BattleContentIds.Poison) &&
                    (d.Values![0] > 0 || d.Values[1] > 0):
                    value += medicine == null ? 50 : target.MaxHp * medicine.Detox *
                        target.ActiveBuffs.Count(b => b.Definition.Id == BattleContentIds.Poison);
                    break;
            }
        var hpValue = Math.Min(hp, target.MaxHp - target.Hp);
        var total = value + hpValue + Math.Min(mp, target.MaxMp - target.Mp) / (medicine?.MpDivisor ?? 1) +
            (medicine == null ? 50d : target.MaxHp * medicine.Rage) * Math.Min(rage, BattleUnit.MaxRage - target.Rage);
        values?.Include(target, total);
        if (hpValue > 0) values?.Include(target, hpValue, healing: true);
        return total;
    }

    public static BattleTurnPlan Fallback(BattleState state, BattleUnit actor) =>
        new(actor.Id, actor.Position, actor.AiType != BattleAiType.RestOnly &&
            state.Candidates?.Fallback == BattleFallback.End
                ? new(BattleMainActionKind.End) : BattleMainActionPlan.Rest());

    public static bool IsCurrent(BattleEngine engine, BattleState state, BattleTurnPlan plan,
        IReadOnlyList<InventoryEntry> inventory)
    {
        if (state.Candidates == null || plan.Snapshot is not { } saved || !state.AcceptsCommands ||
            state.TryGetUnit(plan.UnitId) is not { IsAlive: true } actor ||
            state.CurrentAction is not { HasCommittedMainAction: false } action ||
            action.ActingUnitId != actor.Id || state.GetUnitAt(actor.Position) != actor) return false;

        var generator = new BattleTurnCandidateGenerator(engine, inventory: () => inventory);
        return generator.Recheck(state, actor, plan).Any(c => c.Plan.MainAction == plan.MainAction &&
            c.Plan.MoveDestination == plan.MoveDestination && c.Plan.Assessment == plan.Assessment &&
            saved.Matches(c.Plan.Snapshot));
    }
}
