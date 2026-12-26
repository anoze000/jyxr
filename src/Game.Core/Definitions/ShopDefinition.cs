namespace Game.Core.Definitions;

public sealed record ShopDefinition
{
    public required string Id { get; init; }

    public required string Name { get; init; }

    public string? Music { get; init; }

    public string? Background { get; init; }

    public bool EnableBuyback { get; init; }

    public IReadOnlyList<ShopProductDefinition> Products { get; init; } = [];
}

public sealed record ClaimPool(string Id, int Limit, IReadOnlyList<Game.Core.Model.ShopProductKey> Products);

public sealed record ShopProductDefinition
{
    public required string Id { get; init; }

    public required RewardDefinition Reward { get; init; }

    [System.Text.Json.Serialization.JsonIgnore]
    public ClaimPool? Pool { get; private set; }

    public void BindPool(ClaimPool pool) => Pool = pool;

    [System.Text.Json.Serialization.JsonIgnore]
    public string? PaymentKey { get; private set; }

    public void BindPayment(string key) => PaymentKey = key;

    public int? MaxClaims { get; init; }

    public int? RefreshDays { get; init; }

    public string? RequiredStoryId { get; init; }

    public int? Price { get; init; }

    public int? PremiumPrice { get; init; }
}
