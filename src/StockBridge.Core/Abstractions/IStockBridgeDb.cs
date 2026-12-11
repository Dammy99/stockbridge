using Microsoft.EntityFrameworkCore;
using StockBridge.Core.Domain;

namespace StockBridge.Core.Abstractions;

public interface IStockBridgeDb
{
    DbSet<InboxMessage> InboxMessages { get; }
    DbSet<OutboxMessage> OutboxMessages { get; }
    DbSet<ProductMapping> ProductMappings { get; }
    DbSet<StockState> StockStates { get; }
    DbSet<Reservation> Reservations { get; }
    DbSet<OrderSync> Orders { get; }
    DbSet<StockDrift> StockDrifts { get; }
    DbSet<JobRun> JobRuns { get; }

    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);

    void ClearTracking();
}
