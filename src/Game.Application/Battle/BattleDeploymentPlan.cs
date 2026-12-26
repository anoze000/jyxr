using System.Collections.Frozen;
using Game.Core.Definitions;
using Game.Core.Model;
using Game.Core.Model.Character;

namespace Game.Application;

// The panel edits a draft of IDs. No roster mutations need to be undone on cancel;
// a stale draft must never restore an old party over a new one.
public sealed class BattleDeploymentPlan
{
    private readonly BattleStage _stage;
    private readonly GameSession _session;
    private readonly Party _party;
    private readonly long _revision;
    private readonly BattleDefinition _field;
    private readonly BattleDeployment _policy;
    private readonly int[] _slots;
    private readonly string? _problem;
    private readonly IReadOnlySet<string> _down;

    public IReadOnlyList<CharacterInstance> Members { get; }
    public IReadOnlySet<string> Required { get; }
    public IReadOnlySet<string> Forbidden { get; }
    public int Minimum { get; }
    public int Maximum { get; }

    internal BattleDeploymentPlan(GameSession session, BattleStage stage, BattleDeployment policy)
    {
        _session = session;
        _stage = stage;
        _party = session.State.Party;
        _revision = _party.MembershipRevision;
        _policy = policy;
        _field = stage.Instance.Entry.Formation ?? throw new InvalidOperationException("缺少已装配的出战阵型。");
        Members = Array.AsReadOnly(_party.Members.ToArray());
        _down = Members.Where(m => stage.IsDown(m)).Select(m => m.Id).ToFrozenSet(StringComparer.Ordinal);
        int player = session.Config.BattlePlayerTeam;
        if (stage.Instance.Entry.Parameters.Encounter != null && _field.RandomParticipants.Any(p => p.Team == player))
            _problem = _session.Display.Ui("battle.deploy.enemy_team");
        var fixedMembers = new HashSet<string>(StringComparer.Ordinal);
        int allies = _field.RandomParticipants.Count(p => p.Team == player);
        int opponents = _field.RandomParticipants.Count - allies;
        var slots = new List<int>();
        foreach (var item in _field.Participants)
        {
            if (item.PartyIndex is int slot)
            {
                if (item.Team != player) _problem ??= _session.Display.Ui("battle.deploy.wrong_slot", slot);
                else if (!policy.ExcludedPositions.Contains(item.Position)) slots.Add(slot);
                continue;
            }
            string id = item.CharacterId!;
            if (item.Team == player) allies++;
            else opponents++;
            if (item.Team == player && _party.TryGetMember(id, out var member))
            {
                if (!fixedMembers.Add(id)) _problem ??= _session.Display.Ui("battle.deploy.duplicate_fixed", id);
                if (policy.Forbidden.Contains(id)) _problem ??= _session.Display.Ui("battle.deploy.forbidden_fixed", id);
                if (_down.Contains(member.Id)) _problem ??= _session.Display.Ui("battle.deploy.fixed_down", id);
            }
            else if (!session.ContentRepository.TryGetCharacter(id, out _))
                _problem ??= _session.Display.Ui("battle.deploy.fixed_absent", id);
        }
        _slots = slots.Order().ToArray();
        int defaults = _slots.Length == 0 && allies > 0 ? 0 : 1;
        Minimum = policy.Duel ? 1 : policy.Minimum ?? defaults;
        Maximum = Math.Min(_slots.Length, policy.Duel ? 1 : policy.Maximum ?? _slots.Length);

        var required = _field.RequiredCharacterIds.Concat(policy.Required).Concat(policy.Bindings.Keys)
            .ToHashSet(StringComparer.Ordinal);
        if (stage.LockedRoster is { } roster)
        {
            if (!fixedMembers.IsSubsetOf(roster) || !required.IsSubsetOf(roster))
                _problem ??= _session.Display.Ui("battle.deploy.lineup");
            required.UnionWith(roster);
        }
        foreach (var id in required.Order(StringComparer.Ordinal))
        {
            if (policy.Forbidden.Contains(id)) _problem ??= _session.Display.Ui("battle.deploy.conflict", id);
            if (!_party.TryGetMember(id, out var member)) _problem ??= _session.Display.Ui("battle.deploy.required_absent", id);
            else if (_down.Contains(member.Id)) _problem ??= _session.Display.Ui("battle.deploy.required_down", id);
        }
        foreach (var (id, slot) in policy.Bindings.OrderBy(x => x.Value))
        {
            if (fixedMembers.Contains(id)) _problem ??= _session.Display.Ui("battle.deploy.already_fixed", id);
            if (!_slots.Contains(slot)) _problem ??= _session.Display.Ui("battle.deploy.invalid_binding", id, slot);
        }
        required.ExceptWith(fixedMembers);
        Required = required.ToFrozenSet(StringComparer.Ordinal);
        Forbidden = policy.Forbidden.Concat(fixedMembers)
            .Concat(_down)
            .Concat(Members.Where(m => stage.LockedRoster?.Contains(m.Id) == false).Select(m => m.Id))
            .ToFrozenSet(StringComparer.Ordinal);
        if (policy.Duel && (allies != 0 || opponents != 1))
            _problem ??= _session.Display.Ui("battle.deploy.duel");
        if (_slots.Length == 0 && (Minimum > 0 || required.Count > 0 || allies == 0))
            _problem ??= _session.Display.Ui("battle.deploy.no_free");
        if (Minimum == 0 && allies == 0) _problem ??= _session.Display.Ui("battle.deploy.nonzero");
        if (Minimum > Maximum || Required.Count > Maximum)
            _problem ??= _session.Display.Ui("battle.deploy.mismatch", Maximum, Minimum, Required.Count);
        if (Members.Count(m => !Forbidden.Contains(m.Id)) < Minimum)
            _problem ??= _session.Display.Ui("battle.deploy.short", Minimum);
    }

