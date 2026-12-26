using Game.Core.Definitions.Skills;

namespace Game.Core.Definitions;

// Index 0 is the cost at level one. The final row bounds the pool at the cap.
public sealed record MasteryPlan(string Id, string Kind, string Skill, int[] Costs,
    Dictionary<int,int>? Points = null, int? CastBase = null, int InsightDivisor = 0,
    int Bonus = 0, int Chance = 100, bool KeepAtCap = true)
{
    public int MaxLevel => Costs.Length;
    public int Cost(int level) => Costs[Math.Min(level, MaxLevel) - 1];
}

public sealed record PracticePlan(string Id, int Cost, int Limit, int Percent,
    ExternalSkillDefinition? External, InternalSkillDefinition? Internal)
{
    public string Skill => External?.Id ?? Internal!.Id;
}
