using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using OnlineBanking.Api.Controllers;
using OnlineBanking.Infrastructure.Messaging;
using OnlineBanking.Infrastructure.Observability;
using OnlineBanking.Persistence.Health;
using OnlineBanking.ServiceChassis.Hosting;
using OnlineBanking.ServiceChassis.Persistence;
using OnlineBanking.Shared.Time;

namespace OnlineBanking.UnitTests.Observability;

public sealed class ObservabilityEndpointsTests
{
    [Fact]
    public async Task MetricsEndpoint_ExposesHttpAndCustomBankingMetricsInPrometheusFormat()
    {
        await using var host = await CreateTestHostAsync(
            dbChecker: new StubDatabaseHealthChecker(true),
            rabbitChecker: new StubRabbitMqHealthChecker(new RabbitMqHealthResult(true, "Healthy")),
            rabbitEnabled: false);

        var metrics = host.App.Services.GetRequiredService<BankingMetrics>();
        metrics.RecordTransfer("completed", "UAH", 0.042);
        metrics.RecordOutboxPublished("PaymentCompleted");
        metrics.RecordOutboxFailed("PaymentFailed", deadLettered: true);
        metrics.RecordNotificationProcessed("sent");

        var liveResponse = await host.Client.GetAsync(new Uri("/health/live", UriKind.Relative));
        Assert.Equal(HttpStatusCode.OK, liveResponse.StatusCode);

        var response = await host.Client.GetAsync(new Uri("/metrics", UriKind.Relative));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var body = await response.Content.ReadAsStringAsync();
        Assert.Contains("http_server_request_duration_seconds", body, StringComparison.Ordinal);
        Assert.Contains("banking_transfers_total{", body, StringComparison.Ordinal);
        Assert.DoesNotContain("banking_transfers_total_total", body, StringComparison.Ordinal);
        Assert.Contains("banking_transfer_duration_seconds_bucket{", body, StringComparison.Ordinal);
        Assert.DoesNotContain("banking_transfer_duration_seconds_seconds", body, StringComparison.Ordinal);
        Assert.Contains("banking_outbox_published_total{", body, StringComparison.Ordinal);
        Assert.Contains("banking_outbox_failed_total{", body, StringComparison.Ordinal);
        Assert.Contains("banking_notifications_processed_total{", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task HealthLive_ReturnsOkEvenWhenDependenciesFail_WhileReadyAndHealthReturn503()
    {
        var dbChecker = new StubDatabaseHealthChecker(false);
        var rabbitChecker = new StubRabbitMqHealthChecker(new RabbitMqHealthResult(false, "Unhealthy"));

        await using var host = await CreateTestHostAsync(
            dbChecker: dbChecker,
            rabbitChecker: rabbitChecker,
            rabbitEnabled: true,
            isConsumerHealthy: false);

        var liveResponse = await host.Client.GetAsync(new Uri("/health/live", UriKind.Relative));
        Assert.Equal(HttpStatusCode.OK, liveResponse.StatusCode);
        using (var liveJson = JsonDocument.Parse(await liveResponse.Content.ReadAsStringAsync()))
        {
            Assert.Equal("Healthy", liveJson.RootElement.GetProperty("status").GetString());
            Assert.Equal("online-banking-test-service", liveJson.RootElement.GetProperty("service").GetString());
        }

        var readyResponse = await host.Client.GetAsync(new Uri("/health/ready", UriKind.Relative));
        Assert.Equal(HttpStatusCode.ServiceUnavailable, readyResponse.StatusCode);

        var legacyHealthResponse = await host.Client.GetAsync(new Uri("/health", UriKind.Relative));
        Assert.Equal(HttpStatusCode.ServiceUnavailable, legacyHealthResponse.StatusCode);
    }

    [Fact]
    public async Task HealthReady_AndHealth_ReturnOkWhenDependenciesAndConsumerAreHealthy()
    {
        await using var host = await CreateTestHostAsync(
            dbChecker: new StubDatabaseHealthChecker(true),
            rabbitChecker: new StubRabbitMqHealthChecker(new RabbitMqHealthResult(true, "Healthy")),
            rabbitEnabled: true,
            isConsumerHealthy: true);

        var readyResponse = await host.Client.GetAsync(new Uri("/health/ready", UriKind.Relative));
        Assert.Equal(HttpStatusCode.OK, readyResponse.StatusCode);

        var legacyHealthResponse = await host.Client.GetAsync(new Uri("/health", UriKind.Relative));
        Assert.Equal(HttpStatusCode.OK, legacyHealthResponse.StatusCode);

        using var json = JsonDocument.Parse(await readyResponse.Content.ReadAsStringAsync());
        Assert.Equal("Healthy", json.RootElement.GetProperty("status").GetString());
        Assert.Equal("Healthy", json.RootElement.GetProperty("checks").GetProperty("database").GetString());
        Assert.Equal("Healthy", json.RootElement.GetProperty("checks").GetProperty("rabbitmq").GetString());
    }

    [Fact]
    public async Task HealthReady_Returns503WhenConsumerIsDisconnected()
    {
        await using var host = await CreateTestHostAsync(
            dbChecker: new StubDatabaseHealthChecker(true),
            rabbitChecker: new StubRabbitMqHealthChecker(new RabbitMqHealthResult(true, "Healthy")),
            rabbitEnabled: true,
            isConsumerHealthy: false);

        var readyResponse = await host.Client.GetAsync(new Uri("/health/ready", UriKind.Relative));
        Assert.Equal(HttpStatusCode.ServiceUnavailable, readyResponse.StatusCode);

        using var json = JsonDocument.Parse(await readyResponse.Content.ReadAsStringAsync());
        Assert.Equal("Unhealthy", json.RootElement.GetProperty("status").GetString());
        Assert.Equal("Unhealthy", json.RootElement.GetProperty("checks").GetProperty("rabbitmq").GetString());
    }

    [Fact]
    public async Task MonolithHealthController_SeparatesLivenessFromReadiness()
    {
        var unhealthyController = new HealthController(
            new StubMonolithDatabaseHealthChecker(false),
            new StubRabbitMqHealthChecker(new RabbitMqHealthResult(false, "Unhealthy")),
            new StubDateTimeProvider(new DateTimeOffset(2026, 11, 28, 20, 0, 0, TimeSpan.Zero)),
            NullLogger<HealthController>.Instance);

        var liveResult = Assert.IsType<OkObjectResult>(unhealthyController.GetLiveness());
        Assert.Equal(StatusCodes.Status200OK, liveResult.StatusCode);

        var readyUnhealthy = Assert.IsType<ObjectResult>(await unhealthyController.GetReadiness(CancellationToken.None));
        Assert.Equal(StatusCodes.Status503ServiceUnavailable, readyUnhealthy.StatusCode);

        var legacyUnhealthy = Assert.IsType<ObjectResult>(await unhealthyController.GetHealth(CancellationToken.None));
        Assert.Equal(StatusCodes.Status503ServiceUnavailable, legacyUnhealthy.StatusCode);

        var healthyController = new HealthController(
            new StubMonolithDatabaseHealthChecker(true),
            new StubRabbitMqHealthChecker(new RabbitMqHealthResult(true, "Healthy")),
            new StubDateTimeProvider(new DateTimeOffset(2026, 11, 28, 20, 0, 0, TimeSpan.Zero)),
            NullLogger<HealthController>.Instance);

        var readyHealthy = Assert.IsType<OkObjectResult>(await healthyController.GetReadiness(CancellationToken.None));
        Assert.Equal(StatusCodes.Status200OK, readyHealthy.StatusCode);
    }

    private static async Task<TestServiceHost> CreateTestHostAsync(
        IServiceDatabaseHealthChecker dbChecker,
        IRabbitMqHealthChecker rabbitChecker,
        bool rabbitEnabled,
        bool isConsumerHealthy = true)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            EnvironmentName = Environments.Production
        });
        builder.WebHost.UseTestServer();