    public string? Problem => !_stage.AcceptsSelection ? _session.Display.Ui("battle.deploy.expired") :
        !ReferenceEquals(_party, _session.State.Party) || _party.MembershipRevision != _revision
            ? _session.Display.Ui("battle.deploy.party_changed") :
        Members.Any(member => _down.Contains(member.Id) != _stage.IsDown(member))
            ? _session.Display.Ui("battle.deploy.status_changed") : _problem;

    public string? Validate(IReadOnlyList<string> selected)
    {
        if (Problem is { } error) return error;
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var id in selected)
        {
            if (string.IsNullOrWhiteSpace(id) || !_party.ContainsMember(id)) return _session.Display.Ui("battle.deploy.not_member", id);
            if (!ids.Add(id)) return _session.Display.Ui("battle.deploy.duplicate", id);
            if (Forbidden.Contains(id)) return _session.Display.Ui("battle.deploy.unavailable", id);
        }
        if (!Required.IsSubsetOf(ids)) return _session.Display.Ui("battle.deploy.missing_required");
        if (ids.Count < Minimum || ids.Count > Maximum) return _session.Display.Ui("battle.deploy.range", Minimum, Maximum);
        return null;
    }

    // Normalize only this request's slot indices. Preserve original participant order,
    // including holes, so NPC IDs, facing and random draw order stay stable.
    internal BattleDefinition Resolve(IReadOnlyList<string> selected)
    {
        if (Validate(selected) is { } error) throw new InvalidOperationException(error);
        var indices = selected.Select((id, index) => (id, index))
            .ToDictionary(pair => pair.id, pair => pair.index, StringComparer.Ordinal);
        var assigned = _policy.Bindings.ToDictionary(pair => pair.Value, pair => indices[pair.Key]);
        var free = new Queue<int>(_slots.Where(slot => !assigned.ContainsKey(slot)));
        foreach (var member in Members)
            if (indices.TryGetValue(member.Id, out int index) && !_policy.Bindings.ContainsKey(member.Id))
                assigned.Add(free.Dequeue(), index);
        return _field with
        {
            Participants = _field.Participants.Select(item => item.PartyIndex is int slot
                ? item with { PartyIndex = assigned.TryGetValue(slot, out int index) ? index : null }
                : item).ToArray()
        };
    }
}
