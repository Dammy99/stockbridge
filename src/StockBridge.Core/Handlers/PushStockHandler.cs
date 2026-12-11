using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using StockBridge.Core.Abstractions;
using StockBridge.Core.Domain;
using StockBridge.Core.Integration;
using StockBridge.Core.Messaging;
using StockBridge.Core.Stock;

namespace StockBridge.Core.Handlers;

public sealed partial class PushStockHandler(
    IStockBridgeDb db,
    IShopifyClient shopify,
    StockService stock,
    TimeProvider clock,
    IOptions<SyncOptions> options,
    ILogger<PushStockHandler> logger) : IOutboxHandler
{
    public string Type => OutboxTypes.PushStock;

    public async Task HandleAsync(OutboxMessage message, CancellationToken cancellationToken)
    {
        var command = JsonDefaults.Deserialize<PushStockCommand>(message.Payload, JsonDefaults.Web);

        var mapping = await db.ProductMappings
            .Where(m => m.Sku == command.Sku && m.IsSyncable)
            .FirstOrDefaultAsync(cancellationToken);

        var view = await stock.GetViewAsync(command.Sku, cancellationToken);
        if (mapping is null || view is null)
        {
            LogNotSyncable(command.Sku);
            return;
        }

        if (await db.Reservations.AnyAsync(r => r.Sku == command.Sku && r.ErpAppliedSequence == null && !r.IsCancelled, cancellationToken))
        {
            LogAwaitingErp(command.Sku);
            return;
        }

        var state = view.State;
        var expected = state.ShopifyAvailable
            ?? await shopify.GetAvailableAsync(mapping.InventoryItemId, cancellationToken)
            ?? 0;

        var now = clock.GetUtcNow();
        if (expected == view.Target)
        {
            state.ApplyShopifyObservation(expected, now);
            state.RecordInSync(view.Target, now);
            return;
        }

        var key = string.Create(
            CultureInfo.InvariantCulture,
            $"{message.IdempotencyKey}-{expected}-{view.Target}");

        var result = await shopify.SetAvailableAsync(mapping.InventoryItemId, view.Target, expected, key, cancellationToken);
        if (result.Applied)
        {
            state.RecordShopifyWrite(view.Target, now);
            LogWritten(command.Sku, expected, view.Target);
            return;
        }

        var actual = result.ActualQuantity ?? await shopify.GetAvailableAsync(mapping.InventoryItemId, cancellationToken);
        if (actual is { } observed)
        {
            state.ApplyShopifyObservation(observed, now);
        }

        LogMismatch(command.Sku, expected, actual);

        if (message.Attempts <= options.Value.StockMismatchDeferrals)
        {
            await db.SaveChangesAsync(cancellationToken);
            throw new TransientException(
                $"Shopify stock for {command.Sku} changed from {expected} to {actual}; waiting for in-flight orders.",
                options.Value.StockMismatchDelay);
        }

        if (actual is { } current && current != view.Target)
        {
            var retry = await shopify.SetAvailableAsync(mapping.InventoryItemId, view.Target, current, $"{key}-{current}", cancellationToken);
            if (!retry.Applied)
            {
                throw new TransientException($"Shopify stock for {command.Sku} keeps changing; retrying later.");
            }

            state.RecordShopifyWrite(view.Target, now);
        }
    }

    [LoggerMessage(Level = LogLevel.Debug, Message = "SKU {Sku} is not syncable or has no ERP stock yet; push skipped")]
    private partial void LogNotSyncable(string sku);

    [LoggerMessage(Level = LogLevel.Debug, Message = "SKU {Sku} has orders not yet confirmed by the ERP; the confirmation pushes stock")]
    private partial void LogAwaitingErp(string sku);

    [LoggerMessage(Level = LogLevel.Information, Message = "Shopify stock for {Sku} set from {From} to {To}")]
    private partial void LogWritten(string sku, int from, int to);

    [LoggerMessage(Level = LogLevel.Information, Message = "Shopify stock for {Sku} was {Actual}, expected {Expected}")]
    private partial void LogMismatch(string sku, int expected, int? actual);
}
