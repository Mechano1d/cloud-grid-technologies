using System.Net.Sockets;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using OnlineBanking.Shared.Time;
using RabbitMQ.Client;
using RabbitMQ.Client.Exceptions;

namespace OnlineBanking.Infrastructure.Messaging;

public sealed record RabbitMqHealthResult(bool IsHealthy, string Status);

public interface IRabbitMqHealthChecker
{
    Task<RabbitMqHealthResult> CheckAsync(CancellationToken cancellationToken = default);
}

public sealed partial class RabbitMqHealthChecker(
    IOptions<RabbitMqOptions> options,
    IDateTimeProvider dateTimeProvider,
    ILogger<RabbitMqHealthChecker> logger) : IRabbitMqHealthChecker, IDisposable
{
    private static readonly TimeSpan CacheTtl = TimeSpan.FromSeconds(5);
    private readonly SemaphoreSlim _gate = new(1, 1);
    private RabbitMqHealthResult? _cachedResult;
    private DateTimeOffset _cachedAtUtc = DateTimeOffset.MinValue;

    public async Task<RabbitMqHealthResult> CheckAsync(CancellationToken cancellationToken = default)
    {
        var cfg = options.Value;
        if (!cfg.Enabled)
        {
            return new RabbitMqHealthResult(true, "Disabled");
        }

        await _gate.WaitAsync(cancellationToken);
        try
        {
            var now = dateTimeProvider.UtcNow;
            if (_cachedResult is not null && now - _cachedAtUtc < CacheTtl)
            {
                return _cachedResult;
            }

            var result = await ProbeAsync(cfg, cancellationToken);
            _cachedResult = result;
            _cachedAtUtc = dateTimeProvider.UtcNow;
            return result;
        }
        finally
        {
            _gate.Release();
        }
    }

    public void Dispose() => _gate.Dispose();

    private async Task<RabbitMqHealthResult> ProbeAsync(RabbitMqOptions cfg, CancellationToken cancellationToken)
    {
        using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutCts.CancelAfter(TimeSpan.FromSeconds(2));

        try
        {
            var factory = new ConnectionFactory
            {
                HostName = cfg.Host,
                Port = cfg.Port,
                VirtualHost = cfg.VirtualHost,
                UserName = cfg.UserName,
                Password = cfg.Password,
                RequestedConnectionTimeout = TimeSpan.FromSeconds(2)
            };

            await using var connection = await factory.CreateConnectionAsync(timeoutCts.Token);
            return connection.IsOpen
                ? new RabbitMqHealthResult(true, "Healthy")
                : new RabbitMqHealthResult(false, "Unhealthy");
        }
        catch (Exception ex) when (
            ex is BrokerUnreachableException
                or OperationInterruptedException
                or SocketException
                or IOException
                or TimeoutException ||
            (ex is OperationCanceledException && !cancellationToken.IsCancellationRequested))
        {
            LogHealthCheckFailed(logger, ex, cfg.Host, cfg.Port);
            return new RabbitMqHealthResult(false, "Unhealthy");
        }
    }

    [LoggerMessage(
        EventId = 1502,
        Level = LogLevel.Warning,
        Message = "RabbitMQ health probe failed for {Host}:{Port}")]
    private static partial void LogHealthCheckFailed(ILogger logger, Exception exception, string host, int port);
}