        builder.Configuration["Jwt:Issuer"] = "OnlineBanking.Api";
        builder.Configuration["Jwt:Audience"] = "OnlineBanking.Web";
        builder.Configuration["Jwt:SecretKey"] = "unit-test-jwt-secret-key-at-least-32-bytes";
        builder.Configuration["InternalAuth:ApiKey"] = "unit-test-internal-api-key-1234";
        builder.Configuration["RabbitMq:Enabled"] = rabbitEnabled ? "true" : "false";
        builder.Configuration["RabbitMq:UserName"] = "banking";
        builder.Configuration["RabbitMq:Password"] = "StrongTestPass#2026";
        builder.Configuration["Logging:UseJsonConsole"] = "false";

        builder.AddServiceWebDefaults(
            "online-banking-test-service",
            "Test Service",
            "4.0.0");

        builder.Services.RemoveAll<IServiceDatabaseHealthChecker>();
        builder.Services.RemoveAll<IRabbitMqHealthChecker>();
        builder.Services.AddSingleton(dbChecker);
        builder.Services.AddSingleton(rabbitChecker);

        var app = builder.Build();
        app.UseServiceWebDefaults();
        app.MapServiceHealthEndpoint("online-banking-test-service", _ => isConsumerHealthy);

        await app.StartAsync();
        var client = app.GetTestClient();
        return new TestServiceHost(app, client);
    }

    private sealed class TestServiceHost(WebApplication app, HttpClient client) : IAsyncDisposable
    {
        public WebApplication App { get; } = app;
        public HttpClient Client { get; } = client;

        public async ValueTask DisposeAsync()
        {
            Client.Dispose();
            await App.StopAsync();
            await App.DisposeAsync();
        }
    }

    private sealed class StubDatabaseHealthChecker(bool canConnect) : IServiceDatabaseHealthChecker
    {
        public Task<bool> CanConnectAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(canConnect);
    }

    private sealed class StubRabbitMqHealthChecker(RabbitMqHealthResult result) : IRabbitMqHealthChecker
    {
        public Task<RabbitMqHealthResult> CheckAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(result);
    }

    private sealed class StubMonolithDatabaseHealthChecker(bool canConnect) : IDatabaseHealthChecker
    {
        public Task<bool> CanConnectAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(canConnect);
    }

    private sealed class StubDateTimeProvider(DateTimeOffset utcNow) : IDateTimeProvider
    {
        public DateTimeOffset UtcNow { get; } = utcNow;
    }
}
