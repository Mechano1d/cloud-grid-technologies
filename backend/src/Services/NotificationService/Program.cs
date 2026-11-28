using Microsoft.EntityFrameworkCore;
using OnlineBanking.Module.Notifications;
using OnlineBanking.Module.Notifications.Application.Abstractions;
using OnlineBanking.NotificationService.Data;
using OnlineBanking.NotificationService.Data.Repositories;
using OnlineBanking.NotificationService.Messaging;
using OnlineBanking.NotificationService.Seeding;
using OnlineBanking.NotificationService.Services;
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
    "online-banking-notification-service",
    "Online Banking System — Notification Service",
    "3.0.0",
    typeof(NotificationsModule).Assembly);

builder.Services.AddServiceDbContext<NotificationsDbContext>(builder.Configuration, NotificationsDbContext.SchemaName);
builder.Services.AddScoped<INotificationRepository, NotificationRepository>();
builder.Services.AddInternalServiceClient<IClientsApi, HttpClientsApi>(builder.Configuration, "ClientService");
builder.Services.AddNotificationsModule();
builder.Services.AddScoped<NotificationEventProcessor>();
builder.Services.AddSingleton<RabbitMqNotificationConsumer>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<RabbitMqNotificationConsumer>());

var app = builder.Build();

var applyMigrations = app.Configuration.GetValue<bool>("Database:ApplyMigrationsOnStartup");
var seedReferenceData = app.Configuration.GetValue("Database:SeedReferenceDataOnStartup", true);
var seedDevData = app.Environment.IsDevelopment() && app.Configuration.GetValue<bool>("Database:SeedOnStartup");

if (applyMigrations || seedReferenceData || seedDevData)
{
    await using var scope = app.Services.CreateAsyncScope();
    var dbContext = scope.ServiceProvider.GetRequiredService<NotificationsDbContext>();
    var dateTimeProvider = scope.ServiceProvider.GetRequiredService<IDateTimeProvider>();

    if (applyMigrations)
    {
        await dbContext.Database.MigrateAsync();
    }

    if (seedReferenceData)
    {
        await NotificationReferenceDataSeeder.SeedAsync(dbContext, dateTimeProvider);
    }

    if (seedDevData)
    {
        await NotificationDevDataSeeder.SeedAsync(dbContext, dateTimeProvider);
    }
}

app.UseServiceWebDefaults();
app.MapServiceHealthEndpoint(
    "online-banking-notification-service",
    sp => sp.GetRequiredService<RabbitMqNotificationConsumer>().IsConnected);

app.Run();
return 0;
