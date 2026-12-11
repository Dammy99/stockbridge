using Microsoft.EntityFrameworkCore;
using StockBridge.Core.Abstractions;
using StockBridge.Core.Domain;
using StockBridge.Core.Integration;
using StockBridge.Core.Messaging;

namespace StockBridge.Core.Handlers;

public sealed class CancelErpOrderHandler(
    IStockBridgeDb db,
    IErpClient erp,
    SyncQueue queue,
    TimeProvider clock) : IOutboxHandler
{
    public string Type => OutboxTypes.CancelErpOrder;

    public async Task HandleAsync(OutboxMessage message, CancellationToken cancellationToken)
    {
        var command = JsonDefaults.Deserialize<CancelErpOrderCommand>(message.Payload, JsonDefaults.Web);
        var order = await db.Orders.FirstOrDefaultAsync(o => o.ShopifyOrderId == command.ShopifyOrderId, cancellationToken)
            ?? throw new PermanentException($"Order {command.ShopifyOrderId} does not exist.");

        if (order.Status == OrderSyncStatus.Cancelled)
        {
            return;
        }

        if (order.ErpOrderId is null)
        {
            if (order.Status == OrderSyncStatus.Failed)
            {
                order.MarkCancelled(clock.GetUtcNow());
                return;
            }

            throw new ParkException($"Order {order.ShopifyOrderId} has not reached the ERP yet.");
        }

        await erp.CancelOrderAsync(order.ErpOrderId, message.IdempotencyKey, cancellationToken);
        order.MarkCancelled(clock.GetUtcNow());

        var reservations = await db.Reservations
            .Where(r => r.ShopifyOrderId == order.ShopifyOrderId)
            .ToListAsync(cancellationToken);

        db.Reservations.RemoveRange(reservations);

        foreach (var sku in order.Lines.Select(l => l.Sku).Distinct(StringComparer.Ordinal))
        {
            await queue.PushStockAsync(sku, message.CorrelationId, cancellationToken);
        }
    }
}
