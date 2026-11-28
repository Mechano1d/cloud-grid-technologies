using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using OnlineBanking.Module.Transactions.Application.Abstractions;
using OnlineBanking.Module.Transactions.Domain;
using OnlineBanking.ServiceChassis.Http;
using OnlineBanking.Shared.Contracts;
using OnlineBanking.Shared.Events;
using OnlineBanking.Shared.Results;
using OnlineBanking.Shared.Time;
using OnlineBanking.TransactionService.Data;

namespace OnlineBanking.TransactionService.Orchestration;

public sealed partial class PendingTransferReconciliationProcessor(
    TransactionsDbContext dbContext,
    ITransactionRepository transactionRepository,
    IAccountsApi accountsApi,
    IIntegrationEventOutbox outbox,
    IUnitOfWork unitOfWork,
    IDateTimeProvider dateTimeProvider,
    IOptions<PendingTransferReconciliationOptions> options,
    ILogger<PendingTransferReconciliationProcessor> logger)
{
    public async Task<int> ReconcileBatchAsync(CancellationToken cancellationToken = default)
    {
        var cfg = options.Value;
        var now = dateTimeProvider.UtcNow;
        var graceCutoff = now.AddSeconds(-Math.Max(1, cfg.GracePeriodSeconds));
        var batchSize = Math.Clamp(cfg.BatchSize, 1, 100);

        var candidates = await dbContext.Transactions
            .AsNoTracking()
            .Where(t => t.Status == TransactionStatus.Pending && t.CreatedAtUtc <= graceCutoff)
            .OrderBy(t => t.CreatedAtUtc)
            .Take(batchSize)
            .ToListAsync(cancellationToken);

        return candidates.Count == 0
            ? 0
            : await ReconcileCandidatesAsync(candidates, cancellationToken);
    }

    public async Task<int> ReconcileCandidatesAsync(
        IReadOnlyList<Transaction> candidates,
        CancellationToken cancellationToken = default)
    {
        var cfg = options.Value;
        var now = dateTimeProvider.UtcNow;
        var maxPendingAge = TimeSpan.FromSeconds(Math.Max(30, cfg.MaxPendingAgeSeconds));
        var resolvedCount = 0;

        foreach (var candidate in candidates)
        {
            TransferExecutionResult? executed;
            try
            {
                executed = await accountsApi.GetExecutedTransferAsync(candidate.Id, cancellationToken);
            }
            catch (Exception ex) when (
                !cancellationToken.IsCancellationRequested &&
                DownstreamServiceException.IsTransientFailure(ex, cancellationToken))
            {
                LogReconciliationCheckDeferred(logger, ex, candidate.Id);
                continue;
            }

            if (executed is not null)
            {
                if (await TryCompleteAsync(candidate.Id, executed, now, cancellationToken))
                {
                    resolvedCount++;
                }

                continue;
            }

            if (now - candidate.CreatedAtUtc >= maxPendingAge &&
                await TryExpireAsFailedAsync(candidate.Id, now, cancellationToken))
            {
                resolvedCount++;
            }
        }

        return resolvedCount;
    }

    private async Task<bool> TryCompleteAsync(
        Guid transactionId,
        TransferExecutionResult executed,
        DateTimeOffset completedAtUtc,
        CancellationToken cancellationToken)
    {
        await using var tx = await unitOfWork.BeginTransactionAsync(cancellationToken);
        var locked = await transactionRepository.GetByIdForUpdateAsync(transactionId, cancellationToken);
        if (locked is null || locked.Status != TransactionStatus.Pending)
        {
            await tx.RollbackAsync(cancellationToken);
            return false;
        }

        locked.MarkCompleted(completedAtUtc);
        await outbox.EnqueueAsync(
            new PaymentCompletedEvent(
                Guid.NewGuid(),
                completedAtUtc,
                null,
                locked.Id,
                executed.FromAccountId,
                executed.ToAccountId,
                executed.FromClientId,
                executed.ToClientId,
                locked.ToIban,
                executed.Amount,
                executed.FeeAmount,
                executed.Currency,
                locked.Description),
            cancellationToken);

        await transactionRepository.SaveChangesAsync(cancellationToken);
        await tx.CommitAsync(cancellationToken);
        LogPendingTransferCompleted(logger, locked.Id, locked.FromAccountId, locked.ToAccountId);
        return true;
    }

    private async Task<bool> TryExpireAsFailedAsync(
        Guid transactionId,
        DateTimeOffset failedAtUtc,
        CancellationToken cancellationToken)
    {
        await using var tx = await unitOfWork.BeginTransactionAsync(cancellationToken);
        var locked = await transactionRepository.GetByIdForUpdateAsync(transactionId, cancellationToken);
        if (locked is null || locked.Status != TransactionStatus.Pending)
        {
            await tx.RollbackAsync(cancellationToken);
            return false;
        }

        var error = DomainError.Unavailable(
            "Transactions.ReconciliationTimedOut",
            "Transfer execution could not be confirmed by AccountService within the reconciliation window.");
        locked.MarkFailed(error, failedAtUtc);
        await outbox.EnqueueAsync(
            new PaymentFailedEvent(
                Guid.NewGuid(),
                failedAtUtc,
                null,
                locked.Id,
                locked.FromAccountId,
                locked.ToAccountId,
                locked.InitiatedByClientId,
                locked.ToIban,
                locked.Amount,
                locked.Currency,
                error.Code,
                error.Message),
            cancellationToken);

        await transactionRepository.SaveChangesAsync(cancellationToken);
        await tx.CommitAsync(cancellationToken);
        LogPendingTransferTimedOut(logger, locked.Id, locked.FromAccountId, locked.ToAccountId);
        return true;
    }

    [LoggerMessage(
        EventId = 4201,
        Level = LogLevel.Information,
        Message = "Background reconciliation completed pending transfer {TransactionId} ({FromAccountId} -> {ToAccountId})")]
    private static partial void LogPendingTransferCompleted(
        ILogger logger,
        Guid transactionId,
        Guid fromAccountId,
        Guid toAccountId);

    [LoggerMessage(
        EventId = 4202,
        Level = LogLevel.Warning,
        Message = "Background reconciliation marked stale pending transfer {TransactionId} ({FromAccountId} -> {ToAccountId}) as failed")]
    private static partial void LogPendingTransferTimedOut(
        ILogger logger,
        Guid transactionId,
        Guid fromAccountId,
        Guid toAccountId);

    [LoggerMessage(
        EventId = 4203,
        Level = LogLevel.Warning,
        Message = "Deferred background reconciliation check for pending transfer {TransactionId} because AccountService is unavailable")]
    private static partial void LogReconciliationCheckDeferred(
        ILogger logger,
        Exception exception,
        Guid transactionId);
}
