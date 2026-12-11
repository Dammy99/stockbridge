using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using StockBridge.Infrastructure.Persistence;

namespace StockBridge.Infrastructure.Notifications;

public sealed partial class ChangeNotifier(IDbContextFactory<StockBridgeDbContext> factory, ILogger<ChangeNotifier> logger)
{
    public async Task NotifyAsync(CancellationToken cancellationToken)
    {
        try
        {
            await using var db = await factory.CreateDbContextAsync(cancellationToken);
            await db.Database.ExecuteSqlAsync($"SELECT pg_notify({PersistenceSetup.ChangesChannel}, '')", cancellationToken);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            LogNotifyFailed(ex);
        }
    }

    [LoggerMessage(Level = LogLevel.Debug, Message = "Change notification could not be sent")]
    private partial void LogNotifyFailed(Exception exception);
}
