using Microsoft.EntityFrameworkCore;
using Npgsql;
using StockBridge.Core.Domain;
using StockBridge.Infrastructure.Notifications;
using StockBridge.Infrastructure.Persistence;

namespace StockBridge.Api.Webhooks;

public enum InboxWriteResult
{
    Accepted,
    Duplicate
}

public sealed class InboxWriter(IDbContextFactory<StockBridgeDbContext> factory, ChangeNotifier notifier)
{
    public async Task<InboxWriteResult> WriteAsync(InboxMessage message, CancellationToken cancellationToken)
    {
        await using var db = await factory.CreateDbContextAsync(cancellationToken);
        db.InboxMessages.Add(message);

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            db.ChangeTracker.Clear();
            await db.InboxMessages
                .Where(m => m.DeliveryId == message.DeliveryId)
                .ExecuteUpdateAsync(s => s.SetProperty(m => m.DuplicateCount, m => m.DuplicateCount + 1), cancellationToken);

            return InboxWriteResult.Duplicate;
        }

        await notifier.NotifyAsync(cancellationToken);
        return InboxWriteResult.Accepted;
    }
}
