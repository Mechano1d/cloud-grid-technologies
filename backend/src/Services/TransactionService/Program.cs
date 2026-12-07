using Microsoft.EntityFrameworkCore;
using OnlineBanking.Module.Transactions;
using OnlineBanking.Module.Transactions.Application.Abstractions;
using OnlineBanking.ServiceChassis.Hosting;
using OnlineBanking.ServiceChassis.Http;
using OnlineBanking.ServiceChassis.Persistence;
using OnlineBanking.Shared.Contracts;
using OnlineBanking.Shared.Time;
using OnlineBanking.TransactionService.Clients;
using OnlineBanking.TransactionService.Data;
using OnlineBanking.TransactionService.Data.Repositories;
using OnlineBanking.TransactionService.Orchestration;
using OnlineBanking.TransactionService.Seeding;

if (await ServiceWebDefaults.RunHealthCheckCliAsync(args) is { } exitCode)
{
    return exitCode;
}

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceWebDefaults(
    "online-banking-transaction-service",
    "Online Banking System — Transaction Service",
    "3.0.0",
    typeof(TransactionsModule).Assembly);

builder.Services.AddServiceDbContext<TransactionsDbContext>(builder.Configuration, TransactionsDbContext.SchemaName);
builder.Services.AddServiceOutboxPublisher<TransactionsDbContext>();
builder.Services.AddScoped<ITransactionRepository, TransactionRepository>();
builder.Services.AddScoped<ITransactionCategoryRepository, TransactionCategoryRepository>();
builder.Services.AddScoped<IPaymentTemplateRepository, PaymentTemplateRepository>();
builder.Services.AddInternalServiceClient<IClientsApi, HttpClientsApi>(builder.Configuration, "ClientService");
builder.Services.AddInternalServiceClient<IAccountsApi, HttpAccountsApi>(
    builder.Configuration,
    "AccountService",
    allowUnsafeMethodRetries: true);
builder.Services.Configure<PendingTransferReconciliationOptions>(
    builder.Configuration.GetSection(PendingTransferReconciliationOptions.SectionName));
builder.Services.AddScoped<ITransferExecutionCoordinator, DistributedTransferExecutionCoordinator>();
builder.Services.AddScoped<PendingTransferReconciliationProcessor>();
builder.Services.AddHostedService<PendingTransferReconciliationService>();
builder.Services.AddTransactionsModule();

var app = builder.Build();

var applyMigrations = app.Configuration.GetValue<bool>("Database:ApplyMigrationsOnStartup");
var seedReferenceData = app.Configuration.GetValue("Database:SeedReferenceDataOnStartup", true);
if (applyMigrations || seedReferenceData)
{
    await using var scope = app.Services.CreateAsyncScope();
    var dbContext = scope.ServiceProvider.GetRequiredService<TransactionsDbContext>();
    var dateTimeProvider = scope.ServiceProvider.GetRequiredService<IDateTimeProvider>();

    if (applyMigrations)
    {
        await dbContext.Database.MigrateAsync();
    }

    if (seedReferenceData)
    {
        await TransactionReferenceDataSeeder.SeedAsync(dbContext, dateTimeProvider);
    }
}

app.UseServiceWebDefaults();
app.MapServiceHealthEndpoint("online-banking-transaction-service");

app.Run();
return 0;
