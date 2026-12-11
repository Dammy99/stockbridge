using Microsoft.EntityFrameworkCore;
using StockBridge.Core.Domain;
using StockBridge.Infrastructure.Notifications;
using StockBridge.Infrastructure.Persistence;

namespace StockBridge.Api.Dashboard;

public sealed class DashboardActions(
    IDbContextFactory<StockBridgeDbContext> factory,
    ChangeNotifier notifier,
    TimeProvider clock)
{
    public async Task<bool> RetryAsync(QueueName queue, long id, CancellationToken cancellationToken)
    {
        await using var db = await factory.CreateDbContextAsync(cancellationToken);
        QueuedMessage? message = queue == QueueName.Inbox
            ? await db.InboxMessages.FirstOrDefaultAsync(m => m.Id == id, cancellationToken)
            : await db.OutboxMessages.FirstOrDefaultAsync(m => m.Id == id, cancellationToken);

        if (message is null || message.Status is MessageStatus.Done or MessageStatus.Processing)
        {
            return false;
        }

        message.RequeueManually(clock.GetUtcNow());
        await db.SaveChangesAsync(cancellationToken);
        await notifier.NotifyAsync(cancellationToken);
        return true;
    }

    public async Task<int> RetryAllDeadLettersAsync(QueueName queue, CancellationToken cancellationToken)
    {
        await using var db = await factory.CreateDbContextAsync(cancellationToken);
        var now = clock.GetUtcNow();
        List<QueuedMessage> messages = queue == QueueName.Inbox
            ? [.. await db.InboxMessages.Where(m => m.Status == MessageStatus.DeadLettered).ToListAsync(cancellationToken)]
            : [.. await db.OutboxMessages.Where(m => m.Status == MessageStatus.DeadLettered).ToListAsync(cancellationToken)];

        foreach (var message in messages)
        {
            message.RequeueManually(now);
        }

        await db.SaveChangesAsync(cancellationToken);
        await notifier.NotifyAsync(cancellationToken);
        return messages.Count;
    }

    public async Task<(JobRun Run, bool Created)> RequestJobAsync(JobKind kind, CancellationToken cancellationToken)
    {
        await using var db = await factory.CreateDbContextAsync(cancellationToken);
        var active = await db.JobRuns
            .Where(j => j.Kind == kind && (j.Status == JobStatus.Requested || j.Status == JobStatus.Running))
            .FirstOrDefaultAsync(cancellationToken);

        if (active is not null)
        {
            return (active, false);
        }

        var run = JobRun.Request(kind, JobTrigger.Manual, clock.GetUtcNow());
        db.JobRuns.Add(run);
        await db.SaveChangesAsync(cancellationToken);
        await notifier.NotifyAsync(cancellationToken);
        return (run, true);
    }
}
