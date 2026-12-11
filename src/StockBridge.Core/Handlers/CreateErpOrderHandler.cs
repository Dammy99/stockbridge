using Microsoft.EntityFrameworkCore;
using StockBridge.Core.Abstractions;
using StockBridge.Core.Domain;
using StockBridge.Core.Integration;
using StockBridge.Core.Messaging;
using StockBridge.Core.Stock;

namespace StockBridge.Core.Handlers;

public sealed class CreateErpOrderHandler(
    IStockBridgeDb db,
    IErpClient erp,
    SyncQueue queue,
    StockService stock,
    TimeProvider clock) : IOutboxHandler
{
    public string Type => OutboxTypes.CreateErpOrder;

    public async Task HandleAsync(OutboxMessage message, CancellationToken cancellationToken)
    {
        var command = JsonDefaults.Deserialize<CreateErpOrderCommand>(message.Payload, JsonDefaults.Web);
        var order = await db.Orders.FirstOrDefaultAsync(o => o.ShopifyOrderId == command.ShopifyOrderId, cancellationToken)
            ?? throw new PermanentException($"Order {command.ShopifyOrderId} does not exist.");

        if (order.ErpOrderId is not null)
        {
            return;
        }

        var request = new ErpOrderRequest(
            order.ShopifyOrderId.ToString(System.Globalization.CultureInfo.InvariantCulture),
            order.OrderName,
            [.. order.Lines.Select(l => new ErpOrderLineRequest(l.Sku, l.Quantity, l.UnitPrice))]);

        ErpOrderResult result;
        try
        {
            result = await erp.CreateOrderAsync(request, message.IdempotencyKey, cancellationToken);
        }
        catch (IntegrationException ex) when (!ex.IsTransient)
        {
            await ReleaseFailedOrderAsync(order, message.CorrelationId, cancellationToken);
            throw;
        }

        order.MarkSentToErp(result.OrderId, clock.GetUtcNow());

        var reservations = await db.Reservations
            .Where(r => r.ShopifyOrderId == order.ShopifyOrderId)
            .ToListAsync(cancellationToken);

        foreach (var reservation in reservations)
        {
            reservation.ConfirmApplied(result.SequenceFor(reservation.Sku));
        }

        foreach (var sku in order.Lines.Select(l => l.Sku).Distinct(StringComparer.Ordinal))
        {
            var state = await stock.GetOrCreateStateAsync(sku, cancellationToken);
            await stock.ReleaseReflectedReservationsAsync(state, cancellationToken);
            await queue.PushStockAsync(sku, message.CorrelationId, cancellationToken);
        }
    }

    private async Task ReleaseFailedOrderAsync(OrderSync order, string? correlationId, CancellationToken cancellationToken)
    {
        order.MarkFailed(clock.GetUtcNow());
        var reservations = await db.Reservations
            .Where(r => r.ShopifyOrderId == order.ShopifyOrderId)
            .ToListAsync(cancellationToken);
        db.Reservations.RemoveRange(reservations);

        foreach (var sku in order.Lines.Select(l => l.Sku).Distinct(StringComparer.Ordinal))
        {
            await queue.PushStockAsync(sku, correlationId, cancellationToken);
        }

        await db.SaveChangesAsync(cancellationToken);
    }
}
