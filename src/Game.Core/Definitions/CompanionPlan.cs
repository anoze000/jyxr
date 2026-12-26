using Game.Core.Model;

namespace Game.Core.Definitions;

// Ownership is roster membership. This definition only grants the right to establish a link.
public sealed record CompanionPlan(string Id, string Actor, string[] Skills, int MinLevel = 1,
    Dictionary<StatType,int>? Requirements = null, string[]? Masters = null,
    string OnFailure = "retain", int SharePercent = 0, bool RestoreOnLevel = false,
    bool InitiallyEnabled = true, bool TrainInner = true, int? CastBase = null, int InsightDivisor = 0);
