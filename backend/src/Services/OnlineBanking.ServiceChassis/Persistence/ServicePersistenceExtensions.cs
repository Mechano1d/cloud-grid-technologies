using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using OnlineBanking.ServiceChassis.Messaging;
using OnlineBanking.Shared.Contracts;
using OnlineBanking.Shared.Events;

namespace OnlineBanking.ServiceChassis.Persistence;

public static class ServicePersistenceExtensions
{
    public static IServiceCollection AddServiceDbContext<TDbContext>(
        this IServiceCollection services,
        IConfiguration configuration,
        string schemaName)
        where TDbContext : DbContext
    {
        var connectionString = configuration.GetConnectionString("Default")
            ?? throw new InvalidOperationException("Connection string 'ConnectionStrings:Default' is not configured.");

        services.AddDbContextPool<TDbContext>(
            options => options.UseNpgsql(connectionString, npgsql => npgsql.MigrationsHistoryTable("__EFMigrationsHistory", schemaName)),
            poolSize: 64);

        services.AddScoped<IServiceDatabaseHealthChecker, ServiceDatabaseHealthChecker<TDbContext>>();
        services.AddScoped<IUnitOfWork, EfServiceUnitOfWork<TDbContext>>();

        return services;
    }

    public static async Task ExecuteWithSeedLockAsync(
        this DbContext dbContext,
        long lockKey,
        Func<CancellationToken, Task> action,
        CancellationToken cancellationToken = default)
    {
        if (!dbContext.Database.IsNpgsql() || dbContext.Database.CurrentTransaction is not null)
        {
            await action(cancellationToken);
            return;
        }

        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);
        // Serialize concurrent startup seeding across replicas with a transaction-scoped advisory lock.
        await dbContext.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT pg_advisory_xact_lock({lockKey});",
            cancellationToken);
        await action(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    public static IServiceCollection AddServiceOutboxPublisher<TDbContext>(this IServiceCollection services)
        where TDbContext : DbContext, IOutboxDbContext
    {
        services.AddScoped<IIntegrationEventOutbox, EfServiceOutbox<TDbContext>>();
        services.AddScoped<ServiceOutboxBatchProcessor<TDbContext>>();
        services.AddHostedService<ServiceOutboxPublisherBackgroundService<TDbContext>>();

        return services;
    }
}
