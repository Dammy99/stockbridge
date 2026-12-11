using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using StockBridge.Core.Domain;

namespace StockBridge.Infrastructure.Persistence.Configurations;

internal sealed class ProductMappingConfiguration : IEntityTypeConfiguration<ProductMapping>
{
    public void Configure(EntityTypeBuilder<ProductMapping> builder)
    {
        builder.ToTable("product_mappings");
        builder.HasKey(m => m.ShopifyVariantId);
        builder.Property(m => m.ShopifyVariantId).ValueGeneratedNever();
        builder.Property(m => m.Sku).HasMaxLength(128);
        builder.Property(m => m.ProductTitle).HasMaxLength(512);
        builder.Property(m => m.VariantTitle).HasMaxLength(512);
        builder.Property(m => m.Issue).HasMaxLength(128);
        builder.HasIndex(m => m.Sku);
        builder.HasIndex(m => m.InventoryItemId);
    }
}

internal sealed class StockStateConfiguration : IEntityTypeConfiguration<StockState>
{
    public void Configure(EntityTypeBuilder<StockState> builder)
    {
        builder.ToTable("stock_states");
        builder.HasKey(s => s.Sku);
        builder.Property(s => s.Sku).HasMaxLength(128);
        builder.Property(s => s.Version).IsRowVersion();
    }
}

internal sealed class ReservationConfiguration : IEntityTypeConfiguration<Reservation>
{
    public void Configure(EntityTypeBuilder<Reservation> builder)
    {
        builder.ToTable("reservations");
        builder.HasKey(r => r.Id);
        builder.Property(r => r.Id).UseIdentityAlwaysColumn();
        builder.Property(r => r.Sku).HasMaxLength(128);
        builder.HasIndex(r => r.Sku);
        builder.HasIndex(r => r.ShopifyOrderId);
    }
}

internal sealed class OrderSyncConfiguration : IEntityTypeConfiguration<OrderSync>
{
    public void Configure(EntityTypeBuilder<OrderSync> builder)
    {
        builder.ToTable("orders");
        builder.HasKey(o => o.ShopifyOrderId);
        builder.Property(o => o.ShopifyOrderId).ValueGeneratedNever();
        builder.Property(o => o.OrderName).HasMaxLength(64);
        builder.Property(o => o.ErpOrderId).HasMaxLength(64);
        builder.Property(o => o.Currency).HasMaxLength(3);
        builder.HasIndex(o => o.Status);
        builder.HasIndex(o => o.ShopifyCreatedAt);

        builder.OwnsMany(o => o.Lines, lines =>
        {
            lines.ToTable("order_lines");
            lines.WithOwner().HasForeignKey("order_id");
            lines.Property<int>("id").UseIdentityAlwaysColumn();
            lines.HasKey("id");
            lines.Property(l => l.Sku).HasMaxLength(128);
            lines.Property(l => l.Title).HasMaxLength(512);
            lines.HasIndex(l => l.Sku);
        });

        builder.Navigation(o => o.Lines).UsePropertyAccessMode(PropertyAccessMode.Field).AutoInclude();
    }
}

internal sealed class StockDriftConfiguration : IEntityTypeConfiguration<StockDrift>
{
    public void Configure(EntityTypeBuilder<StockDrift> builder)
    {
        builder.ToTable("stock_drifts");
        builder.HasKey(d => d.Id);
        builder.Property(d => d.Id).UseIdentityAlwaysColumn();
        builder.Property(d => d.Sku).HasMaxLength(128);
        builder.HasIndex(d => new { d.Sku, d.ResolvedAt });
    }
}

internal sealed class JobRunConfiguration : IEntityTypeConfiguration<JobRun>
{
    public void Configure(EntityTypeBuilder<JobRun> builder)
    {
        builder.ToTable("job_runs");
        builder.HasKey(j => j.Id);
        builder.Property(j => j.Id).UseIdentityAlwaysColumn();
        builder.Property(j => j.BulkOperationId).HasMaxLength(256);
        builder.Property(j => j.Summary).HasMaxLength(1000);
        builder.Property(j => j.LastError).HasMaxLength(2000);
        builder.HasIndex(j => new { j.Kind, j.Status });
    }
}
