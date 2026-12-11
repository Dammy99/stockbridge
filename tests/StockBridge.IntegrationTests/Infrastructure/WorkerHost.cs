using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using StockBridge.Core.Domain;
using StockBridge.Infrastructure.Processing;

namespace StockBridge.IntegrationTests.Infrastructure;

public sealed class WorkerHost(IHost host, SyncEnvironment environment) : IAsyncDisposable
{
    private static readonly TimeSpan QuietPeriod = TimeSpan.FromMilliseconds(600);

    public IServiceProvider Services => host.Services;

    public async Task SettleAsync(CancellationToken cancellationToken, TimeSpan? timeout = null)
    {
        var inbox = Services.GetRequiredService<InboxProcessor>();
        var outbox = Services.GetRequiredService<OutboxProcessor>();
        var jobs = Services.GetRequiredService<JobRunner>();
        var deadline = DateTimeOffset.UtcNow + (timeout ?? TimeSpan.FromSeconds(30));
        var quietSince = (DateTimeOffset?)null;

        while (DateTimeOffset.UtcNow < deadline)
        {
            var worked = await inbox.ProcessBatchAsync(cancellationToken) > 0;
            worked |= await outbox.ProcessBatchAsync(cancellationToken) > 0;
            worked |= await jobs.RunNextAsync(cancellationToken);

            if (worked || await HasOpenWorkAsync(cancellationToken))
            {
                quietSince = null;
                await Task.Delay(TimeSpan.FromMilliseconds(50), cancellationToken);
                continue;
            }

            quietSince ??= DateTimeOffset.UtcNow;
            if (DateTimeOffset.UtcNow - quietSince >= QuietPeriod)
            {
                return;
            }

            await Task.Delay(TimeSpan.FromMilliseconds(50), cancellationToken);
        }

        throw new TimeoutException("The sync pipeline did not settle in time.");
    }

    public async Task RunForAsync(TimeSpan duration, CancellationToken cancellationToken)
    {
        var inbox = Services.GetRequiredService<InboxProcessor>();
        var outbox = Services.GetRequiredService<OutboxProcessor>();
        var until = DateTimeOffset.UtcNow + duration;
        while (DateTimeOffset.UtcNow < until)
        {
            await inbox.ProcessBatchAsync(cancellationToken);
            await outbox.ProcessBatchAsync(cancellationToken);
            await Task.Delay(TimeSpan.FromMilliseconds(50), cancellationToken);
        }
    }

    public async Task<JobRun> RunJobAsync(JobKind kind, CancellationToken cancellationToken)
    {
        long id;
        await using (var db = environment.CreateDb())
        {
            var run = JobRun.Request(kind, JobTrigger.Manual, DateTimeOffset.UtcNow);
            db.JobRuns.Add(run);
            await db.SaveChangesAsync(cancellationToken);
            id = run.Id;
        }

        await SettleAsync(cancellationToken, TimeSpan.FromSeconds(120));

        await using var check = environment.CreateDb();
        return await check.JobRuns.AsNoTracking().FirstAsync(j => j.Id == id, cancellationToken);
    }

    public async Task ImportCatalogAsync(CancellationToken cancellationToken)
    {
        var run = await RunJobAsync(JobKind.Import, cancellationToken);
        if (run.Status != JobStatus.Succeeded)
        {
            throw new InvalidOperationException($"Catalog import failed: {run.LastError}");
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (host is IAsyncDisposable asyncDisposable)
        {
            await asyncDisposable.DisposeAsync();
        }
        else
        {
            host.Dispose();
        }
    }

    private async Task<bool> HasOpenWorkAsync(CancellationToken cancellationToken)
    {
        await using var db = environment.CreateDb();
        var open = await db.InboxMessages.AnyAsync(m => m.Status != MessageStatus.Done && m.Status != MessageStatus.DeadLettered, cancellationToken)
            || await db.OutboxMessages.AnyAsync(m => m.Status != MessageStatus.Done && m.Status != MessageStatus.DeadLettered, cancellationToken)
            || await db.JobRuns.AnyAsync(j => j.Status == JobStatus.Requested || j.Status == JobStatus.Running, cancellationToken);

        return open || await environment.HasPendingExternalWorkAsync(cancellationToken);
    }
}
