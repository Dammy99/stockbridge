using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using StockBridge.Core.Domain;

namespace StockBridge.Infrastructure.Persistence.Configurations;

internal sealed class InboxMessageConfiguration : IEntityTypeConfiguration<InboxMessage>
{
    public void Configure(EntityTypeBuilder<InboxMessage> builder)
    {
        builder.ToTable("inbox_messages");
        QueuedMessageMapping.Configure(builder);
        builder.Property(m => m.Topic).HasMaxLength(128);
        builder.Property(m => m.DeliveryId).HasMaxLength(256);
        builder.Property(m => m.EventId).HasMaxLength(256);
        builder.HasIndex(m => m.DeliveryId).IsUnique();
        builder.HasIndex(m => new { m.Source, m.Topic });
    }
}

internal sealed class OutboxMessageConfiguration : IEntityTypeConfiguration<OutboxMessage>
{
    public void Configure(EntityTypeBuilder<OutboxMessage> builder)
    {
        builder.ToTable("outbox_messages");
        QueuedMessageMapping.Configure(builder);
        builder.Property(m => m.Type).HasMaxLength(128);
        builder.Property(m => m.IdempotencyKey).HasMaxLength(256);
        builder.HasIndex(m => m.IdempotencyKey).IsUnique();
        builder.HasIndex(m => m.Type);
    }
}

internal static class QueuedMessageMapping
{
    public static void Configure<T>(EntityTypeBuilder<T> builder) where T : QueuedMessage
    {
        builder.HasKey(m => m.Id);
        builder.Property(m => m.Id).UseIdentityAlwaysColumn();
        builder.Property(m => m.AggregateKey).HasMaxLength(256);
        builder.Property(m => m.Payload).HasColumnType("jsonb");
        builder.Property(m => m.CorrelationId).HasMaxLength(256);
        builder.Property(m => m.LastError).HasMaxLength(2000);
        builder.HasIndex(m => new { m.Status, m.NextAttemptAt });
        builder.HasIndex(m => new { m.AggregateKey, m.Status });
        builder.HasIndex(m => m.CreatedAt);
    }
}
