using Microsoft.EntityFrameworkCore;
using StockBridge.Core.Analytics;
using StockBridge.Core.Domain;
using StockBridge.Core.Stock;
using StockBridge.Infrastructure.Persistence;

namespace StockBridge.Api.Dashboard;

public sealed class DashboardQueries(IDbContextFactory<StockBridgeDbContext> factory, TimeProvider clock)
{
    private static readonly TimeSpan Window = TimeSpan.FromHours(24);

    public async Task<OverviewStats> GetOverviewAsync(CancellationToken cancellationToken)
    {
        await using var db = await factory.CreateDbContextAsync(cancellationToken);
        var since = clock.GetUtcNow() - Window;
        var external = db.InboxMessages.Where(m => m.Source != MessageSource.Internal && m.CreatedAt >= since);

        var received = await external.CountAsync(cancellationToken);
        var processed = await external.CountAsync(m => m.Status == MessageStatus.Done, cancellationToken);
        var duplicates = await external.SumAsync(m => m.DuplicateCount, cancellationToken);
        var deadLetters = await db.InboxMessages.CountAsync(m => m.Status == MessageStatus.DeadLettered, cancellationToken)
            + await db.OutboxMessages.CountAsync(m => m.Status == MessageStatus.DeadLettered, cancellationToken);
        var inboxDepth = await db.InboxMessages.CountAsync(m => m.Status == MessageStatus.Pending || m.Status == MessageStatus.Processing || m.Status == MessageStatus.Parked, cancellationToken);
        var outboxDepth = await db.OutboxMessages.CountAsync(m => m.Status == MessageStatus.Pending || m.Status == MessageStatus.Processing || m.Status == MessageStatus.Parked, cancellationToken);

        var lags = await external
            .Where(m => m.Status == MessageStatus.Done && m.ProcessedAt != null)
            .OrderByDescending(m => m.Id)
            .Take(1000)
            .Select(m => new { m.CreatedAt, m.ProcessedAt })
            .ToListAsync(cancellationToken);
        var lagSeconds = lags.Select(l => (l.ProcessedAt!.Value - l.CreatedAt).TotalSeconds).Order().ToList();

        var failures = await RecentFailuresAsync(db, cancellationToken);
        var lastReconcile = await db.JobRuns.AsNoTracking()
            .Where(j => j.Kind == JobKind.Reconcile && j.FinishedAt != null)
            .OrderByDescending(j => j.Id)
            .FirstOrDefaultAsync(cancellationToken);

        return new OverviewStats(
            received,
            processed,
            duplicates,
            deadLetters,
            inboxDepth,
            outboxDepth,
            lagSeconds.Count == 0 ? null : lagSeconds.Average(),
            lagSeconds.Count == 0 ? null : lagSeconds[(int)Math.Ceiling(lagSeconds.Count * 0.95) - 1],
            await db.Orders.CountAsync(o => o.CreatedAt >= since, cancellationToken),
            await db.StockDrifts.CountAsync(d => d.ResolvedAt == null, cancellationToken),
            await db.ProductMappings.CountAsync(m => !m.IsSyncable, cancellationToken),
            failures,
            lastReconcile is null ? null : ToRow(lastReconcile));
    }

    public async Task<PagedResult<EventRow>> GetEventsAsync(EventFilter filter, CancellationToken cancellationToken)
    {
        await using var db = await factory.CreateDbContextAsync(cancellationToken);
        var page = Math.Max(1, filter.Page);
        var size = Math.Clamp(filter.PageSize, 5, 200);
        var search = filter.Search?.Trim();

        if (filter.Queue == QueueName.Inbox)
        {
            var query = db.InboxMessages.AsNoTracking();
            if (filter.Status is { } status)
            {
                query = query.Where(m => m.Status == status);
            }

            if (!string.IsNullOrEmpty(search))
            {
                query = query.Where(m => m.Topic.Contains(search) || m.AggregateKey.Contains(search) || m.DeliveryId.Contains(search));
            }

            var total = await query.CountAsync(cancellationToken);
            var items = await query.OrderByDescending(m => m.Id).Skip((page - 1) * size).Take(size).ToListAsync(cancellationToken);
            return new PagedResult<EventRow>([.. items.Select(ToRow)], page, size, total);
        }
        else
        {
            var query = db.OutboxMessages.AsNoTracking();
            if (filter.Status is { } status)
            {
                query = query.Where(m => m.Status == status);
            }

            if (!string.IsNullOrEmpty(search))
            {
                query = query.Where(m => m.Type.Contains(search) || m.AggregateKey.Contains(search) || m.IdempotencyKey.Contains(search));
            }

            var total = await query.CountAsync(cancellationToken);
            var items = await query.OrderByDescending(m => m.Id).Skip((page - 1) * size).Take(size).ToListAsync(cancellationToken);
            return new PagedResult<EventRow>([.. items.Select(ToRow)], page, size, total);
        }
    }

