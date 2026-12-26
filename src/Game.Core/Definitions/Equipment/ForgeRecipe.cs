using Game.Core.Affix;
using Game.Core.Model;

namespace Game.Core.Definitions;

// An upgrade describes the complete rank bonus. Rerolling extra groups never consumes it.
public sealed record ForgeRecipe(string Id, string Item, string Mode, int Silver = 0, double Chance = 1,
    int FailureSilver = 0, string Material = "", int Quantity = 0, int FailureQuantity = 0,
    int FromRank = 0, Dictionary<StatType, int>? Stats = null, string Table = "",
    int[]? Locked = null, int MaxGroups = 3, int Rolls = 1, ForgeOffer[]? Offers = null,
    Dictionary<StatType,int>? Targets = null)
{
    public IReadOnlyList<AffixDefinition> Bonuses() =>
        (Stats ?? []).Select(x => (AffixDefinition)new StatModifierAffix(x.Key, ModifierValue.Add(x.Value))).ToArray();
}

// Each offer is a complete alternative. Amounts refer to one attempt, never a
// surcharge on the base recipe or a second payment on adoption.
public sealed record ForgeFee(int Silver = 0, int Yuanbao = 0, int Quantity = 0)
{
    public bool Charged => Silver > 0 || Yuanbao > 0 || Quantity > 0;
    public bool Within(ForgeFee ceiling) => Silver >= 0 && Silver <= ceiling.Silver &&
        Yuanbao >= 0 && Yuanbao <= ceiling.Yuanbao && Quantity >= 0 && Quantity <= ceiling.Quantity;
    public static ForgeFee operator +(ForgeFee a, ForgeFee b) =>
        new(checked(a.Silver + b.Silver), checked(a.Yuanbao + b.Yuanbao), checked(a.Quantity + b.Quantity));
}

public sealed record ForgeOffer(string Label, ForgeFee Success, double Chance = 1, ForgeFee? Failure = null,
    ForgeFee? Keep = null, int MaxDraws = 0, int MinGroups = 0, int MaxGroups = 32,
    int MinRank = 0, int MaxRank = 100, int MinRound = 1, int MaxRound = int.MaxValue,
    int MinLevel = 0, int MaxLevel = int.MaxValue, int WearerLevel = 0)
{
    public bool Matches(int groups, int rank, int round, int level, int wearerLevel) =>
        groups >= MinGroups && groups <= MaxGroups && rank >= MinRank && rank <= MaxRank &&
        round >= MinRound && round <= MaxRound && level >= MinLevel && level <= MaxLevel &&
        wearerLevel >= WearerLevel;
}
