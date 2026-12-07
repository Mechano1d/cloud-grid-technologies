using Microsoft.Extensions.Options;

namespace OnlineBanking.TransactionService.Orchestration;

public sealed partial class PendingTransferReconciliationService(
    IServiceScopeFactory scopeFactory,
    IOptions<PendingTransferReconciliationOptions> options,
    ILogger<PendingTransferReconciliationService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var cfg = options.Value;
        if (!cfg.Enabled)
        {
            return;
        }

        var delay = TimeSpan.FromSeconds(Math.Clamp(cfg.PollIntervalSeconds, 2, 300));
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await using var scope = scopeFactory.CreateAsyncScope();
                var processor = scope.ServiceProvider.GetRequiredService<PendingTransferReconciliationProcessor>();
                await processor.ReconcileBatchAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                LogReconciliationLoopError(logger, ex);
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

    [LoggerMessage(
        EventId = 4204,
        Level = LogLevel.Warning,
        Message = "Pending transfer reconciliation cycle failed")]
    private static partial void LogReconciliationLoopError(ILogger logger, Exception exception);
}
