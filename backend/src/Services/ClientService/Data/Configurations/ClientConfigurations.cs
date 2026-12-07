using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using OnlineBanking.Module.Clients.Domain;

namespace OnlineBanking.ClientService.Data.Configurations;

internal sealed class ClientConfiguration : IEntityTypeConfiguration<Client>
{
    public void Configure(EntityTypeBuilder<Client> builder)
    {
        builder.ToTable("clients", ClientsDbContext.SchemaName);

        builder.HasKey(c => c.Id);

        builder.Property(c => c.Id).HasColumnName("id");
        builder.Property(c => c.FullName).HasColumnName("full_name").HasMaxLength(200).IsRequired();
        builder.Property(c => c.Email).HasColumnName("email").HasMaxLength(256).IsRequired();
        builder.Property(c => c.Phone).HasColumnName("phone").HasMaxLength(30).IsRequired();
        builder.Property(c => c.BirthDate).HasColumnName("birth_date").IsRequired();
        builder.Property(c => c.TaxId).HasColumnName("tax_id").HasMaxLength(20).IsRequired();
        builder.Property(c => c.PasswordHash).HasColumnName("password_hash").HasMaxLength(512).IsRequired();
        builder.Property(c => c.Role).HasColumnName("role").HasConversion<string>().HasMaxLength(32).IsRequired();
        builder.Property(c => c.Status).HasColumnName("status").HasConversion<string>().HasMaxLength(32).IsRequired();
        builder.Property(c => c.StatusReason).HasColumnName("status_reason").HasMaxLength(500);
        builder.Property(c => c.KycStatus).HasColumnName("kyc_status").HasConversion<string>().HasMaxLength(32).HasDefaultValue(KycStatus.Unverified).IsRequired();
        builder.Property(c => c.CreatedAtUtc).HasColumnName("created_at_utc").IsRequired();
        builder.Property(c => c.UpdatedAtUtc).HasColumnName("updated_at_utc").IsRequired();

        builder.HasIndex(c => c.Email).IsUnique().HasDatabaseName("ux_clients_email");
        builder.HasIndex(c => c.TaxId).IsUnique().HasDatabaseName("ux_clients_tax_id");
        builder.HasIndex(c => c.CreatedAtUtc).HasDatabaseName("ix_clients_created_at_utc");
    }
}

internal sealed class ClientKycDocumentConfiguration : IEntityTypeConfiguration<ClientKycDocument>
{
    public void Configure(EntityTypeBuilder<ClientKycDocument> builder)
    {
        builder.ToTable("client_kyc_documents", ClientsDbContext.SchemaName);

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
        builder.ToTable("client_status_history", ClientsDbContext.SchemaName);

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
        builder.ToTable("client_sessions", ClientsDbContext.SchemaName);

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
