using Microsoft.Extensions.Logging;
using OnlineBanking.Module.Transactions.Application.Abstractions;
using OnlineBanking.Module.Transactions.Domain;
using OnlineBanking.ServiceChassis.Http;
using OnlineBanking.Shared.Contracts;
using OnlineBanking.Shared.Events;
using OnlineBanking.Shared.Results;
using OnlineBanking.Shared.Time;
using Polly.CircuitBreaker;
using Polly.Timeout;

namespace OnlineBanking.TransactionService.Orchestration;

public sealed partial class DistributedTransferExecutionCoordinator(
    ITransactionRepository transactionRepository,
    IAccountsApi accountsApi,
    IIntegrationEventOutbox outbox,
    IUnitOfWork unitOfWork,
    ICorrelationContext correlationContext,
    IDateTimeProvider dateTimeProvider,
    ILogger<DistributedTransferExecutionCoordinator> logger) : ITransferExecutionCoordinator
{
    public bool SupportsConcurrentReads => true;

    public async Task<Result> ExecuteAsync(
        Transaction transaction,
        Guid clientId,
        Guid fromAccountId,
        Guid toAccountId,
        decimal amount,
        string currency,
        decimal feeAmount,
        CancellationToken cancellationToken = default)
    {
        // Keep the local DB transaction closed during the cross-service HTTP call to avoid holding pool connections.
        Result<TransferExecutionResult> executionResult;
        try
        {
            executionResult = await accountsApi.ExecuteTransferAsync(
                new TransferExecutionRequest(
                    transaction.Id,
                    fromAccountId,
                    toAccountId,
                    amount,
                    currency,
                    feeAmount),
                cancellationToken);
        }
        catch (Exception ex) when (IsAmbiguousExecutionException(ex))
        {
            return await ReconcileAfterAmbiguousFailureAsync(
                transaction,
                fromAccountId,
                toAccountId,
                ex);
        }
        catch (Exception ex)
        {
            var unexpectedError = DomainError.Conflict(
                "Transactions.ExecutionFailed",
                "Transfer execution failed unexpectedly.");
            await PersistFailedTransferAsync(transaction, clientId, unexpectedError);
            LogTransferException(logger, ex, transaction.Id, fromAccountId, toAccountId);
            throw;
        }

        if (executionResult.IsFailure)
        {
            await PersistFailedTransferAsync(transaction, clientId, executionResult.Error);
            LogTransferFailed(logger, transaction.Id, fromAccountId, toAccountId, executionResult.Error.Code);
            return Result.Failure(executionResult.Error);
        }

        await PersistCompletedTransferAsync(transaction, executionResult.Value);
        LogTransferCompleted(logger, transaction.Id, fromAccountId, toAccountId, amount, currency);
        return Result.Success();
    }

    public async Task<bool> TryReconcilePendingAsync(
        Transaction pendingTransaction,
        CancellationToken cancellationToken = default)
    {
        if (pendingTransaction.Status != TransactionStatus.Pending)
        {
            return false;
        }

        TransferExecutionResult? reconciled;
        try
        {
            reconciled = await accountsApi.GetExecutedTransferAsync(pendingTransaction.Id, cancellationToken);
        }
        catch (Exception ex) when (DownstreamServiceException.IsTransientFailure(ex, cancellationToken))
        {
            LogReconciliationFailed(
                logger,
                ex,
                pendingTransaction.Id,
                pendingTransaction.FromAccountId,
                pendingTransaction.ToAccountId);
            return false;
        }

        if (reconciled is null)
        {
            return false;
        }

        await using var tx = await unitOfWork.BeginTransactionAsync(cancellationToken);
        var locked = await transactionRepository.GetByIdForUpdateAsync(pendingTransaction.Id, cancellationToken);
        if (locked is null || locked.Status != TransactionStatus.Pending)
        {
            await tx.RollbackAsync(cancellationToken);
            if (locked is { Status: TransactionStatus.Completed })
            {
                pendingTransaction.MarkCompleted(locked.CompletedAtUtc ?? dateTimeProvider.UtcNow);
                return true;
            }

            return false;
        }

        await CompleteTransactionCoreAsync(locked, reconciled, tx, cancellationToken);
        pendingTransaction.MarkCompleted(locked.CompletedAtUtc ?? dateTimeProvider.UtcNow);
        LogTransferReconciledCompleted(
            logger,
            initialException: null,
            locked.Id,
            locked.FromAccountId,
            locked.ToAccountId);
        return true;
    }

    private async Task<Result> ReconcileAfterAmbiguousFailureAsync(
        Transaction transaction,
        Guid fromAccountId,
        Guid toAccountId,
        Exception initialException)
    {
        TransferExecutionResult? reconciled;
        try
        {
            reconciled = await accountsApi.GetExecutedTransferAsync(transaction.Id, CancellationToken.None);
        }
        catch (Exception reconcileException) when (IsAmbiguousExecutionException(reconcileException))
        {
            LogReconciliationFailed(logger, reconcileException, transaction.Id, fromAccountId, toAccountId);
            return Result.Failure(DomainError.Unavailable(
                "Transactions.ExecutionIndeterminate",
                "Transfer outcome could not be confirmed yet and remains pending reconciliation."));
        }

        if (reconciled is not null)
        {
            await PersistCompletedTransferAsync(transaction, reconciled);
            LogTransferReconciledCompleted(logger, initialException, transaction.Id, fromAccountId, toAccountId);
            return Result.Success();
        }

        // Keep the transaction Pending because AccountService may still be committing after the caller timeout.
        LogTransferPendingReconciliation(logger, initialException, transaction.Id, fromAccountId, toAccountId);
        return Result.Failure(DomainError.Unavailable(
            "Transactions.ExecutionIndeterminate",
            "Transfer execution timed out or could not be confirmed yet and remains pending reconciliation."));
    }

    private async Task PersistCompletedTransferAsync(
        Transaction transaction,
        TransferExecutionResult executed)
    {
        await using var tx = await unitOfWork.BeginTransactionAsync(CancellationToken.None);
        await CompleteTransactionCoreAsync(transaction, executed, tx, CancellationToken.None);
    }

    private async Task CompleteTransactionCoreAsync(
        Transaction transaction,
        TransferExecutionResult executed,
        ITransactionScope tx,
        CancellationToken cancellationToken)
    {
        var completedAt = dateTimeProvider.UtcNow;
        transaction.MarkCompleted(completedAt);
        await outbox.EnqueueAsync(
            new PaymentCompletedEvent(
                Guid.NewGuid(),
                completedAt,
                correlationContext.CorrelationId,
                transaction.Id,
                executed.FromAccountId,
                executed.ToAccountId,
                executed.FromClientId,
                executed.ToClientId,
                transaction.ToIban,
                executed.Amount,
                executed.FeeAmount,
                executed.Currency,
                transaction.Description),
            cancellationToken);

        await transactionRepository.SaveChangesAsync(cancellationToken);
        await tx.CommitAsync(cancellationToken);
    }

    private async Task PersistFailedTransferAsync(
        Transaction transaction,
        Guid clientId,
        DomainError failureError)
    {
        var failedAt = dateTimeProvider.UtcNow;
        await using var tx = await unitOfWork.BeginTransactionAsync(CancellationToken.None);
        transaction.MarkFailed(failureError, failedAt);
        await outbox.EnqueueAsync(
            new PaymentFailedEvent(
                Guid.NewGuid(),
                failedAt,
                correlationContext.CorrelationId,
                transaction.Id,
                transaction.FromAccountId,
                transaction.ToAccountId,
                clientId,
                transaction.ToIban,
                transaction.Amount,
                transaction.Currency,
                failureError.Code,
                failureError.Message),
            CancellationToken.None);

        await transactionRepository.SaveChangesAsync(CancellationToken.None);
        await tx.CommitAsync(CancellationToken.None);
    }

    private static bool IsAmbiguousExecutionException(Exception ex) =>
        ex is DownstreamServiceException
            or HttpRequestException
            or TimeoutRejectedException
            or BrokenCircuitException
            or OperationCanceledException;

    [LoggerMessage(
        EventId = 4101,
        Level = LogLevel.Information,
        Message = "Distributed transfer {TransactionId} completed from {FromAccountId} to {ToAccountId} for {Amount} {Currency}")]
    private static partial void LogTransferCompleted(
        ILogger logger,
        Guid transactionId,
        Guid fromAccountId,
        Guid toAccountId,
        decimal amount,
        string currency);

    [LoggerMessage(
        EventId = 4102,
        Level = LogLevel.Warning,
        Message = "Distributed transfer {TransactionId} failed from {FromAccountId} to {ToAccountId} with code {ErrorCode}")]
    private static partial void LogTransferFailed(
        ILogger logger,
        Guid transactionId,
        Guid fromAccountId,
        Guid toAccountId,
        string errorCode);

    [LoggerMessage(
        EventId = 4103,
        Level = LogLevel.Error,
        Message = "Distributed transfer {TransactionId} threw an unexpected exception from {FromAccountId} to {ToAccountId}")]
    private static partial void LogTransferException(
        ILogger logger,
        Exception exception,
        Guid transactionId,
        Guid fromAccountId,
        Guid toAccountId);

    [LoggerMessage(
        EventId = 4104,
        Level = LogLevel.Warning,
        Message = "Distributed transfer {TransactionId} from {FromAccountId} to {ToAccountId} recovered via AccountService reconciliation")]
    private static partial void LogTransferReconciledCompleted(
        ILogger logger,
        Exception? initialException,
        Guid transactionId,
        Guid fromAccountId,
        Guid toAccountId);

    [LoggerMessage(
        EventId = 4105,
        Level = LogLevel.Warning,
        Message = "Distributed transfer {TransactionId} from {FromAccountId} to {ToAccountId} could not be confirmed immediately and stays pending reconciliation")]
    private static partial void LogTransferPendingReconciliation(
        ILogger logger,
        Exception initialException,
        Guid transactionId,
        Guid fromAccountId,
        Guid toAccountId);

    [LoggerMessage(
        EventId = 4106,
        Level = LogLevel.Error,
        Message = "Distributed transfer {TransactionId} reconciliation failed from {FromAccountId} to {ToAccountId}")]
    private static partial void LogReconciliationFailed(
        ILogger logger,
        Exception exception,
        Guid transactionId,
        Guid fromAccountId,
        Guid toAccountId);
}
