using Game.Core.Story;

namespace Game.Core.Persistence;

// Only settled openings are durable. No request, scene, RNG, board or interpreter references.
public sealed record SeriesCheckpoint(int Version, Guid ChallengeId, string EntryId, string OptionId,
    string Schedule, int Total, SeriesVisit[] History, SeriesMember[] Members, string[] LastRoster,
    Dictionary<string, int> RetryHp, ModValueRecord[] Fields)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public Battle.BattleReport? Report { get; init; }

    public SeriesCheckpoint Copy() => this with
    {
        History = [.. History], LastRoster = [.. LastRoster], RetryHp = new(RetryHp), Fields = [.. Fields],
        Members = Members.Select(m => m with
            { Uses = new(m.Uses), Cooldowns = new(m.Cooldowns), Buffs = [.. m.Buffs] }).ToArray()
    };
}

public sealed record SeriesVisit(string Source, BattleOutcome Outcome);

public sealed record SeriesMember(string Id, string Definition, int? Hp, int? Mp, int? Rage,
    int ItemCooldown, Dictionary<string, int> Cooldowns, Dictionary<string, int> Uses,
    long HpLimit, long MpLimit, SeriesBuff[] Buffs);

public sealed record SeriesBuff(string Id, string Source, int Level, int Turns, int Ticks, bool Skip);
