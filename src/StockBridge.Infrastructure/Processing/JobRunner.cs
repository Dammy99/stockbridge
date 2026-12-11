using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using StockBridge.Core.Domain;
using StockBridge.Core.Jobs;
using StockBridge.Infrastructure.Notifications;
using StockBridge.Infrastructure.Persistence;

namespace StockBridge.Infrastructure.Processing;

public sealed partial class JobRunner(
    IServiceScopeFactory scopes,
    IDbContextFactory<StockBridgeDbContext> factory,
    ChangeNotifier notifier,
    TimeProvider clock,
    ILogger<JobRunner> logger)
{
    private static readonly TimeSpan StaleAfter = TimeSpan.FromHours(2);

    public async Task<bool> RunNextAsync(CancellationToken cancellationToken)
    {
        var jobId = await ClaimAsync(cancellationToken);
        if (jobId is null)
        {
            return false;
        }

        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<StockBridgeDbContext>();
        var run = await db.JobRuns.FirstAsync(j => j.Id == jobId, cancellationToken);
        var job = scope.ServiceProvider.GetServices<IJob>().First(j => j.Kind == run.Kind);

        LogStarted(run.Kind, run.Id);
        await notifier.NotifyAsync(cancellationToken);

        try
        {
            var summary = await job.RunAsync(run, cancellationToken);
            run.Succeed(summary, clock.GetUtcNow());
            await db.SaveChangesAsync(cancellationToken);
            LogSucceeded(run.Kind, run.Id, summary);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            db.ChangeTracker.Clear();
            var failed = await db.JobRuns.FirstAsync(j => j.Id == jobId, cancellationToken);
            failed.Fail($"{ex.GetType().Name}: {ex.Message}", clock.GetUtcNow());
            await db.SaveChangesAsync(cancellationToken);
            LogFailed(ex, run.Kind, run.Id);
        }

        await notifier.NotifyAsync(cancellationToken);
        return true;
    }

    public async Task FailStaleRunsAsync(CancellationToken cancellationToken)
    {
        await using var db = await factory.CreateDbContextAsync(cancellationToken);
        var threshold = clock.GetUtcNow() - StaleAfter;
        var stale = await db.JobRuns
            .Where(j => j.Status == JobStatus.Running && j.StartedAt < threshold)
            .ToListAsync(cancellationToken);

        foreach (var run in stale)
        {
            run.Fail("Abandoned: the worker stopped while the job was running.", clock.GetUtcNow());
        }

        await db.SaveChangesAsync(cancellationToken);
    }

    private async Task<long?> ClaimAsync(CancellationToken cancellationToken)
    {
        await using var db = await factory.CreateDbContextAsync(cancellationToken);
        var now = clock.GetUtcNow();
        var ids = await db.Database
            .SqlQuery<long>($"""
                UPDATE job_runs SET status = 'Running', started_at = {now}
                WHERE id = (
                    SELECT id FROM job_runs
                    WHERE status = 'Requested'
                    ORDER BY id
                    FOR UPDATE SKIP LOCKED
                    LIMIT 1)
                RETURNING id AS "Value"
                """)
            .ToListAsync(cancellationToken);

        return ids.Count == 0 ? null : ids[0];
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "{Kind} job {Id} started")]
    private partial void LogStarted(JobKind kind, long id);

    [LoggerMessage(Level = LogLevel.Information, Message = "{Kind} job {Id} succeeded: {Summary}")]
    private partial void LogSucceeded(JobKind kind, long id, string summary);

    [LoggerMessage(Level = LogLevel.Error, Message = "{Kind} job {Id} failed")]
    private partial void LogFailed(Exception exception, JobKind kind, long id);
}