    public async Task<EventDetails?> GetEventAsync(QueueName queue, long id, CancellationToken cancellationToken)
    {
        await using var db = await factory.CreateDbContextAsync(cancellationToken);
        if (queue == QueueName.Inbox)
        {
            var message = await db.InboxMessages.AsNoTracking().FirstOrDefaultAsync(m => m.Id == id, cancellationToken);
            return message is null
                ? null
                : new EventDetails(ToRow(message), message.Payload, message.DeliveryId, message.EventId, message.CorrelationId, null);
        }

        var outbox = await db.OutboxMessages.AsNoTracking().FirstOrDefaultAsync(m => m.Id == id, cancellationToken);
        return outbox is null
            ? null
            : new EventDetails(ToRow(outbox), outbox.Payload, null, null, outbox.CorrelationId, outbox.IdempotencyKey);
    }

    public async Task<IReadOnlyList<InventoryRow>> GetInventoryAsync(CancellationToken cancellationToken)
    {
        await using var db = await factory.CreateDbContextAsync(cancellationToken);
        var mappings = await db.ProductMappings.AsNoTracking().OrderBy(m => m.ProductTitle).ThenBy(m => m.Sku).ToListAsync(cancellationToken);
        var states = await db.StockStates.AsNoTracking().ToDictionaryAsync(s => s.Sku, cancellationToken);
        var reservations = await db.Reservations.AsNoTracking().ToListAsync(cancellationToken);
        var drifts = await db.StockDrifts.AsNoTracking().Where(d => d.ResolvedAt == null).Select(d => d.Sku).ToListAsync(cancellationToken);
        var pushing = await db.OutboxMessages.AsNoTracking()
            .Where(m => m.Type == "shopify.push-stock" && (m.Status == MessageStatus.Pending || m.Status == MessageStatus.Processing))
            .Select(m => m.AggregateKey)
            .ToListAsync(cancellationToken);

        var driftSet = drifts.ToHashSet(StringComparer.Ordinal);
        var pushSet = pushing.ToHashSet(StringComparer.Ordinal);
        var bySku = reservations.ToLookup(r => r.Sku, StringComparer.Ordinal);

        return [.. mappings.Select(mapping =>
        {
            var state = mapping.Sku is { } sku ? states.GetValueOrDefault(sku) : null;
            int? target = state?.ErpAvailable is { } erp ? StockTarget.Calculate(erp, state.ErpSequence, bySku[mapping.Sku!]) : null;
            var reserved = state?.ErpAvailable is { } available && target is { } t ? available - t : 0;

            var syncState = !mapping.IsSyncable ? StockSyncState.NotSyncable
                : state?.ErpAvailable is null ? StockSyncState.AwaitingErp
                : driftSet.Contains(mapping.Sku!) ? StockSyncState.Drift
                : pushSet.Contains($"sku:{mapping.Sku}") || state.ShopifyAvailable != target ? StockSyncState.Syncing
                : StockSyncState.InSync;

            return new InventoryRow(
                mapping.Sku,
                mapping.ProductTitle,
                mapping.VariantTitle,
                state?.ErpAvailable,
                reserved,
                target,
                state?.ShopifyAvailable,
                syncState,
                mapping.Issue,
                state?.LastSyncedAt);
        })];
    }

