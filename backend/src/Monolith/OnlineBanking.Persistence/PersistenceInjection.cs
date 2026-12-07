using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using OnlineBanking.Module.Accounts.Application.Abstractions;
using OnlineBanking.Module.Clients.Application.Abstractions;
using OnlineBanking.Module.Notifications.Application.Abstractions;
using OnlineBanking.Module.Transactions.Application.Abstractions;
using OnlineBanking.Persistence.Health;
using OnlineBanking.Persistence.Repositories;
using OnlineBanking.Shared.Contracts;
using OnlineBanking.Shared.Events;

namespace OnlineBanking.Persistence;

public static class PersistenceInjection
{
    public static IServiceCollection AddPersistence(this IServiceCollection services, IConfiguration configuration)
    {
        var configuredProfile = configuration["Database:ConnectionProfile"];
        var connectionName = string.IsNullOrWhiteSpace(configuredProfile) ? "Default" : configuredProfile.Trim();
        var connectionString = configuration.GetConnectionString(connectionName)
            ?? throw new InvalidOperationException($"Connection string 'ConnectionStrings:{connectionName}' is not configured.");

        services.AddDbContext<OnlineBankingDbContext>(options =>
            options.UseNpgsql(connectionString, npgsql => npgsql.MigrationsHistoryTable("__EFMigrationsHistory", "public")));

        services.AddScoped<IDatabaseHealthChecker, DatabaseHealthChecker>();
        services.AddScoped<IUnitOfWork, EfUnitOfWork>();
        services.AddScoped<IIntegrationEventOutbox, IntegrationEventOutbox>();

        services.AddScoped<IClientRepository, ClientRepository>();
        services.AddScoped<IClientKycRepository, ClientKycRepository>();
        services.AddScoped<IClientSessionRepository, ClientSessionRepository>();
        services.AddScoped<IClientStatusHistoryRepository, ClientStatusHistoryRepository>();

        services.AddScoped<IAccountRepository, AccountRepository>();
        services.AddScoped<IAccountLimitRepository, AccountLimitRepository>();
        services.AddScoped<IAccountHoldRepository, AccountHoldRepository>();
        services.AddScoped<IBalanceEntryRepository, BalanceEntryRepository>();

        services.AddScoped<ITransactionRepository, TransactionRepository>();
        services.AddScoped<ITransactionCategoryRepository, TransactionCategoryRepository>();
        services.AddScoped<IPaymentTemplateRepository, PaymentTemplateRepository>();

        services.AddScoped<INotificationRepository, NotificationRepository>();

        return services;
    }
}
