using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OnlineBanking.Infrastructure.Messaging;
using OnlineBanking.Persistence.Health;
using OnlineBanking.Shared.Time;

namespace OnlineBanking.Api.Controllers;

[ApiController]
[AllowAnonymous]
[Route("health")]
public sealed partial class HealthController(
    IDatabaseHealthChecker databaseHealthChecker,
    IRabbitMqHealthChecker rabbitMqHealthChecker,
    IDateTimeProvider dateTimeProvider,
    ILogger<HealthController> logger) : ControllerBase
{
    [HttpGet]
    public Task<IActionResult> GetHealth(CancellationToken cancellationToken) =>
        GetReadinessAsync(cancellationToken);

    [HttpGet("ready")]
    public Task<IActionResult> GetReadiness(CancellationToken cancellationToken) =>
        GetReadinessAsync(cancellationToken);

    [HttpGet("live")]
    public IActionResult GetLiveness() =>
        Ok(new
        {
            status = "Healthy",
            service = "online-banking-monolith",
            timestampUtc = dateTimeProvider.UtcNow
        });

    private async Task<IActionResult> GetReadinessAsync(CancellationToken cancellationToken)
    {
        var dbTask = CheckDatabaseAsync(cancellationToken);
        var rabbitTask = rabbitMqHealthChecker.CheckAsync(cancellationToken);
        await Task.WhenAll(dbTask, rabbitTask);

        var dbHealthy = dbTask.Result;
        var rabbitResult = rabbitTask.Result;
        var overallHealthy = dbHealthy && rabbitResult.IsHealthy;

        var payload = new
        {
            status = overallHealthy ? "Healthy" : "Unhealthy",
            service = "online-banking-monolith",
            timestampUtc = dateTimeProvider.UtcNow,
            checks = new
            {
                database = dbHealthy ? "Healthy" : "Unhealthy",
                rabbitmq = rabbitResult.Status
            }
        };

        return overallHealthy
            ? Ok(payload)
            : StatusCode(StatusCodes.Status503ServiceUnavailable, payload);
    }

    private async Task<bool> CheckDatabaseAsync(CancellationToken cancellationToken)
    {
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(2));

        try
        {
            return await databaseHealthChecker.CanConnectAsync(timeoutCts.Token);
        }
        catch (OperationCanceledException ex) when (!cancellationToken.IsCancellationRequested)
        {
            LogDatabaseHealthTimeout(logger, ex);
            return false;
        }
    }

    [LoggerMessage(EventId = 1610, Level = LogLevel.Warning, Message = "Database health check timed out")]
    private static partial void LogDatabaseHealthTimeout(ILogger logger, Exception exception);
}
