using Game.Core.Affix;
using Game.Core.Model;

namespace Game.Core.Battle;

internal static class ResourceSettlement
{
    internal static (long, IReadOnlyList<BattleUnit>) Apply(BattleHookContext context, ResourceFlowEffect rule)
    {
        var owner = context.Unit;
        var payer = context.Target!;
        var distance = Math.Max(1, owner.Position.ManhattanDistanceTo(payer.Position));
        if (context.Receipt is not { } hit || owner.Character == payer.Character ||
            owner.SpendableMp < rule.TransferMpCost ||
            rule.Mode != "recover" && !payer.IsAlive ||
            rule.Range < distance && (rule.ExtendWith == null || !owner.Character.HasCandidateTalent(rule.ExtendWith)))
            return (0, []);

        int Quote(FlowAmount amount)
        {
            int basis = amount.Basis switch
            {
                "actual" => hit.Actual, "requested" => hit.Requested, "incoming" => hit.Incoming,
                "dealt" => hit.Dealt, "energy" => hit.Energy,
                "targetMp" => payer.Mp, "targetMaxMp" => payer.MaxMp, "targetMaxHp" => payer.MaxHp,
                "sourceMaxHp" => owner.MaxHp, "sourceMaxMp" => owner.MaxMp, "fixed" => 1,
                _ => throw new InvalidOperationException("Unknown resource basis.")
            };
            if (basis == 0) return 0;
            double rate = amount.Rate;
            if (amount.Contest is { } contest)
            {
                bool behind = owner.Mp < payer.Mp;
                var lo = behind ? contest.BehindLow ?? contest.Low : contest.Low;
                var hi = behind ? contest.BehindHigh ?? contest.High : contest.High;
                var difference = (long)owner.Character.GetBaseStat(contest.Attack) -
                    payer.Character.GetBaseStat(contest.Defence);
                var bias = Math.Clamp((double)difference / contest.Spread, -1d, 1d);
                if (bias > 0) lo = bias == 1 ? hi : lo + (hi - lo) * bias;
                else if (bias < 0) hi = bias == -1 ? lo : hi + (hi - lo) * bias;
                rate *= lo == hi ? lo : context.SampleRange(lo, hi);
            }
            long requested = (long)Math.Min(int.MaxValue, Math.Floor(basis * rate / (amount.PerDistance ? distance : 1)));
            if (amount.DoubleIfLearned != null && owner.Character.HasTalent(amount.DoubleIfLearned)) requested *= 2;
            if (amount.SourceMpCap is double cap) requested = Math.Min(requested, (long)Math.Floor(owner.Mp * cap));
            return (int)Math.Min(requested, amount.Cap ?? int.MaxValue);
        }

        int requested = Quote(rule.Amount);
        if (requested == 0) return (0, []);
        bool hp = rule.Resource == "hp";
        if (rule.Mode == "recover")
        {
            var result = context.Engine.RecoveryResolver.Apply(context.State, owner, owner,
                hp ? BattleRecoveryKind.Hp : BattleRecoveryKind.Mp, requested);
            int levels = Record(rule.Mode, requested, 0, result.ResolvedAmount, result.ActualAmount, 0, 0);
            // One successful conversion can claim the branch even at full health.
            return (result.ActualAmount > 0 ? result.ActualAmount : levels > 0 ? 1 : 0, [owner]);
        }

        // Quote the secondary leg against the same pre-transfer values, then cap by the remaining balance.
        int extra = 0;
        int moved = 0, clipped = 0, paid = 0, received = 0;
        bool hasLimit = rule.Mode is "siphon" or "limit" or "lower";
        bool onlyLimit = rule.Mode is "limit" or "lower";
        if (hasLimit)
        {
            var stat = hp ? StatType.MaxHp : StatType.MaxMp;
            int floor = rule.Floor ?? (hp ? 1 : 0);
            int before = hp ? payer.MaxHp : payer.MaxMp;
            int now = hp ? payer.Hp : payer.Mp;
            int targetBase = payer.Character.GetBaseStat(stat);
            int ownerBase = owner.Character.GetBaseStat(stat);
            bool credit = rule.Mode != "lower";
            int ceiling = hp ? owner.MaxHp : owner.MaxMp;
            moved = Math.Min(requested, Math.Max(0, before - Math.Max(floor, hp ? 1 : payer.HeldMp)));
            if (credit) moved = Math.Min(moved, int.MaxValue - ceiling);
            if (rule.Permanent)
            {
                moved = Math.Min(moved, Math.Max(0, targetBase - floor));
                if (credit) moved = Math.Min(moved, int.MaxValue - ownerBase);
            }
            if (rule.Mode == "siphon") moved = Math.Min(moved, payer.SpendableMp);
            if (moved == 0)
            {
                Record(rule.Mode, requested, 0, 0, 0, 0, 0);
                return (0, []);
            }
            if (rule.Extra != null) extra = Quote(rule.Extra);
            // Debit current MP before clamping its maximum. Never debit the clamp a second time.
            if (!onlyLimit) paid = payer.DamageMp(moved);
            payer.ChangeLimit(stat, -moved, rule.Permanent, rule.ScaleCurrent);
            if (credit) owner.ChangeLimit(stat, moved, rule.Permanent, rule.ScaleCurrent);
            clipped = Math.Max(0, now - (hp ? payer.Hp : payer.Mp) - paid);
            if (onlyLimit)
            {
                Record(rule.Mode, requested, moved, credit ? moved : 0, credit ? moved : 0, moved, clipped);
                return (moved, credit ? [owner] : [payer]);
            }
        }
        else
        {
            if (rule.TransferMpCost > 0)
            {
                // A paid drain requires an actual transfer. Price and quote are independent of the gain.
                if (payer.SpendableMp <= 0) return (0, []);
                BattleResourceResolver.SpendMp(context.State, owner, rule.TransferMpCost, context.Timing, "resource_flow");
            }
            paid = Drain(requested);
        }

        if (paid > 0) received = owner.RestoreMp(paid);
        Record(rule.Mode, requested, paid, paid, received, moved, clipped);
        if (paid > 0 && extra > 0)
        {
            int debit = Drain(extra);
            int gain = debit == 0 ? 0 : owner.RestoreMp(debit);
            Record("extra", extra, debit, debit, gain, 0, 0);
            received += gain;
        }
        return (received, [owner]);

        int Drain(int amount) => payer.DamageMp(rule.FitReceiver
            ? Math.Min(amount, Math.Max(0, owner.MaxMp - owner.Mp)) : amount);

        int Record(string mode, int request, int debit, int offered, int actual, int limit, int clip)
        {
            int overflow = Math.Max(0, offered - actual);
            int levels = 0;
            if (overflow > 0 && rule.Shield is { } shield && owner.IsAlive)
            {
                double cost = shield.ScaleByMaxMp ? Math.Floor(owner.MaxMp * shield.PerLevel) : shield.PerLevel;
                int grant = cost > 0 ? (int)Math.Min(int.MaxValue, Math.Floor(overflow / cost)) : 0;
                if (grant > 0 && context.Engine.BuffResolver.Apply(context.State, owner, owner,
                    shield.Buff, grant, shield.Turns, out var gained, context.Timing))
                    levels = gained;
            }
            context.State.AddMessage(new BattleFact(BattleFactKind.ResourceSettled, owner.Id, context.Timing)
            {
                Flow = new(payer.Id, owner.Id, rule.Resource, mode, request, debit, offered, actual,
                    overflow, limit, clip, levels)
            });
            return levels;
        }
    }
}
