using System.Net.Sockets;
using System.Text;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using RabbitMQ.Client;
using RabbitMQ.Client.Exceptions;

namespace OnlineBanking.Infrastructure.Messaging;

public interface IRabbitMqEventPublisher
{
    Task PublishAsync(
        Guid eventId,
        string eventType,
        string routingKey,
        string payloadJson,
        string? correlationId,
        DateTimeOffset occurredAtUtc,
        CancellationToken cancellationToken = default);
}

public sealed partial class RabbitMqEventPublisher(
    IOptions<RabbitMqOptions> options,
    ILogger<RabbitMqEventPublisher> logger) : IRabbitMqEventPublisher, IAsyncDisposable
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private IConnection? _connection;
    private IChannel? _channel;
    private volatile bool _disposed;

    public async Task PublishAsync(
        Guid eventId,
        string eventType,
        string routingKey,
        string payloadJson,
        string? correlationId,
        DateTimeOffset occurredAtUtc,
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        await _gate.WaitAsync(cancellationToken);
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            var channel = await EnsureChannelAsync(cancellationToken);
            var properties = new BasicProperties
            {
                MessageId = eventId.ToString("D"),
                CorrelationId = correlationId,
                Type = eventType,
                ContentType = "application/json",
                DeliveryMode = DeliveryModes.Persistent,
                Timestamp = new AmqpTimestamp(occurredAtUtc.ToUnixTimeSeconds())
            };

            var body = Encoding.UTF8.GetBytes(payloadJson);
            await channel.BasicPublishAsync(
                exchange: options.Value.ExchangeName,
                routingKey: routingKey,
                mandatory: false,
                basicProperties: properties,
                body: body,
                cancellationToken: cancellationToken);

            LogEventPublished(logger, eventType, eventId, routingKey);
        }
        catch
        {
            await ResetConnectionAsync();
            throw;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        await _gate.WaitAsync();
        try
        {
            await ResetConnectionAsync();
        }
        finally
        {
            _gate.Release();
            _gate.Dispose();
        }
    }

    private async Task<IChannel> EnsureChannelAsync(CancellationToken cancellationToken)
    {
        if (_connection is { IsOpen: true } && _channel is { IsOpen: true })
        {
            return _channel;
        }

        await ResetConnectionAsync();

        var cfg = options.Value;
        var factory = new ConnectionFactory
        {
            HostName = cfg.Host,
            Port = cfg.Port,
            VirtualHost = cfg.VirtualHost,
            UserName = cfg.UserName,
            Password = cfg.Password,
            RequestedConnectionTimeout = TimeSpan.FromSeconds(5),
            AutomaticRecoveryEnabled = true
        };

        _connection = await factory.CreateConnectionAsync(cancellationToken);
        _channel = await _connection.CreateChannelAsync(cancellationToken: cancellationToken);
        await _channel.ExchangeDeclareAsync(
            exchange: cfg.ExchangeName,
            type: ExchangeType.Topic,
            durable: true,
            autoDelete: false,
            arguments: null,
            cancellationToken: cancellationToken);

        return _channel;
    }

    private async Task ResetConnectionAsync()
    {
        if (_channel is not null)
        {
            try
            {
                await _channel.DisposeAsync();
            }
            catch (Exception ex) when (ex is AlreadyClosedException or IOException or SocketException or TimeoutException or ObjectDisposedException)
            {
                LogResourceDisposeWarning(logger, ex);
            }
            finally
            {
                _channel = null;
            }
        }

        if (_connection is not null)
        {
            try
            {
                await _connection.DisposeAsync();
            }
            catch (Exception ex) when (ex is AlreadyClosedException or IOException or SocketException or TimeoutException or ObjectDisposedException)
            {
                LogResourceDisposeWarning(logger, ex);
            }
            finally
            {
                _connection = null;
            }
        }
    }

    [LoggerMessage(
        EventId = 1501,
        Level = LogLevel.Debug,
        Message = "Published event {EventType} ({EventId}) to routing key {RoutingKey}")]
    private static partial void LogEventPublished(
        ILogger logger,
        string eventType,
        Guid eventId,
        string routingKey);

    [LoggerMessage(
        EventId = 1503,
        Level = LogLevel.Debug,
        Message = "Ignored error while disposing RabbitMQ resource during reset")]
    private static partial void LogResourceDisposeWarning(ILogger logger, Exception exception);
}
