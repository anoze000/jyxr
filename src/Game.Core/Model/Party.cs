using System.Diagnostics.CodeAnalysis;
using Game.Core.Persistence;
using Game.Core.Model.Character;

namespace Game.Core.Model;

public sealed partial class Party
{
    public const string HeroCharacterId = "主角";
    public const string HeroineCharacterId = "女主";

    private readonly OrderedDictionary<string, CharacterInstance> _members = new(StringComparer.Ordinal);
    private readonly Dictionary<string, CharacterInstance> _followers = new(StringComparer.Ordinal);
    private readonly Dictionary<string, CharacterInstance> _reserves = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _reserveGroups = new(StringComparer.Ordinal);

    internal Func<int>? PermanentResourceLimit { get; private set; }

    internal GameConfig? GrowthConfig { get; private set; }
    internal int GrowthRound => _round?.Invoke() ?? 1;
    private Func<int>? _round;

    public void BindGrowthLimit(Func<int> limit, GameConfig config, Func<int> round)
    {
        PermanentResourceLimit = limit;
        GrowthConfig = config;
        _round = round;
    }

    public long MembershipRevision { get; private set; }

    public string? GetReserveGroup(string characterId) => _reserveGroups.GetValueOrDefault(characterId);

    public static bool IsReserveGroup(string group) =>
        !string.IsNullOrWhiteSpace(group) && group != "*" && group == group.Trim();

    // Ordinary reserves have no recall group. Only an explicit transfer keeps the equipment on the actor.
    public bool MoveToReserveGroup(string characterId, string group)
    {
        if (!IsReserveGroup(group)) throw new ArgumentException("暂离分组无效。", nameof(group));
        if (characterId == HeroCharacterId || !MoveToReserves(characterId)) return false;
        _reserveGroups.Add(characterId, group);
        return true;
    }

    public IReadOnlyList<CharacterInstance> Members => [.. _members.Values];

    public IReadOnlyList<CharacterInstance> Followers => [.. _followers.Values];

    public IReadOnlyList<CharacterInstance> Reserves => [.. _reserves.Values];

    public void AddMember(CharacterInstance character) => AddCharacter(character, PartyPlacement.Member);

    public void AddFollower(CharacterInstance character) => AddCharacter(character, PartyPlacement.Follower);

    public void AddReserve(CharacterInstance character) => AddCharacter(character, PartyPlacement.Reserve);

    public bool ContainsMember(string characterId) => _members.ContainsKey(characterId);

    public bool ContainsFollower(string characterId) => _followers.ContainsKey(characterId);

    public bool ContainsReserve(string characterId) => _reserves.ContainsKey(characterId);

    public bool ContainsCharacter(string characterId) => TryGetCharacter(characterId, out _);

    public bool TryGetMember(string characterId, [NotNullWhen(true)] out CharacterInstance? character) =>
        _members.TryGetValue(characterId, out character);

    public bool TryGetFollower(string characterId, [NotNullWhen(true)] out CharacterInstance? character) =>
        _followers.TryGetValue(characterId, out character);

    public bool TryGetReserve(string characterId, [NotNullWhen(true)] out CharacterInstance? character) =>
        _reserves.TryGetValue(characterId, out character);

    public bool TryGetCharacter(string characterId, [NotNullWhen(true)]  out CharacterInstance? character) =>
        TryGetPlacement(characterId, out character, out _);

    public CharacterInstance GetMember(string characterId) => _members[characterId];

    public bool MoveMember(string characterId, int targetIndex)
    {
        if (!_members.TryGetValue(characterId, out var character))
        {
            throw new InvalidOperationException($"Character '{characterId}' is not in the party.");
        }

        ArgumentOutOfRangeException.ThrowIfNegative(targetIndex);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(targetIndex, _members.Count);

        if (string.Equals(characterId, HeroCharacterId, StringComparison.Ordinal))
        {
            return targetIndex == 0 ? false : throw new InvalidOperationException("Hero must remain at the first party position.");
        }

        if (_members.Count > 0 && string.Equals(_members.GetAt(0).Value.Id, HeroCharacterId, StringComparison.Ordinal) && targetIndex == 0)
        {
            throw new InvalidOperationException("Hero occupies the first party position and cannot be displaced.");
        }

        var currentIndex = _members.IndexOf(characterId);
        if (currentIndex < 0)
        {
            throw new InvalidOperationException($"Character '{characterId}' is not in the party.");
        }

        if (currentIndex == targetIndex)
        {
            return false;
        }

        _members.Remove(characterId);
        _members.Insert(targetIndex, characterId, character);
        MembershipRevision++;
        return true;
    }

    public bool MoveToMembers(string characterId) => MoveExisting(characterId, PartyPlacement.Member);

    public bool MoveToFollowers(string characterId) => MoveExisting(characterId, PartyPlacement.Follower);

    public bool MoveToReserves(string characterId) => MoveExisting(characterId, PartyPlacement.Reserve);

    public IReadOnlyList<CharacterInstance> GetActiveMembers() => [.. Members, .. Followers];

    public IReadOnlyList<CharacterInstance> GetAllCharacters() => [.. Members, .. Followers, .. Reserves];

    private readonly HashSet<PartyRelation> _relations = [];

    public bool Related(string source, string kind, string target) =>
        _relations.Contains(new PartyRelation(source, kind, target));

