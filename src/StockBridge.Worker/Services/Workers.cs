using Microsoft.Extensions.Options;
using StockBridge.Core;
using StockBridge.Infrastructure.Processing;

namespace StockBridge.Worker.Services;

public abstract partial class LoopWorker(SchemaGate schema, TimeProvider clock, ILogger logger) : BackgroundService
{
    private static readonly TimeSpan ErrorBackoff = TimeSpan.FromSeconds(5);

    protected TimeProvider Clock { get; } = clock;

    protected abstract TimeSpan IdleDelay { get; }

    protected abstract Task<bool> RunOnceAsync(CancellationToken cancellationToken);

    protected virtual Task StartingAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await schema.WaitAsync(stoppingToken);
        await StartingAsync(stoppingToken);

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                if (!await RunOnceAsync(stoppingToken))
                {
                    await Task.Delay(IdleDelay, Clock, stoppingToken);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex)
            {
                LogLoopFailed(ex, GetType().Name);
                await Task.Delay(ErrorBackoff, Clock, stoppingToken);
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "{Worker} iteration failed; retrying shortly")]
    private partial void LogLoopFailed(Exception exception, string worker);
}

public sealed class InboxWorker(
    InboxProcessor processor,
    IOptions<SyncOptions> options,
    SchemaGate schema,
    TimeProvider clock,
    ILogger<InboxWorker> logger) : LoopWorker(schema, clock, logger)
{
    protected override TimeSpan IdleDelay => options.Value.IdlePollInterval;

    protected override async Task<bool> RunOnceAsync(CancellationToken cancellationToken) =>
        await processor.ProcessBatchAsync(cancellationToken) > 0;
}

public sealed class OutboxWorker(
    OutboxProcessor processor,
    IOptions<SyncOptions> options,
    SchemaGate schema,
    TimeProvider clock,
    ILogger<OutboxWorker> logger) : LoopWorker(schema, clock, logger)
{
    protected override TimeSpan IdleDelay => options.Value.IdlePollInterval;

    protected override async Task<bool> RunOnceAsync(CancellationToken cancellationToken) =>
        await processor.ProcessBatchAsync(cancellationToken) > 0;
}

public sealed class JobWorker(
    JobRunner runner,
    SchemaGate schema,
    TimeProvider clock,
    ILogger<JobWorker> logger) : LoopWorker(schema, clock, logger)
{
    protected override TimeSpan IdleDelay => TimeSpan.FromSeconds(1);

    protected override Task StartingAsync(CancellationToken cancellationToken) => runner.FailStaleRunsAsync(cancellationToken);

    protected override Task<bool> RunOnceAsync(CancellationToken cancellationToken) => runner.RunNextAsync(cancellationToken);
}

public sealed class SchedulerWorker(
    Maintenance maintenance,
    IConfiguration configuration,
    SchemaGate schema,
    TimeProvider clock,
    ILogger<SchedulerWorker> logger) : LoopWorker(schema, clock, logger)
{
    private static readonly TimeSpan PurgeInterval = TimeSpan.FromHours(1);
    private DateTimeOffset _nextPurge;

    protected override TimeSpan IdleDelay => TimeSpan.FromSeconds(30);

    protected override async Task<bool> RunOnceAsync(CancellationToken cancellationToken)
    {
        if (configuration.GetValue("Sync:ScheduledReconciliation", true))
        {
            await maintenance.ScheduleReconciliationIfDueAsync(cancellationToken);
        }

        var now = Clock.GetUtcNow();
        if (now >= _nextPurge)
        {
            await maintenance.PurgePayloadsAsync(cancellationToken);
            _nextPurge = now + PurgeInterval;
        }

        return false;
    }
}
