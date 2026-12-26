using Game.Core.Persistence;

namespace Game.Core.Model;

public sealed class ShopState
{
    private readonly Dictionary<ShopProductKey, int> _purchasedQuantities = [];
    private readonly Dictionary<ShopProductKey, int> _periodStarts = [];

    public IReadOnlyDictionary<ShopProductKey, int> PurchasedQuantities => _purchasedQuantities;

    public static ShopState Restore(ShopStateRecord? record)
    {
        var state = new ShopState();
        if (record is null)
        {
            return state;
        }

        foreach (var purchase in record.Purchases ?? [])
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(purchase.ShopId);
            ArgumentException.ThrowIfNullOrWhiteSpace(purchase.ProductId);
            ArgumentOutOfRangeException.ThrowIfNegative(purchase.Quantity);
            ArgumentOutOfRangeException.ThrowIfNegative(purchase.PeriodStartDay);
            if (purchase.Quantity > 0)
            {
                var key = new ShopProductKey(purchase.ShopId, purchase.ProductId);
                state._purchasedQuantities.Add(key, purchase.Quantity);
                if (purchase.PeriodStartDay > 0) state._periodStarts.Add(key, purchase.PeriodStartDay);
            }
        }

        return state;
    }

    public int GetPurchasedQuantity(string shopId, string productId, int? periodStartDay = null)
    {
        var key = CreateKey(shopId, productId);
        if (periodStartDay is int day && day != _periodStarts.GetValueOrDefault(key)) return 0;
        return _purchasedQuantities.GetValueOrDefault(key);
    }

    public void AddPurchasedQuantity(string shopId, string productId, int quantity, int? periodStartDay = null)
    {
        var key = CreateKey(shopId, productId);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(quantity);
        ArgumentOutOfRangeException.ThrowIfNegative(periodStartDay.GetValueOrDefault());
        _purchasedQuantities[key] = checked(GetPurchasedQuantity(shopId, productId, periodStartDay) + quantity);
        if (periodStartDay is > 0) _periodStarts[key] = periodStartDay.Value;
        else _periodStarts.Remove(key);
    }

    public ShopStateRecord ToRecord() =>
        new(_purchasedQuantities
            .OrderBy(static entry => entry.Key.ShopId, StringComparer.Ordinal)
            .ThenBy(static entry => entry.Key.ProductId, StringComparer.Ordinal)
            .Select(entry => new ShopPurchaseRecord(
                entry.Key.ShopId,
                entry.Key.ProductId,
                entry.Value) { PeriodStartDay = _periodStarts.GetValueOrDefault(entry.Key) })
            .ToArray());

    private static ShopProductKey CreateKey(string shopId, string productId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(shopId);
        ArgumentException.ThrowIfNullOrWhiteSpace(productId);
        return new ShopProductKey(shopId, productId);
    }
}

public readonly record struct ShopProductKey(string ShopId, string ProductId);