    public bool SetRelation(string source, string kind, string target, bool enabled, bool mutual)
    {
        if (source == target || !ContainsCharacter(source) || !ContainsCharacter(target) ||
            string.IsNullOrWhiteSpace(kind) || kind.Trim() != kind)
            throw new InvalidOperationException($"无效关系：{source}/{kind}/{target}。");
        bool Apply(PartyRelation link) => enabled ? _relations.Add(link) : _relations.Remove(link);
        var changed = Apply(new(source, kind, target));
        if (mutual) changed |= Apply(new(target, kind, source));
        if (changed)
        {
            ClampSource(source);
            if (mutual) ClampSource(target);
        }
        return changed;
    }

    private void ClampSource(string id)
    {
        if (TryGetCharacter(id, out var actor) && actor.Definition.Rules != null)
            actor.ClampBattleResources();
    }

    public PartyRecord ToRecord() => new(
        Members.Select(member => member.Id).ToList(),
        Followers.Select(member => member.Id).ToList(),
        Reserves.Select(member => member.Id).ToList())
    {
        Companions = SaveCompanions(),
        Relations = _relations.Count == 0 ? null : _relations.OrderBy(r => r.Source, StringComparer.Ordinal)
            .ThenBy(r => r.Kind, StringComparer.Ordinal).ThenBy(r => r.Target, StringComparer.Ordinal).ToArray(),
        ReserveGroups = _reserveGroups.Count == 0 ? null : new Dictionary<string, string>(_reserveGroups, StringComparer.Ordinal),
    };

    public static Party FromRecord(PartyRecord record, IReadOnlyDictionary<string, CharacterInstance> characters)
    {
        var party = new Party();
        foreach (var memberId in record.MemberIds)
        {
            if (!characters.TryGetValue(memberId, out var character))
            {
                throw new InvalidOperationException($"Party references missing character '{memberId}'.");
            }

            party.AddMember(character);
        }

        foreach (var memberId in record.FollowerIds)
        {
            if (!characters.TryGetValue(memberId, out var character))
            {
                throw new InvalidOperationException($"Party followers reference missing character '{memberId}'.");
            }

            party.AddFollower(character);
        }

        foreach (var memberId in record.ReserveIds)
        {
            if (!characters.TryGetValue(memberId, out var character))
            {
                throw new InvalidOperationException($"Party reserves reference missing character '{memberId}'.");
            }

            party.AddReserve(character);
        }

        if (party._members.Count + party._followers.Count + party._reserves.Count != characters.Count)
            throw new InvalidDataException("存档中的角色与队伍名册不一致。");
        if (record.ReserveGroups is { } groups)
        {
            foreach (var (id, group) in groups)
            {
                if (!party.ContainsReserve(id) || id == HeroCharacterId || !IsReserveGroup(group))
                    throw new InvalidDataException($"存档中的暂离分组无效：{id}。");
                party._reserveGroups.Add(id, group);
            }
        }
        foreach (var relation in record.Relations ?? [])
            if (relation is null || relation.Source == relation.Target ||
                !party.ContainsCharacter(relation.Source) || !party.ContainsCharacter(relation.Target) ||
                string.IsNullOrWhiteSpace(relation.Kind) || relation.Kind != relation.Kind.Trim() ||
                !party._relations.Add(relation))
                throw new InvalidDataException("关系记录为空或重复。");
        party.RestoreCompanions(record.Companions);
        // Restore the whole graph before limiting resources: multiple sources can stack.
        foreach (var source in party._relations.Select(r => r.Source).Distinct())
            party.ClampSource(source);
        return party;
    }

    private void AddCharacter(CharacterInstance character, PartyPlacement placement)
    {
        ArgumentNullException.ThrowIfNull(character);

        if (ContainsCharacter(character.Id))
        {
            throw new InvalidOperationException($"Character '{character.Id}' is already in the party roster.");
        }

        AddToPool(character, placement);
    }

    private bool MoveExisting(string characterId, PartyPlacement targetPlacement)
    {
        if (!TryGetPlacement(characterId, out var character, out var sourcePlacement))
        {
            return false;
        }

        if (sourcePlacement == targetPlacement)
        {
            return false;
        }

        GetPool(sourcePlacement).Remove(characterId);
        if (sourcePlacement == PartyPlacement.Reserve) _reserveGroups.Remove(characterId);
        AddToPool(character, targetPlacement);
        InvalidateLoans(characterId);
        if (_relations.Count > 0)
        {
            foreach (var link in _relations)
                if (link.Target == characterId || link.Source == characterId) ClampSource(link.Source);
        }
        return true;
    }

    private bool TryGetPlacement(
        string characterId,
        out CharacterInstance character,
        out PartyPlacement placement)
    {
        foreach (var placementCandidate in Enum.GetValues<PartyPlacement>())
        {
            if (GetPool(placementCandidate).TryGetValue(characterId, out var found))
            {
                character = found;
                placement = placementCandidate;
                return true;
            }
        }

        character = null!;
        placement = default;
        return false;
    }

    private void AddToPool(CharacterInstance character, PartyPlacement placement)
    {
        var added = GetPool(placement).TryAdd(character.Id, character);
        if (added) character.RuleParty = this;

        if (!added)
        {
            throw new InvalidOperationException($"Character '{character.Id}' is already in party placement '{placement}'.");
        }
        MembershipRevision++;
    }

    private IDictionary<string, CharacterInstance> GetPool(PartyPlacement placement) =>
        placement switch
        {
            PartyPlacement.Member => _members,
            PartyPlacement.Follower => _followers,
            PartyPlacement.Reserve => _reserves,
            _ => throw new InvalidOperationException($"Unsupported party placement '{placement}'."),
        };

    private enum PartyPlacement
    {
        Member,
        Follower,
        Reserve,
    }

}
