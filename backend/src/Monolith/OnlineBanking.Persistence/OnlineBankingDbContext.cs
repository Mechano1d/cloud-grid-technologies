using Microsoft.EntityFrameworkCore;
using OnlineBanking.Module.Accounts.Domain;
using OnlineBanking.Module.Clients.Domain;
using OnlineBanking.Module.Notifications.Domain;
using OnlineBanking.Module.Transactions.Domain;

namespace OnlineBanking.Persistence;

public sealed class OnlineBankingDbContext(DbContextOptions<OnlineBankingDbContext> options) : DbContext(options)
{
    public DbSet<Client> Clients => Set<Client>();
    public DbSet<ClientKycDocument> ClientKycDocuments => Set<ClientKycDocument>();
    public DbSet<ClientStatusHistory> ClientStatusHistory => Set<ClientStatusHistory>();
    public DbSet<ClientSession> ClientSessions => Set<ClientSession>();

    public DbSet<Account> Accounts => Set<Account>();
    public DbSet<AccountHold> AccountHolds => Set<AccountHold>();
    public DbSet<AccountLimit> AccountLimits => Set<AccountLimit>();
    public DbSet<BalanceEntry> BalanceEntries => Set<BalanceEntry>();

    public DbSet<Transaction> Transactions => Set<Transaction>();
    public DbSet<TransactionCategory> TransactionCategories => Set<TransactionCategory>();
    public DbSet<PaymentTemplate> PaymentTemplates => Set<PaymentTemplate>();
    public DbSet<OutboxMessage> OutboxMessages => Set<OutboxMessage>();

    public DbSet<NotificationTemplate> NotificationTemplates => Set<NotificationTemplate>();
    public DbSet<ClientNotificationPreference> ClientNotificationPreferences => Set<ClientNotificationPreference>();
    public DbSet<NotificationLog> NotificationLogs => Set<NotificationLog>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(OnlineBankingDbContext).Assembly);
    }
}
