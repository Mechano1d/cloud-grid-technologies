using OnlineBanking.ClientService;
using OnlineBanking.ClientService.Data;
using OnlineBanking.ClientService.Data.Repositories;
using OnlineBanking.Module.Clients;
using OnlineBanking.Module.Clients.Application.Abstractions;
using OnlineBanking.ServiceChassis.Hosting;
using OnlineBanking.ServiceChassis.Persistence;
using OnlineBanking.Shared.Events;

if (await ServiceWebDefaults.RunHealthCheckCliAsync(args) is { } exitCode)
{
    return exitCode;
}

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceWebDefaults(
    "Online Banking System — Client Service",
    "3.0.0",
    typeof(ClientsModule).Assembly,
    typeof(ClientServiceProgram).Assembly);

builder.Services.AddServiceDbContext<ClientsDbContext>(builder.Configuration, ClientsDbContext.SchemaName);
builder.Services.AddScoped<IIntegrationEventOutbox, EfServiceOutbox<ClientsDbContext>>();
builder.Services.AddScoped<IClientRepository, ClientRepository>();
builder.Services.AddScoped<IClientKycRepository, ClientKycRepository>();
builder.Services.AddScoped<IClientSessionRepository, ClientSessionRepository>();
builder.Services.AddScoped<IClientStatusHistoryRepository, ClientStatusHistoryRepository>();
builder.Services.AddClientsModule();

var app = builder.Build();

app.UseServiceWebDefaults();
app.MapServiceHealthEndpoint("online-banking-client-service");

app.Run();
return 0;
