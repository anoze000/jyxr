using Game.Core.Definitions;
using Game.Core.Model;
using Game.Core.Model.Character;

namespace Game.Core.Battle;

public sealed partial class BattleState
{
    internal FieldRuntime? Field { get; private set; }
    public string? FieldPhase => Field?.Phase;
    public int FieldEventCount(string id) => Field?.Counts.GetValueOrDefault(id) ?? 0;

    internal void OpenField()
    {
        if (RuleSettings.Instance?.Entry.Parameters.Field is not { } rules) return;
        Field = new FieldRuntime(rules, RuleSettings.NextFieldEquipmentNumber);
        foreach (var unit in Units) Field.Apply(this, unit);
        Field.Observe(this, start: true);
    }

    public void CloseField()
    {
        if (Field == null) return;
        Field = null;
        foreach (var unit in Units) unit.SetFieldModifiers([]);
        foreach (var unit in Units) unit.ClampResourcesToLimits();
    }

    internal sealed class FieldRuntime(BattleFieldRules rules, long equipmentNumber)
    {
        internal string Phase { get; private set; } = rules.Initial;
        internal Dictionary<string, int> Counts { get; private init; } = new(StringComparer.Ordinal);
        private HashSet<(string Event, string Unit)> _active = [];
        private readonly EquipmentInstanceFactory _equipment = EquipmentInstanceFactory.Restore(equipmentNumber);
        private int _serial;

        internal FieldRuntime Copy() => new(rules, _equipment.NextNumber)
        {
            Phase = Phase, Counts = new(Counts, StringComparer.Ordinal), _active = [.. _active],
            _serial = _serial
        };

        private static bool Matches(BattleState state, BattleUnit unit, string target) =>
            state.MatchesCombatant(unit, target);

        internal void Apply(BattleState state, BattleUnit unit)
        {
            unit.SetFieldModifiers(rules.Always.Concat(rules.Phases[Phase])
                .Where(m => Matches(state, unit, m.Target)).ToArray());
            unit.ClampResourcesToLimits();
        }

        // Evaluate edges against the same completed hit/defeat batch. A transition may enable
        // a later event, but never edits the input snapshot or replays earlier events.
        internal void Observe(BattleState state, bool start = false, bool tick = false)
        {
            List<(FieldEvent Event, string Unit)>? due = null;
            foreach (var e in rules.Events)
            {
                if (Counts.GetValueOrDefault(e.Id) >= e.Limit) continue;
                string? subject = e.When switch
                {
                    FieldTrigger.Start when start => state.Units[0].Id,
                    FieldTrigger.Tick when tick && state.Tick % e.Value == 0 => state.Units[0].Id,
                    FieldTrigger.BelowHp or FieldTrigger.Defeated => Edge(state, e),
                    _ => null
                };
                // An existing wound at entry is a baseline, not a crossing.
                if (subject != null && (!start || e.When == FieldTrigger.Start)) (due ??= []).Add((e, subject));
            }
            if (due == null) return;
            foreach (var (e, subject) in due)
            {
                if (e.From != null && e.From != Phase) continue;
                Counts[e.Id] = Counts.GetValueOrDefault(e.Id) + 1;
                state.AddMessage(new BattleFact(BattleFactKind.FieldTriggered, subject, detail: e.Id));
                if (e.To != null && e.To != Phase)
                {
                    Phase = e.To;
                    foreach (var unit in state.Units) Apply(state, unit);
                    state.AddMessage(new BattleFact(BattleFactKind.FieldPhaseChanged, subject, detail: Phase));
                }
                foreach (var aid in e.Reinforcements) Arrive(state, aid, subject);
            }
            // New arrivals and a different maximum HP create a baseline, not another hit.
            foreach (var e in rules.Events)
                if (e.Watch != null) Edge(state, e);
        }

        private string? Edge(BattleState state, FieldEvent e)
        {
            string? subject = null;
            foreach (var unit in state.Units)
            {
                if (!Matches(state, unit, e.Watch!)) continue;
                bool active = e.When == FieldTrigger.Defeated ? !unit.IsAlive :
                    unit.IsAlive && (long)unit.Hp * 10000 < (long)unit.MaxHp * e.Value;
                var key = (e.Id, unit.Id);
                if (!active) _active.Remove(key);
                else if (_active.Add(key)) subject ??= unit.Id;
            }
            return subject;
        }

        private void Arrive(BattleState state, FieldReinforcement aid, string subject)
        {
            var excluded = state.RuleSettings.Instance!.Entry.Parameters.Deployment!.ExcludedPositions;
            foreach (var cell in aid.Positions)
            {
                if (excluded.Contains(cell) || !state.Grid.IsWalkable(cell) || state.IsOccupied(cell)) continue;
                if (aid.Template.Rules?.CooldownClock is { } clock && state.CooldownClock != null &&
                    state.CooldownClock != clock)
                {
                    state.AddMessage(new BattleFact(BattleFactKind.ReinforcementBlocked, subject,
                        detail: $"{aid.Template.Id}：冷却时钟冲突"));
                    return;
                }
                string key = $"reinforcement_{++_serial}_{aid.Template.Id}";
                var actor = CharacterMapper.CreateInitial(key, aid.Template, _equipment);
                var unit = new BattleUnit(key, actor, aid.Team, cell,
                    aid.Facing == 0 ? BattleFacing.Left : BattleFacing.Right,
                    actor.CurrentHp, actor.CurrentMp, actor.CurrentRage) { IsReinforcement = true };
                state.RegisterParticipant(unit);
                state.BindClock(unit);
                unit.BindProjectionResolver(state.ProjectionResolver);
                state._units.Add(unit);
                Apply(state, unit);
                state.AddMessage(new BattleFact(BattleFactKind.ReinforcementArrived, key,
                    detail: aid.Template.Id, effectDestination: cell));
                return;
            }
            state.AddMessage(new BattleFact(BattleFactKind.ReinforcementBlocked, subject, detail: $"{aid.Template.Id}：无可用站位"));
        }
    }
}
