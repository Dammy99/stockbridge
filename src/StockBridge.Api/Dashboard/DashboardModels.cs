using StockBridge.Core.Analytics;
using StockBridge.Core.Domain;

namespace StockBridge.Api.Dashboard;

public enum QueueName
{
    Inbox,
    Outbox
}

public sealed record OverviewStats(
    int EventsReceived,
    int EventsProcessed,
    int DuplicatesIgnored,
    int DeadLetters,
    int InboxDepth,
    int OutboxDepth,
    double? AverageLagSeconds,
    double? P95LagSeconds,
    int OrdersSynced,
    int OpenDrifts,
    int FlaggedProducts,
    IReadOnlyList<EventRow> RecentFailures,
    JobRow? LastReconciliation);

public sealed record EventRow(
    QueueName Queue,
    long Id,
    string Source,
    string Name,
    string AggregateKey,
    MessageStatus Status,
    int Attempts,
    int Duplicates,
    DateTimeOffset CreatedAt,
    DateTimeOffset? ProcessedAt,
    DateTimeOffset NextAttemptAt,
    string? LastError);

public sealed record EventDetails(EventRow Row, string? Payload, string? DeliveryId, string? EventId, string? CorrelationId, string? IdempotencyKey)
{
    public bool CanRetry => Row.Status is MessageStatus.DeadLettered or MessageStatus.Parked or MessageStatus.Pending;
}

public sealed record EventFilter(QueueName Queue, MessageStatus? Status, string? Search, int Page = 1, int PageSize = 25);

public sealed record PagedResult<T>(IReadOnlyList<T> Items, int Page, int PageSize, int Total)
{
    public int Pages => Math.Max(1, (int)Math.Ceiling(Total / (double)PageSize));
}

public enum StockSyncState
{
    InSync,
    Syncing,
    Drift,
    AwaitingErp,
    NotSyncable
}

public sealed record InventoryRow(
    string? Sku,
    string Product,
    string? Variant,
    int? ErpAvailable,
    int Reserved,
    int? Target,
    int? ShopifyAvailable,
    StockSyncState State,
    string? Issue,
    DateTimeOffset? LastSyncedAt);

public sealed record DriftRow(long Id, string Sku, int Expected, int Actual, DateTimeOffset DetectedAt, DateTimeOffset LastSeenAt, DateTimeOffset? ResolvedAt);

public sealed record JobRow(
    long Id,
    JobKind Kind,
    JobStatus Status,
    JobTrigger Trigger,
    DateTimeOffset RequestedAt,
    DateTimeOffset? StartedAt,
    DateTimeOffset? FinishedAt,
    int ObjectCount,
    string? Summary,
    string? LastError)
{
    public TimeSpan? Duration => StartedAt is { } start && FinishedAt is { } end ? end - start : null;
}

public sealed record AnalyticsReport(
    int Orders,
    int CancelledOrders,
    decimal Revenue,
    string Currency,
    IReadOnlyList<ProductRevenue> TopProducts,
    IReadOnlyList<AbcItem> Abc);