    public async Task<IReadOnlyList<DriftRow>> GetDriftsAsync(bool openOnly, CancellationToken cancellationToken)
    {
        await using var db = await factory.CreateDbContextAsync(cancellationToken);
        var query = db.StockDrifts.AsNoTracking();
        if (openOnly)
        {
            query = query.Where(d => d.ResolvedAt == null);
        }

        return await query
            .OrderByDescending(d => d.LastSeenAt)
            .Take(200)
            .Select(d => new DriftRow(d.Id, d.Sku, d.Expected, d.Actual, d.DetectedAt, d.LastSeenAt, d.ResolvedAt))
            .ToListAsync(cancellationToken);
    }

    public async Task<IReadOnlyList<JobRow>> GetJobsAsync(CancellationToken cancellationToken)
    {
        await using var db = await factory.CreateDbContextAsync(cancellationToken);
        var runs = await db.JobRuns.AsNoTracking().OrderByDescending(j => j.Id).Take(50).ToListAsync(cancellationToken);
        return [.. runs.Select(ToRow)];
    }

    public async Task<JobRow?> GetJobAsync(long id, CancellationToken cancellationToken)
    {
        await using var db = await factory.CreateDbContextAsync(cancellationToken);
        var run = await db.JobRuns.AsNoTracking().FirstOrDefaultAsync(j => j.Id == id, cancellationToken);
        return run is null ? null : ToRow(run);
    }

    public async Task<AnalyticsReport> GetAnalyticsAsync(CancellationToken cancellationToken)
    {
        await using var db = await factory.CreateDbContextAsync(cancellationToken);
        var orders = db.Orders.AsNoTracking();
        var active = orders.Where(o => o.Status != OrderSyncStatus.Cancelled && o.Status != OrderSyncStatus.CancelRequested);

        var products = await active
            .SelectMany(o => o.Lines)
            .GroupBy(l => l.Sku)
            .Select(g => new
            {
                Sku = g.Key,
                Title = g.Max(l => l.Title),
                Units = g.Sum(l => l.Quantity),
                Revenue = g.Sum(l => l.UnitPrice * l.Quantity)
            })
            .ToListAsync(cancellationToken);

        var revenue = products.Select(p => new ProductRevenue(p.Sku, p.Title ?? p.Sku, p.Units, p.Revenue)).ToList();
        var currency = await orders.Select(o => o.Currency).FirstOrDefaultAsync(cancellationToken) ?? "USD";

        return new AnalyticsReport(
            await active.CountAsync(cancellationToken),
            await orders.CountAsync(o => o.Status == OrderSyncStatus.Cancelled || o.Status == OrderSyncStatus.CancelRequested, cancellationToken),
            revenue.Sum(p => p.Revenue),
            currency,
            [.. revenue.OrderByDescending(p => p.Revenue).Take(10)],
            AbcAnalysis.Classify(revenue));
    }

    private static async Task<IReadOnlyList<EventRow>> RecentFailuresAsync(StockBridgeDbContext db, CancellationToken cancellationToken)
    {
        var inbox = await db.InboxMessages.AsNoTracking()
            .Where(m => m.Status == MessageStatus.DeadLettered)
            .OrderByDescending(m => m.Id)
            .Take(5)
            .ToListAsync(cancellationToken);
        var outbox = await db.OutboxMessages.AsNoTracking()
            .Where(m => m.Status == MessageStatus.DeadLettered)
            .OrderByDescending(m => m.Id)
            .Take(5)
            .ToListAsync(cancellationToken);

        return [.. inbox.Select(ToRow).Concat(outbox.Select(ToRow)).OrderByDescending(r => r.ProcessedAt).Take(5)];
    }

    private static EventRow ToRow(InboxMessage m) => new(
        QueueName.Inbox, m.Id, m.Source.ToString(), m.Topic, m.AggregateKey, m.Status, m.Attempts, m.DuplicateCount,
        m.CreatedAt, m.ProcessedAt, m.NextAttemptAt, m.LastError);

    private static EventRow ToRow(OutboxMessage m) => new(
        QueueName.Outbox, m.Id, m.Target.ToString(), m.Type, m.AggregateKey, m.Status, m.Attempts, 0,
        m.CreatedAt, m.ProcessedAt, m.NextAttemptAt, m.LastError);

    private static JobRow ToRow(JobRun j) => new(
        j.Id, j.Kind, j.Status, j.Trigger, j.RequestedAt, j.StartedAt, j.FinishedAt, j.ObjectCount, j.Summary, j.LastError);
}
