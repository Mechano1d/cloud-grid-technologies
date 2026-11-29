using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using OnlineBanking.Module.Clients.Domain;

namespace OnlineBanking.Persistence.Configurations;

internal sealed class ClientKycDocumentConfiguration : IEntityTypeConfiguration<ClientKycDocument>
{
    public void Configure(EntityTypeBuilder<ClientKycDocument> builder)
    {
        builder.ToTable("client_kyc_documents", "clients");

        builder.HasKey(d => d.Id);

        builder.Property(d => d.Id).HasColumnName("id");
        builder.Property(d => d.ClientId).HasColumnName("client_id").IsRequired();
        builder.Property(d => d.DocumentType).HasColumnName("document_type").HasConversion<string>().HasMaxLength(32).IsRequired();
        builder.Property(d => d.DocumentNumber).HasColumnName("document_number").HasMaxLength(64).IsRequired();
        builder.Property(d => d.Status).HasColumnName("status").HasConversion<string>().HasMaxLength(32).IsRequired();
        builder.Property(d => d.SubmittedAtUtc).HasColumnName("submitted_at_utc").IsRequired();
        builder.Property(d => d.ReviewedAtUtc).HasColumnName("reviewed_at_utc");
        builder.Property(d => d.ReviewedByClientId).HasColumnName("reviewed_by_client_id");
        builder.Property(d => d.ReviewNote).HasColumnName("review_note").HasMaxLength(500);

        builder.HasOne<Client>()
            .WithMany()
            .HasForeignKey(d => d.ClientId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasIndex(d => new { d.ClientId, d.SubmittedAtUtc }).HasDatabaseName("ix_client_kyc_documents_client_submitted");
        builder.HasIndex(d => new { d.Status, d.SubmittedAtUtc }).HasDatabaseName("ix_client_kyc_documents_status_submitted");
    }
}

internal sealed class ClientStatusHistoryConfiguration : IEntityTypeConfiguration<ClientStatusHistory>
{
    public void Configure(EntityTypeBuilder<ClientStatusHistory> builder)
    {
        builder.ToTable("client_status_history", "clients");

        builder.HasKey(h => h.Id);

        builder.Property(h => h.Id).HasColumnName("id");
        builder.Property(h => h.ClientId).HasColumnName("client_id").IsRequired();
        builder.Property(h => h.PreviousStatus).HasColumnName("previous_status").HasConversion<string>().HasMaxLength(32).IsRequired();
        builder.Property(h => h.NewStatus).HasColumnName("new_status").HasConversion<string>().HasMaxLength(32).IsRequired();
        builder.Property(h => h.Reason).HasColumnName("reason").HasMaxLength(500);
        builder.Property(h => h.ChangedByClientId).HasColumnName("changed_by_client_id").IsRequired();
        builder.Property(h => h.ChangedAtUtc).HasColumnName("changed_at_utc").IsRequired();

        builder.HasOne<Client>()
            .WithMany()
            .HasForeignKey(h => h.ClientId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasIndex(h => new { h.ClientId, h.ChangedAtUtc }).HasDatabaseName("ix_client_status_history_client_changed");
    }
}

internal sealed class ClientSessionConfiguration : IEntityTypeConfiguration<ClientSession>
{
    public void Configure(EntityTypeBuilder<ClientSession> builder)
    {
        builder.ToTable("client_sessions", "clients");

        builder.HasKey(s => s.Id);

        builder.Property(s => s.Id).HasColumnName("id");
        builder.Property(s => s.ClientId).HasColumnName("client_id").IsRequired();
        builder.Property(s => s.RefreshTokenHash).HasColumnName("refresh_token_hash").HasMaxLength(128).IsRequired();
        builder.Property(s => s.CreatedAtUtc).HasColumnName("created_at_utc").IsRequired();
        builder.Property(s => s.ExpiresAtUtc).HasColumnName("expires_at_utc").IsRequired();
        builder.Property(s => s.RevokedAtUtc).HasColumnName("revoked_at_utc");

        builder.HasOne<Client>()
            .WithMany()
            .HasForeignKey(s => s.ClientId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasIndex(s => s.RefreshTokenHash).IsUnique().HasDatabaseName("ux_client_sessions_refresh_token_hash");
        builder.HasIndex(s => s.ClientId).HasDatabaseName("ix_client_sessions_client_id");
    }
}
