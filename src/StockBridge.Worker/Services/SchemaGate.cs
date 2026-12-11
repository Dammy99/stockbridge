using Microsoft.EntityFrameworkCore;
using StockBridge.Infrastructure.Persistence;

namespace StockBridge.Worker.Services;

public sealed partial class SchemaGate(
    IDbContextFactory<StockBridgeDbContext> factory,
    TimeProvider clock,
    ILogger<SchemaGate> logger)
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(2);
    private readonly Lock _gate = new();
    private Task? _wait;

    public Task WaitAsync(CancellationToken cancellationToken)
    {
        lock (_gate)
        {
            return _wait ??= WaitForSchemaAsync(cancellationToken);
        }
    }

    private async Task WaitForSchemaAsync(CancellationToken cancellationToken)
    {
        while (true)
        {
            try
            {
                await using var db = await factory.CreateDbContextAsync(cancellationToken);
                var pending = (await db.Database.GetPendingMigrationsAsync(cancellationToken)).ToList();
                if (pending.Count == 0)
                {
                    LogReady();
                    return;
                }

                LogWaiting(pending.Count);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                LogUnavailable(ex.Message);
            }

            await Task.Delay(PollInterval, clock, cancellationToken);
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Database schema is ready; processing starts")]
    private partial void LogReady();

    [LoggerMessage(Level = LogLevel.Information, Message = "Waiting for the Api to apply {Count} migration(s)")]
    private partial void LogWaiting(int count);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Database not reachable yet: {Reason}")]
    private partial void LogUnavailable(string reason);
}
