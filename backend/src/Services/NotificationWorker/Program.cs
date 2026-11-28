using Microsoft.EntityFrameworkCore;
using OnlineBanking.Infrastructure.Messaging;
using OnlineBanking.NotificationWorker.Data;
using OnlineBanking.NotificationWorker.Messaging;
using OnlineBanking.NotificationWorker.Services;
using OnlineBanking.Shared.Time;

if (args.Contains("--healthcheck", StringComparer.OrdinalIgnoreCase))
{
    var rawPort = Environment.GetEnvironmentVariable("PORT")
        ?? Environment.GetEnvironmentVariable("ASPNETCORE_HTTP_PORTS")?.Split(';').FirstOrDefault();
    var port = int.TryParse(rawPort?.Trim(), out var parsedPort) ? parsedPort : 8081;

    using var httpClient = new HttpClient { Timeout = TimeSpan.FromSeconds(3) };
    try
    {
        var response = await httpClient.GetAsync(new Uri($"http://127.0.0.1:{port}/health"));
        return response.IsSuccessStatusCode ? 0 : 1;
    }
    catch (HttpRequestException)
    {
        return 1;
    }
    catch (TaskCanceledException)
    {
        return 1;
    }
}

var builder = WebApplication.CreateBuilder(args);

var connectionString = builder.Configuration.GetConnectionString("Default")
    ?? throw new InvalidOperationException("Connection string 'ConnectionStrings:Default' is not configured.");

builder.Services.AddSingleton<IDateTimeProvider, SystemDateTimeProvider>();
builder.Services.Configure<RabbitMqOptions>(builder.Configuration.GetSection(RabbitMqOptions.SectionName));
builder.Services.AddSingleton<IRabbitMqHealthChecker, RabbitMqHealthChecker>();
builder.Services.AddDbContext<NotificationsWorkerDbContext>(options => options.UseNpgsql(connectionString));
builder.Services.AddScoped<NotificationEventProcessor>();
builder.Services.AddHostedService<RabbitMqNotificationConsumer>();

var app = builder.Build();

app.MapGet("/health", async (
    NotificationsWorkerDbContext dbContext,
    IRabbitMqHealthChecker rabbitMqHealthChecker,
    IDateTimeProvider dateTimeProvider,
    CancellationToken cancellationToken) =>
{
    var dbHealthy = await dbContext.Database.CanConnectAsync(cancellationToken);
    var rabbitResult = await rabbitMqHealthChecker.CheckAsync(cancellationToken);
    var overallHealthy = dbHealthy && rabbitResult.IsHealthy;

    var payload = new
    {
        status = overallHealthy ? "Healthy" : "Unhealthy",
        service = "online-banking-notification-worker",
        timestampUtc = dateTimeProvider.UtcNow,
        checks = new
        {
            database = dbHealthy ? "Healthy" : "Unhealthy",
            rabbitmq = rabbitResult.Status
        }
    };

    return overallHealthy
        ? Results.Ok(payload)
        : Results.Json(payload, statusCode: StatusCodes.Status503ServiceUnavailable);
});

app.Run();
return 0;
