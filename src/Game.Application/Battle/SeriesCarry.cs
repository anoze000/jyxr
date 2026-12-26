using Game.Core.Battle;
using Game.Core.Model.Character;
using Game.Core.Persistence;

namespace Game.Application;

public sealed partial class BattleChallenge
{
    private readonly Dictionary<string, SeriesMember> _members = new(StringComparer.Ordinal);
    private HashSet<string>? _lastRoster;
    internal IReadOnlySet<string>? LockedRoster => Entry.Series?.Carry?.Roster == true ? _lastRoster : null;

    internal int? EntryHp(CharacterInstance actor) =>
        _members.TryGetValue(actor.Id, out var previous) ? previous.Hp : actor.CurrentHp;

    private static IEnumerable<BattleUnit> Deployed(BattleStage stage, BattleState state) =>
        state.Units.Where(u => !u.IsReinforcement && stage.Deployment?.Members.Contains(u.Character) == true);

    internal void ApplyCarry(BattleStage stage, BattleState state)
    {
        if (Entry.Series?.Carry == null || _members.Count == 0) return;
        var units = Deployed(stage, state).ToArray();
        var destinations = units.ToDictionary(u => u.Character.Id, u => u.Id);
        foreach (var unit in units)
        {
            if (!_members.TryGetValue(unit.Character.Id, out var saved)) continue;
            if (unit.Character.Definition.Id != saved.Definition)
                throw new InvalidOperationException("跨场队员来源已变化。");
            unit.SeedSeriesMember(saved, destinations, _session.ContentRepository);
        }
        foreach (var unit in units)
            if (_members.TryGetValue(unit.Character.Id, out var saved)) unit.ApplySeriesResources(saved);
    }

    internal void CaptureCarry(BattleStage stage)
    {
        if (Entry.Series?.Carry is not { } policy) return;
        var state = stage.State ?? throw new InvalidOperationException("缺少跨场结算战场。");
        var units = Deployed(stage, state).ToArray();
        var sources = units.ToDictionary(u => u.Id, u => u.Character.Id);
        _lastRoster = sources.Values.ToHashSet(StringComparer.Ordinal);
        foreach (var unit in units)
            _members[unit.Character.Id] = unit.CaptureSeriesMember(policy, sources);
    }

    internal void ClearCarry(BattleStage stage, BattleState state)
    {
        // Shared character instances must never serve as a second, implicit checkpoint.
        if (Entry.Series?.Carry == null) return;
        foreach (var unit in Deployed(stage, state)) unit.Character.RestoreBattleResources();
    }

    internal SeriesCheckpoint Freeze(int total, List<SeriesVisit> history) =>
        new(1, Id, Entry.Id, Entry.OptionId, Entry.Series!.Carry!.Schedule, total, history.ToArray(),
            _members.Values.ToArray(), _lastRoster!.ToArray(),
            _retryHp?.ToDictionary(p => p.Key.Id, p => p.Value) ?? [], _session.ModState.SnapshotChallenge())
        { Report = _report };

    internal void Resume(SeriesCheckpoint checkpoint)
    {
        Id = checkpoint.ChallengeId;
        _report = checkpoint.Report;
        _stages = checkpoint.History.Length;
        _lastRoster = checkpoint.LastRoster.ToHashSet(StringComparer.Ordinal);
        foreach (var member in checkpoint.Members) _members.Add(member.Id, member);
        _retryHp = checkpoint.RetryHp.ToDictionary(p => _session.State.Party.GetAllCharacters().Single(m => m.Id == p.Key), p => p.Value);
        _session.ModState.RestoreChallenge(checkpoint.Fields, apply: true);
    }
}
