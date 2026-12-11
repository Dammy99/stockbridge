using StockBridge.Core.Integration;

namespace StockBridge.Core.Abstractions;

public interface IShopifyClient
{
    Task<int?> GetAvailableAsync(long inventoryItemId, CancellationToken cancellationToken);

    Task<SetStockResult> SetAvailableAsync(
        long inventoryItemId,
        int quantity,
        int expectedCurrent,
        string idempotencyKey,
        CancellationToken cancellationToken);

    Task<string> StartVariantExportAsync(CancellationToken cancellationToken);

    Task<BulkOperationInfo> GetBulkOperationAsync(string bulkOperationId, CancellationToken cancellationToken);

    IAsyncEnumerable<ShopifyVariantSnapshot> ReadVariantExportAsync(Uri url, CancellationToken cancellationToken);

    IAsyncEnumerable<ShopifyOrderPayload> GetOrdersUpdatedSinceAsync(DateTimeOffset since, CancellationToken cancellationToken);

    Task<IReadOnlyList<string>> EnsureWebhooksAsync(
        Uri callbackUrl,
        IReadOnlyCollection<string> topics,
        CancellationToken cancellationToken);
}

public sealed record SetStockResult(bool Applied, int? ActualQuantity)
{
    public static SetStockResult Success { get; } = new(true, null);

    public static SetStockResult Stale(int? actual) => new(false, actual);
}

public sealed record BulkOperationInfo(string Id, string Status, long ObjectCount, Uri? Url, string? ErrorCode)
{
    public bool IsCompleted => string.Equals(Status, "COMPLETED", StringComparison.OrdinalIgnoreCase);

    public bool IsFailed => Status.ToUpperInvariant() is "FAILED" or "CANCELED" or "CANCELLED" or "EXPIRED";
}

public sealed record ShopifyVariantSnapshot(
    long VariantId,
    long ProductId,
    string ProductTitle,
    string? VariantTitle,
    string? Sku,
    long InventoryItemId,
    int? Available,
    DateTimeOffset? UpdatedAt);
