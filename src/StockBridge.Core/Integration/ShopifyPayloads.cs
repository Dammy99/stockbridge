using System.Globalization;
using System.Text.Json.Serialization;

namespace StockBridge.Core.Integration;

public sealed record ShopifyOrderPayload(
    long Id,
    string? Name,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    DateTimeOffset? CancelledAt,
    string? Currency,
    string? TotalPrice,
    IReadOnlyList<ShopifyLineItemPayload> LineItems)
{
    [JsonIgnore]
    public decimal TotalAmount => ParseMoney(TotalPrice);

    internal static decimal ParseMoney(string? value) =>
        decimal.TryParse(value, NumberStyles.Number, CultureInfo.InvariantCulture, out var amount) ? amount : 0m;
}

public sealed record ShopifyLineItemPayload(long? Id, string? Sku, string? Title, int Quantity, string? Price, long? VariantId)
{
    [JsonIgnore]
    public decimal UnitPrice => ShopifyOrderPayload.ParseMoney(Price);
}

public sealed record ShopifyProductPayload(
    long Id,
    string Title,
    DateTimeOffset? UpdatedAt,
    IReadOnlyList<ShopifyVariantPayload> Variants);

public sealed record ShopifyVariantPayload(long Id, string? Sku, string? Title, long InventoryItemId, int? InventoryQuantity);

public sealed record ShopifyInventoryLevelPayload(long InventoryItemId, long LocationId, int? Available, DateTimeOffset UpdatedAt);

public sealed record ErpStockChangedPayload(string EventId, string Sku, int Available, long Sequence, DateTimeOffset OccurredAt);
