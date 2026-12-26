using Game.Core.Model;

namespace Game.Core.Definitions;

// First matching row wins. The strategy contains no per-battle mutable state.
public sealed record BattleStrategy(string Id, string Actor = "all", string? Phase = null,
    string? Focus = null, string? Protect = null, GridPosition? Post = null,
    int Radius = 1, int? PreferredDistance = null, string Tie = "first",
    BattleScoreWeights? Weights = null, BattleSkillRank? Rank = null,
    BattleMedicineValue? Medicine = null, BattleSpecialValue? SpecialBase = null,
    BattleCenterValue? CenterValue = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    IReadOnlyList<BattleQuote>? Quotes = null,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    BattleSearch? Search = null)
{
    [System.Text.Json.Serialization.JsonIgnore]
    public BattleScoreWeights Scale => Weights ?? BattleScoreWeights.Default;
}

public sealed record BattleScoreWeights(
    double Damage = 1, double Heal = 1, double Utility = 1, double Kill = 5000, double Area = 400,
    double FriendlyFire = 1, double AllyDeath = 8000, double Risk = 0,
    double Mp = 0, double Rage = 0, double Cooldown = 0, double Item = 0,
    double Focus = 0, double Intercept = 0, double Guard = 0, double Move = 0,
    double Distance = 0, double Borrowed = 1)
{
    internal static readonly BattleScoreWeights Default = new();
}

// Rank determines the order of regular attacks only; it never adds points to a target or a move.
public sealed record BattleSkillRank(double Harmony = 1, double Affinity = 0, double Rage = 0,
    double Cooldown = 0, double Borrowed = 1, bool KeepHalf = false, BattleShapeRank? Shape = null);

public sealed record BattleShapeRank(double Single = 0, double Plus = 0, double Star = 0,
    double Line = 0, double Square = 0, double Fan = 0, double Ring = 0, double X = 0, double Cleave = 0);

public sealed record BattleMedicineValue(int MpDivisor = 1, double NewBuff = 0,
    double Detox = 0, double Rage = 0);

public sealed record BattleSpecialValue(string Skill, double SelfHp = 0, double AllyHp = 0, double EnemyHp = 0);

// A missing empty-cell value leaves that centre unpriced, distinct from an explicit zero.
public sealed record BattleCenterValue(string Skill, double? Empty = null, double Occupied = 0, string Kind = "external");

// Special quotations replace only the effect component. No calculator may commit an action.
public sealed record BattleQuote(string Skill, string Basis, double Scale = 1, int Offset = 0,
    int Cap = 1000000, string Side = "any", int Steps = 1);

public sealed record BattleExchange(string Id, string Actor, string Target, int? Silver = null,
    string? Slot = null, string? Skill = null, string? Talent = null, string? Group = null,
    double Chance = 1, string? Exclude = null, bool ToBag = true, int? Until = null);
