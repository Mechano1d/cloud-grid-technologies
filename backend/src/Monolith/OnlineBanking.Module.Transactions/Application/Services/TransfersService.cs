using Microsoft.Extensions.Logging;
using OnlineBanking.Infrastructure.Auth;
using OnlineBanking.Module.Transactions.Application.Abstractions;
using OnlineBanking.Module.Transactions.Application.Dtos;
using OnlineBanking.Module.Transactions.Domain;
using OnlineBanking.Shared.Contracts;
using OnlineBanking.Shared.Events;
using OnlineBanking.Shared.Results;
using OnlineBanking.Shared.Time;
using OnlineBanking.Shared.Validation;

namespace OnlineBanking.Module.Transactions.Application.Services;

public sealed partial class TransfersService(
    ITransactionRepository transactionRepository,
    ITransactionCategoryRepository categoryRepository,
    IAccountsApi accountsApi,
    IClientsApi clientsApi,
    IIntegrationEventOutbox outbox,
    IUnitOfWork unitOfWork,
    ICorrelationContext correlationContext,
    ICurrentUser currentUser,
    IDateTimeProvider dateTimeProvider,
    ILogger<TransfersService> logger)
{
    public Task<Result<TransactionResponse>> CreateTransferAsync(
        CreateTransferRequest request,
        string? idempotencyKey,
        CancellationToken cancellationToken = default) =>
        CreateTransferInternalAsync(request, idempotencyKey, TransactionType.InternalTransfer, cancellationToken);

    internal async Task<Result<TransactionResponse>> CreateTransferInternalAsync(
        CreateTransferRequest request,
        string? idempotencyKey,
        TransactionType transactionType,
        CancellationToken cancellationToken = default)
    {
        if (!currentUser.TryGetClientId(out var clientId))
        {
            return Result.Failure<TransactionResponse>(DomainError.Unauthorized(
                "Auth.Unauthenticated",
                "Authentication is required."));
        }

        if (!await clientsApi.IsActiveClientAsync(clientId, cancellationToken))
        {
            return Result.Failure<TransactionResponse>(DomainError.Forbidden(
                "Clients.Inactive",
                "Client account is not active."));
        }

        var normalizedKey = string.IsNullOrWhiteSpace(idempotencyKey) ? null : idempotencyKey.Trim();
        if (normalizedKey is { Length: > 100 })
        {
            return Result.Failure<TransactionResponse>(DomainError.Validation(
                "Transactions.IdempotencyKeyTooLong",
                "Idempotency-Key must not exceed 100 characters."));
        }

        var normalizedToIban = request.ToIban?.Trim().ToUpperInvariant() ?? string.Empty;
        var normalizedDescription = string.IsNullOrWhiteSpace(request.Description) ? null : request.Description.Trim();

        if (normalizedKey is not null)
        {
            var existing = await transactionRepository.GetByIdempotencyKeyAsync(
                clientId,
                normalizedKey,
                cancellationToken);

            if (existing is not null)
            {
                return await EvaluateIdempotentReplayAsync(
                    existing,
                    request.FromAccountId,
                    normalizedToIban,
                    request.Amount,
                    normalizedDescription,
                    cancellationToken);
            }
        }

        if (!MoneyValidation.IsValidPositiveAmount(request.Amount))
        {
            return Result.Failure<TransactionResponse>(DomainError.Validation(
                "Transactions.InvalidAmount",
                "Transfer amount must be greater than zero with at most 2 decimal places."));
        }

        var hasExplicitCategory = !string.IsNullOrWhiteSpace(request.CategoryCode);
        var resolvedCategoryCode = CategoryClassifier.ResolveCode(request.CategoryCode, normalizedDescription);
        var category = await categoryRepository.GetByCodeAsync(resolvedCategoryCode, cancellationToken);
        if (hasExplicitCategory && category is null)
        {
            return Result.Failure<TransactionResponse>(DomainError.Validation(
                "Transactions.CategoryNotFound",
                $"Transaction category '{resolvedCategoryCode}' does not exist."));
        }

        var fromAccount = await accountsApi.GetByIdAsync(request.FromAccountId, cancellationToken);
        if (fromAccount is null)
        {
            return Result.Failure<TransactionResponse>(DomainError.NotFound(
                "Accounts.SourceNotFound",
                "Source account was not found."));
        }

        if (fromAccount.ClientId != clientId)
        {
            return Result.Failure<TransactionResponse>(DomainError.Forbidden(
                "Accounts.Forbidden",
                "You do not own the source account."));
        }

        var toAccount = await accountsApi.GetByIbanAsync(normalizedToIban, cancellationToken);
        if (toAccount is null)
        {
            return Result.Failure<TransactionResponse>(DomainError.NotFound(
                "Accounts.DestinationNotFound",
                "Destination account for the specified IBAN was not found."));
        }

        var feeAmount = TransactionFeeCalculator.Calculate(
            request.Amount,
            fromAccount.ClientId == toAccount.ClientId);

        var pendingResult = Transaction.CreatePending(
            clientId,
            fromAccount.Id,
            toAccount.Id,
            toAccount.Iban,
            request.Amount,
            fromAccount.Currency,
            normalizedDescription,
            normalizedKey,
            dateTimeProvider.UtcNow,
            type: transactionType,
            categoryId: category?.Id,
            feeAmount: feeAmount);

        if (pendingResult.IsFailure)
        {
            return Result.Failure<TransactionResponse>(pendingResult.Error);
        }

        var transaction = pendingResult.Value;
        await transactionRepository.AddAsync(transaction, cancellationToken);
        if (!await transactionRepository.TrySaveChangesAsync(cancellationToken))
        {
            if (normalizedKey is not null)
            {
                var concurrentExisting = await transactionRepository.GetByIdempotencyKeyAsync(
                    clientId,
                    normalizedKey,
                    cancellationToken);

                if (concurrentExisting is not null)
                {
                    return await EvaluateIdempotentReplayAsync(
                        concurrentExisting,
                        request.FromAccountId,
                        normalizedToIban,
                        request.Amount,
                        normalizedDescription,
                        cancellationToken);
                }
            }

            return Result.Failure<TransactionResponse>(DomainError.Conflict(
                "Transactions.DuplicateRequest",
                "Duplicate transfer request."));
        }

        return await ExecuteWithinUnitOfWorkAsync(
            transaction,
            clientId,
            fromAccount.Id,
            toAccount.Id,
            request.Amount,
            fromAccount.Currency,
            feeAmount,
            category?.Code,
            cancellationToken);
    }

    public async Task<Result<TransactionPageResponse>> ListAsync(
        Guid? accountId,
        int page,
        int pageSize,
        CancellationToken cancellationToken = default)
    {
        if (!currentUser.TryGetClientId(out var clientId))
        {
            return Result.Failure<TransactionPageResponse>(DomainError.Unauthorized(
                "Auth.Unauthenticated",
                "Authentication is required."));
        }

        if (page < 1)
        {
            return Result.Failure<TransactionPageResponse>(DomainError.Validation(
                "Transactions.InvalidPage",
                "Page must be at least 1."));
        }

        if (pageSize is < 1 or > 100)
        {
            return Result.Failure<TransactionPageResponse>(DomainError.Validation(
                "Transactions.InvalidPageSize",
                "Page size must be between 1 and 100."));
        }

        if ((long)(page - 1) * pageSize > int.MaxValue)
        {
            return Result.Failure<TransactionPageResponse>(DomainError.Validation(
                "Transactions.PageOverflow",
                "Requested page exceeds maximum pagination range."));
        }

        IReadOnlyCollection<Guid>? filterAccountIds;
        if (accountId.HasValue)
        {
            var account = await accountsApi.GetByIdAsync(accountId.Value, cancellationToken);
            if (account is null)
            {
                return Result.Failure<TransactionPageResponse>(DomainError.NotFound(
                    "Accounts.NotFound",
                    "Account was not found."));
            }

            if (!currentUser.IsAdmin && account.ClientId != clientId)
            {
                return Result.Failure<TransactionPageResponse>(DomainError.Forbidden(
                    "Accounts.Forbidden",
                    "You do not have access to this account's transactions."));
            }

            filterAccountIds = [accountId.Value];
        }
        else
        {
            filterAccountIds = currentUser.IsAdmin
                ? null
                : await accountsApi.GetAccountIdsByClientAsync(clientId, cancellationToken);
        }

        var (items, totalCount) = await transactionRepository.ListPageAsync(
            filterAccountIds,
            page,
            pageSize,
            cancellationToken);

        var categoryIds = items
            .Where(t => t.CategoryId.HasValue)
            .Select(t => t.CategoryId!.Value)
            .Distinct()
            .ToList();

        var categoryCodeMap = categoryIds.Count > 0
            ? await categoryRepository.GetCodeMapByIdsAsync(categoryIds, cancellationToken)
            : new Dictionary<Guid, string>();

        return Result.Success(new TransactionPageResponse(
            items.Select(t => MapToResponse(
                t,
                t.CategoryId.HasValue && categoryCodeMap.TryGetValue(t.CategoryId.Value, out var code) ? code : null))
                .ToList(),
            page,
            pageSize,
            totalCount));
    }

    public async Task<Result<TransactionResponse>> GetByIdAsync(
        Guid transactionId,
        CancellationToken cancellationToken = default)
    {
        if (!currentUser.TryGetClientId(out var clientId))
        {
            return Result.Failure<TransactionResponse>(DomainError.Unauthorized(
                "Auth.Unauthenticated",
                "Authentication is required."));
        }

        var transaction = await transactionRepository.GetByIdAsync(transactionId, cancellationToken);
        if (transaction is null)
        {
            return Result.Failure<TransactionResponse>(DomainError.NotFound(
                "Transactions.NotFound",
                "Transaction was not found."));
        }

        if (!currentUser.IsAdmin)
        {
            var myAccountIds = await accountsApi.GetAccountIdsByClientAsync(clientId, cancellationToken);

            if (!myAccountIds.Contains(transaction.FromAccountId) &&
                !myAccountIds.Contains(transaction.ToAccountId))
            {
                return Result.Failure<TransactionResponse>(DomainError.Forbidden(
                    "Transactions.Forbidden",
                    "You do not have access to this transaction."));
            }
        }

        string? categoryCode = null;
        if (transaction.CategoryId.HasValue)
        {
            var map = await categoryRepository.GetCodeMapByIdsAsync([transaction.CategoryId.Value], cancellationToken);
            map.TryGetValue(transaction.CategoryId.Value, out categoryCode);
        }

        return Result.Success(MapToResponse(transaction, categoryCode));
    }

    public async Task<Result<AccountAggregatesResponse>> GetAccountAggregatesAsync(
        Guid accountId,
        int periodMonths,
        CancellationToken cancellationToken = default)
    {
        if (!currentUser.TryGetClientId(out var clientId))
        {
            return Result.Failure<AccountAggregatesResponse>(DomainError.Unauthorized(
                "Auth.Unauthenticated",
                "Authentication is required."));
        }

        if (periodMonths is < 1 or > 24)
        {
            return Result.Failure<AccountAggregatesResponse>(DomainError.Validation(
                "Transactions.InvalidPeriodMonths",
                "Period must be between 1 and 24 months."));
        }

        var account = await accountsApi.GetByIdAsync(accountId, cancellationToken);
        if (account is null)
        {
            return Result.Failure<AccountAggregatesResponse>(DomainError.NotFound(
                "Accounts.NotFound",
                "Account was not found."));
        }

        if (!currentUser.IsAdmin && account.ClientId != clientId)
        {
            return Result.Failure<AccountAggregatesResponse>(DomainError.Forbidden(
                "Accounts.Forbidden",
                "You do not have access to this account's aggregates."));
        }

        var toUtc = dateTimeProvider.UtcNow;
        var fromUtc = toUtc.AddMonths(-periodMonths);
        var agg = await transactionRepository.GetAccountAggregatesAsync(accountId, fromUtc, toUtc, cancellationToken);
        var avgMonthlyTurnover = Math.Round(
            (agg.TotalIncome + agg.TotalExpense) / periodMonths,
            2,
            MidpointRounding.AwayFromZero);

        return Result.Success(new AccountAggregatesResponse(
            accountId,
            periodMonths,
            fromUtc,
            toUtc,
            agg.TotalIncome,
            agg.TotalExpense,
            agg.TotalFees,
            avgMonthlyTurnover,
            agg.CompletedTransactionCount,
            agg.FailedTransactionCount,
            agg.CategoryBreakdown.Select(c => new CategorySpendingAggregate(
                c.CategoryCode,
                c.CategoryName,
                c.TotalAmount,
                c.TransactionCount)).ToList()));
    }

    private async Task<Result<TransactionResponse>> ExecuteWithinUnitOfWorkAsync(
        Transaction transaction,
        Guid clientId,
        Guid fromAccountId,
        Guid toAccountId,
        decimal amount,
        string currency,
        decimal feeAmount,
        string? categoryCode,
        CancellationToken cancellationToken)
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
            return Result.Failure<TransactionResponse>(executionResult.Error);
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
        return Result.Success(MapToResponse(transaction, categoryCode));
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

    private async Task<Result<TransactionResponse>> EvaluateIdempotentReplayAsync(
        Transaction existing,
        Guid fromAccountId,
        string normalizedToIban,
        decimal amount,
        string? normalizedDescription,
        CancellationToken cancellationToken)
    {
        if (existing.FromAccountId != fromAccountId ||
            existing.Amount != amount ||
            !string.Equals(existing.ToIban, normalizedToIban, StringComparison.Ordinal) ||
            !string.Equals(existing.Description, normalizedDescription, StringComparison.Ordinal))
        {
            return Result.Failure<TransactionResponse>(DomainError.Conflict(
                "Transactions.IdempotencyKeyMismatch",
                "Idempotency-Key was already used with different transfer parameters."));
        }

        if (existing.Status == TransactionStatus.Completed)
        {
            string? categoryCode = null;
            if (existing.CategoryId.HasValue)
            {
                var map = await categoryRepository.GetCodeMapByIdsAsync([existing.CategoryId.Value], cancellationToken);
                map.TryGetValue(existing.CategoryId.Value, out categoryCode);
            }

            return Result.Success(MapToResponse(existing, categoryCode));
        }

        return existing.Status == TransactionStatus.Failed
            ? Result.Failure<TransactionResponse>(existing.GetFailureDomainError())
            : Result.Failure<TransactionResponse>(DomainError.Conflict(
                "Transactions.InProgress",
                "Transfer is currently in progress."));
    }

    private static TransactionResponse MapToResponse(Transaction transaction, string? categoryCode) =>
        new(
            transaction.Id,
            transaction.FromAccountId,
            transaction.ToAccountId,
            transaction.ToIban,
            transaction.Amount,
            transaction.Currency,
            transaction.Status.ToString(),
            transaction.Type.ToString(),
            transaction.Description,
            transaction.IdempotencyKey,
            transaction.CreatedAtUtc,
            transaction.FeeAmount,
            categoryCode);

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
