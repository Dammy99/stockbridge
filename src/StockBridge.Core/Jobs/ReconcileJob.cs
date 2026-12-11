using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using StockBridge.Core.Abstractions;
using StockBridge.Core.Domain;
using StockBridge.Core.Handlers;
using StockBridge.Core.Integration;
using StockBridge.Core.Messaging;
using StockBridge.Core.Stock;

namespace StockBridge.Core.Jobs;

public sealed class ReconcileJob(
    IStockBridgeDb db,
    IErpClient erp,
    IShopifyClient shopify,
    CatalogExport export,
    StockService stock,
    SyncQueue queue,
    TimeProvider clock) : IJob
{
    private static readonly TimeSpan FirstRunLookback = TimeSpan.FromDays(1);
    private static readonly TimeSpan CursorOverlap = TimeSpan.FromMinutes(5);

    public JobKind Kind => JobKind.Reconcile;

    public async Task<string> RunAsync(JobRun run, CancellationToken cancellationToken)
    {
        var correlationId = $"reconcile-{run.Id}";
        var exported = await export.RunAsync(run, cancellationToken);
        var recoveredOrders = await RecoverOrdersAsync(run, cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
        var erpUpdated = await RefreshErpStockAsync(cancellationToken);
        var (drifts, pushes) = await CompareStockAsync(exported.ShopifyAvailableBySku, correlationId, cancellationToken);
        await db.SaveChangesAsync(cancellationToken);

        return string.Create(
            CultureInfo.InvariantCulture,
            $"{exported.Variants} variants checked, {erpUpdated} ERP snapshots updated, {drifts} drifted, {pushes} corrections queued, {recoveredOrders} missed order events recovered.");
    }

    private async Task<int> RefreshErpStockAsync(CancellationToken cancellationToken)
    {
        var updated = 0;
        await foreach (var item in erp.GetAllStockAsync(cancellationToken))
        {
            var state = await stock.GetOrCreateStateAsync(item.Sku, cancellationToken);
            if (state.ApplyErpSnapshot(item.Available, item.Sequence, item.UpdatedAt))
            {
                await stock.ReleaseReflectedReservationsAsync(state, cancellationToken);
                updated++;
            }
        }

        await db.SaveChangesAsync(cancellationToken);
        return updated;
    }

    private async Task<(int Drifts, int Pushes)> CompareStockAsync(
        IReadOnlyDictionary<string, int> shopifyAvailable,
        string correlationId,
        CancellationToken cancellationToken)
    {
        var drifts = 0;
        var pushes = 0;
        var now = clock.GetUtcNow();

        foreach (var (sku, actual) in shopifyAvailable)
        {
            var view = await stock.GetViewAsync(sku, cancellationToken);
            if (view is null)
            {
                continue;
            }

            if (await DriftRecorder.RecordAsync(db, sku, view.Target, actual, now, cancellationToken))
            {
                drifts++;
                pushes++;
                await queue.PushStockAsync(sku, correlationId, cancellationToken);
            }
            else
            {
                view.State.RecordInSync(view.Target, now);
            }
        }

        return (drifts, pushes);
    }

    private async Task<int> RecoverOrdersAsync(JobRun run, CancellationToken cancellationToken)
    {
        var lastRun = await db.JobRuns
            .Where(j => j.Kind == JobKind.Reconcile && j.Status == JobStatus.Succeeded && j.Id != run.Id)
            .OrderByDescending(j => j.StartedAt)
            .Select(j => j.StartedAt)
            .FirstOrDefaultAsync(cancellationToken);

        var now = clock.GetUtcNow();
        var since = lastRun is { } previous ? previous - CursorOverlap : now - FirstRunLookback;
        var recovered = 0;

        await foreach (var order in shopify.GetOrdersUpdatedSinceAsync(since, cancellationToken))
        {
            var known = await db.Orders
                .Where(o => o.ShopifyOrderId == order.Id)
                .Select(o => new { o.Status })
                .FirstOrDefaultAsync(cancellationToken);

            if (known is null)
            {
                recovered += await EnqueueAsync(Topics.OrderCreated, order, now, cancellationToken);
            }
            else if (order.CancelledAt is not null
                && known.Status is not (OrderSyncStatus.CancelRequested or OrderSyncStatus.Cancelled))
            {
                recovered += await EnqueueAsync(Topics.OrderCancelled, order, now, cancellationToken);
            }
        }

        return recovered;
    }

    private async Task<int> EnqueueAsync(string topic, ShopifyOrderPayload order, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var deliveryId = string.Create(
            CultureInfo.InvariantCulture,
            $"reconcile-{topic.Replace('/', '-')}-{order.Id}-{order.UpdatedAt.ToUnixTimeMilliseconds()}");

        if (await db.InboxMessages.AnyAsync(m => m.DeliveryId == deliveryId, cancellationToken))
        {
            return 0;
        }

        db.InboxMessages.Add(InboxMessage.Receive(
            MessageSource.Reconciliation,
            topic,
            deliveryId,
            AggregateKeys.Order(order.Id),
            JsonSerializer.Serialize(order, JsonDefaults.Shopify),
            now,
            triggeredAt: order.UpdatedAt));

        return 1;
    }
}
