using System.Text.Json.Serialization;
using Game.Core.Battle;

namespace Game.Core.Definitions;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record BuffRules
{
    public bool PerSource { get; init; }
    public string Reapply { get; init; } = "merge";
    public string Level { get; init; } = "max";
    public string Duration { get; init; } = "max";
    public int MaxLevel { get; init; } = int.MaxValue;
    public int MaxDuration { get; init; } = int.MaxValue;
    public bool ResetClock { get; init; }
    public string Clock { get; init; } = "timeline";
    public int? IntervalTicks { get; init; }
    public IReadOnlyList<BattleDamageOrigin>? DamageImmunity { get; init; }
    public bool SkipCurrentAction { get; init; }
    public bool SkipFirst { get; init; }
    public string? PauseWhile { get; init; }
    public bool RequiresSource { get; init; }
    public bool EnemiesOnly { get; init; }
    public bool IgnoreResistance { get; init; }
    public string? ImmuneWhile { get; init; }
    public bool Dispellable { get; init; } = true;
    public string? Category { get; init; }

    public static bool ValidAxis(string axis) => axis is "max" or "keep" or "add" or "replace";

    internal string? Blocked(BattleUnit source, BattleUnit target) =>
        RequiresSource && !source.IsAlive ? "sourceLost" :
        EnemiesOnly && !BattleState.AreEnemies(source, target) ? "ineligible" :
        ImmuneWhile != null && target.HasBuff(ImmuneWhile) ? "immune" : null;

    internal BuffMerge Plan(BattleBuffInstance? old, int level, int turns, string? mode)
    {
        mode ??= Reapply;
        if (old == null)
            return mode == "renew" ? new("absent", 0, 0, false) :
                new("applied", Math.Min(level, MaxLevel), Math.Min(turns, MaxDuration), true);
        if (mode == "first") return new("kept", old.Level, old.RemainingTurns, false);
        if (mode == "replace")
            return new("replaced", Math.Min(level, MaxLevel), Math.Min(turns, MaxDuration), true);

        int next = mode == "renew" ? old.Level : Combine(Level, old.Level, level, MaxLevel);
        int remaining = Combine(Duration, old.RemainingTurns, turns, MaxDuration);
        bool changed = next != old.Level || remaining != old.RemainingTurns ||
            ResetClock && old.HasClockProgress;
        return new(changed ? "refreshed" : "unchanged", next, remaining, changed);
    }

    private static int Combine(string axis, int before, int incoming, int limit) =>
        (int)Math.Min(limit, axis switch
        {
            "max" => Math.Max(before, incoming),
            "keep" => before,
            "add" => (long)before + incoming,
            "replace" => incoming,
            _ => throw new ArgumentOutOfRangeException(nameof(axis))
        });
}

internal readonly record struct BuffMerge(string Result, int Level, int Turns, bool Changed);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record DispelFilter
{
    public string? Category { get; init; }
    public bool OwnSourceOnly { get; init; }
    public int Limit { get; init; } = int.MaxValue;

    [JsonIgnore]
    public bool Valid => Limit > 0 && (Category == null || !string.IsNullOrWhiteSpace(Category));

    internal static IEnumerable<BattleBuffInstance> Select(BattleUnit target, BattleUnit source,
        Func<BattleBuffInstance, bool> matches, DispelFilter? filter) =>
        target.ActiveBuffs.Where(b => b.Definition.BuffRules?.Dispellable != false &&
            (filter?.Category == null || b.Definition.BuffRules?.Category == filter.Category) &&
            (filter?.OwnSourceOnly != true || b.SourceUnitId == source.Id) && matches(b))
            .Take(filter?.Limit ?? int.MaxValue);
}
