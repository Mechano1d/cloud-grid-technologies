using Microsoft.EntityFrameworkCore;
using OnlineBanking.Module.Accounts.Domain;
using OnlineBanking.ServiceChassis.Persistence;
using OnlineBanking.Shared.Events;

namespace OnlineBanking.AccountService.Data;

public sealed class AccountsDbContext(DbContextOptions<AccountsDbContext> options)
    : DbContext(options), IOutboxDbContext
{
    public const string SchemaName = "accounts";

    public string OutboxSchema => SchemaName;

    public DbSet<Account> Accounts => Set<Account>();
    public DbSet<AccountHold> AccountHolds => Set<AccountHold>();
    public DbSet<AccountLimit> AccountLimits => Set<AccountLimit>();
    public DbSet<BalanceEntry> BalanceEntries => Set<BalanceEntry>();
    public DbSet<ProcessedTransfer> ProcessedTransfers => Set<ProcessedTransfer>();
    public DbSet<ServiceOutboxMessage> OutboxMessages => Set<ServiceOutboxMessage>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(AccountsDbContext).Assembly);
        modelBuilder.ApplyConfiguration(new ServiceOutboxConfiguration(SchemaName));
    }
}
