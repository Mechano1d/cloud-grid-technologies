using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace OnlineBanking.ClientService.Data;

internal sealed class ClientsDesignTimeDbContextFactory : IDesignTimeDbContextFactory<ClientsDbContext>
{
    public ClientsDbContext CreateDbContext(string[] args)
    {
        var connectionString = Environment.GetEnvironmentVariable("ConnectionStrings__Default")
            ?? "Host=localhost;Port=5432;Database=online_banking_clients;Username=banking_user";

        var optionsBuilder = new DbContextOptionsBuilder<ClientsDbContext>()
            .UseNpgsql(
                connectionString,
                npgsql => npgsql.MigrationsHistoryTable("__EFMigrationsHistory", ClientsDbContext.SchemaName));

        return new ClientsDbContext(optionsBuilder.Options);
    }
}
