using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using OnlineBanking.Infrastructure.Messaging;
using OnlineBanking.Infrastructure.Observability;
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

builder.AddBankingObservability("online-banking-notification-worker");

if (builder.Environment.IsProduction() && builder.Configuration.GetValue<bool>("RabbitMq:Enabled"))
{
    var rabbitUser = builder.Configuration["RabbitMq:UserName"];
    var rabbitPass = builder.Configuration["RabbitMq:Password"];
    if (string.Equals(rabbitUser, "guest", StringComparison.OrdinalIgnoreCase) &&
        string.Equals(rabbitPass, "guest", StringComparison.Ordinal))
    {
        throw new InvalidOperationException("Default RabbitMQ guest credentials cannot be used in Production.");
    }
}

var connectionString = builder.Configuration.GetConnectionString("Default")
    ?? throw new InvalidOperationException("Connection string 'ConnectionStrings:Default' is not configured.");

builder.Services.AddSingleton<IDateTimeProvider, SystemDateTimeProvider>();
builder.Services.Configure<RabbitMqOptions>(builder.Configuration.GetSection(RabbitMqOptions.SectionName));
builder.Services.AddSingleton<IRabbitMqHealthChecker, RabbitMqHealthChecker>();
builder.Services.AddDbContext<NotificationsWorkerDbContext>(options => options.UseNpgsql(connectionString));
builder.Services.AddScoped<NotificationEventProcessor>();
builder.Services.AddSingleton<RabbitMqNotificationConsumer>();
builder.Services.AddHostedService(sp => sp.GetRequiredService<RabbitMqNotificationConsumer>());

var app = builder.Build();

app.MapGet("/health/live", (IDateTimeProvider dateTimeProvider) =>
    Results.Ok(new
    {
        status = "Healthy",
        service = "online-banking-notification-worker",
        timestampUtc = dateTimeProvider.UtcNow
    }));

var readinessHandler = async (
    NotificationsWorkerDbContext dbContext,
    IRabbitMqHealthChecker rabbitMqHealthChecker,
    RabbitMqNotificationConsumer consumer,
    IOptions<RabbitMqOptions> rabbitMqOptions,
    IDateTimeProvider dateTimeProvider,
    CancellationToken cancellationToken) =>
{
    async Task<bool> CheckDatabaseAsync()
    {
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(2));
        try
        {
            return await dbContext.Database.CanConnectAsync(timeoutCts.Token);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return false;
        }
    }

    var dbTask = CheckDatabaseAsync();
    var rabbitTask = rabbitMqHealthChecker.CheckAsync(cancellationToken);
    await Task.WhenAll(dbTask, rabbitTask);

    var dbHealthy = dbTask.Result;
    var rabbitResult = rabbitTask.Result;
    var rabbitEnabled = rabbitMqOptions.Value.Enabled;
    var consumerHealthy = !rabbitEnabled || consumer.IsConnected;
    var overallHealthy = dbHealthy && rabbitResult.IsHealthy && consumerHealthy;
    var rabbitStatus = !rabbitEnabled
        ? rabbitResult.Status
        : (rabbitResult.IsHealthy && consumerHealthy ? "Healthy" : "Unhealthy");

    var payload = new
    {
        status = overallHealthy ? "Healthy" : "Unhealthy",
        service = "online-banking-notification-worker",
        timestampUtc = dateTimeProvider.UtcNow,
        checks = new
        {
            database = dbHealthy ? "Healthy" : "Unhealthy",
            rabbitmq = rabbitStatus
        }
    };

    return overallHealthy
        ? Results.Ok(payload)
        : Results.Json(payload, statusCode: StatusCodes.Status503ServiceUnavailable);
};

app.MapGet("/health", readinessHandler);
app.MapGet("/health/ready", readinessHandler);
app.MapBankingMetrics();

app.Run();
return 0;
