using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace OnlineBanking.TransactionService.Data;

internal sealed class TransactionsDesignTimeDbContextFactory : IDesignTimeDbContextFactory<TransactionsDbContext>
{
    public TransactionsDbContext CreateDbContext(string[] args)
    {
        var connectionString = Environment.GetEnvironmentVariable("ConnectionStrings__Default")
            ?? "Host=localhost;Port=5432;Database=online_banking_transactions;Username=banking_user";

        var optionsBuilder = new DbContextOptionsBuilder<TransactionsDbContext>()
            .UseNpgsql(
                connectionString,
                npgsql => npgsql.MigrationsHistoryTable("__EFMigrationsHistory", TransactionsDbContext.SchemaName));

        return new TransactionsDbContext(optionsBuilder.Options);
    }
}
