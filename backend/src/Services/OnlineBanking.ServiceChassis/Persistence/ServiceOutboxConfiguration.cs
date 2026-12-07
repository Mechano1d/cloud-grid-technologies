using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using OnlineBanking.Shared.Events;

namespace OnlineBanking.ServiceChassis.Persistence;

public sealed class ServiceOutboxConfiguration(string schemaName) : IEntityTypeConfiguration<ServiceOutboxMessage>
{
    public void Configure(EntityTypeBuilder<ServiceOutboxMessage> builder)
    {
        builder.ToTable("outbox_messages", schemaName);

        builder.HasKey(o => o.Id);

        builder.Property(o => o.Id).HasColumnName("id").ValueGeneratedOnAdd();
        builder.Property(o => o.EventId).HasColumnName("event_id").IsRequired();
        builder.Property(o => o.EventType).HasColumnName("event_type").HasMaxLength(100).IsRequired();
        builder.Property(o => o.RoutingKey).HasColumnName("routing_key").HasMaxLength(100).IsRequired();
        builder.Property(o => o.PayloadJson).HasColumnName("payload_json").IsRequired();
        builder.Property(o => o.CorrelationId).HasColumnName("correlation_id").HasMaxLength(64);
        builder.Property(o => o.OccurredAtUtc).HasColumnName("occurred_at_utc").IsRequired();
        builder.Property(o => o.ProcessedAtUtc).HasColumnName("processed_at_utc");
        builder.Property(o => o.RetryCount).HasColumnName("retry_count").IsRequired();
        builder.Property(o => o.NextRetryAtUtc).HasColumnName("next_retry_at_utc");
        builder.Property(o => o.DeadLetteredAtUtc).HasColumnName("dead_lettered_at_utc");
        builder.Property(o => o.LastError).HasColumnName("last_error").HasMaxLength(1000);

        builder.HasIndex(o => o.EventId).IsUnique().HasDatabaseName("ux_outbox_messages_event_id");
        builder.HasIndex(o => o.Id)
            .HasFilter("processed_at_utc IS NULL AND dead_lettered_at_utc IS NULL")
            .HasDatabaseName("ix_outbox_messages_unprocessed");
    }
}
