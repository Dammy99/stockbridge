using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using StockBridge.Core.Abstractions;
using StockBridge.Core.Domain;
using StockBridge.Core.Integration;
using StockBridge.Core.Messaging;

namespace StockBridge.Core.Handlers;

public sealed partial class OrderCreatedHandler(
    IStockBridgeDb db,
    SyncQueue queue,
    TimeProvider clock,
    ILogger<OrderCreatedHandler> logger) : IInboxHandler
{
    public string Topic => Topics.OrderCreated;

    public async Task HandleAsync(InboxMessage message, CancellationToken cancellationToken)
    {
        var payload = JsonDefaults.Deserialize<ShopifyOrderPayload>(message.Payload, JsonDefaults.Shopify);

        if (await db.Orders.AnyAsync(o => o.ShopifyOrderId == payload.Id, cancellationToken))
        {
            LogAlreadyKnown(payload.Id);
            return;
        }

        var now = clock.GetUtcNow();
        var lines = payload.LineItems
            .Where(item => !string.IsNullOrWhiteSpace(item.Sku) && item.Quantity > 0)
            .Select(item => new OrderLine(item.Sku!.Trim(), item.Title ?? item.Sku!, item.Quantity, item.UnitPrice))
            .ToList();

        var skipped = payload.LineItems.Count - lines.Count;
        if (skipped > 0)
        {
            LogLinesWithoutSku(payload.Id, skipped);
        }

        var order = OrderSync.Receive(
            payload.Id,
            payload.Name ?? $"#{payload.Id}",
            payload.TotalAmount,
            payload.Currency ?? "USD",
            payload.CreatedAt,
            payload.UpdatedAt,
            lines,
            now);

        db.Orders.Add(order);

        if (order.Status == OrderSyncStatus.Skipped)
        {
            return;
        }

        foreach (var line in lines)
        {
            db.Reservations.Add(Reservation.Hold(payload.Id, line.Sku, line.Quantity, now));
        }

        queue.CreateErpOrder(payload.Id, message.CorrelationId);

        if (payload.CancelledAt is { } cancelledAt)
        {
            order.RequestCancellation(cancelledAt, payload.UpdatedAt, now);
            queue.CancelErpOrder(payload.Id, message.CorrelationId);
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Order {OrderId} is already known; delivery ignored")]
    private partial void LogAlreadyKnown(long orderId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Order {OrderId} has {Count} line(s) without SKU; they are not sent to the ERP")]
    private partial void LogLinesWithoutSku(long orderId, int count);
}
