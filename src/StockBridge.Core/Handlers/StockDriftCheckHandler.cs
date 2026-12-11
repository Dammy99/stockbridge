using Microsoft.EntityFrameworkCore;
using StockBridge.Core.Abstractions;
using StockBridge.Core.Domain;
using StockBridge.Core.Integration;
using StockBridge.Core.Messaging;
using StockBridge.Core.Stock;

namespace StockBridge.Core.Handlers;

public sealed class StockDriftCheckHandler(
    IStockBridgeDb db,
    StockService stock,
    SyncQueue queue,
    TimeProvider clock) : IInboxHandler
{
    public string Topic => Topics.StockDriftCheck;

    public async Task HandleAsync(InboxMessage message, CancellationToken cancellationToken)
    {
        var command = JsonDefaults.Deserialize<StockDriftCheckCommand>(message.Payload, JsonDefaults.Web);

        if (await queue.HasActiveOutboxAsync(OutboxTypes.PushStock, AggregateKeys.Sku(command.Sku), null, cancellationToken))
        {
            return;
        }

        var view = await stock.GetViewAsync(command.Sku, cancellationToken);
        if (view?.State.ShopifyAvailable is not { } actual)
        {
            return;
        }

        await DriftRecorder.RecordAsync(db, command.Sku, view.Target, actual, clock.GetUtcNow(), cancellationToken);
    }
}

public static class DriftRecorder
{
    public static async Task<bool> RecordAsync(
        IStockBridgeDb db,
        string sku,
        int expected,
        int actual,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var open = await db.StockDrifts
            .Where(d => d.Sku == sku && d.ResolvedAt == null)
            .FirstOrDefaultAsync(cancellationToken);

        if (expected == actual)
        {
            open?.Resolve(now);
            return false;
        }

        if (open is null)
        {
            db.StockDrifts.Add(StockDrift.Detect(sku, expected, actual, now));
        }
        else
        {
            open.Observe(expected, actual, now);
        }

        return true;
    }
}
