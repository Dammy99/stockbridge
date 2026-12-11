using Microsoft.EntityFrameworkCore;
using StockBridge.Infrastructure.Persistence;

namespace StockBridge.Infrastructure.Processing;

public enum QueueKind
{
    Inbox,
    Outbox
}

public sealed class QueueClaimer(IDbContextFactory<StockBridgeDbContext> factory, TimeProvider clock)
{
    private const long InboxLockKey = 7_301_001;
    private const long OutboxLockKey = 7_301_002;

    public async Task<IReadOnlyList<long>> ClaimAsync(QueueKind kind, int batchSize, TimeSpan lease, CancellationToken cancellationToken)
    {
        var table = kind == QueueKind.Inbox ? "inbox_messages" : "outbox_messages";
        var lockKey = kind == QueueKind.Inbox ? InboxLockKey : OutboxLockKey;
        var now = clock.GetUtcNow();

        var sql = $"""
            WITH claimable AS (
                SELECT DISTINCT ON (m.aggregate_key) m.id, m.aggregate_key
                FROM {table} m
                WHERE ((m.status IN ('Pending', 'Parked') AND m.next_attempt_at <= @now)
                       OR (m.status = 'Processing' AND m.locked_until < @now))
                ORDER BY m.aggregate_key, m.id
            ),
            free AS (
                SELECT c.id
                FROM claimable c
                WHERE NOT EXISTS (
                    SELECT 1 FROM {table} busy
                    WHERE busy.aggregate_key = c.aggregate_key
                      AND busy.status = 'Processing'
                      AND busy.locked_until >= @now)
                ORDER BY c.id
                LIMIT @batch
            )
            UPDATE {table} t
            SET status = 'Processing', locked_until = @lease, attempts = t.attempts + 1
            FROM free
            WHERE t.id = free.id
            RETURNING t.id AS "Value"
            """;

        await using var db = await factory.CreateDbContextAsync(cancellationToken);
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        await db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock({lockKey})", cancellationToken);

        var ids = await db.Database
            .SqlQueryRaw<long>(
                sql,
                new Npgsql.NpgsqlParameter("now", now),
                new Npgsql.NpgsqlParameter("lease", now + lease),
                new Npgsql.NpgsqlParameter("batch", batchSize))
            .ToListAsync(cancellationToken);

        await transaction.CommitAsync(cancellationToken);
        return ids;
    }
}
