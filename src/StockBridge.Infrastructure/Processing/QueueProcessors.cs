using System.Diagnostics;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using StockBridge.Core;
using StockBridge.Core.Domain;
using StockBridge.Core.Messaging;
using StockBridge.Core.Processing;
using StockBridge.Infrastructure.Notifications;
using StockBridge.Infrastructure.Persistence;

namespace StockBridge.Infrastructure.Processing;

public abstract partial class QueueProcessor<TMessage>(
    IServiceScopeFactory scopes,
    QueueClaimer claimer,
    ChangeNotifier notifier,
    RetryPolicy retryPolicy,
    SyncTelemetry telemetry,
    TimeProvider clock,
    IOptions<SyncOptions> options,
    ILogger logger)
    where TMessage : QueuedMessage
{
    private readonly SyncOptions _options = options.Value;

    protected abstract QueueKind Kind { get; }

    public async Task<int> ProcessBatchAsync(CancellationToken cancellationToken)
    {
        var ids = await claimer.ClaimAsync(Kind, _options.BatchSize, _options.LeaseDuration, cancellationToken);
        if (ids.Count == 0)
        {
            return 0;
        }

        await Parallel.ForEachAsync(
            ids,
            new ParallelOptions { MaxDegreeOfParallelism = _options.MaxParallelism, CancellationToken = cancellationToken },
            async (id, token) => await ProcessOneAsync(id, token));

        await notifier.NotifyAsync(cancellationToken);
        return ids.Count;
    }

    public async Task<int> DrainAsync(TimeSpan timeout, CancellationToken cancellationToken)
    {
        var total = 0;
        var deadline = clock.GetUtcNow() + timeout;
        while (clock.GetUtcNow() < deadline)
        {
            var processed = await ProcessBatchAsync(cancellationToken);
            if (processed == 0)
            {
                break;
            }

            total += processed;
        }

        return total;
    }

    protected abstract DbSet<TMessage> Set(StockBridgeDbContext db);

    protected abstract string Describe(TMessage message);

    protected abstract Task HandleAsync(IServiceProvider services, TMessage message, CancellationToken cancellationToken);

    private async Task ProcessOneAsync(long id, CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<StockBridgeDbContext>();
        var message = await Set(db).FirstOrDefaultAsync(m => m.Id == id, cancellationToken);
        if (message is null || message.Status != MessageStatus.Processing)
        {
            return;
        }

        var name = Describe(message);
        using var activity = SyncTelemetry.ActivitySource.StartActivity($"{Kind} {name}", ActivityKind.Consumer);
        activity?.SetTag("stockbridge.message.id", id);
        activity?.SetTag("stockbridge.aggregate", message.AggregateKey);
        activity?.SetTag("stockbridge.correlation_id", message.CorrelationId);

        try
        {
            await HandleAsync(scope.ServiceProvider, message, cancellationToken);
            var now = clock.GetUtcNow();
            message.MarkDone(now);
            await db.SaveChangesAsync(cancellationToken);
            telemetry.Record(Kind.ToString(), name, "done", now - message.CreatedAt);
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            activity?.SetStatus(ActivityStatusCode.Error, ex.Message);
            db.ChangeTracker.Clear();

            var fresh = await Set(db).FirstAsync(m => m.Id == id, cancellationToken);
            retryPolicy.Apply(fresh, ex, clock.GetUtcNow(), cancellationToken);
            await db.SaveChangesAsync(cancellationToken);

            telemetry.Record(Kind.ToString(), name, fresh.Status.ToString().ToLowerInvariant(), null);
            if (fresh.Status == MessageStatus.DeadLettered)
            {
                LogDeadLettered(ex, Kind, id, name, fresh.Attempts);
            }
            else
            {
                LogWillRetry(Kind, id, name, fresh.Status, fresh.Attempts, ex.Message);
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "{Kind} message {Id} ({Name}) dead-lettered after {Attempts} attempt(s)")]
    private partial void LogDeadLettered(Exception exception, QueueKind kind, long id, string name, int attempts);

    [LoggerMessage(Level = LogLevel.Information, Message = "{Kind} message {Id} ({Name}) is {Status} after attempt {Attempts}: {Reason}")]
    private partial void LogWillRetry(QueueKind kind, long id, string name, MessageStatus status, int attempts, string reason);
}

public sealed class InboxProcessor(
    IServiceScopeFactory scopes,
    QueueClaimer claimer,
    ChangeNotifier notifier,
    RetryPolicy retryPolicy,
    SyncTelemetry telemetry,
    TimeProvider clock,
    IOptions<SyncOptions> options,
    ILogger<InboxProcessor> logger)
    : QueueProcessor<InboxMessage>(scopes, claimer, notifier, retryPolicy, telemetry, clock, options, logger)
{
    protected override QueueKind Kind => QueueKind.Inbox;

    protected override DbSet<InboxMessage> Set(StockBridgeDbContext db) => db.InboxMessages;

    protected override string Describe(InboxMessage message) => message.Topic;

    protected override Task HandleAsync(IServiceProvider services, InboxMessage message, CancellationToken cancellationToken)
    {
        var handler = services.GetServices<IInboxHandler>().FirstOrDefault(h => h.Topic == message.Topic)
            ?? throw new PermanentException($"No handler for topic '{message.Topic}'.");

        return handler.HandleAsync(message, cancellationToken);
    }
}

public sealed class OutboxProcessor(
    IServiceScopeFactory scopes,
    QueueClaimer claimer,
    ChangeNotifier notifier,
    RetryPolicy retryPolicy,
    SyncTelemetry telemetry,
    TimeProvider clock,
    IOptions<SyncOptions> options,
    ILogger<OutboxProcessor> logger)
    : QueueProcessor<OutboxMessage>(scopes, claimer, notifier, retryPolicy, telemetry, clock, options, logger)
{
    protected override QueueKind Kind => QueueKind.Outbox;

    protected override DbSet<OutboxMessage> Set(StockBridgeDbContext db) => db.OutboxMessages;

    protected override string Describe(OutboxMessage message) => message.Type;

    protected override Task HandleAsync(IServiceProvider services, OutboxMessage message, CancellationToken cancellationToken)
    {
        var handler = services.GetServices<IOutboxHandler>().FirstOrDefault(h => h.Type == message.Type)
            ?? throw new PermanentException($"No handler for outbox type '{message.Type}'.");

        return handler.HandleAsync(message, cancellationToken);
    }
}
