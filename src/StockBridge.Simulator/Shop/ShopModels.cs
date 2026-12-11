namespace StockBridge.Simulator.Shop;

public sealed class ShopProduct
{
    public required long Id { get; init; }
    public required string Title { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public List<ShopVariant> Variants { get; } = [];
}

public sealed class ShopVariant
{
    public required long Id { get; init; }
    public required long ProductId { get; init; }
    public required long InventoryItemId { get; init; }
    public string? Sku { get; set; }
    public required string Title { get; init; }
    public decimal Price { get; init; }
    public int Available { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}

public sealed class ShopOrder
{
    public required long Id { get; init; }
    public required string Name { get; init; }
    public required string Currency { get; init; }
    public DateTimeOffset CreatedAt { get; init; }
    public DateTimeOffset UpdatedAt { get; set; }
    public DateTimeOffset? CancelledAt { get; set; }
    public required IReadOnlyList<ShopOrderLine> Lines { get; init; }

    public decimal Total => Lines.Sum(l => l.Price * l.Quantity);
}

public sealed record ShopOrderLine(long Id, long VariantId, long InventoryItemId, string? Sku, string Title, int Quantity, decimal Price);

public sealed record BulkOperation(string Id, DateTimeOffset CreatedAt, DateTimeOffset CompletesAt, string Content, int ObjectCount);

public sealed record WebhookSubscription(string Id, string Topic, string Uri);

public sealed record WebhookDelivery(
    string WebhookId,
    string EventId,
    string Topic,
    byte[] Body,
    DateTimeOffset TriggeredAt,
    bool ValidSignature)
{
    public int? StatusCode { get; set; }
    public DateTimeOffset? DeliveredAt { get; set; }
}

public sealed record StockChange(ShopVariant Variant, int Before, int After);
