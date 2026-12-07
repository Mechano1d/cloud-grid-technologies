using Microsoft.EntityFrameworkCore;
using OnlineBanking.ClientService;
using OnlineBanking.ClientService.Data;
using OnlineBanking.ClientService.Data.Repositories;
using OnlineBanking.ClientService.Seeding;
using OnlineBanking.Infrastructure.Auth;
using OnlineBanking.Module.Clients;
using OnlineBanking.Module.Clients.Application.Abstractions;
using OnlineBanking.ServiceChassis.Hosting;
using OnlineBanking.ServiceChassis.Persistence;
using OnlineBanking.Shared.Time;

if (await ServiceWebDefaults.RunHealthCheckCliAsync(args) is { } exitCode)
{
    return exitCode;
}

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceWebDefaults(
    "online-banking-client-service",
    "Online Banking System — Client Service",
    "3.0.0",
    typeof(ClientsModule).Assembly,
    typeof(ClientServiceProgram).Assembly);

builder.Services.AddServiceDbContext<ClientsDbContext>(builder.Configuration, ClientsDbContext.SchemaName);
builder.Services.AddServiceOutboxPublisher<ClientsDbContext>();
builder.Services.AddScoped<IClientRepository, ClientRepository>();
builder.Services.AddScoped<IClientKycRepository, ClientKycRepository>();
builder.Services.AddScoped<IClientSessionRepository, ClientSessionRepository>();
builder.Services.AddScoped<IClientStatusHistoryRepository, ClientStatusHistoryRepository>();
builder.Services.AddClientsModule();

var app = builder.Build();

var applyMigrations = app.Configuration.GetValue<bool>("Database:ApplyMigrationsOnStartup");
var seedDevData = app.Environment.IsDevelopment() && app.Configuration.GetValue<bool>("Database:SeedOnStartup");
var adminBootstrap = app.Configuration.GetSection(ClientAdminBootstrapOptions.SectionName).Get<ClientAdminBootstrapOptions>();
var hasAdminBootstrap = adminBootstrap is not null &&
    !string.IsNullOrWhiteSpace(adminBootstrap.Email) &&
    !string.IsNullOrWhiteSpace(adminBootstrap.Password);

if (applyMigrations || hasAdminBootstrap || seedDevData)
{
    await using var scope = app.Services.CreateAsyncScope();
    var dbContext = scope.ServiceProvider.GetRequiredService<ClientsDbContext>();
    var dateTimeProvider = scope.ServiceProvider.GetRequiredService<IDateTimeProvider>();

    if (applyMigrations)
    {
        await dbContext.Database.MigrateAsync();
    }

    var passwordHasher = scope.ServiceProvider.GetRequiredService<IPasswordHasherService>();

    if (hasAdminBootstrap)
    {
        await ClientAdminBootstrapper.BootstrapAsync(dbContext, adminBootstrap!, passwordHasher.Hash, dateTimeProvider);
    }

    if (seedDevData)
    {
        await ClientDevDataSeeder.SeedAsync(dbContext, passwordHasher.Hash, dateTimeProvider);
    }
}

app.UseServiceWebDefaults();
app.MapServiceHealthEndpoint("online-banking-client-service");

app.Run();
return 0;
