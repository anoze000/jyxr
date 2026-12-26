using Game.Core.Definitions;
using static Game.Content.Loading.ProgressionLoader;

namespace Game.Content.Loading;

internal static class PaymentsLoader
{
    private sealed record Offer(string Id, string Shop, string Product);

    public static void Bind(IReadOnlyList<ModContentInput> inputs, InMemoryContentRepository repo)
    {
        repo.PaymentsReaders = inputs.Where(i => i.EnablePayments).Select(i => i.ModId).ToHashSet(StringComparer.Ordinal);
        var keys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var input in inputs)
        foreach (var row in Read<Offer>(input, "payment-offers.json", input.EnablePayments, "economy.payments"))
        {
            var key = $"shop:{input.ModId}:{row.Id}";
            if (!Key(row.Id) || !Key(row.Shop) || !Key(row.Product) || !keys.Add(key) ||
                repo.Shops.GetValueOrDefault(row.Shop)?.Products.SingleOrDefault(p => p.Id == row.Product) is not { } product ||
                product.PaymentKey != null || product.Price is not > 0 || product.PremiumPrice is not > 0 ||
                product.Reward is not ItemRewardDefinition || product.RefreshDays != null || product.MaxClaims is not (null or 1))
                throw new ContentLoadException($"{input.ModId}/payment-offers.json/{row.Id}：须为唯一、非周期的双价物品，限购一次。");
            product.BindPayment(key);
        }
    }
}
