namespace Game.Core.Battle;

public enum BattleDamageOrigin
{
    Skill,
    ExtraStrike,
    Periodic,
    Reflection,
    Transfer,
    Share,
    CastCost,
    Counter,
}

public enum BattleHitMode { Roll, Guaranteed }
public enum BattleMitigation { Standard, IgnoreArmor, True }

[Flags]
public enum BattleDamageResponse
{
    None = 0,
    Reduce = 1,
    Reflect = 2,
    Transfer = 4,
    Share = 8,
    Absorb = 16,
    Taken = 32,
    Dealt = 64,
    Lifesteal = 128,
    BeforeApplication = Reduce | Reflect | Transfer | Share | Absorb,
    All = BeforeApplication | Taken | Dealt | Lifesteal,
}

/// <summary>Damage policy for one recipient. The producer supplies the amount for nonstandard formulas.</summary>
public readonly record struct BattleDamageSpec(
    BattleDamageOrigin Origin,
    BattleHitMode Hit,
    BattleMitigation Mitigation,
    BattleDamageResponse Responses)
{
    public static BattleDamageSpec Ordinary => new(
        BattleDamageOrigin.Skill, BattleHitMode.Roll, BattleMitigation.Standard, BattleDamageResponse.All);

    public static BattleDamageSpec Independent => Ordinary with { Mitigation = BattleMitigation.IgnoreArmor };

    public static BattleDamageSpec ExtraStrike => Independent with
    {
        Origin = BattleDamageOrigin.ExtraStrike,
        Hit = BattleHitMode.Guaranteed,
    };

    public static BattleDamageSpec Fixed => new(
        BattleDamageOrigin.Skill, BattleHitMode.Guaranteed, BattleMitigation.True,
        BattleDamageResponse.Taken | BattleDamageResponse.Dealt | BattleDamageResponse.Lifesteal);

    // The target still takes a skill hit, but draining it cannot offset the cast's HP cost.
    public static BattleDamageSpec Sacrificial => Fixed with
    {
        Responses = BattleDamageResponse.Taken | BattleDamageResponse.Dealt,
    };

    public static BattleDamageSpec CastCost => Fixed with
    {
        Origin = BattleDamageOrigin.CastCost,
        Responses = BattleDamageResponse.Taken,
    };

    public static BattleDamageSpec Periodic => Fixed with
    {
        Origin = BattleDamageOrigin.Periodic,
        Responses = BattleDamageResponse.None,
    };

    internal static BattleDamageSpec Secondary(BattleDamageOrigin origin) =>
        Fixed with { Origin = origin, Responses = BattleDamageResponse.Taken };

    public bool Allows(BattleDamageResponse response) => (Responses & response) != 0;
}
