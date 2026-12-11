using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using StockBridge.Core;
using StockBridge.Core.Domain;
using StockBridge.Infrastructure.Persistence;

namespace StockBridge.Infrastructure.Processing;

public sealed partial class Maintenance(
    IDbContextFactory<StockBridgeDbContext> factory,
    TimeProvider clock,
    IOptions<SyncOptions> options,
    ILogger<Maintenance> logger)
{
    public async Task<bool> ScheduleReconciliationIfDueAsync(CancellationToken cancellationToken)
    {
        await using var db = await factory.CreateDbContextAsync(cancellationToken);
        var now = clock.GetUtcNow();

        var active = await db.JobRuns.AnyAsync(
            j => j.Kind == JobKind.Reconcile && (j.Status == JobStatus.Requested || j.Status == JobStatus.Running),
            cancellationToken);
        if (active)
        {
            return false;
        }

        var last = await db.JobRuns
            .Where(j => j.Kind == JobKind.Reconcile)
            .OrderByDescending(j => j.RequestedAt)
            .Select(j => (DateTimeOffset?)j.RequestedAt)
            .FirstOrDefaultAsync(cancellationToken);

        if (last is { } previous && now - previous < options.Value.ReconcileInterval)
        {
            return false;
        }

        db.JobRuns.Add(JobRun.Request(JobKind.Reconcile, JobTrigger.Scheduled, now));
        await db.SaveChangesAsync(cancellationToken);
        return true;
    }

    public async Task<int> PurgePayloadsAsync(CancellationToken cancellationToken)
    {
        await using var db = await factory.CreateDbContextAsync(cancellationToken);
        var threshold = clock.GetUtcNow() - options.Value.PayloadRetention;

        var inbox = await db.InboxMessages
            .Where(m => m.Payload != null && m.ProcessedAt < threshold)
            .ExecuteUpdateAsync(s => s.SetProperty(m => m.Payload, (string?)null), cancellationToken);

        var outbox = await db.OutboxMessages
            .Where(m => m.Payload != null && m.ProcessedAt < threshold)
            .ExecuteUpdateAsync(s => s.SetProperty(m => m.Payload, (string?)null), cancellationToken);

        if (inbox + outbox > 0)
        {
            LogPurged(inbox + outbox);
        }

        return inbox + outbox;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Purged payloads of {Count} processed messages")]
    private partial void LogPurged(int count);
}
