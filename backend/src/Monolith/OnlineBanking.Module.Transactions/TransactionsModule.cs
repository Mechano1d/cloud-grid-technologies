using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using OnlineBanking.Module.Transactions.Application.Abstractions;
using OnlineBanking.Module.Transactions.Application.Services;

namespace OnlineBanking.Module.Transactions;

public static class TransactionsModule
{
    public static IServiceCollection AddTransactionsModule(this IServiceCollection services)
    {
        services.TryAddScoped<ITransferExecutionCoordinator, InProcessTransferExecutionCoordinator>();
        services.AddScoped<TransfersService>();
        services.AddScoped<PaymentTemplatesService>();
        return services;
    }
}
