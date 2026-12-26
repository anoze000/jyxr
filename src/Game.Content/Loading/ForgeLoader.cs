using Game.Core.Definitions;
using static Game.Content.Loading.ProgressionLoader;

namespace Game.Content.Loading;

internal static class ForgeLoader
{
    public static void Bind(IReadOnlyList<ModContentInput> inputs, InMemoryContentRepository repo)
    {
        repo.ForgeReaders = inputs.Where(i => i.EnableForge).Select(i => i.ModId).ToHashSet(StringComparer.Ordinal);
        var sources = new Dictionary<string,string>(StringComparer.Ordinal);
        var plans = new Dictionary<string, List<ForgeRecipe>>(StringComparer.Ordinal);
        foreach (var input in inputs)
        foreach (var r in Read<ForgeRecipe>(input, "forge-recipes.json", input.EnableForge, "equipment.crafting"))
        {
            ContentLoadException Error(string why) => new($"{input.ModId}/forge-recipes.json/{r.Id}：{why}。");
            if (!Key(r.Id) || !Key(r.Item) || !repo.Equipments.ContainsKey(r.Item) ||
                r.Mode is not ("append" or "replace" or "upgrade")) throw Error("配方、装备或操作无效");
            if (!sources.TryAdd(r.Id, input.ModId)) throw Error($"与 {sources[r.Id]} 配方重复");
            if (r.Silver < 0 || r.FailureSilver < 0 || r.FailureSilver > r.Silver ||
                !double.IsFinite(r.Chance) || r.Chance is < 0 or > 1 ||
                r.FailureQuantity < 0 || r.FailureQuantity > r.Quantity ||
                (r.Material == "" ? r.Quantity != 0 : !Key(r.Material) || r.Quantity < 0 || r.Offers == null && r.Quantity == 0 ||
                    !repo.Items.TryGetValue(r.Material, out var material) || material is EquipmentDefinition))
                throw Error("成功费用、失败费用、材料或概率无效");
            if (r.Targets != null && (r.Offers == null || r.Mode != "replace" ||
                r.Targets.Count == 0 || !Stats(r.Targets) || r.Stats != null || r.Table != ""))
                throw Error("定向改造需要高级替换报价及有效属性下限表");
            if (r.Offers is { } offers)
            {
                if (!input.EnableRefining || offers.Length is < 1 or > 32 || r.Silver != 0 || r.Quantity != 0 ||
                    r.Chance != 1 || r.Rolls != 1)
                    throw Error("高级报价需要本包必选 equipment.refining、1–32 档、单组操作，基础价及概率须留空");
                var labels = new HashSet<string>(StringComparer.Ordinal);
                foreach (var offer in offers)
                {
                    if (offer == null || !Key(offer.Label) || !labels.Add(offer.Label) ||
                        !double.IsFinite(offer.Chance) || offer.Chance is < 0 or > 1 ||
                        offer.MaxDraws is < 0 or > 12 ||
                        offer.MaxDraws == 0 && offer.Keep != null ||
                        offer.MaxDraws > 0 && r.Mode == "upgrade" ||
                        offer.MaxDraws > 1 && r.Table == "" ||
                        offer.MinGroups < 0 || offer.MinGroups > offer.MaxGroups || offer.MaxGroups > 32 ||
                        offer.MinRank < 0 || offer.MinRank > offer.MaxRank || offer.MaxRank > 100 ||
                        offer.MinRound < 1 || offer.MinRound > offer.MaxRound ||
                        offer.MinLevel < 0 || offer.MinLevel > offer.MaxLevel || offer.WearerLevel < 0)
                        throw Error("报价名称、候选轮次、概率或前置条件无效");
                    var limit = int.MaxValue / Math.Max(1, offer.MaxDraws);
                    if (offer.Success == null || !offer.Success.Within(new ForgeFee(limit, limit, limit)) ||
                        offer.Failure?.Within(offer.Success) == false || offer.Keep?.Within(offer.Success) == false ||
                        offer.Success.Quantity > 0 && r.Material == "" ||
                        offer.Success.Yuanbao > 0 && !input.EnablePayments)
                        throw Error("费用越界、材料缺失或未必选 economy.payments");
                }
                if (r.Material != "" && offers.All(o => o.Success.Quantity == 0))
                    throw Error("指定的材料没有任何报价使用");
            }
            if (!Stats(r.Stats) || r.MaxGroups is < 1 or > 32 || r.Rolls is < 1 or > 32 ||
                r.Rolls > r.MaxGroups || r.Mode != "append" && r.Rolls != 1 ||
                r.Locked != null && (r.Mode != "replace" || r.Locked.Distinct().Count() != r.Locked.Length ||
                    r.Locked.Any(i => i < 1 || i > r.MaxGroups)))
                throw Error("词条数、锁定组或加成无效");
            if (r.Mode == "upgrade")
            {
                if (r.FromRank is < 0 or > 99 || r.Stats is not {Count: > 0} || r.Table != "")
                    throw Error("升阶需要起始阶及完整加成");
            }
            else if (r.FromRank != 0 ||
                r.Targets == null && (r.Table == "" ? r.Stats is not { Count: 1 } || r.Rolls != 1 :
                    r.Stats != null || !Key(r.Table) || !repo.EquipmentRandomAffixTables.Any(t => t.Id == r.Table)))
                throw Error("追加与替换需要一个指定数值或有效的候选表");
            if (!plans.TryGetValue(r.Item, out var rows)) plans.Add(r.Item, rows = []);
            rows.Add(r);
        }
        foreach (var (item, rows) in plans)
        {
            int next = 0;
            foreach (var recipe in rows.Where(r => r.Mode == "upgrade").OrderBy(r => r.FromRank))
                if (recipe.FromRank != next++)
                    throw new ContentLoadException($"{item} 升阶重复或不连续：" +
                        string.Join("、", rows.Select(r => $"{sources[r.Id]}/{r.Id}")));
            repo.Equipments[item].BindRecipes(rows.ToArray());
        }
        repo.ForgeKeys = sources.Keys.ToHashSet(StringComparer.Ordinal);
    }
}
