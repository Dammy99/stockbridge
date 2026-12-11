using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using StockBridge.Core.Abstractions;
using StockBridge.Core.Domain;
using StockBridge.Core.Integration;

namespace StockBridge.Core.Messaging;

public sealed class SyncQueue(IStockBridgeDb db, TimeProvider clock, IOptions<SyncOptions> options)
{
    public void CreateErpOrder(long shopifyOrderId, string? correlationId) =>
        db.OutboxMessages.Add(OutboxMessage.Create(
            OutboxTarget.Erp,
            OutboxTypes.CreateErpOrder,
            AggregateKeys.Order(shopifyOrderId),
            $"erp-order-create-{shopifyOrderId}",
            Serialize(new CreateErpOrderCommand(shopifyOrderId)),
            clock.GetUtcNow(),
            correlationId));

    public void CancelErpOrder(long shopifyOrderId, string? correlationId) =>
        db.OutboxMessages.Add(OutboxMessage.Create(
            OutboxTarget.Erp,
            OutboxTypes.CancelErpOrder,
            AggregateKeys.Order(shopifyOrderId),
            $"erp-order-cancel-{shopifyOrderId}",
            Serialize(new CancelErpOrderCommand(shopifyOrderId)),
            clock.GetUtcNow(),
            correlationId));

    public async Task PushStockAsync(string sku, string? correlationId, CancellationToken cancellationToken)
    {
        var key = AggregateKeys.Sku(sku);
        if (await HasPendingOutboxAsync(OutboxTypes.PushStock, key, cancellationToken))
        {
            return;
        }

        var now = clock.GetUtcNow();
        db.OutboxMessages.Add(OutboxMessage.Create(
            OutboxTarget.Shopify,
            OutboxTypes.PushStock,
            key,
            $"stock-push-{sku}-{Guid.CreateVersion7():N}",
            Serialize(new PushStockCommand(sku)),
            now,
            correlationId));
    }

    public async Task ScheduleDriftCheckAsync(string sku, string? correlationId, CancellationToken cancellationToken)
    {
        var key = AggregateKeys.Sku(sku);
        var pending = db.InboxMessages.Local.Any(m => IsPendingDriftCheck(m, key))
            || await db.InboxMessages.AnyAsync(
                m => m.Topic == Topics.StockDriftCheck
                    && m.AggregateKey == key
                    && (m.Status == MessageStatus.Pending || m.Status == MessageStatus.Parked),
                cancellationToken);

        if (pending)
        {
            return;
        }

        var now = clock.GetUtcNow();
        db.InboxMessages.Add(InboxMessage.Receive(
            MessageSource.Internal,
            Topics.StockDriftCheck,
            $"drift-check-{sku}-{Guid.CreateVersion7():N}",
            key,
            Serialize(new StockDriftCheckCommand(sku)),
            now,
            correlationId: correlationId,
            notBefore: now + options.Value.DriftGracePeriod));
    }

    public async Task<bool> HasPendingOutboxAsync(string type, string aggregateKey, CancellationToken cancellationToken) =>
        db.OutboxMessages.Local.Any(m => m.Type == type && m.AggregateKey == aggregateKey && m.Status == MessageStatus.Pending)
        || await db.OutboxMessages.AnyAsync(
            m => m.Type == type && m.AggregateKey == aggregateKey && m.Status == MessageStatus.Pending,
            cancellationToken);

    public async Task<bool> HasActiveOutboxAsync(string type, string aggregateKey, long? excludingId, CancellationToken cancellationToken) =>
        await db.OutboxMessages.AnyAsync(
            m => m.Type == type
                && m.AggregateKey == aggregateKey
                && m.Id != excludingId
                && (m.Status == MessageStatus.Pending || m.Status == MessageStatus.Processing),
            cancellationToken);

    private static bool IsPendingDriftCheck(InboxMessage message, string key) =>
        message.Topic == Topics.StockDriftCheck
        && message.AggregateKey == key
        && message.Status is MessageStatus.Pending or MessageStatus.Parked;

    private static string Serialize<T>(T value) => JsonSerializer.Serialize(value, JsonDefaults.Web);
}
