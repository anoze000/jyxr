using System.Collections.Immutable;

namespace Game.Core.Definitions;

// Ordered grants. Each pool has exactly one draw; an explicit empty prize owns its weight.
public sealed record BattleRewards(ImmutableArray<BattlePrize> Grants, string Scope = "profile",
    int? Limit = null, string Count = "win", bool Show = true);

public sealed record BattlePrize(string Kind, string? Id = null, int Amount = 1, bool First = false,
    ImmutableArray<BattleDrop>? Pool = null);

public sealed record BattleDrop(int Weight, string? Item = null, int Amount = 1);
