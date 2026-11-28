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
                clientId,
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

    private async Task<Result> ReconcileAfterAmbiguousFailureAsync(
        Transaction transaction,
        Guid clientId,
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
            var indeterminateError = DomainError.Unavailable(
                "Transactions.ExecutionIndeterminate",
                "Transfer outcome could not be confirmed because AccountService is unavailable.");
            await PersistFailedTransferAsync(transaction, clientId, indeterminateError);
            return Result.Failure(indeterminateError);
        }

        if (reconciled is not null)
        {
            await PersistCompletedTransferAsync(transaction, reconciled);
            LogTransferReconciledCompleted(logger, initialException, transaction.Id, fromAccountId, toAccountId);
            return Result.Success();
        }

        LogDownstreamUnavailableConfirmedNotExecuted(logger, initialException, transaction.Id, fromAccountId, toAccountId);
        var unavailableError = DomainError.Unavailable(
            "Transactions.AccountServiceUnavailable",
            "AccountService is temporarily unavailable and did not process the transfer.");
        await PersistFailedTransferAsync(transaction, clientId, unavailableError);
        return Result.Failure(unavailableError);
    }

    private async Task PersistCompletedTransferAsync(
        Transaction transaction,
        TransferExecutionResult executed)
    {
        var completedAt = dateTimeProvider.UtcNow;
        await using var tx = await unitOfWork.BeginTransactionAsync(CancellationToken.None);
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
            CancellationToken.None);

        await transactionRepository.SaveChangesAsync(CancellationToken.None);
        await tx.CommitAsync(CancellationToken.None);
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
        Exception initialException,
        Guid transactionId,
        Guid fromAccountId,
        Guid toAccountId);

    [LoggerMessage(
        EventId = 4105,
        Level = LogLevel.Warning,
        Message = "Distributed transfer {TransactionId} from {FromAccountId} to {ToAccountId} confirmed not executed after AccountService unavailability")]
    private static partial void LogDownstreamUnavailableConfirmedNotExecuted(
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
