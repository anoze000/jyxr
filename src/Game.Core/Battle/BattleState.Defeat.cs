using Game.Core.Abstractions;
using Game.Core.Affix;
using Game.Core.Model;

namespace Game.Core.Battle;

public sealed partial class BattleState
{
    private List<FallenUnit>? _fallen;
    private HashSet<long>? _retiring;
    private long _fallSequence;
    public IReadOnlyList<FallenUnit> Fallen => _fallen?.AsReadOnly() ?? (IReadOnlyList<FallenUnit>)[];
    internal bool ResolvingDefeatBatch => RuleSettings.EnableDefeatRules && _commandDepth != 0;

    internal FallenUnit? RegisterDefeat(BattleUnit unit, BattleUnit source, BattleDamageOrigin origin, bool marked)
    {
        if (!RuleSettings.EnableDefeatRules) return null;
        var entry = new FallenUnit(++_fallSequence, unit.Id, unit.Team, unit.Position, unit.LifeGeneration,
            source.Id, origin, marked, unit.Hp);
        unit.ConfirmDefeat();
        (_fallen ??= []).Add(entry);
        (_retiring ??= []).Add(entry.Entry);
        return entry;
    }

    internal void FinishDefeat(FallenUnit entry) => _retiring!.Remove(entry.Entry);

    // Pick 0 lists the possible draws without consuming one. Keep blocked rows for ordinal selection.
    public IReadOnlyList<RevivalCandidate> PreviewRevival(BattleUnit caster, ReviveEffect rule,
        GridPosition? center = null, GridPosition? projectedCaster = null)
    {
        if (_fallen == null || !ReferenceEquals(TryGetUnit(caster.Id), caster) ||
            rule.HpRate is < 1 or > 10000 || rule.MpRate is < 0 or > 10000 || rule.Pick < -1) return [];
        bool Occupied(GridPosition position) => projectedCaster == null ? IsOccupied(position) :
            position == projectedCaster || IsOccupied(position, caster.Id);
        var candidates = _fallen.Where(row => row.Team == caster.Team && !_retiring!.Contains(row.Entry) &&
            (!caster.HasFallen || row.UnitId == caster.Id) &&
            Matches(GetUnit(row.UnitId), rule)).ToList();
        if (candidates.Count == 0) return [];
        bool free = rule.Placement != "original" && center is { } cell && Grid.IsWalkable(cell) && !Occupied(cell);
        if (rule.Pick != -1)
        {
            var match = free ? candidates.FirstOrDefault(r => r.Position == center) : null;
            if (match != null) candidates = [match];
            else if (rule.Pick > 0) candidates = [candidates[Math.Min(candidates.Count, rule.Pick) - 1]];
        }
        var reserved = new HashSet<GridPosition>();
        var result = new List<RevivalCandidate>();
        foreach (var row in candidates)
        {
            GridPosition? destination = free && !reserved.Contains(center!.Value) ? center :
                rule.Placement != "center" && Grid.IsWalkable(row.Position) && !Occupied(row.Position) &&
                !reserved.Contains(row.Position) ? row.Position : null;
            var unit = GetUnit(row.UnitId);
            var quote = destination is { } landing && !unit.HasHeldCost
                ? unit.QuoteRevival(landing, rule) : default;
            if (quote.Hp == 0) destination = null;
            if (rule.Pick == -1 && destination is { } occupied) reserved.Add(occupied);
            result.Add(new(row, destination, quote.Hp, quote.Mp));
        }
        return result;
    }

    private static bool Matches(BattleUnit unit, ReviveEffect rule) =>
        unit.HasFallen && (rule.RequireTalent == null || unit.Character.HasCandidateTalent(rule.RequireTalent)) &&
        (rule.PreferRequired && rule.RequireTalent != null || rule.ExcludeTalent == null ||
            !unit.Character.HasCandidateTalent(rule.ExcludeTalent));

    internal IReadOnlyList<BattleUnit> Revive(BattleUnit caster, ReviveEffect rule, IRandomService random,
        HookTiming? timing = null)
    {
        if (!caster.IsAlive && timing != HookTiming.AfterDefeat) return [];
        var rows = PreviewRevival(caster, rule, CastCenter);
        if (rule.Pick == 0 && rows.Count > 1) rows = [rows[random.NextInt(0, rows.Count)]];
        var returned = new List<BattleUnit>();
        foreach (var candidate in rows)
        {
            var row = candidate.Fallen;
            var unit = GetUnit(row.UnitId);
            if (candidate.Destination is not { } cell || IsOccupied(cell) || !Grid.IsWalkable(cell) ||
                unit.LifeGeneration != row.Generation || unit.HasHeldCost || !Matches(unit, rule) ||
                !_fallen!.Contains(row)) continue;
            var current = unit.QuoteRevival(cell, rule);
            if (current.Hp == 0) continue;
            unit.ReturnToBattle(cell, rule, current);
            _fallen.Remove(row);
            returned.Add(unit);
            AddMessage(new BattleFact(BattleFactKind.UnitRevived, unit.Id, timing, detail: caster.Id)
            {
                Life = new("revived", caster.Id, unit.LifeGeneration, 0, unit.Hp, 0,
                    Entry: row.Entry, Cell: cell)
            });
        }
        return returned;
    }
}
