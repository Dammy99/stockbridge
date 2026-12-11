using Microsoft.EntityFrameworkCore;
using StockBridge.Core.Abstractions;
using StockBridge.Core.Domain;

namespace StockBridge.Infrastructure.Persistence;

public sealed class StockBridgeDbContext(DbContextOptions<StockBridgeDbContext> options) : DbContext(options), IStockBridgeDb
{
    public DbSet<InboxMessage> InboxMessages => Set<InboxMessage>();
    public DbSet<OutboxMessage> OutboxMessages => Set<OutboxMessage>();
    public DbSet<ProductMapping> ProductMappings => Set<ProductMapping>();
    public DbSet<StockState> StockStates => Set<StockState>();
    public DbSet<Reservation> Reservations => Set<Reservation>();
    public DbSet<OrderSync> Orders => Set<OrderSync>();
    public DbSet<StockDrift> StockDrifts => Set<StockDrift>();
    public DbSet<JobRun> JobRuns => Set<JobRun>();

    public void ClearTracking() => ChangeTracker.Clear();

    protected override void OnModelCreating(ModelBuilder modelBuilder) =>
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(StockBridgeDbContext).Assembly);

    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        configurationBuilder.Properties<MessageSource>().HaveConversion<string>().HaveMaxLength(32);
        configurationBuilder.Properties<MessageStatus>().HaveConversion<string>().HaveMaxLength(32);
        configurationBuilder.Properties<OutboxTarget>().HaveConversion<string>().HaveMaxLength(32);
        configurationBuilder.Properties<OrderSyncStatus>().HaveConversion<string>().HaveMaxLength(32);
        configurationBuilder.Properties<JobKind>().HaveConversion<string>().HaveMaxLength(32);
        configurationBuilder.Properties<JobStatus>().HaveConversion<string>().HaveMaxLength(32);
        configurationBuilder.Properties<JobTrigger>().HaveConversion<string>().HaveMaxLength(32);
        configurationBuilder.Properties<decimal>().HavePrecision(18, 2);
    }
}
