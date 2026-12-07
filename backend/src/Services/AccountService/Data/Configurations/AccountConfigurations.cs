using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using OnlineBanking.Module.Accounts.Domain;

namespace OnlineBanking.AccountService.Data.Configurations;

internal sealed class AccountConfiguration : IEntityTypeConfiguration<Account>
{
    public void Configure(EntityTypeBuilder<Account> builder)
    {
        builder.ToTable("accounts", AccountsDbContext.SchemaName, t =>
        {
            t.HasCheckConstraint("ck_accounts_balance_non_negative", "balance >= 0");
            t.HasCheckConstraint("ck_accounts_blocked_non_negative", "blocked_amount >= 0");
            t.HasCheckConstraint("ck_accounts_blocked_lte_balance", "blocked_amount <= balance");
        });

        builder.HasKey(a => a.Id);

        builder.Property(a => a.Id).HasColumnName("id");
        builder.Property(a => a.ClientId).HasColumnName("client_id").IsRequired();
        builder.Property(a => a.Iban).HasColumnName("iban").HasMaxLength(34).IsRequired();
        builder.Property(a => a.Currency).HasColumnName("currency").HasConversion<string>().HasMaxLength(16).IsRequired();
        builder.Property(a => a.AccountType).HasColumnName("account_type").HasConversion<string>().HasMaxLength(32).HasDefaultValue(AccountType.Checking).IsRequired();
        builder.Property(a => a.Balance).HasColumnName("balance").HasPrecision(18, 2).IsRequired();
        builder.Property(a => a.BlockedAmount).HasColumnName("blocked_amount").HasPrecision(18, 2).IsRequired();
        builder.Property(a => a.Status).HasColumnName("status").HasConversion<string>().HasMaxLength(16).IsRequired();
        builder.Property(a => a.FrozenReason).HasColumnName("frozen_reason").HasMaxLength(500);
        builder.Property(a => a.FrozenByAdmin).HasColumnName("frozen_by_admin").HasDefaultValue(false).IsRequired();
        builder.Property(a => a.OpenedAtUtc).HasColumnName("opened_at_utc").IsRequired();
        builder.Property(a => a.ClosedAtUtc).HasColumnName("closed_at_utc");

        builder.Ignore(a => a.AvailableBalance);

        builder.HasIndex(a => a.Iban).IsUnique().HasDatabaseName("ux_accounts_iban");
        builder.HasIndex(a => a.ClientId).HasDatabaseName("ix_accounts_client_id");
    }
}

internal sealed class AccountHoldConfiguration : IEntityTypeConfiguration<AccountHold>
{
    public void Configure(EntityTypeBuilder<AccountHold> builder)
    {
        builder.ToTable("account_holds", AccountsDbContext.SchemaName, t =>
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
        builder.ToTable("account_limits", AccountsDbContext.SchemaName, t =>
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
        builder.ToTable("balance_entries", AccountsDbContext.SchemaName, t =>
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

internal sealed class ProcessedTransferConfiguration : IEntityTypeConfiguration<ProcessedTransfer>
{
    public void Configure(EntityTypeBuilder<ProcessedTransfer> builder)
    {
        builder.ToTable("processed_transfers", AccountsDbContext.SchemaName, t =>
        {
            t.HasCheckConstraint("ck_processed_transfers_amount_positive", "amount > 0");
            t.HasCheckConstraint("ck_processed_transfers_fee_non_negative", "fee_amount >= 0");
        });

        builder.HasKey(p => p.TransactionId);

        builder.Property(p => p.TransactionId).HasColumnName("transaction_id").ValueGeneratedNever();
        builder.Property(p => p.FromAccountId).HasColumnName("from_account_id").IsRequired();
        builder.Property(p => p.ToAccountId).HasColumnName("to_account_id").IsRequired();
        builder.Property(p => p.FromClientId).HasColumnName("from_client_id").IsRequired();
        builder.Property(p => p.ToClientId).HasColumnName("to_client_id").IsRequired();
        builder.Property(p => p.Currency).HasColumnName("currency").HasMaxLength(16).IsRequired();
        builder.Property(p => p.Amount).HasColumnName("amount").HasPrecision(18, 2).IsRequired();
        builder.Property(p => p.FeeAmount).HasColumnName("fee_amount").HasPrecision(18, 2).IsRequired();
        builder.Property(p => p.ProcessedAtUtc).HasColumnName("processed_at_utc").IsRequired();
    }
}
