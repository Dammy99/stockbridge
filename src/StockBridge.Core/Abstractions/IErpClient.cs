namespace StockBridge.Core.Abstractions;

public interface IErpClient
{
    Task<ErpOrderResult> CreateOrderAsync(ErpOrderRequest request, string idempotencyKey, CancellationToken cancellationToken);

    Task<ErpOrderResult> CancelOrderAsync(string erpOrderId, string idempotencyKey, CancellationToken cancellationToken);

    IAsyncEnumerable<ErpStockItem> GetAllStockAsync(CancellationToken cancellationToken);
}

public sealed record ErpOrderRequest(string ExternalId, string Reference, IReadOnlyList<ErpOrderLineRequest> Lines);

public sealed record ErpOrderLineRequest(string Sku, int Quantity, decimal UnitPrice);

public sealed record ErpOrderResult(string OrderId, string Status, long StockSequence, IReadOnlyDictionary<string, long>? SkuSequences = null)
{
    public long SequenceFor(string sku) => SkuSequences?.GetValueOrDefault(sku) is { } sequence and > 0 ? sequence : StockSequence;
}

public sealed record ErpStockItem(string Sku, int Available, long Sequence, DateTimeOffset UpdatedAt);
