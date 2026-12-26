using System.Text.Json.Serialization;
using Game.Core.Abstractions;
using Game.Core.Definitions;
using Game.Core.Model;

namespace Game.Core.Battle;

// Integer ratios use basis points. A continuation owns the optional once-per-battle counter.
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record LethalGuardEffect(
    string Id, string Mode = "recover", int? Hp = null, int? HpRate = null,
    int MpRate = 0, int? Rage = null, int MpCost = 0, int MpPerDamage = 0,
    int? Below = null, double Chance = 1, string? FirstWithTalent = null,
    string? BlockedByBuff = null, BattleDamageOrigin? Origin = null,
    bool Continue = false, string? LimitCost = null, int MaxMpRateCost = 0,
    GuardBuff? RequiredBuff = null) : BattleEffectDefinition
{
    public bool MeetsLifeThreshold(int hp, int maxHp) =>
        hp > 0 && (Below is not int below || (long)hp * 10000 < (long)maxHp * below);

    public override void Resolve(IContentRepository contentRepository) =>
        RequiredBuff?.Resolve(contentRepository);
}

// A required grant must create a new, deterministic self status. Ordinary follow-ups
// continue to use apply_buff, including their independent chance and merge semantics.
[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record GuardBuff(string BuffId, int Duration, int Level = 1)
{
    [JsonIgnore]
    internal BuffDefinition? Definition { get; private set; }

    internal void Resolve(IContentRepository repository)
    {
        if (string.IsNullOrWhiteSpace(BuffId) || !repository.TryGetBuff(BuffId, out var definition))
            throw new InvalidOperationException($"requiredBuff.buffId 引用了未知状态 '{BuffId}'。");
        Definition = definition;
    }
}

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record MarkDefeatEffect : BattleEffectDefinition;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ReviveEffect(
    int HpRate, int MpRate = 0, int Pick = 1, string Placement = "original",
    string? RequireTalent = null, string? ExcludeTalent = null, bool PreferRequired = false,
    int Rage = 0, bool KeepBuffs = false) : BattleEffectDefinition;

public sealed record BattleLifeEvent(string Result, string SourceId, long Generation, int HpBefore,
    int HpAfter, int Incoming, int MpSpent = 0, bool Stopped = false, bool Marked = false,
    long? Entry = null, GridPosition? Cell = null, int LimitPaid = 0);

public sealed record FallenUnit(long Entry, string UnitId, int Team, GridPosition Position, long Generation,
    string SourceId, BattleDamageOrigin Origin, bool Marked, int HpAtDecision);

public sealed record RevivalCandidate(FallenUnit Fallen, GridPosition? Destination, int Hp, int Mp);
