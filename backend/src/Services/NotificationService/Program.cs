using OnlineBanking.Module.Notifications;
using OnlineBanking.Module.Notifications.Application.Abstractions;
using OnlineBanking.NotificationService.Clients;
using OnlineBanking.NotificationService.Data;
using OnlineBanking.NotificationService.Data.Repositories;
using OnlineBanking.NotificationService.Messaging;
using OnlineBanking.NotificationService.Services;
using OnlineBanking.ServiceChassis.Hosting;
using OnlineBanking.ServiceChassis.Http;
using OnlineBanking.ServiceChassis.Persistence;
using OnlineBanking.Shared.Contracts;

if (await ServiceWebDefaults.RunHealthCheckCliAsync(args) is { } exitCode)
{
    return exitCode;
}

var builder = WebApplication.CreateBuilder(args);

builder.AddServiceWebDefaults(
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

app.UseServiceWebDefaults();
app.MapServiceHealthEndpoint(
    "online-banking-notification-service",
    sp => sp.GetRequiredService<RabbitMqNotificationConsumer>().IsConnected);

app.Run();
return 0;
