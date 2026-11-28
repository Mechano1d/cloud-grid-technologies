using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using OnlineBanking.Module.Transactions.Domain;

namespace OnlineBanking.Persistence.Configurations;

internal sealed class TransactionCategoryConfiguration : IEntityTypeConfiguration<TransactionCategory>
{
    public void Configure(EntityTypeBuilder<TransactionCategory> builder)
    {
        builder.ToTable("transaction_categories", "transactions");

        builder.HasKey(c => c.Id);

        builder.Property(c => c.Id).HasColumnName("id");
        builder.Property(c => c.Code).HasColumnName("code").HasMaxLength(40).IsRequired();
        builder.Property(c => c.Name).HasColumnName("name").HasMaxLength(100).IsRequired();
        builder.Property(c => c.IsSystem).HasColumnName("is_system").IsRequired();
        builder.Property(c => c.CreatedAtUtc).HasColumnName("created_at_utc").IsRequired();

        builder.HasIndex(c => c.Code).IsUnique().HasDatabaseName("ux_transaction_categories_code");
    }
}

internal sealed class PaymentTemplateConfiguration : IEntityTypeConfiguration<PaymentTemplate>
{
    public void Configure(EntityTypeBuilder<PaymentTemplate> builder)
    {
        builder.ToTable("payment_templates", "transactions", t =>
        {
            t.HasCheckConstraint("ck_payment_templates_amount_positive", "default_amount IS NULL OR default_amount > 0");
        });

        builder.HasKey(p => p.Id);

        builder.Property(p => p.Id).HasColumnName("id");
        builder.Property(p => p.ClientId).HasColumnName("client_id").IsRequired();
        builder.Property(p => p.Name).HasColumnName("name").HasMaxLength(100).IsRequired();
        builder.Property(p => p.ToIban).HasColumnName("to_iban").HasMaxLength(34).IsRequired();
        builder.Property(p => p.DefaultAmount).HasColumnName("default_amount").HasPrecision(18, 2);
        builder.Property(p => p.CategoryId).HasColumnName("category_id");
        builder.Property(p => p.Description).HasColumnName("description").HasMaxLength(250);
        builder.Property(p => p.CreatedAtUtc).HasColumnName("created_at_utc").IsRequired();

        builder.HasOne<TransactionCategory>()
            .WithMany()
            .HasForeignKey(p => p.CategoryId)
            .OnDelete(DeleteBehavior.SetNull);

        builder.HasIndex(p => p.ClientId).HasDatabaseName("ix_payment_templates_client_id");
    }
}

internal sealed class OutboxMessageConfiguration : IEntityTypeConfiguration<OutboxMessage>
{
    public void Configure(EntityTypeBuilder<OutboxMessage> builder)
    {
        builder.ToTable("outbox_messages", "transactions");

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
