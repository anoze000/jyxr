using System.Text.Json.Serialization;
using Game.Core.Abstractions;
using Game.Core.Definitions;
using Game.Core.Model;

namespace Game.Core.Battle;

// One immutable receipt per confirmed hit. Dealt may include credited secondary losses.
public readonly record struct DamageReceipt(int Requested, int Incoming, int Actual, int Dealt, int Energy = 0);

public sealed record DamageAllocation(string Unit, int Assigned, int Actual);
public sealed record DamageRoute(string Mode, int Before, int Remaining, int Discarded,
    IReadOnlyList<DamageAllocation> Parts);
public sealed record DamageAbsorption(string Pool, int Before, int Wanted, int Spent, int Prevented, int Remaining);
public sealed record ResourceReceipt(string From, string To, string Resource, string Mode, int Requested,
    int Debited, int Offered, int Received, int Overflow, int LimitMoved, int Clipped, int ShieldLevels);

public abstract record SettlementEffect : BattleEffectDefinition
{
    internal abstract BattleDamageResponse Response { get; }
    internal bool Allowed(BattleHookContext context) =>
        context.DamageSpec.Allows(Response) && context.DamageSpec.Origin == BattleDamageOrigin.Skill &&
        context.Source is { } source && context.Target is { } target && context.Unit.IsAlive &&
        context.DamageAmount > 0 && (this is ResourceFlowEffect
            ? context.Unit == source && BattleState.AreEnemies(source, target) &&
                (this is not ResourceFlowEffect { ExcludeSelfImpact: true } || context.Skill?.CanImpactSelf == false)
            : context.Unit == target && (this is not RouteDamageEffect { EnemiesOnly: true } ||
                BattleState.AreEnemies(source, target)));
}

public sealed record RouteDamageEffect(BattleUnitSelectorDefinition Target, string Mode = "transfer",
    double Rate = 1, int? Cap = null, int MinimumAllies = 1, double Threshold = 0,
    string Remainder = "primary", bool KeepAlive = false, bool IncludeInAttack = false,
    bool TriggerTaken = true, bool EnemiesOnly = true) : SettlementEffect
{
    internal override BattleDamageResponse Response => Mode == "share"
        ? BattleDamageResponse.Share : BattleDamageResponse.Transfer;
}

public sealed record AbsorbDamageEffect(double Rate = 1, double PerUnit = 1, string? BuffId = null,
    bool ScaleByMaxMp = false, string CostRounding = "ceil", int? Cap = null,
    double AboveMpRatio = 0) : SettlementEffect
{
    internal override BattleDamageResponse Response => BattleDamageResponse.Absorb;
}

// A bounded contest interpolates one rate between two endpoints using base attributes.
public sealed record FlowContest(StatType Attack, StatType Defence, double Low, double High,
    int Spread = 100, double? BehindLow = null, double? BehindHigh = null);
public sealed record FlowAmount(string Basis, double Rate = 1, int? Cap = null,
    double? SourceMpCap = null, bool PerDistance = false, string? DoubleIfLearned = null,
    FlowContest? Contest = null);

public sealed record OverflowShield(string BuffId, double PerLevel, int Turns, bool ScaleByMaxMp = false)
{
    [JsonIgnore] public BuffDefinition Buff { get; private set; } = null!;
    internal void Resolve(IContentRepository repository) => Buff = repository.GetBuff(BuffId);
}

public sealed record ResourceFlowEffect(string Resource, FlowAmount Amount, string Mode = "recover",
    int? Range = null, string? ExtendWith = null, FlowAmount? Extra = null,
    OverflowShield? Shield = null, bool Permanent = false, int? Floor = null,
    bool FitReceiver = false, bool ScaleCurrent = false,
    int TransferMpCost = 0, bool ExcludeSelfImpact = false) : SettlementEffect
{
    internal override BattleDamageResponse Response => Mode == "recover" && Resource == "hp"
        ? BattleDamageResponse.Lifesteal : BattleDamageResponse.Transfer;
    public override void Resolve(IContentRepository contentRepository) => Shield?.Resolve(contentRepository);
}
