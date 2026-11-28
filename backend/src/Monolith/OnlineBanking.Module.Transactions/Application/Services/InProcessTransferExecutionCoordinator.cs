using Microsoft.Extensions.Logging;
using OnlineBanking.Module.Transactions.Application.Abstractions;
using OnlineBanking.Module.Transactions.Domain;
using OnlineBanking.Shared.Contracts;
using OnlineBanking.Shared.Events;
using OnlineBanking.Shared.Results;
using OnlineBanking.Shared.Time;

namespace OnlineBanking.Module.Transactions.Application.Services;

internal sealed partial class InProcessTransferExecutionCoordinator(
    ITransactionRepository transactionRepository,
    IAccountsApi accountsApi,
    IIntegrationEventOutbox outbox,
    IUnitOfWork unitOfWork,
    ICorrelationContext correlationContext,
    IDateTimeProvider dateTimeProvider,
    ILogger<InProcessTransferExecutionCoordinator> logger) : ITransferExecutionCoordinator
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
        await using var tx = await unitOfWork.BeginTransactionAsync(cancellationToken);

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
        catch (Exception ex)
        {
            await tx.RollbackAsync(CancellationToken.None);
            var failureError = DomainError.Conflict(
                "Transactions.ExecutionFailed",
                "Transfer execution failed unexpectedly.");
            await PersistFailedTransferAsync(transaction, clientId, failureError);
            LogTransferException(logger, ex, transaction.Id, fromAccountId, toAccountId);
            throw;
        }

        if (executionResult.IsFailure)
        {
            await tx.RollbackAsync(CancellationToken.None);
            await PersistFailedTransferAsync(transaction, clientId, executionResult.Error);
            LogTransferFailed(logger, transaction.Id, fromAccountId, toAccountId, executionResult.Error.Code);
            return Result.Failure(executionResult.Error);
        }

        var completedAt = dateTimeProvider.UtcNow;
        var executed = executionResult.Value;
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

        LogTransferCompleted(logger, transaction.Id, fromAccountId, toAccountId, amount, currency);
        return Result.Success();
    }

    private async Task PersistFailedTransferAsync(
        Transaction transaction,
        Guid clientId,
        DomainError failureError)
    {
        var failedAt = dateTimeProvider.UtcNow;
        await using var failureTx = await unitOfWork.BeginTransactionAsync(CancellationToken.None);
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
        await failureTx.CommitAsync(CancellationToken.None);
    }

    [LoggerMessage(
        EventId = 4001,
        Level = LogLevel.Information,
        Message = "Transfer {TransactionId} completed from {FromAccountId} to {ToAccountId} for {Amount} {Currency}")]
    private static partial void LogTransferCompleted(
        ILogger logger,
        Guid transactionId,
        Guid fromAccountId,
        Guid toAccountId,
        decimal amount,
        string currency);

    [LoggerMessage(
        EventId = 4002,
        Level = LogLevel.Warning,
        Message = "Transfer {TransactionId} failed from {FromAccountId} to {ToAccountId} with code {ErrorCode}")]
    private static partial void LogTransferFailed(
        ILogger logger,
        Guid transactionId,
        Guid fromAccountId,
        Guid toAccountId,
        string errorCode);

    [LoggerMessage(
        EventId = 4003,
        Level = LogLevel.Error,
        Message = "Transfer {TransactionId} threw an unexpected exception from {FromAccountId} to {ToAccountId}")]
    private static partial void LogTransferException(
        ILogger logger,
        Exception exception,
        Guid transactionId,
        Guid fromAccountId,
        Guid toAccountId);
}
