using System.Data;
using System.Globalization;
using Microsoft.EntityFrameworkCore;
using OnlineBanking.Module.Accounts.Application.Abstractions;
using OnlineBanking.Module.Accounts.Domain;
using OnlineBanking.Shared.Contracts;
using OnlineBanking.Shared.Results;
using OnlineBanking.Shared.Time;
using OnlineBanking.Shared.Validation;

namespace OnlineBanking.AccountService.Data.Repositories;

public interface IProcessedTransferReader
{
    Task<TransferExecutionResult?> GetProcessedTransferAsync(
        Guid transactionId,
        CancellationToken cancellationToken = default);
}

internal sealed class AccountRepository(
    AccountsDbContext dbContext,
    IDateTimeProvider dateTimeProvider) : IAccountRepository, IProcessedTransferReader
{
    public Task<Account?> GetByIdAsNoTrackingAsync(Guid id, CancellationToken cancellationToken = default) =>
        dbContext.Accounts.AsNoTracking().FirstOrDefaultAsync(a => a.Id == id, cancellationToken);

    public Task<Account?> GetByIbanAsNoTrackingAsync(string normalizedIban, CancellationToken cancellationToken = default) =>
        dbContext.Accounts.AsNoTracking().FirstOrDefaultAsync(a => a.Iban == normalizedIban, cancellationToken);

    public async Task<IReadOnlyList<Account>> ListByClientIdAsync(
        Guid clientId,
        CancellationToken cancellationToken = default) =>
        await dbContext.Accounts
            .AsNoTracking()
            .Where(a => a.ClientId == clientId)
            .OrderByDescending(a => a.OpenedAtUtc)
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<Guid>> GetAccountIdsByClientIdAsync(
        Guid clientId,
        CancellationToken cancellationToken = default) =>
        await dbContext.Accounts
            .AsNoTracking()
            .Where(a => a.ClientId == clientId)
            .Select(a => a.Id)
            .ToListAsync(cancellationToken);

    public Task<bool> ExistsByIbanAsync(string normalizedIban, CancellationToken cancellationToken = default) =>
        dbContext.Accounts.AnyAsync(a => a.Iban == normalizedIban, cancellationToken);

    public Task AddAsync(Account account, CancellationToken cancellationToken = default) =>
        dbContext.Accounts.AddAsync(account, cancellationToken).AsTask();

    public Task SaveChangesAsync(CancellationToken cancellationToken = default) =>
        dbContext.SaveChangesAsync(cancellationToken);

    public async Task<TransferExecutionResult?> GetProcessedTransferAsync(
        Guid transactionId,
        CancellationToken cancellationToken = default) =>
        await dbContext.ProcessedTransfers
            .AsNoTracking()
            .Where(p => p.TransactionId == transactionId)
            .Select(p => new TransferExecutionResult(
                p.FromAccountId,
                p.ToAccountId,
                p.FromClientId,
                p.ToClientId,
                p.Currency,
                p.Amount,
                p.FeeAmount))
            .FirstOrDefaultAsync(cancellationToken);

    public Task<Result<(Account Account, AccountStatus PreviousStatus)>> CloseAccountAtomicAsync(
        Guid accountId,
        Guid ownerClientId,
        DateTimeOffset closedAtUtc,
        CancellationToken cancellationToken = default) =>
        ExecuteWithLockedAccountAsync(
            accountId,
            (account, _) =>
            {
                if (account.ClientId != ownerClientId)
                {
                    return Task.FromResult(Result.Failure<(Account, AccountStatus)>(DomainError.Forbidden(
                        "Accounts.Forbidden",
                        "You do not have permission to close this account.")));
                }

                var previousStatus = account.Status;
                var closeResult = account.Close(closedAtUtc);
                return Task.FromResult(closeResult.IsFailure
                    ? Result.Failure<(Account, AccountStatus)>(closeResult.Error)
                    : Result.Success((account, previousStatus)));
            },
            cancellationToken);

    public Task<Result<Account>> FreezeAccountAtomicAsync(
        Guid accountId,
        Guid actorClientId,
        bool isAdmin,
        string reason,
        CancellationToken cancellationToken = default) =>
        ExecuteWithLockedAccountAsync(
            accountId,
            (account, _) =>
            {
                if (!isAdmin && account.ClientId != actorClientId)
                {
                    return Task.FromResult(Result.Failure<Account>(DomainError.Forbidden(
                        "Accounts.Forbidden",
                        "You do not have permission to freeze this account.")));
                }

                var freezeResult = account.Freeze(reason, isAdmin);
                return Task.FromResult(freezeResult.IsFailure
                    ? Result.Failure<Account>(freezeResult.Error)
                    : Result.Success(account));
            },
            cancellationToken);

    public Task<Result<Account>> UnfreezeAccountAtomicAsync(
        Guid accountId,
        Guid actorClientId,
        bool isAdmin,
        CancellationToken cancellationToken = default) =>
        ExecuteWithLockedAccountAsync(
            accountId,
            (account, _) =>
            {
                if (!isAdmin && account.ClientId != actorClientId)
                {
                    return Task.FromResult(Result.Failure<Account>(DomainError.Forbidden(
                        "Accounts.Forbidden",
                        "You do not have permission to unfreeze this account.")));
                }

                var unfreezeResult = account.Unfreeze(isAdmin);
                return Task.FromResult(unfreezeResult.IsFailure
                    ? Result.Failure<Account>(unfreezeResult.Error)
                    : Result.Success(account));
            },
            cancellationToken);

    public Task<Result<AccountHoldMutationResult>> PlaceHoldAtomicAsync(
        Guid accountId,
        decimal amount,
        string reason,
        DateTimeOffset createdAtUtc,
        DateTimeOffset? expiresAtUtc,
        CancellationToken cancellationToken = default) =>
        ExecuteWithLockedAccountAsync(
            accountId,
            async (account, ct) =>
            {
                var holdResult = AccountHold.Create(accountId, amount, reason, createdAtUtc, expiresAtUtc);
                if (holdResult.IsFailure)
                {
                    return Result.Failure<AccountHoldMutationResult>(holdResult.Error);
                }

                var placeResult = account.PlaceHold(amount);
                if (placeResult.IsFailure)
                {
                    return Result.Failure<AccountHoldMutationResult>(placeResult.Error);
                }

                var hold = holdResult.Value;
                await dbContext.AccountHolds.AddAsync(hold, ct);
                return Result.Success(new AccountHoldMutationResult(hold, account));
            },
            cancellationToken);

    public Task<Result<AccountHoldMutationResult>> CaptureHoldAtomicAsync(
        Guid accountId,
        Guid holdId,
        DateTimeOffset resolvedAtUtc,
        CancellationToken cancellationToken = default) =>
        ExecuteWithLockedAccountAsync(
            accountId,
            async (account, ct) =>
            {
                var hold = await dbContext.AccountHolds
                    .FirstOrDefaultAsync(h => h.Id == holdId && h.AccountId == accountId, ct);
                if (hold is null)
                {
                    return Result.Failure<AccountHoldMutationResult>(DomainError.NotFound(
                        "Accounts.HoldNotFound",
                        "Account hold was not found."));
                }

                var holdCaptureResult = hold.Capture(resolvedAtUtc);
                if (holdCaptureResult.IsFailure)
                {
                    return Result.Failure<AccountHoldMutationResult>(holdCaptureResult.Error);
                }

                var accountCaptureResult = account.CaptureHold(hold.Amount);
                if (accountCaptureResult.IsFailure)
                {
                    return Result.Failure<AccountHoldMutationResult>(accountCaptureResult.Error);
                }

                var entry = BalanceEntry.Record(
                    account.Id,
                    null,
                    BalanceEntryType.HoldCapture,
                    hold.Amount,
                    account.Balance,
                    resolvedAtUtc);

                await dbContext.BalanceEntries.AddAsync(entry, ct);
                return Result.Success(new AccountHoldMutationResult(hold, account));
            },
            cancellationToken);

    public Task<Result<AccountHoldMutationResult>> ReleaseHoldAtomicAsync(
        Guid accountId,
        Guid holdId,
        DateTimeOffset resolvedAtUtc,
        CancellationToken cancellationToken = default) =>
        ExecuteWithLockedAccountAsync(
            accountId,
            async (account, ct) =>
            {
                var hold = await dbContext.AccountHolds
                    .FirstOrDefaultAsync(h => h.Id == holdId && h.AccountId == accountId, ct);
                if (hold is null)
                {
                    return Result.Failure<AccountHoldMutationResult>(DomainError.NotFound(
                        "Accounts.HoldNotFound",
                        "Account hold was not found."));
                }

                var holdReleaseResult = hold.Release(resolvedAtUtc);
                if (holdReleaseResult.IsFailure)
                {
                    return Result.Failure<AccountHoldMutationResult>(holdReleaseResult.Error);
                }

                var accountReleaseResult = account.ReleaseHold(hold.Amount);
                if (accountReleaseResult.IsFailure)
                {
                    return Result.Failure<AccountHoldMutationResult>(accountReleaseResult.Error);
                }

                return Result.Success(new AccountHoldMutationResult(hold, account));
            },
            cancellationToken);

    public async Task<Result<TransferExecutionResult>> ExecuteAtomicTransferAsync(
        TransferExecutionRequest request,
        CancellationToken cancellationToken = default)
    {
        if (ValidateTransferRequest(request) is { } requestError)
        {
            return Result.Failure<TransferExecutionResult>(requestError);
        }

        DetachAccountEntities();

        var ownsTransaction = dbContext.Database.CurrentTransaction is null;
        var transaction = ownsTransaction
            ? await dbContext.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken)
            : null;

        try
        {
            var (firstId, secondId) = request.FromAccountId.CompareTo(request.ToAccountId) < 0
                ? (request.FromAccountId, request.ToAccountId)
                : (request.ToAccountId, request.FromAccountId);

            // Deterministic primary-key lock order prevents deadlocks across concurrent opposite transfers.
            var lockedAccounts = await dbContext.Accounts
                .FromSqlInterpolated(
                    $"SELECT * FROM accounts.accounts WHERE id IN ({firstId}, {secondId}) ORDER BY id FOR UPDATE")
                .ToListAsync(cancellationToken);

            var replayResult = await TryHandleProcessedTransferAsync(request, transaction, cancellationToken);
            if (replayResult is not null)
            {
                return replayResult;
            }

            var fromAccount = lockedAccounts.FirstOrDefault(a => a.Id == request.FromAccountId);
            var toAccount = lockedAccounts.FirstOrDefault(a => a.Id == request.ToAccountId);
            var now = dateTimeProvider.UtcNow;

            var eligibilityError = await ValidateTransferEligibilityAsync(
                fromAccount,
                toAccount,
                request,
                now,
                cancellationToken);
            if (eligibilityError is not null)
            {
                return await AbortTransferAsync(transaction, eligibilityError, cancellationToken);
            }

            var applyResult = await ApplyTransferLedgerEntriesAsync(
                fromAccount!,
                toAccount!,
                request,
                now,
                cancellationToken);
            if (applyResult.IsFailure)
            {
                return await AbortTransferAsync(transaction, applyResult.Error, cancellationToken);
            }

            await dbContext.SaveChangesAsync(cancellationToken);
            if (transaction is not null)
            {
                await transaction.CommitAsync(cancellationToken);
            }

            return applyResult;
        }
        catch
        {
            DetachAccountEntities();
            if (transaction is not null)
            {
                await transaction.RollbackAsync(CancellationToken.None);
            }

            throw;
        }
        finally
        {
            if (transaction is not null)
            {
                await transaction.DisposeAsync();
            }
        }
    }

    private static DomainError? ValidateTransferRequest(TransferExecutionRequest request)
    {
        if (request.TransactionId == Guid.Empty)
        {
            return DomainError.Validation("Accounts.InvalidTransactionId", "Transaction identifier is required.");
        }

        if (request.FromAccountId == Guid.Empty || request.ToAccountId == Guid.Empty)
        {
            return DomainError.Validation("Accounts.InvalidAccountId", "Source and destination account identifiers are required.");
        }

        if (request.FromAccountId == request.ToAccountId)
        {
            return DomainError.Validation("Accounts.SameAccount", "Source and destination accounts must differ.");
        }

        if (!MoneyValidation.IsValidPositiveAmount(request.Amount))
        {
            return DomainError.Validation(
                "Accounts.InvalidAmount",
                "Transfer amount must be greater than zero with at most 2 decimal places.");
        }

        if (!MoneyValidation.IsValidNonNegativeAmount(request.FeeAmount))
        {
            return DomainError.Validation(
                "Accounts.InvalidFeeAmount",
                "Fee amount must be non-negative with at most 2 decimal places.");
        }

        if (string.IsNullOrWhiteSpace(request.ExpectedCurrency))
        {
            return DomainError.Validation("Accounts.InvalidCurrency", "Expected currency is required.");
        }

        return null;
    }

    private async Task<Result<TransferExecutionResult>?> TryHandleProcessedTransferAsync(
        TransferExecutionRequest request,
        Microsoft.EntityFrameworkCore.Storage.IDbContextTransaction? transaction,
        CancellationToken cancellationToken)
    {
        var existingTransfer = await dbContext.ProcessedTransfers
            .AsNoTracking()
            .FirstOrDefaultAsync(p => p.TransactionId == request.TransactionId, cancellationToken);

        if (existingTransfer is null)
        {
            return null;
        }

        if (existingTransfer.FromAccountId != request.FromAccountId ||
            existingTransfer.ToAccountId != request.ToAccountId ||
            existingTransfer.Amount != request.Amount ||
            existingTransfer.FeeAmount != request.FeeAmount ||
            !string.Equals(existingTransfer.Currency, request.ExpectedCurrency, StringComparison.OrdinalIgnoreCase))
        {
            return await AbortTransferAsync(
                transaction,
                DomainError.Conflict(
                    "Accounts.TransferIdConflict",
                    "TransactionId was already processed with different transfer parameters."),
                cancellationToken);
        }

        DetachAccountEntities();
        if (transaction is not null)
        {
            await transaction.RollbackAsync(cancellationToken);
        }

        return Result.Success(new TransferExecutionResult(
            existingTransfer.FromAccountId,
            existingTransfer.ToAccountId,
            existingTransfer.FromClientId,
            existingTransfer.ToClientId,
            existingTransfer.Currency,
            existingTransfer.Amount,
            existingTransfer.FeeAmount));
    }

    private async Task<DomainError?> ValidateTransferEligibilityAsync(
        Account? fromAccount,
        Account? toAccount,
        TransferExecutionRequest request,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        if (fromAccount is null)
        {
            return DomainError.NotFound("Accounts.SourceNotFound", "Source account was not found.");
        }

        if (toAccount is null)
        {
            return DomainError.NotFound("Accounts.DestinationNotFound", "Destination account was not found.");
        }

        if (fromAccount.Status != AccountStatus.Active)
        {
            return DomainError.Conflict("Accounts.NotActive", "Source account must be active to debit funds.");
        }

        if (toAccount.Status != AccountStatus.Active)
        {
            return DomainError.Conflict("Accounts.NotActive", "Destination account must be active to credit funds.");
        }

        if (fromAccount.Currency != toAccount.Currency ||
            !string.Equals(fromAccount.Currency.ToString(), request.ExpectedCurrency, StringComparison.OrdinalIgnoreCase))
        {
            return DomainError.Conflict("Accounts.CurrencyMismatch", "Transfers require matching account currencies.");
        }

        var limit = await dbContext.AccountLimits
            .AsNoTracking()
            .FirstOrDefaultAsync(l => l.AccountId == fromAccount.Id, cancellationToken)
            ?? AccountLimit.CreateDefault(fromAccount.Id, false, now);

        if (request.Amount > limit.SingleTransferLimit)
        {
            return DomainError.Conflict(
                "Accounts.SingleTransferLimitExceeded",
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"Transfer amount {request.Amount:F2} exceeds single transfer limit {limit.SingleTransferLimit:F2}."));
        }

        var dayStartUtc = new DateTimeOffset(now.UtcDateTime.Date, TimeSpan.Zero);
        var dailySpent = await dbContext.BalanceEntries
            .AsNoTracking()
            .Where(e =>
                e.AccountId == fromAccount.Id &&
                e.EntryType == BalanceEntryType.Debit &&
                e.CreatedAtUtc >= dayStartUtc)
            .SumAsync(e => (decimal?)e.Amount, cancellationToken) ?? 0m;

        if (dailySpent + request.Amount > limit.DailyTransferLimit)
        {
            return DomainError.Conflict(
                "Accounts.DailyTransferLimitExceeded",
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"Transfer exceeds daily transfer limit {limit.DailyTransferLimit:F2}."));
        }

        var totalRequired = request.Amount + request.FeeAmount;
        if (fromAccount.AvailableBalance < totalRequired)
        {
            return DomainError.Conflict("Accounts.InsufficientFunds", "Insufficient available funds on source account.");
        }

        return null;
    }

    private async Task<Result<TransferExecutionResult>> ApplyTransferLedgerEntriesAsync(
        Account fromAccount,
        Account toAccount,
        TransferExecutionRequest request,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var debitResult = fromAccount.Debit(request.Amount);
        if (debitResult.IsFailure)
        {
            return Result.Failure<TransferExecutionResult>(debitResult.Error);
        }

        await dbContext.BalanceEntries.AddAsync(
            BalanceEntry.Record(
                fromAccount.Id,
                request.TransactionId,
                BalanceEntryType.Debit,
                request.Amount,
                fromAccount.Balance,
                now),
            cancellationToken);

        if (request.FeeAmount > 0m)
        {
            var feeDebitResult = fromAccount.Debit(request.FeeAmount);
            if (feeDebitResult.IsFailure)
            {
                return Result.Failure<TransferExecutionResult>(feeDebitResult.Error);
            }

            await dbContext.BalanceEntries.AddAsync(
                BalanceEntry.Record(
                    fromAccount.Id,
                    request.TransactionId,
                    BalanceEntryType.Fee,
                    request.FeeAmount,
                    fromAccount.Balance,
                    now),
                cancellationToken);
        }

        var creditResult = toAccount.Credit(request.Amount);
        if (creditResult.IsFailure)
        {
            return Result.Failure<TransferExecutionResult>(creditResult.Error);
        }

        await dbContext.BalanceEntries.AddAsync(
            BalanceEntry.Record(
                toAccount.Id,
                request.TransactionId,
                BalanceEntryType.Credit,
                request.Amount,
                toAccount.Balance,
                now),
            cancellationToken);

        var currencyCode = fromAccount.Currency.ToString();
        await dbContext.ProcessedTransfers.AddAsync(
            new ProcessedTransfer(
                request.TransactionId,
                fromAccount.Id,
                toAccount.Id,
                fromAccount.ClientId,
                toAccount.ClientId,
                currencyCode,
                request.Amount,
                request.FeeAmount,
                now),
            cancellationToken);

        return Result.Success(new TransferExecutionResult(
            fromAccount.Id,
            toAccount.Id,
            fromAccount.ClientId,
            toAccount.ClientId,
            currencyCode,
            request.Amount,
            request.FeeAmount));
    }

    private async Task<Result<TResult>> ExecuteWithLockedAccountAsync<TResult>(
        Guid accountId,
        Func<Account, CancellationToken, Task<Result<TResult>>> action,
        CancellationToken cancellationToken)
    {
        DetachAccountEntities();

        var ownsTransaction = dbContext.Database.CurrentTransaction is null;
        var transaction = ownsTransaction
            ? await dbContext.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken)
            : null;

        try
        {
            var account = await dbContext.Accounts
                .FromSqlInterpolated($"SELECT * FROM accounts.accounts WHERE id = {accountId} FOR UPDATE")
                .FirstOrDefaultAsync(cancellationToken);

            if (account is null)
            {
                DetachAccountEntities();
                if (transaction is not null)
                {
                    await transaction.RollbackAsync(cancellationToken);
                }

                return Result.Failure<TResult>(DomainError.NotFound(
                    "Accounts.NotFound",
                    "Account was not found."));
            }

            var result = await action(account, cancellationToken);
            if (result.IsFailure)
            {
                DetachAccountEntities();
                if (transaction is not null)
                {
                    await transaction.RollbackAsync(cancellationToken);
                }

                return result;
            }

            await dbContext.SaveChangesAsync(cancellationToken);
            if (transaction is not null)
            {
                await transaction.CommitAsync(cancellationToken);
            }

            return result;
        }
        catch
        {
            DetachAccountEntities();
            if (transaction is not null)
            {
                await transaction.RollbackAsync(CancellationToken.None);
            }

            throw;
        }
        finally
        {
            if (transaction is not null)
            {
                await transaction.DisposeAsync();
            }
        }
    }

    private async Task<Result<TransferExecutionResult>> AbortTransferAsync(
        Microsoft.EntityFrameworkCore.Storage.IDbContextTransaction? ownedTransaction,
        DomainError error,
        CancellationToken cancellationToken)
    {
        DetachAccountEntities();
        if (ownedTransaction is not null)
        {
            await ownedTransaction.RollbackAsync(cancellationToken);
        }

        return Result.Failure<TransferExecutionResult>(error);
    }

    private void DetachAccountEntities()
    {
        foreach (var entry in dbContext.ChangeTracker.Entries<Account>().ToList())
        {
            entry.State = EntityState.Detached;
        }

        foreach (var entry in dbContext.ChangeTracker.Entries<AccountHold>().ToList())
        {
            entry.State = EntityState.Detached;
        }

        foreach (var entry in dbContext.ChangeTracker.Entries<BalanceEntry>().ToList())
        {
            entry.State = EntityState.Detached;
        }

        foreach (var entry in dbContext.ChangeTracker.Entries<ProcessedTransfer>().ToList())
        {
            entry.State = EntityState.Detached;
        }
    }
}
