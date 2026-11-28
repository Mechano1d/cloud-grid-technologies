using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using OnlineBanking.Infrastructure.Messaging;
using OnlineBanking.Persistence;
using OnlineBanking.Shared.Time;

namespace OnlineBanking.Api.Messaging;

public sealed partial class OutboxPublisherBackgroundService(
    IServiceScopeFactory scopeFactory,
    IRabbitMqEventPublisher publisher,
    IOptions<RabbitMqOptions> rabbitMqOptions,
    IDateTimeProvider dateTimeProvider,
    ILogger<OutboxPublisherBackgroundService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var cfg = rabbitMqOptions.Value;
        if (!cfg.Enabled)
        {
            LogOutboxDisabled(logger);
            return;
        }

        var pollDelay = TimeSpan.FromSeconds(Math.Clamp(cfg.OutboxPollIntervalSeconds, 1, 30));
        var batchSize = Math.Clamp(cfg.OutboxBatchSize, 1, 200);

        while (!stoppingToken.IsCancellationRequested)
        {
            var delay = pollDelay;
            try
            {
                var processedCount = await ProcessBatchAsync(batchSize, stoppingToken);
                if (processedCount == batchSize)
                {
                    continue;
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                LogOutboxLoopError(logger, ex);
                delay = TimeSpan.FromSeconds(Math.Min(15, pollDelay.TotalSeconds * 2));
            }

            try
            {
                await Task.Delay(delay, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
        }
    }

    private async Task<int> ProcessBatchAsync(int batchSize, CancellationToken cancellationToken)
    {
        await using var scope = scopeFactory.CreateAsyncScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<OnlineBankingDbContext>();

        var pending = await dbContext.OutboxMessages
            .Where(m => m.ProcessedAtUtc == null)
            .OrderBy(m => m.Id)
            .Take(batchSize)
            .ToListAsync(cancellationToken);

        if (pending.Count == 0)
        {
            return 0;
        }

        var processedCount = 0;
        foreach (var message in pending)
        {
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
                processedCount++;
            }
            catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
            {
                message.MarkFailed(ex.Message);
                LogMessagePublishFailed(logger, ex, message.Id, message.EventType, message.RetryCount);
                break;
            }
        }

        await dbContext.SaveChangesAsync(CancellationToken.None);
        return processedCount;
    }

    [LoggerMessage(EventId = 1601, Level = LogLevel.Information, Message = "Outbox publisher is idle because RabbitMq:Enabled is false")]
    private static partial void LogOutboxDisabled(ILogger logger);

    [LoggerMessage(EventId = 1602, Level = LogLevel.Warning, Message = "Outbox polling iteration failed")]
    private static partial void LogOutboxLoopError(ILogger logger, Exception exception);

    [LoggerMessage(EventId = 1603, Level = LogLevel.Warning, Message = "Failed publishing outbox message {OutboxId} ({EventType}), retry {RetryCount}")]
    private static partial void LogMessagePublishFailed(ILogger logger, Exception exception, long outboxId, string eventType, int retryCount);
}
