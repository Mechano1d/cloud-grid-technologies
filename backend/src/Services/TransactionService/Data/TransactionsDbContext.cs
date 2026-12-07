using Microsoft.EntityFrameworkCore;
using OnlineBanking.Module.Transactions.Domain;
using OnlineBanking.ServiceChassis.Persistence;
using OnlineBanking.Shared.Events;

namespace OnlineBanking.TransactionService.Data;

public sealed class TransactionsDbContext(DbContextOptions<TransactionsDbContext> options)
    : DbContext(options), IOutboxDbContext
{
    public const string SchemaName = "transactions";

    public string OutboxSchema => SchemaName;

    public DbSet<Transaction> Transactions => Set<Transaction>();
    public DbSet<TransactionCategory> TransactionCategories => Set<TransactionCategory>();
    public DbSet<PaymentTemplate> PaymentTemplates => Set<PaymentTemplate>();
    public DbSet<ServiceOutboxMessage> OutboxMessages => Set<ServiceOutboxMessage>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(TransactionsDbContext).Assembly);
        modelBuilder.ApplyConfiguration(new ServiceOutboxConfiguration(SchemaName));
    }
}
