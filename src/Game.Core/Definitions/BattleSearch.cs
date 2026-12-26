using Game.Core.Model;

namespace Game.Core.Definitions;

// Read-only planning options. Precomputation is dispensable and never owns a live command.
public sealed record BattleSearch(int? FormLimit = null, bool Training = false, bool PreferLevel = false,
    int? Positions = null, int Seed = 0, int UnitMs = 750, int TotalMs = 1500,
    double AllyChance = 1, IReadOnlyList<string>? Negative = null, double StatusChance = 1, int StatusValue = 0,
    int? AllyLimit = null, int AllyValue = 10000, int EnemyCost = 5000)
{
    [System.Text.Json.Serialization.JsonIgnore]
    public bool Valid => (FormLimit is null or >= 1 and <= 256) && (Positions is null or >= 2 and <= 256) &&
        (AllyLimit is null or >= 1 and <= 256) && !(AllyLimit != null && PreferLevel) &&
        AllyValue is > 0 and <= 1000000 && EnemyCost is >= 0 and <= 1000000 &&
        UnitMs is >= 1 and <= 60000 && TotalMs >= UnitMs && TotalMs <= 120000 &&
        AllyChance is >= 0 and <= 1 && StatusChance is >= 0 and <= 1 && StatusValue is >= 0 and <= 1000000;

    public string Budget(TimeSpan unit, TimeSpan total)
    {
        if (unit < TimeSpan.Zero || total < unit) throw new ArgumentOutOfRangeException(nameof(unit));
        return total.TotalMilliseconds >= TotalMs ? "stop" : unit.TotalMilliseconds >= UnitMs ? "next" : "continue";
    }

    public IReadOnlyList<T> Pool<T>(IEnumerable<T> items, Func<T,bool> derived, Func<T,double> value)
    {
        var result = new List<T>();
        foreach (var item in items)
        {
            if (FormLimit is not int n || !derived(item) || result.Count < n) result.Add(item);
            else if (!Training)
            {
                var min = 0;
                for (int j=1; j<result.Count; j++) if (value(result[j]) < value(result[min])) min=j;
                if (value(item)>value(result[min])) result[min]=item;
            }
        }
        return result;
    }

    // Use a private order per action. Rechecks recompute it; neither simulation nor movement advances combat RNG.
    internal Random Stream(long serial, GridPosition position, int lane)
    {
        // Adjacent System.Random seeds give correlated first draws. Mix every coordinate
        // before taking a repeatable sample; never consume the engine's live stream.
        static ulong Mix(ulong x)
        {
            unchecked
            {
                x += 0x9E3779B97F4A7C15UL;
                x = (x ^ (x >> 30)) * 0xBF58476D1CE4E5B9UL;
                x = (x ^ (x >> 27)) * 0x94D049BB133111EBUL;
                return x ^ (x >> 31);
            }
        }
        unchecked
        {
            var cell = (ulong)(uint)position.X << 32 | (uint)position.Y;
            return new((int)Mix(Mix(Mix(Mix((uint)Seed) ^ (ulong)serial) ^ cell) ^ (uint)lane));
        }
    }

    public IReadOnlyList<GridPosition> Sample(GridPosition start,IReadOnlyList<GridPosition> ordered)
    {
        if (Positions is not int limit || ordered.Count <= limit) return ordered;
        return [start, ..ordered.Take(limit-1)];
    }
}
