using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using OnlineBanking.Infrastructure.Messaging;
using OnlineBanking.Persistence.Health;
using OnlineBanking.Shared.Time;

namespace OnlineBanking.Api.Controllers;

[ApiController]
[AllowAnonymous]
[Route("health")]
public sealed class HealthController(
    IDatabaseHealthChecker databaseHealthChecker,
    IRabbitMqHealthChecker rabbitMqHealthChecker,
    IDateTimeProvider dateTimeProvider) : ControllerBase
{
    [HttpGet]
    public async Task<IActionResult> GetHealth(CancellationToken cancellationToken)
    {
        var dbHealthy = await databaseHealthChecker.CanConnectAsync(cancellationToken);
        var rabbitResult = await rabbitMqHealthChecker.CheckAsync(cancellationToken);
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
}
