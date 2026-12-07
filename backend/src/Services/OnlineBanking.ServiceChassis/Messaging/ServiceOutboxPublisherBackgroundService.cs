using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using OnlineBanking.Infrastructure.Messaging;
using OnlineBanking.ServiceChassis.Persistence;

namespace OnlineBanking.ServiceChassis.Messaging;

public sealed partial class ServiceOutboxPublisherBackgroundService<TDbContext>(
    IServiceScopeFactory scopeFactory,
    IOptions<RabbitMqOptions> rabbitMqOptions,
    ILogger<ServiceOutboxPublisherBackgroundService<TDbContext>> logger) : BackgroundService
    where TDbContext : DbContext, IOutboxDbContext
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
        LogOutboxStarted(logger, (int)pollDelay.TotalSeconds, batchSize);

        while (!stoppingToken.IsCancellationRequested)
        {
            var delay = pollDelay;
            try
            {
                await using var scope = scopeFactory.CreateAsyncScope();
                var processor = scope.ServiceProvider.GetRequiredService<ServiceOutboxBatchProcessor<TDbContext>>();
                var processedCount = await processor.ProcessBatchAsync(batchSize, stoppingToken);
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

    [LoggerMessage(EventId = 6101, Level = LogLevel.Information, Message = "Outbox publisher is idle because RabbitMq:Enabled is false")]
    private static partial void LogOutboxDisabled(ILogger logger);

    [LoggerMessage(EventId = 6102, Level = LogLevel.Warning, Message = "Outbox polling iteration failed")]
    private static partial void LogOutboxLoopError(ILogger logger, Exception exception);

    [LoggerMessage(EventId = 6105, Level = LogLevel.Information, Message = "Outbox publisher started (pollInterval={PollIntervalSeconds}s, batchSize={BatchSize})")]
    private static partial void LogOutboxStarted(ILogger logger, int pollIntervalSeconds, int batchSize);
}
