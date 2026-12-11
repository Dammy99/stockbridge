using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;

namespace MockErp.Api.Data;

public sealed class ErpDbContext(DbContextOptions<ErpDbContext> options) : DbContext(options)
{
    public const string StockSequence = "stock_sequence";

    public DbSet<StockItem> Stock => Set<StockItem>();
    public DbSet<SalesOrder> Orders => Set<SalesOrder>();
    public DbSet<IdempotencyRecord> IdempotencyRecords => Set<IdempotencyRecord>();
    public DbSet<StockEvent> StockEvents => Set<StockEvent>();

    public const string OrderNumberSequence = "order_number";

    public async Task<long> NextSequenceAsync(CancellationToken cancellationToken) =>
        (await Database.SqlQuery<long>($"SELECT nextval('stock_sequence') AS \"Value\"").ToListAsync(cancellationToken))[0];

    public async Task<long> NextOrderNumberAsync(CancellationToken cancellationToken) =>
        (await Database.SqlQuery<long>($"SELECT nextval('order_number') AS \"Value\"").ToListAsync(cancellationToken))[0];

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasSequence<long>(StockSequence);
        modelBuilder.HasSequence<long>(OrderNumberSequence).StartsAt(1001);

        modelBuilder.Entity<StockItem>(e =>
        {
            e.ToTable("stock");
            e.HasKey(s => s.Sku);
            e.Property(s => s.Sku).HasMaxLength(128);
        });

        modelBuilder.Entity<SalesOrder>(e =>
        {
            e.ToTable("sales_orders");
            e.HasKey(o => o.Id);
            e.Property(o => o.Id).HasMaxLength(32);
            e.Property(o => o.ExternalId).HasMaxLength(64);
            e.HasIndex(o => o.ExternalId).IsUnique();
            e.Property(o => o.Status).HasConversion<string>().HasMaxLength(16);
            e.OwnsMany(o => o.Lines, lines => lines.ToJson());
            e.Property(o => o.SkuSequences)
                .HasColumnType("jsonb")
                .HasConversion(
                    value => JsonSerializer.Serialize(value, JsonSerializerOptions.Default),
                    json => JsonSerializer.Deserialize<Dictionary<string, long>>(json, JsonSerializerOptions.Default) ?? new(),
                    new ValueComparer<Dictionary<string, long>>(
                        (left, right) => left!.Count == right!.Count && !left.Except(right).Any(),
                        value => value.Aggregate(0, (hash, pair) => HashCode.Combine(hash, pair.Key, pair.Value)),
                        value => new Dictionary<string, long>(value)));
        });

        modelBuilder.Entity<IdempotencyRecord>(e =>
        {
            e.ToTable("idempotency_records");
            e.HasKey(r => r.Key);
            e.Property(r => r.Key).HasMaxLength(256);
            e.Property(r => r.ResponseBody).HasColumnType("jsonb");
        });

        modelBuilder.Entity<StockEvent>(e =>
        {
            e.ToTable("stock_events");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).UseIdentityAlwaysColumn();
            e.HasIndex(x => x.DeliveredAt);
        });
    }
}

public sealed class StockItem
{
    public required string Sku { get; init; }
    public int Available { get; set; }
    public long Sequence { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
}

public enum SalesOrderStatus
{
    Open,
    Cancelled
}

public sealed class SalesOrder
{
    public required string Id { get; init; }
    public required string ExternalId { get; init; }
    public required string Reference { get; init; }
    public SalesOrderStatus Status { get; set; }
    public DateTimeOffset CreatedAt { get; init; }
    public DateTimeOffset? CancelledAt { get; set; }
    public long StockSequence { get; set; }
    public Dictionary<string, long> SkuSequences { get; set; } = [];
    public List<SalesOrderLine> Lines { get; init; } = [];
}

public sealed class SalesOrderLine
{
    public required string Sku { get; init; }
    public int Quantity { get; init; }
    public decimal UnitPrice { get; init; }
}

public sealed class IdempotencyRecord
{
    public required string Key { get; init; }
    public required string RequestHash { get; init; }
    public int? StatusCode { get; set; }
    public string? ResponseBody { get; set; }
    public DateTimeOffset CreatedAt { get; init; }
    public DateTimeOffset? CompletedAt { get; set; }
}

public sealed class StockEvent
{
    public long Id { get; init; }
    public Guid EventId { get; init; }
    public required string Sku { get; init; }
    public int Available { get; init; }
    public long Sequence { get; init; }
    public DateTimeOffset OccurredAt { get; init; }
    public DateTimeOffset? DeliveredAt { get; set; }
    public int Attempts { get; set; }
    public DateTimeOffset NextAttemptAt { get; set; }
}
