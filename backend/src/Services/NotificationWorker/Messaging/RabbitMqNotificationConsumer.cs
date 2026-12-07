using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;
using OnlineBanking.Infrastructure.Messaging;
using OnlineBanking.Infrastructure.Observability;
using OnlineBanking.NotificationWorker.Services;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;
using RabbitMQ.Client.Exceptions;

namespace OnlineBanking.NotificationWorker.Messaging;

public sealed partial class RabbitMqNotificationConsumer(
    IServiceScopeFactory scopeFactory,
    IOptions<RabbitMqOptions> rabbitMqOptions,
    ILogger<RabbitMqNotificationConsumer> logger,
    BankingMetrics? metrics = null) : BackgroundService
{
    private volatile bool _isConnected;

    public bool IsConnected => _isConnected;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var cfg = rabbitMqOptions.Value;
        if (!cfg.Enabled)
        {
            LogConsumerDisabled(logger);
            return;
        }

        var backoffSeconds = 2;

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await RunConsumerSessionAsync(cfg, stoppingToken);
                backoffSeconds = 2;
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                _isConnected = false;
                LogConsumerSessionFailed(logger, ex, backoffSeconds);
                try
                {
                    await Task.Delay(TimeSpan.FromSeconds(backoffSeconds), stoppingToken);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    break;
                }

                backoffSeconds = Math.Min(30, backoffSeconds * 2);
            }
        }

        _isConnected = false;
    }

    private async Task RunConsumerSessionAsync(RabbitMqOptions cfg, CancellationToken stoppingToken)
    {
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

        await using var connection = await factory.CreateConnectionAsync(stoppingToken);
        await using var channel = await connection.CreateChannelAsync(cancellationToken: stoppingToken);

        var disconnectSignal = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        connection.ConnectionShutdownAsync += (_, _) =>
        {
            _isConnected = false;
            disconnectSignal.TrySetResult();
            return Task.CompletedTask;
        };
        channel.ChannelShutdownAsync += (_, _) =>
        {
            _isConnected = false;
            disconnectSignal.TrySetResult();
            return Task.CompletedTask;
        };

        try
        {
            await DeclareTopologyAsync(channel, cfg, stoppingToken);

            var consumer = new AsyncEventingBasicConsumer(channel);
            consumer.ReceivedAsync += (_, ea) => HandleDeliveryAsync(channel, ea, stoppingToken);

            await channel.BasicConsumeAsync(cfg.NotificationsQueueName, autoAck: false, consumer: consumer, cancellationToken: stoppingToken);
            _isConnected = true;
            LogConsumerStarted(logger, cfg.NotificationsQueueName, cfg.ExchangeName);

            using var cancellationRegistration = stoppingToken.Register(() => disconnectSignal.TrySetResult());
            await disconnectSignal.Task;
        }
        finally
        {
            _isConnected = false;
        }
    }

    private static async Task DeclareTopologyAsync(IChannel channel, RabbitMqOptions cfg, CancellationToken stoppingToken)
    {
        await channel.ExchangeDeclareAsync(cfg.DeadLetterExchangeName, ExchangeType.Topic, durable: true, autoDelete: false, arguments: null, cancellationToken: stoppingToken);
        await channel.QueueDeclareAsync(cfg.DeadLetterQueueName, durable: true, exclusive: false, autoDelete: false, arguments: null, cancellationToken: stoppingToken);
        await channel.QueueBindAsync(cfg.DeadLetterQueueName, cfg.DeadLetterExchangeName, cfg.DeadLetterQueueName, arguments: null, cancellationToken: stoppingToken);

        await channel.ExchangeDeclareAsync(cfg.ExchangeName, ExchangeType.Topic, durable: true, autoDelete: false, arguments: null, cancellationToken: stoppingToken);

        var queueArgs = new Dictionary<string, object?>
        {
            ["x-dead-letter-exchange"] = cfg.DeadLetterExchangeName,
            ["x-dead-letter-routing-key"] = cfg.DeadLetterQueueName
        };

        await channel.QueueDeclareAsync(cfg.NotificationsQueueName, durable: true, exclusive: false, autoDelete: false, arguments: queueArgs, cancellationToken: stoppingToken);
        await channel.QueueBindAsync(cfg.NotificationsQueueName, cfg.ExchangeName, "payment.#", arguments: null, cancellationToken: stoppingToken);
        await channel.QueueBindAsync(cfg.NotificationsQueueName, cfg.ExchangeName, "client.#", arguments: null, cancellationToken: stoppingToken);
        await channel.QueueBindAsync(cfg.NotificationsQueueName, cfg.ExchangeName, "account.#", arguments: null, cancellationToken: stoppingToken);

        await channel.BasicQosAsync(0, 10, false, stoppingToken);
    }

    private async Task HandleDeliveryAsync(IChannel channel, BasicDeliverEventArgs ea, CancellationToken stoppingToken)
    {
        var correlationId = ea.BasicProperties.CorrelationId;
        using var correlationScope = !string.IsNullOrWhiteSpace(correlationId)
            ? logger.BeginScope(new Dictionary<string, object> { ["CorrelationId"] = correlationId })
            : null;

        var payload = Encoding.UTF8.GetString(ea.Body.Span);
        try
        {
            await using var scope = scopeFactory.CreateAsyncScope();
            var processor = scope.ServiceProvider.GetRequiredService<NotificationEventProcessor>();
            await processor.ProcessMessageAsync(
                ea.BasicProperties.Type,
                ea.RoutingKey,
                payload,
                correlationId,
                stoppingToken);

            await TryAckAsync(channel, ea.DeliveryTag, stoppingToken);
        }
        catch (JsonException ex)
        {
            LogMalformedMessage(logger, ex, ea.RoutingKey);
            metrics?.RecordNotificationProcessed("dlq");
            await TryNackAsync(channel, ea.DeliveryTag, requeue: false, stoppingToken);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
        }
        catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
        {
            var requeue = !ea.Redelivered;
            LogMessageProcessingError(logger, ex, ea.RoutingKey, requeue);
            if (requeue)
            {
                try
                {
                    await Task.Delay(TimeSpan.FromSeconds(2), stoppingToken);
                }
                catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
                {
                    return;
                }
            }
            else
            {
                metrics?.RecordNotificationProcessed("dlq");
            }

            await TryNackAsync(channel, ea.DeliveryTag, requeue, stoppingToken);
        }
    }

    private static async Task TryAckAsync(IChannel channel, ulong deliveryTag, CancellationToken stoppingToken)
    {
        if (!channel.IsOpen)
        {
            return;
        }

        try
        {
            await channel.BasicAckAsync(deliveryTag, multiple: false, stoppingToken);
        }
        catch (AlreadyClosedException)
        {
        }
    }

    private static async Task TryNackAsync(IChannel channel, ulong deliveryTag, bool requeue, CancellationToken stoppingToken)
    {
        if (!channel.IsOpen)
        {
            return;
        }

        try
        {
            await channel.BasicNackAsync(deliveryTag, multiple: false, requeue: requeue, stoppingToken);
        }
        catch (AlreadyClosedException)
        {
        }
    }

    [LoggerMessage(EventId = 5101, Level = LogLevel.Information, Message = "Notification consumer is idle because RabbitMq:Enabled is false")]
    private static partial void LogConsumerDisabled(ILogger logger);

    [LoggerMessage(EventId = 5102, Level = LogLevel.Information, Message = "Notification consumer subscribed to queue {QueueName} on exchange {ExchangeName}")]
    private static partial void LogConsumerStarted(ILogger logger, string queueName, string exchangeName);

    [LoggerMessage(EventId = 5103, Level = LogLevel.Warning, Message = "Notification consumer connection/session failed; retrying in {DelaySeconds}s")]
    private static partial void LogConsumerSessionFailed(ILogger logger, Exception exception, int delaySeconds);

    [LoggerMessage(EventId = 5104, Level = LogLevel.Error, Message = "Malformed message payload on {RoutingKey}; routing to DLQ")]
    private static partial void LogMalformedMessage(ILogger logger, Exception exception, string routingKey);

    [LoggerMessage(EventId = 5105, Level = LogLevel.Warning, Message = "Failed processing message on {RoutingKey}; requeue={Requeue}")]
    private static partial void LogMessageProcessingError(ILogger logger, Exception exception, string routingKey, bool requeue);
}
