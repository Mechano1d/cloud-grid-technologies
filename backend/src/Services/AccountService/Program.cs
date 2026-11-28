using Microsoft.EntityFrameworkCore;
using OnlineBanking.AccountService;
using OnlineBanking.AccountService.Clients;
using OnlineBanking.AccountService.Data;
using OnlineBanking.AccountService.Data.Repositories;
using OnlineBanking.AccountService.Seeding;
using OnlineBanking.Module.Accounts;
using OnlineBanking.Module.Accounts.Application.Abstractions;
using OnlineBanking.ServiceChassis.Hosting;
using OnlineBanking.ServiceChassis.Http;
using OnlineBanking.ServiceChassis.Persistence;
using OnlineBanking.Shared.Contracts;
using OnlineBanking.Shared.Time;

if (await ServiceWebDefaults.RunHealthCheckCliAsync(args) is { } exitCode)
{
    return exitCode;
}

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceWebDefaults(
    "Online Banking System — Account Service",
    "3.0.0",
    typeof(AccountsModule).Assembly,
    typeof(AccountServiceProgram).Assembly);

builder.Services.AddServiceDbContext<AccountsDbContext>(builder.Configuration, AccountsDbContext.SchemaName);
builder.Services.AddServiceOutboxPublisher<AccountsDbContext>();
builder.Services.AddScoped<AccountRepository>();
builder.Services.AddScoped<IAccountRepository>(sp => sp.GetRequiredService<AccountRepository>());
builder.Services.AddScoped<IProcessedTransferReader>(sp => sp.GetRequiredService<AccountRepository>());
builder.Services.AddScoped<IAccountLimitRepository, AccountLimitRepository>();
builder.Services.AddScoped<IAccountHoldRepository, AccountHoldRepository>();
builder.Services.AddScoped<IBalanceEntryRepository, BalanceEntryRepository>();
builder.Services.AddInternalServiceClient<IClientsApi, HttpClientsApi>(builder.Configuration, "ClientService");
builder.Services.AddAccountsModule();

var app = builder.Build();

var applyMigrations = app.Configuration.GetValue<bool>("Database:ApplyMigrationsOnStartup");
var seedDevData = app.Environment.IsDevelopment() && app.Configuration.GetValue<bool>("Database:SeedOnStartup");

if (applyMigrations || seedDevData)
{
    await using var scope = app.Services.CreateAsyncScope();
    var dbContext = scope.ServiceProvider.GetRequiredService<AccountsDbContext>();
    var dateTimeProvider = scope.ServiceProvider.GetRequiredService<IDateTimeProvider>();

    if (applyMigrations)
    {
        await dbContext.Database.MigrateAsync();
    }

    if (seedDevData)
    {
        await AccountDevDataSeeder.SeedAsync(dbContext, dateTimeProvider);
    }
}

app.UseServiceWebDefaults();
app.MapServiceHealthEndpoint("online-banking-account-service");

app.Run();
return 0;
