using System.Data;
using System.Net.Sockets;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using OnlineBanking.Infrastructure.Messaging;
using OnlineBanking.Infrastructure.Observability;
using OnlineBanking.ServiceChassis.Persistence;
using OnlineBanking.Shared.Events;
using OnlineBanking.Shared.Time;
using RabbitMQ.Client.Exceptions;

namespace OnlineBanking.ServiceChassis.Messaging;

public sealed partial class ServiceOutboxBatchProcessor<TDbContext>(
    TDbContext dbContext,
    IRabbitMqEventPublisher publisher,
    IOptions<RabbitMqOptions> rabbitMqOptions,
    IDateTimeProvider dateTimeProvider,
    ILogger<ServiceOutboxBatchProcessor<TDbContext>> logger,
    BankingMetrics? metrics = null)
    where TDbContext : DbContext, IOutboxDbContext
{
    public async Task<int> ProcessBatchAsync(int batchSize, CancellationToken cancellationToken = default)
    {
        var now = dateTimeProvider.UtcNow;
        var maxRetries = Math.Max(1, rabbitMqOptions.Value.MaxRetryCount);

        await using var transaction = await dbContext.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);

        var pending = await QueryPendingMessages(now, batchSize).ToListAsync(cancellationToken);

        if (pending.Count == 0)
        {
            await transaction.CommitAsync(cancellationToken);
            return 0;
        }

        try
        {
            return await ProcessMessagesAsync(pending, maxRetries, cancellationToken);
        }
        finally
        {
            await dbContext.SaveChangesAsync(CancellationToken.None);
            await transaction.CommitAsync(CancellationToken.None);
        }
    }

    public async Task<int> ProcessMessagesAsync(
        IReadOnlyList<ServiceOutboxMessage> messages,
        int maxRetryCount,
        CancellationToken cancellationToken = default)
    {
        var processedCount = 0;

        foreach (var message in messages)
        {
            using var correlationScope = !string.IsNullOrWhiteSpace(message.CorrelationId)
                ? logger.BeginScope(new Dictionary<string, object> { ["CorrelationId"] = message.CorrelationId })
                : null;

            try
            {
                await publisher.PublishAsync(
                    message.EventId,
                    message.EventType,
                    message.RoutingKey,
                    message.PayloadJson,
                    message.CorrelationId,
                    message.OccurredAtUtc,
                    cancellationToken);

                message.MarkProcessed(dateTimeProvider.UtcNow);
                metrics?.RecordOutboxPublished(message.EventType);
                processedCount++;
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex) when (IsBrokerConnectivityException(ex))
            {
                message.MarkFailed(ex.Message, dateTimeProvider.UtcNow, maxRetryCount);
                LogFailure(message, ex);
                break;
            }
            catch (Exception ex)
            {
                message.MarkFailed(ex.Message, dateTimeProvider.UtcNow, maxRetryCount);
                LogFailure(message, ex);
            }
        }

        return processedCount;
    }

    private IQueryable<ServiceOutboxMessage> QueryPendingMessages(DateTimeOffset now, int batchSize) =>
        dbContext.OutboxSchema switch
        {
            "clients" => dbContext.OutboxMessages.FromSqlInterpolated(
                $"""
                SELECT id, event_id, event_type, routing_key, payload_json, correlation_id,
                       occurred_at_utc, processed_at_utc, retry_count, next_retry_at_utc,
                       dead_lettered_at_utc, last_error
                FROM clients.outbox_messages
                WHERE processed_at_utc IS NULL
                  AND dead_lettered_at_utc IS NULL
                  AND (next_retry_at_utc IS NULL OR next_retry_at_utc <= {now})
                ORDER BY id
                FOR UPDATE SKIP LOCKED
                LIMIT {batchSize}
                """),
            "accounts" => dbContext.OutboxMessages.FromSqlInterpolated(
                $"""
                SELECT id, event_id, event_type, routing_key, payload_json, correlation_id,
                       occurred_at_utc, processed_at_utc, retry_count, next_retry_at_utc,
                       dead_lettered_at_utc, last_error
                FROM accounts.outbox_messages
                WHERE processed_at_utc IS NULL
                  AND dead_lettered_at_utc IS NULL
                  AND (next_retry_at_utc IS NULL OR next_retry_at_utc <= {now})
                ORDER BY id
                FOR UPDATE SKIP LOCKED
                LIMIT {batchSize}
                """),
            "transactions" => dbContext.OutboxMessages.FromSqlInterpolated(
                $"""
                SELECT id, event_id, event_type, routing_key, payload_json, correlation_id,
                       occurred_at_utc, processed_at_utc, retry_count, next_retry_at_utc,
                       dead_lettered_at_utc, last_error
                FROM transactions.outbox_messages
                WHERE processed_at_utc IS NULL
                  AND dead_lettered_at_utc IS NULL
                  AND (next_retry_at_utc IS NULL OR next_retry_at_utc <= {now})
                ORDER BY id
                FOR UPDATE SKIP LOCKED
                LIMIT {batchSize}
                """),
            _ => throw new InvalidOperationException($"Unsupported outbox schema '{dbContext.OutboxSchema}'.")
        };

    private void LogFailure(ServiceOutboxMessage message, Exception ex)
    {
        var deadLettered = message.DeadLetteredAtUtc is not null;
        metrics?.RecordOutboxFailed(message.EventType, deadLettered);
        if (deadLettered)
        {
            LogMessageDeadLettered(logger, ex, message.Id, message.EventType, message.RetryCount);
        }
        else
        {
            LogMessagePublishFailed(logger, ex, message.Id, message.EventType, message.RetryCount);
        }
    }

    private static bool IsBrokerConnectivityException(Exception ex) =>
        ex is BrokerUnreachableException
            or OperationInterruptedException
            or SocketException
            or IOException
            or TimeoutException;

    [LoggerMessage(EventId = 6103, Level = LogLevel.Warning, Message = "Failed publishing outbox message {OutboxId} ({EventType}), retry {RetryCount}")]
    private static partial void LogMessagePublishFailed(ILogger logger, Exception exception, long outboxId, string eventType, int retryCount);

    [LoggerMessage(EventId = 6104, Level = LogLevel.Error, Message = "Outbox message {OutboxId} ({EventType}) exceeded max retries ({RetryCount}) and was dead-lettered")]
    private static partial void LogMessageDeadLettered(ILogger logger, Exception exception, long outboxId, string eventType, int retryCount);
}
