using System.Collections.Immutable;

namespace Game.Core.Battle;

public sealed record BattleContribution(BattleParticipant Participant, long Requested, long Damage,
    long Taken, long HealingRequested, long Healing, int Kills, decimal Score);

public sealed record BattleRanking(ImmutableArray<BattleContribution> Rows, BattleContribution? Best)
{
    // Combine only deployed party identities across fields. Repeated NPC and reinforcement IDs are local.
    internal static BattleRanking Calculate(IEnumerable<BattleStatistics> stages)
    {
        var order = new List<Totals>();
        var members = new Dictionary<(string, string), Totals>();
        BattleStatisticsPolicy? policy = null;
        foreach (var stage in stages)
        {
            policy ??= stage.Policy;
            var local = new Dictionary<string, Totals>(StringComparer.Ordinal);
            foreach (var unit in stage.Units)
            {
                var key = (unit.Character, unit.Definition);
                if (!unit.Member || !members.TryGetValue(key, out var row))
                {
                    row = new(unit, unit.Team == stage.PlayerTeam);
                    order.Add(row);
                    if (unit.Member) members.Add(key, row);
                }
                local.Add(unit.Unit, row);
            }

            foreach (var e in stage.Events)
            {
                var actor = local[e.Source];
                var target = local[e.Target];
                if (e.Origin == null)
                {
                    if (e.SourceTeam != e.TargetTeam || !policy.SelfHealing && e.Source == e.Target) continue;
                    actor.HealingRequested += e.Requested;
                    actor.Healing += e.Actual;
                }
                else if (e.SourceTeam != e.TargetTeam && e.Origin != BattleDamageOrigin.CastCost)
                {
                    if (!e.Secondary) actor.Requested += e.Requested;
                    actor.Damage += e.Actual;
                    target.Taken += e.Actual;
                    if (e.Kill) actor.Kills++;
                }
            }
        }

        var rows = ImmutableArray.CreateBuilder<BattleContribution>();
        BattleContribution? best = null;
        if (policy != null)
        {
            foreach (var team in order.GroupBy(t => t.Actor.Team))
            {
                long damage = team.Sum(t => t.Damage), taken = team.Sum(t => t.Taken), healing = team.Sum(t => t.Healing);
                foreach (var actor in team)
                {
                    var score = Share(actor.Damage, damage, policy.Damage) + Share(actor.Taken, taken, policy.Taken)
                        + Share(actor.Healing, healing, policy.Healing) + (decimal)actor.Kills * policy.Kill / 100;
                    var row = new BattleContribution(actor.Actor, actor.Requested, actor.Damage, actor.Taken,
                        actor.HealingRequested, actor.Healing, actor.Kills, score);
                    rows.Add(row);
                    if (actor.Player && (best == null || row.Score > best.Score)) best = row;
                }
            }
        }
        return new(rows.ToImmutable(), best);
    }

    private static decimal Share(long value, long total, int weight) =>
        total == 0 ? 0 : (decimal)value * weight / total;

    private sealed class Totals(BattleParticipant actor, bool player)
    {
        internal readonly BattleParticipant Actor = actor;
        internal readonly bool Player = player;
        internal long Requested, Damage, Taken, HealingRequested, Healing;
        internal int Kills;
    }
}
