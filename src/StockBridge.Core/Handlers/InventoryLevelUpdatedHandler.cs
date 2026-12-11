using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using StockBridge.Core.Abstractions;
using StockBridge.Core.Domain;
using StockBridge.Core.Integration;
using StockBridge.Core.Messaging;
using StockBridge.Core.Stock;

namespace StockBridge.Core.Handlers;

public sealed partial class InventoryLevelUpdatedHandler(
    IStockBridgeDb db,
    StockService stock,
    SyncQueue queue,
    ILogger<InventoryLevelUpdatedHandler> logger) : IInboxHandler
{
    public string Topic => Topics.InventoryLevelUpdated;

    public async Task HandleAsync(InboxMessage message, CancellationToken cancellationToken)
    {
        var payload = JsonDefaults.Deserialize<ShopifyInventoryLevelPayload>(message.Payload, JsonDefaults.Shopify);
        if (payload.Available is not { } available)
        {
            return;
        }

        var mapping = await db.ProductMappings
            .Where(m => m.InventoryItemId == payload.InventoryItemId && m.IsSyncable)
            .FirstOrDefaultAsync(cancellationToken);

        if (mapping?.Sku is not { } sku)
        {
            LogUnmapped(payload.InventoryItemId);
            return;
        }

        var state = await stock.GetOrCreateStateAsync(sku, cancellationToken);
        if (!state.ApplyShopifyObservation(available, payload.UpdatedAt))
        {
            LogStale(sku, payload.UpdatedAt);
            return;
        }

        await queue.ScheduleDriftCheckAsync(sku, message.CorrelationId, cancellationToken);
    }

    [LoggerMessage(Level = LogLevel.Debug, Message = "Inventory item {InventoryItemId} is not mapped to a syncable SKU")]
    private partial void LogUnmapped(long inventoryItemId);

    [LoggerMessage(Level = LogLevel.Debug, Message = "Stale inventory update for {Sku} at {UpdatedAt} skipped")]
    private partial void LogStale(string sku, DateTimeOffset updatedAt);
}
