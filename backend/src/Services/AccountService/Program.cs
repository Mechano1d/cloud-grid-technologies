using OnlineBanking.AccountService;
using OnlineBanking.AccountService.Clients;
using OnlineBanking.AccountService.Data;
using OnlineBanking.AccountService.Data.Repositories;
using OnlineBanking.Module.Accounts;
using OnlineBanking.Module.Accounts.Application.Abstractions;
using OnlineBanking.ServiceChassis.Hosting;
using OnlineBanking.ServiceChassis.Http;
using OnlineBanking.ServiceChassis.Persistence;
using OnlineBanking.Shared.Contracts;
using OnlineBanking.Shared.Events;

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
builder.Services.AddScoped<IIntegrationEventOutbox, EfServiceOutbox<AccountsDbContext>>();
builder.Services.AddScoped<AccountRepository>();
builder.Services.AddScoped<IAccountRepository>(sp => sp.GetRequiredService<AccountRepository>());
builder.Services.AddScoped<IAccountLimitRepository, AccountLimitRepository>();
builder.Services.AddScoped<IAccountHoldRepository, AccountHoldRepository>();
builder.Services.AddScoped<IBalanceEntryRepository, BalanceEntryRepository>();
builder.Services.AddInternalServiceClient<IClientsApi, HttpClientsApi>(builder.Configuration, "ClientService");
builder.Services.AddAccountsModule();

var app = builder.Build();

app.UseServiceWebDefaults();
app.MapServiceHealthEndpoint("online-banking-account-service");

app.Run();
return 0;
