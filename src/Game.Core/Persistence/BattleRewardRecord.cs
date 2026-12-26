using System.Collections.Immutable;
using Game.Core.Definitions;

namespace Game.Core.Persistence;

public sealed record RewardLine(string Kind, string? Id, int Expected, int Actual, string Reason);

public sealed record BattleRewardRecord(BattleSettlementReference Reference, string Scope, int Round,
    bool First, bool Limited, bool Counted, ImmutableArray<RewardLine> Lines);

// Full receipts live once in the profile. Slots hold ordered references to their own branch.
public sealed class RewardLedger
{
    private OrderedDictionary<Guid,BattleRewardRecord>? _rows;
    public BattleRewardRecord? Find(Guid id) => _rows?.GetValueOrDefault(id);
    public BattleRewardRecord? Last => _rows is { Count: > 0 } ? _rows.GetAt(_rows.Count - 1).Value : null;
    public IReadOnlyList<BattleRewardRecord>? Snapshot() => _rows is { Count: > 0 } ? [.. _rows.Values] : null;
    public IReadOnlyList<Guid>? Keys() => _rows is { Count: > 0 } ? [.. _rows.Keys] : null;
    public void Remove(Guid key) => _rows?.Remove(key);

    public (int Wins, int Claims) Tally(BattleEntry entry, int round)
    {
        int wins = 0, claims = 0;
        if (_rows != null)
            foreach (var row in _rows.Values)
                if (row.Reference.EntryId == entry.Id && row.Reference.OptionId == entry.OptionId &&
                    row.Scope == entry.Rewards!.Scope && (row.Scope != "round" || row.Round == round))
                {
                    wins++;
                    if (row.Counted) claims++;
                }
        return (wins, claims);
    }

    public void Load(IReadOnlyList<BattleRewardRecord>? rows)
    {
        if (rows == null) return;
        foreach (var row in rows) Append(row);
    }

    public void Append(BattleRewardRecord row)
    {
        if (row?.Reference is not { } r || r.ChallengeId == Guid.Empty || r.Stage < 1 ||
            string.IsNullOrWhiteSpace(r.EntryId) || string.IsNullOrWhiteSpace(r.OptionId) ||
            string.IsNullOrWhiteSpace(r.BattleId) || string.IsNullOrWhiteSpace(r.SourceEntryId) ||
            row.Scope is not ("save" or "round" or "profile") || row.Round < 1 ||
            row.Lines.IsDefault || row.Lines.Length > 128 || row.Limited && (row.Counted || !row.Lines.IsEmpty) ||
            row.Lines.Any(l => l == null || l.Expected < 0 || l.Actual < 0 || string.IsNullOrWhiteSpace(l.Reason) ||
                l.Kind is not ("silver" or "item" or "experience" or "unlock" or "skillCap" or "drop")) ||
            !(_rows ??= new()).TryAdd(r.ChallengeId, row))
            throw new InvalidDataException("挑战奖励凭据损坏或重复。");
    }

    public RewardLedger Resolve(IReadOnlyList<Guid> keys)
    {
        if (keys.Count == 0) throw new InvalidDataException("空的奖励凭据。");
        var local = new RewardLedger();
        foreach (var id in keys)
            local.Append(Find(id) ?? throw new InvalidDataException("存档奖励在档案中不存在。"));
        return local;
    }

    public void RequireSubsetOf(RewardLedger other)
    {
        if (_rows == null) return;
        foreach (var (id,row) in _rows)
            if (other.Find(id) is not { } match || row != (match with { Lines = row.Lines }) ||
                !match.Lines.SequenceEqual(row.Lines))
                throw new InvalidDataException("档案奖励凭据缺失或已改变。");
    }
}
