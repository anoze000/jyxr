using System.Text.Json.Serialization;
using Game.Core.Abstractions;

namespace Game.Core;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record RollPolicy(bool AfterRoll = false, bool Inclusive = false, int Steps = 0, bool DrawFixed = false)
{
    public void Validate()
    {
        if (Steps is < 0 or 1 or > 1000000)
            throw new InvalidOperationException("抽样精度须为 0（连续值）或 2 至 1000000 个等分。");
    }
}

public sealed record DrawTrace(long Number, string Candidate, double Draw, double Threshold, bool Accepted);
public sealed record PoolEntry(string Key, int Weight, bool Allowed = true);

// The trail is for diagnostics, not another generator or a save-file RNG.
public sealed class RuleSampling
{
    private readonly Queue<DrawTrace> _trail = new();
    public long Consumed { get; private set; }
    public IReadOnlyList<DrawTrace> Trace => _trail.ToArray();

    public bool Roll(IRandomService random, string key, double probability, RollPolicy policy)
    {
        policy.Validate();
        if (!double.IsFinite(probability) || probability is < 0 or > 1)
            throw new ArgumentOutOfRangeException(nameof(probability));
        var fixedResult = probability is 0 or 1;
        if (fixedResult && !policy.DrawFixed) return probability == 1;
        var draw = policy.Steps == 0 ? random.NextDouble() : (double)random.NextInt(0, policy.Steps) / policy.Steps;
        bool accepted = fixedResult ? probability == 1 : policy.Inclusive ? draw <= probability : draw < probability;
        Record(key, draw, probability, accepted);
        return accepted;
    }

    public static IReadOnlyList<PoolEntry> Preview(IReadOnlyList<PoolEntry> input, bool distinct)
    {
        var items = new List<PoolEntry>();
        var keys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var entry in input)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(entry.Key);
            ArgumentOutOfRangeException.ThrowIfNegative(entry.Weight);
            if (entry.Weight == 0 || distinct && !keys.Add(entry.Key)) continue;
            items.Add(entry);
        }
        _ = items.Sum(item => item.Weight);
        return items;
    }

    public string Pick(IRandomService random, IReadOnlyList<PoolEntry> input, string fallback = "",
        bool distinct = true, int retries = 0, bool drawFixed = false)
    {
        if (retries is < 0 or > 64) throw new ArgumentOutOfRangeException(nameof(retries));
        var pool = Preview(input, distinct).ToList();
        for (int i = 0; pool.Count > 0 && i <= retries; i++)
        {
            var total = pool.Sum(item => item.Weight);
            var sample = pool.Count != 1 || drawFixed;
            var draw = sample ? random.NextInt(0, total) : 0;
            int edge = 0;
            var index = pool.FindIndex(item => (edge += item.Weight) > draw);
            var entry = pool[index];
            if (sample) Record(entry.Key, draw, edge, entry.Allowed);
            if (entry.Allowed) return entry.Key;
            pool.RemoveAt(index);
        }
        return fallback;
    }

    private void Record(string key, double draw, double threshold, bool accepted)
    {
        if (_trail.Count == 64) _trail.Dequeue();
        _trail.Enqueue(new DrawTrace(++Consumed, key, draw, threshold, accepted));
    }
}
