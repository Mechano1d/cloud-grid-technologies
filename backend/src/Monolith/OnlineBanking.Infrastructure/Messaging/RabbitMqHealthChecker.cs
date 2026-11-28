using Microsoft.Extensions.Options;
using RabbitMQ.Client;
using RabbitMQ.Client.Exceptions;

namespace OnlineBanking.Infrastructure.Messaging;

public sealed record RabbitMqHealthResult(bool IsHealthy, string Status);

public interface IRabbitMqHealthChecker
{
    Task<RabbitMqHealthResult> CheckAsync(CancellationToken cancellationToken = default);
}

internal sealed class RabbitMqHealthChecker(IOptions<RabbitMqOptions> options) : IRabbitMqHealthChecker
{
    public async Task<RabbitMqHealthResult> CheckAsync(CancellationToken cancellationToken = default)
    {
        var cfg = options.Value;
        if (!cfg.Enabled)
        {
            return new RabbitMqHealthResult(true, "Disabled");
        }

        try
        {
            var factory = new ConnectionFactory
            {
                HostName = cfg.Host,
                Port = cfg.Port,
                VirtualHost = cfg.VirtualHost,
                UserName = cfg.UserName,
                Password = cfg.Password,
                RequestedConnectionTimeout = TimeSpan.FromSeconds(3)
            };

            await using var connection = await factory.CreateConnectionAsync(cancellationToken);
            return connection.IsOpen
                ? new RabbitMqHealthResult(true, "Healthy")
                : new RabbitMqHealthResult(false, "Unhealthy");
        }
        catch (BrokerUnreachableException)
        {
            return new RabbitMqHealthResult(false, "Unhealthy");
        }
        catch (OperationCanceledException)
        {
            return new RabbitMqHealthResult(false, "Unhealthy");
        }
    }
}
