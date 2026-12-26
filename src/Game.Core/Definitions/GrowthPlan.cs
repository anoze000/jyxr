using Game.Core.Model;
using Game.Core.Model.Character;

namespace Game.Core.Definitions;

public sealed record GrowthGate(int Round = 1, int Silver = 0, string Item = "", int Quantity = 0);
public sealed record GrowthStep(int Cost, int Points = 2, Dictionary<StatType, int>? Stats = null,
    Dictionary<string, int>? Credits = null, GrowthGate? Gate = null);
public sealed record SkillCapacity(int External, int Internal, int Round = 1, string Template = "");
public sealed record GrowthChoice(string Id, string Group, string Label, string Template = "",
    Dictionary<StatType, int>? Stats = null, int Points = 0, string Credit = "", int Spend = 0,
    string Gift = "", int Quantity = 0, int MinLevel = 1, int Round = 1);

public sealed record GrowthPlan(string Id, string Actor, GrowthStep[] Steps, bool Strict = false,
    SkillCapacity[]? Capacities = null, bool RejectOverflow = false, GrowthChoice[]? Choices = null)
{
    public int MaxLevel => Steps.Length + 1;
    public int Start(int level) => Steps.Take(level - 1).Sum(x => x.Cost);
    public int Minimum(int level) => checked(Start(level) + (Strict && level > 1 ? 1 : 0));

    public SkillCapacity? Capacity(string? template, int round) => Capacities?
        .Where(c => c.Round <= round && (c.Template == "" || c.Template == (template ?? CharacterExperienceProgression.DefaultGrowTemplateId)))
        .OrderByDescending(c => c.Template != "").ThenByDescending(c => c.Round).FirstOrDefault();

    public GrowthGate? Pending(CharacterInstance actor) =>
        actor.Level < MaxLevel && actor.GrowthUnlocked < actor.Level + 1 ? Steps[actor.Level - 1].Gate : null;
}
