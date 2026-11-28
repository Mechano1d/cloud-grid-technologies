using OnlineBanking.Module.Transactions;
using OnlineBanking.Module.Transactions.Application.Abstractions;
using OnlineBanking.ServiceChassis.Hosting;
using OnlineBanking.ServiceChassis.Http;
using OnlineBanking.ServiceChassis.Persistence;
using OnlineBanking.Shared.Contracts;
using OnlineBanking.Shared.Events;
using OnlineBanking.TransactionService.Clients;
using OnlineBanking.TransactionService.Data;
using OnlineBanking.TransactionService.Data.Repositories;
using OnlineBanking.TransactionService.Orchestration;

if (await ServiceWebDefaults.RunHealthCheckCliAsync(args) is { } exitCode)
{
    return exitCode;
}

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceWebDefaults(
    "Online Banking System — Transaction Service",
    "3.0.0",
    typeof(TransactionsModule).Assembly);

builder.Services.AddServiceDbContext<TransactionsDbContext>(builder.Configuration, TransactionsDbContext.SchemaName);
builder.Services.AddScoped<IIntegrationEventOutbox, EfServiceOutbox<TransactionsDbContext>>();
builder.Services.AddScoped<ITransactionRepository, TransactionRepository>();
builder.Services.AddScoped<ITransactionCategoryRepository, TransactionCategoryRepository>();
builder.Services.AddScoped<IPaymentTemplateRepository, PaymentTemplateRepository>();
builder.Services.AddInternalServiceClient<IClientsApi, HttpClientsApi>(builder.Configuration, "ClientService");
builder.Services.AddInternalServiceClient<IAccountsApi, HttpAccountsApi>(
    builder.Configuration,
    "AccountService",
    allowUnsafeMethodRetries: true);
builder.Services.AddScoped<ITransferExecutionCoordinator, DistributedTransferExecutionCoordinator>();
builder.Services.AddTransactionsModule();

var app = builder.Build();

app.UseServiceWebDefaults();
app.MapServiceHealthEndpoint("online-banking-transaction-service");

app.Run();
return 0;
