using Game.Core.Definitions;
using Game.Core.Persistence;

namespace Game.Core.Model;

public sealed partial class StoryState
{
    public EncounterLedger Encounters { get; } = new();
}

// Occurrences are ordered by commit, including when the game clock hasn't advanced.
// Only the immutable receipts are saved. Counters and the last real draw are derived.
public sealed class EncounterLedger
{
    private readonly List<EncounterRecord> _records = [];
    private readonly Dictionary<(string Pool, string Trigger), int> _indices = [];
    private readonly Dictionary<(string Pool, string Choice), (int Count, long Slot)> _usage = [];
    private readonly Dictionary<string, string> _last = new(StringComparer.Ordinal);

    internal IReadOnlyList<EncounterRecord>? Snapshot() => _records.Count == 0 ? null : _records.ToArray();
    public EncounterRecord? Find(string pool, string trigger) =>
        _indices.TryGetValue((pool, trigger), out var index) ? _records[index] : null;

    public int Count(string pool, string choice) => _usage.GetValueOrDefault((pool, choice)).Count;

    public static bool ValidTrigger(string? trigger) => !string.IsNullOrWhiteSpace(trigger) &&
        trigger.Length <= 128 && trigger.Trim() == trigger && !trigger.Any(char.IsControl);

    public IReadOnlyList<PoolEntry> Eligible(EncounterPool pool, long now, Func<string, bool> evaluate)
    {
        var poolEntries = new List<PoolEntry>();
        foreach (var row in pool.Candidates)
        {
            if (row.Weight == 0 || row.NoRepeat && _last.GetValueOrDefault(pool.Key) == row.Id) continue;
            if (_usage.TryGetValue((pool.Key, row.Id), out var use) &&
                (use.Count >= row.Limit || now - use.Slot < row.CooldownSlots)) continue;
            if (row.When != null && !evaluate(row.When)) continue;
            poolEntries.Add(new(row.Id, row.Weight));
        }
        return poolEntries;
    }

    public void Record(EncounterRecord row)
    {
        if (row == null || row.Pool?.Split(':') is not [var owner, var pool] ||
            string.IsNullOrEmpty(owner) || owner.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('_' or '.' or '-')) ||
            !EncounterCatalog.ValidKey(pool) || !ValidTrigger(row.Trigger) || !EncounterCatalog.ValidKey(row.Choice) ||
            row.Slot < 0 || _records.Count > 0 && row.Slot < _records[^1].Slot || row.Fallback && row.Claimed ||
            !_indices.TryAdd((row.Pool, row.Trigger), _records.Count))
            throw new InvalidDataException($"见闻记录无效、回退被领取、时序倒置或重复：{row?.Pool}/{row?.Trigger}。");
        _records.Add(row);
        if (row.Fallback) return;
        var key = (row.Pool, row.Choice);
        _usage[key] = (Count(row.Pool, row.Choice) + 1, row.Slot);
        _last[row.Pool] = row.Choice;
    }

    public string Claim(string pool, string trigger)
    {
        if (!_indices.TryGetValue((pool, trigger), out var index)) return "missing";
        var old = _records[index];
        if (old.Fallback) return "fallback";
        if (old.Claimed) return "closed";
        _records[index] = old with { Claimed = true };
        return "claimed";
    }

    public void Validate(EncounterCatalog catalog, long now)
    {
        foreach (var row in _records)
        {
            if (row.Slot > now) throw new InvalidDataException($"见闻 {row.Pool} 的发生时间晚于存档。");
            // An inactive addon cannot issue or claim. Validate the binding again when it returns.
            if (!catalog.ActivePackages.Contains(row.Pool.Split(':')[0])) continue;
            if (!catalog.Entries.TryGetValue(row.Pool, out var pool) ||
                (row.Fallback ? pool.Fallback != row.Choice : !pool.Candidates.Any(c => c.Id == row.Choice)))
                throw new InvalidDataException($"见闻 {row.Pool}/{row.Choice} 已丢失或改变用途。");
        }
    }
}
