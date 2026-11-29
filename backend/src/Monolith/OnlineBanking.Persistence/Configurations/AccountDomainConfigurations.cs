using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using OnlineBanking.Module.Accounts.Domain;

namespace OnlineBanking.Persistence.Configurations;

internal sealed class AccountHoldConfiguration : IEntityTypeConfiguration<AccountHold>
{
    public void Configure(EntityTypeBuilder<AccountHold> builder)
    {
        builder.ToTable("account_holds", "accounts", t =>
        {
            t.HasCheckConstraint("ck_account_holds_amount_positive", "amount > 0");
        });

        builder.HasKey(h => h.Id);

        builder.Property(h => h.Id).HasColumnName("id");
        builder.Property(h => h.AccountId).HasColumnName("account_id").IsRequired();
        builder.Property(h => h.Amount).HasColumnName("amount").HasPrecision(18, 2).IsRequired();
        builder.Property(h => h.Reason).HasColumnName("reason").HasMaxLength(250).IsRequired();
        builder.Property(h => h.Status).HasColumnName("status").HasConversion<string>().HasMaxLength(32).IsRequired();
        builder.Property(h => h.CreatedAtUtc).HasColumnName("created_at_utc").IsRequired();
        builder.Property(h => h.ExpiresAtUtc).HasColumnName("expires_at_utc");
        builder.Property(h => h.ResolvedAtUtc).HasColumnName("resolved_at_utc");

        builder.HasOne<Account>()
            .WithMany()
            .HasForeignKey(h => h.AccountId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasIndex(h => new { h.AccountId, h.Status }).HasDatabaseName("ix_account_holds_account_status");
    }
}

internal sealed class AccountLimitConfiguration : IEntityTypeConfiguration<AccountLimit>
{
    public void Configure(EntityTypeBuilder<AccountLimit> builder)
    {
        builder.ToTable("account_limits", "accounts", t =>
        {
            t.HasCheckConstraint("ck_account_limits_single_positive", "single_transfer_limit > 0");
            t.HasCheckConstraint("ck_account_limits_daily_gte_single", "daily_transfer_limit >= single_transfer_limit");
        });

        builder.HasKey(l => l.Id);

        builder.Property(l => l.Id).HasColumnName("id");
        builder.Property(l => l.AccountId).HasColumnName("account_id").IsRequired();
        builder.Property(l => l.SingleTransferLimit).HasColumnName("single_transfer_limit").HasPrecision(18, 2).IsRequired();
        builder.Property(l => l.DailyTransferLimit).HasColumnName("daily_transfer_limit").HasPrecision(18, 2).IsRequired();
        builder.Property(l => l.UpdatedAtUtc).HasColumnName("updated_at_utc").IsRequired();

        builder.HasOne<Account>()
            .WithOne()
            .HasForeignKey<AccountLimit>(l => l.AccountId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasIndex(l => l.AccountId).IsUnique().HasDatabaseName("ux_account_limits_account_id");
    }
}

internal sealed class BalanceEntryConfiguration : IEntityTypeConfiguration<BalanceEntry>
{
    public void Configure(EntityTypeBuilder<BalanceEntry> builder)
    {
        builder.ToTable("balance_entries", "accounts", t =>
        {
            t.HasCheckConstraint("ck_balance_entries_amount_positive", "amount > 0");
            t.HasCheckConstraint("ck_balance_entries_balance_after_non_negative", "balance_after >= 0");
        });

        builder.HasKey(e => e.Id);

        builder.Property(e => e.Id).HasColumnName("id");
        builder.Property(e => e.AccountId).HasColumnName("account_id").IsRequired();
        builder.Property(e => e.TransactionId).HasColumnName("transaction_id");
        builder.Property(e => e.EntryType).HasColumnName("entry_type").HasConversion<string>().HasMaxLength(32).IsRequired();
        builder.Property(e => e.Amount).HasColumnName("amount").HasPrecision(18, 2).IsRequired();
        builder.Property(e => e.BalanceAfter).HasColumnName("balance_after").HasPrecision(18, 2).IsRequired();
        builder.Property(e => e.CreatedAtUtc).HasColumnName("created_at_utc").IsRequired();

        builder.HasOne<Account>()
            .WithMany()
            .HasForeignKey(e => e.AccountId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasIndex(e => new { e.AccountId, e.CreatedAtUtc }).HasDatabaseName("ix_balance_entries_account_created");
    }
}
