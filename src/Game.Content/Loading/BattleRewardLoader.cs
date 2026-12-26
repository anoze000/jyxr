using Game.Core.Definitions;

namespace Game.Content.Loading;

internal static partial class BattleModeLoader
{
    private static BattleRewards? ValidateRewards(ModContentInput owner, Entry entry, InMemoryContentRepository repo)
    {
        if (entry.Rewards is not { } policy) return null;
        if (!owner.EnableRewards) throw Error(owner, $"{entry.Id} 奖励需要本包必选 battle.modes 1.11。");
        if (policy.Scope is not ("profile" or "save" or "round") || policy.Count is not ("win" or "gain") ||
            policy.Limit is <= 0 || policy.Grants.IsDefault || policy.Grants.Length > 128)
            throw Error(owner, $"{entry.Id} 奖励作用域、计次、限次或奖励条数无效。");

        foreach (var grant in policy.Grants)
        {
            if (grant == null || grant.Amount <= 0 || (grant.Kind == "drop") != grant.Pool.HasValue)
                throw Error(owner, $"{entry.Id} 奖励数量或掉落池无效。");
            var key = grant.Id;
            bool valid = grant.Kind switch
            {
                "silver" => key == null,
                "experience" => key is null or "leader" || key == "best" && entry.Statistics != null,
                "item" => key != null && repo.Items.ContainsKey(key),
                "unlock" => key != null && Valid(key) && grant.Amount == 1,
                "skillCap" => key != null && repo.ExternalSkills.ContainsKey(key) != repo.InternalSkills.ContainsKey(key),
                "drop" => key == null && grant.Amount == 1 && grant.Pool is { Length: > 0 and <= 256 } pool &&
                    pool.All(d => d != null && d.Weight > 0 && d.Amount > 0 &&
                        (d.Item == null ? d.Amount == 1 : repo.Items.ContainsKey(d.Item))) &&
                    pool.Sum(d => (long)d.Weight) <= int.MaxValue,
                _ => false
            };
            if (!valid) throw Error(owner, $"{entry.Id} 奖励 {grant.Kind}/{key} 目标、权重或数量无效；最佳队员需要 statistics。");
        }
        return policy;
    }
}
