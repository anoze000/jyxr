using System.Collections.Frozen;
using Game.Core.Battle;
using Game.Core.Definitions;

namespace Game.Content.Loading;

internal static partial class BattleModeLoader
{
    private sealed record CandidateSpec(bool Move = true, bool Ordinary = true, bool Borrowed = true,
        bool Special = true, bool Support = true, string[]? Items = null, string Fallback = "rest");

    private static BattleCandidateRules ParseCandidates(ModContentInput owner, string id, CandidateSpec spec,
        InMemoryContentRepository repository)
    {
        var fallback = spec.Fallback switch
        {
            "rest" => BattleFallback.Rest,
            "moveRest" when spec.Move => BattleFallback.MoveRest,
            "end" => BattleFallback.End,
            _ => throw Error(owner, $"{id}/candidates 回退无效，moveRest 需要允许移动。")
        };
        var items = new HashSet<string>(StringComparer.Ordinal);
        foreach (var key in spec.Items ?? [])
            if (!Valid(key) || !items.Add(key) || !repository.Items.TryGetValue(key, out var item) ||
                !BattleItemTargeting.IsBattleItem(item) || !BattleCandidatePlanner.Supports(item))
                throw Error(owner, $"{id}/candidates 无效、重复或无法估算的战斗用品：{key}。");
        return new(spec.Move, spec.Ordinary, spec.Borrowed, spec.Special, spec.Support,
            items.ToFrozenSet(StringComparer.Ordinal), fallback);
    }
}
