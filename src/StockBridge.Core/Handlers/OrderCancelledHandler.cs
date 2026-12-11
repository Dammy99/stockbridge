using Microsoft.EntityFrameworkCore;
using StockBridge.Core.Abstractions;
using StockBridge.Core.Domain;
using StockBridge.Core.Integration;
using StockBridge.Core.Messaging;

namespace StockBridge.Core.Handlers;

public sealed class OrderCancelledHandler(IStockBridgeDb db, SyncQueue queue, TimeProvider clock) : IInboxHandler
{
    public string Topic => Topics.OrderCancelled;

    public async Task HandleAsync(InboxMessage message, CancellationToken cancellationToken)
    {
        var payload = JsonDefaults.Deserialize<ShopifyOrderPayload>(message.Payload, JsonDefaults.Shopify);

        var order = await db.Orders.FirstOrDefaultAsync(o => o.ShopifyOrderId == payload.Id, cancellationToken)
            ?? throw new ParkException($"Order {payload.Id} has not been received yet.");

        if (order.IsCancellationRequested)
        {
            return;
        }

        var now = clock.GetUtcNow();
        var wasSkipped = order.Status == OrderSyncStatus.Skipped;
        order.RequestCancellation(payload.CancelledAt ?? payload.UpdatedAt, payload.UpdatedAt, now);

        var reservations = await db.Reservations
            .Where(r => r.ShopifyOrderId == payload.Id)
            .ToListAsync(cancellationToken);

        foreach (var reservation in reservations)
        {
            reservation.Cancel();
        }

        if (!wasSkipped)
        {
            queue.CancelErpOrder(payload.Id, message.CorrelationId);
        }
    }
}
