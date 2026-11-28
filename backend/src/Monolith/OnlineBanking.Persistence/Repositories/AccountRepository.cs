using System.Data;
using System.Globalization;
using Microsoft.EntityFrameworkCore;
using OnlineBanking.Module.Accounts.Application.Abstractions;
using OnlineBanking.Module.Accounts.Domain;
using OnlineBanking.Shared.Contracts;
using OnlineBanking.Shared.Results;
using OnlineBanking.Shared.Time;

namespace OnlineBanking.Persistence.Repositories;

internal sealed class AccountRepository(
    OnlineBankingDbContext dbContext,
    IDateTimeProvider dateTimeProvider) : IAccountRepository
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

    public async Task<Result<Account>> CloseAccountAtomicAsync(
        Guid accountId,
        Guid ownerClientId,
        DateTimeOffset closedAtUtc,
        CancellationToken cancellationToken = default)
    {
        DetachTrackedAccounts();

        await using var transaction = await dbContext.Database
            .BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);

        var account = await dbContext.Accounts
            .FromSqlInterpolated($"SELECT * FROM accounts.accounts WHERE id = {accountId} FOR UPDATE")
            .FirstOrDefaultAsync(cancellationToken);

        if (account is null)
        {
            await transaction.RollbackAsync(cancellationToken);
            return Result.Failure<Account>(DomainError.NotFound(
                "Accounts.NotFound",
                "Account was not found."));
        }

        if (account.ClientId != ownerClientId)
        {
            await transaction.RollbackAsync(cancellationToken);
            return Result.Failure<Account>(DomainError.Forbidden(
                "Accounts.Forbidden",
                "You do not have permission to close this account."));
        }

        var closeResult = account.Close(closedAtUtc);
        if (closeResult.IsFailure)
        {
            await transaction.RollbackAsync(cancellationToken);
            return Result.Failure<Account>(closeResult.Error);
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return Result.Success(account);
    }

    public async Task<Result<Account>> FreezeAccountAtomicAsync(
        Guid accountId,
        Guid actorClientId,
        bool isAdmin,
        string reason,
        CancellationToken cancellationToken = default)
    {
        DetachTrackedAccounts();

        await using var transaction = await dbContext.Database
            .BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);

        var account = await dbContext.Accounts
            .FromSqlInterpolated($"SELECT * FROM accounts.accounts WHERE id = {accountId} FOR UPDATE")
            .FirstOrDefaultAsync(cancellationToken);

        if (account is null)
        {
            await transaction.RollbackAsync(cancellationToken);
            return Result.Failure<Account>(DomainError.NotFound(
                "Accounts.NotFound",
                "Account was not found."));
        }

        if (!isAdmin && account.ClientId != actorClientId)
        {
            await transaction.RollbackAsync(cancellationToken);
            return Result.Failure<Account>(DomainError.Forbidden(
                "Accounts.Forbidden",
                "You do not have permission to freeze this account."));
        }

        var freezeResult = account.Freeze(reason);
        if (freezeResult.IsFailure)
        {
            await transaction.RollbackAsync(cancellationToken);
            return Result.Failure<Account>(freezeResult.Error);
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return Result.Success(account);
    }

    public async Task<Result<Account>> UnfreezeAccountAtomicAsync(
        Guid accountId,
        Guid actorClientId,
        bool isAdmin,
        CancellationToken cancellationToken = default)
    {
        DetachTrackedAccounts();

        await using var transaction = await dbContext.Database
            .BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);

        var account = await dbContext.Accounts
            .FromSqlInterpolated($"SELECT * FROM accounts.accounts WHERE id = {accountId} FOR UPDATE")
            .FirstOrDefaultAsync(cancellationToken);

        if (account is null)
        {
            await transaction.RollbackAsync(cancellationToken);
            return Result.Failure<Account>(DomainError.NotFound(
                "Accounts.NotFound",
                "Account was not found."));
        }

        if (!isAdmin && account.ClientId != actorClientId)
        {
            await transaction.RollbackAsync(cancellationToken);
            return Result.Failure<Account>(DomainError.Forbidden(
                "Accounts.Forbidden",
                "You do not have permission to unfreeze this account."));
        }

        var unfreezeResult = account.Unfreeze();
        if (unfreezeResult.IsFailure)
        {
            await transaction.RollbackAsync(cancellationToken);
            return Result.Failure<Account>(unfreezeResult.Error);
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return Result.Success(account);
    }

    public async Task<Result<AccountHoldMutationResult>> PlaceHoldAtomicAsync(
        Guid accountId,
        decimal amount,
        string reason,
        DateTimeOffset createdAtUtc,
        DateTimeOffset? expiresAtUtc,
        CancellationToken cancellationToken = default)
    {
        DetachTrackedAccounts();

        await using var transaction = await dbContext.Database
            .BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);

        var account = await dbContext.Accounts
            .FromSqlInterpolated($"SELECT * FROM accounts.accounts WHERE id = {accountId} FOR UPDATE")
            .FirstOrDefaultAsync(cancellationToken);

        if (account is null)
        {
            await transaction.RollbackAsync(cancellationToken);
            return Result.Failure<AccountHoldMutationResult>(DomainError.NotFound(
                "Accounts.NotFound",
                "Account was not found."));
        }

        var holdResult = AccountHold.Create(accountId, amount, reason, createdAtUtc, expiresAtUtc);
        if (holdResult.IsFailure)
        {
            await transaction.RollbackAsync(cancellationToken);
            return Result.Failure<AccountHoldMutationResult>(holdResult.Error);
        }

        var placeResult = account.PlaceHold(amount);
        if (placeResult.IsFailure)
        {
            await transaction.RollbackAsync(cancellationToken);
            return Result.Failure<AccountHoldMutationResult>(placeResult.Error);
        }

        var hold = holdResult.Value;
        await dbContext.AccountHolds.AddAsync(hold, cancellationToken);
        await dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return Result.Success(new AccountHoldMutationResult(hold, account));
    }

    public async Task<Result<AccountHoldMutationResult>> CaptureHoldAtomicAsync(
        Guid accountId,
        Guid holdId,
        DateTimeOffset resolvedAtUtc,
        CancellationToken cancellationToken = default)
    {
        DetachTrackedAccounts();

        await using var transaction = await dbContext.Database
            .BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);

        var account = await dbContext.Accounts
            .FromSqlInterpolated($"SELECT * FROM accounts.accounts WHERE id = {accountId} FOR UPDATE")
            .FirstOrDefaultAsync(cancellationToken);

        if (account is null)
        {
            await transaction.RollbackAsync(cancellationToken);
            return Result.Failure<AccountHoldMutationResult>(DomainError.NotFound(
                "Accounts.NotFound",
                "Account was not found."));
        }

        var hold = await dbContext.AccountHolds
            .FirstOrDefaultAsync(h => h.Id == holdId && h.AccountId == accountId, cancellationToken);
        if (hold is null)
        {
            await transaction.RollbackAsync(cancellationToken);
            return Result.Failure<AccountHoldMutationResult>(DomainError.NotFound(
                "Accounts.HoldNotFound",
                "Account hold was not found."));
        }

        var holdCaptureResult = hold.Capture(resolvedAtUtc);
        if (holdCaptureResult.IsFailure)
        {
            await transaction.RollbackAsync(cancellationToken);
            return Result.Failure<AccountHoldMutationResult>(holdCaptureResult.Error);
        }

        var accountCaptureResult = account.CaptureHold(hold.Amount);
        if (accountCaptureResult.IsFailure)
        {
            await transaction.RollbackAsync(cancellationToken);
            return Result.Failure<AccountHoldMutationResult>(accountCaptureResult.Error);
        }

        var entry = BalanceEntry.Record(
            account.Id,
            null,
            BalanceEntryType.HoldCapture,
            hold.Amount,
            account.Balance,
            resolvedAtUtc);

        await dbContext.BalanceEntries.AddAsync(entry, cancellationToken);
        await dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return Result.Success(new AccountHoldMutationResult(hold, account));
    }

    public async Task<Result<AccountHoldMutationResult>> ReleaseHoldAtomicAsync(
        Guid accountId,
        Guid holdId,
        DateTimeOffset resolvedAtUtc,
        CancellationToken cancellationToken = default)
    {
        DetachTrackedAccounts();

        await using var transaction = await dbContext.Database
            .BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);

        var account = await dbContext.Accounts
            .FromSqlInterpolated($"SELECT * FROM accounts.accounts WHERE id = {accountId} FOR UPDATE")
            .FirstOrDefaultAsync(cancellationToken);

        if (account is null)
        {
            await transaction.RollbackAsync(cancellationToken);
            return Result.Failure<AccountHoldMutationResult>(DomainError.NotFound(
                "Accounts.NotFound",
                "Account was not found."));
        }

        var hold = await dbContext.AccountHolds
            .FirstOrDefaultAsync(h => h.Id == holdId && h.AccountId == accountId, cancellationToken);
        if (hold is null)
        {
            await transaction.RollbackAsync(cancellationToken);
            return Result.Failure<AccountHoldMutationResult>(DomainError.NotFound(
                "Accounts.HoldNotFound",
                "Account hold was not found."));
        }

        var holdReleaseResult = hold.Release(resolvedAtUtc);
        if (holdReleaseResult.IsFailure)
        {
            await transaction.RollbackAsync(cancellationToken);
            return Result.Failure<AccountHoldMutationResult>(holdReleaseResult.Error);
        }

        var accountReleaseResult = account.ReleaseHold(hold.Amount);
        if (accountReleaseResult.IsFailure)
        {
            await transaction.RollbackAsync(cancellationToken);
            return Result.Failure<AccountHoldMutationResult>(accountReleaseResult.Error);
        }

        await dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return Result.Success(new AccountHoldMutationResult(hold, account));
    }

    public async Task<Result<TransferExecutionResult>> ExecuteAtomicTransferAsync(
        TransferExecutionRequest request,
        CancellationToken cancellationToken = default)
    {
        DetachTrackedAccounts();

        await using var transaction = await dbContext.Database
            .BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);

        var (firstId, secondId) = request.FromAccountId.CompareTo(request.ToAccountId) < 0
            ? (request.FromAccountId, request.ToAccountId)
            : (request.ToAccountId, request.FromAccountId);

        // Deterministic primary-key lock order prevents deadlocks across concurrent opposite transfers.
        var lockedAccounts = await dbContext.Accounts
            .FromSqlInterpolated(
                $"SELECT * FROM accounts.accounts WHERE id IN ({firstId}, {secondId}) ORDER BY id FOR UPDATE")
            .ToListAsync(cancellationToken);

        var fromAccount = lockedAccounts.FirstOrDefault(a => a.Id == request.FromAccountId);
        if (fromAccount is null)
        {
            await transaction.RollbackAsync(cancellationToken);
            return Result.Failure<TransferExecutionResult>(DomainError.NotFound(
                "Accounts.SourceNotFound",
                "Source account was not found."));
        }

        var toAccount = lockedAccounts.FirstOrDefault(a => a.Id == request.ToAccountId);
        if (toAccount is null)
        {
            await transaction.RollbackAsync(cancellationToken);
            return Result.Failure<TransferExecutionResult>(DomainError.NotFound(
                "Accounts.DestinationNotFound",
                "Destination account was not found."));
        }

        if (fromAccount.Currency != toAccount.Currency ||
            !string.Equals(fromAccount.Currency.ToString(), request.ExpectedCurrency, StringComparison.OrdinalIgnoreCase))
        {
            await transaction.RollbackAsync(cancellationToken);
            return Result.Failure<TransferExecutionResult>(DomainError.Conflict(
                "Accounts.CurrencyMismatch",
                "Transfers require matching account currencies."));
        }

        var now = dateTimeProvider.UtcNow;
        var limit = await dbContext.AccountLimits
            .AsNoTracking()
            .FirstOrDefaultAsync(l => l.AccountId == fromAccount.Id, cancellationToken);

        if (limit is not null)
        {
            if (request.Amount > limit.SingleTransferLimit)
            {
                await transaction.RollbackAsync(cancellationToken);
                return Result.Failure<TransferExecutionResult>(DomainError.Conflict(
                    "Accounts.SingleTransferLimitExceeded",
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $"Transfer amount {request.Amount:F2} exceeds single transfer limit {limit.SingleTransferLimit:F2}.")));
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
                await transaction.RollbackAsync(cancellationToken);
                return Result.Failure<TransferExecutionResult>(DomainError.Conflict(
                    "Accounts.DailyTransferLimitExceeded",
                    string.Create(
                        CultureInfo.InvariantCulture,
                        $"Transfer exceeds daily transfer limit {limit.DailyTransferLimit:F2}.")));
            }
        }

        var debitResult = fromAccount.Debit(request.Amount);
        if (debitResult.IsFailure)
        {
            await transaction.RollbackAsync(cancellationToken);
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
                await transaction.RollbackAsync(cancellationToken);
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
            await transaction.RollbackAsync(cancellationToken);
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

        await dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return Result.Success(new TransferExecutionResult(
            fromAccount.Id,
            toAccount.Id,
            fromAccount.ClientId,
            toAccount.ClientId,
            fromAccount.Currency.ToString(),
            request.Amount,
            request.FeeAmount));
    }

    private void DetachTrackedAccounts()
    {
        foreach (var entry in dbContext.ChangeTracker.Entries<Account>().ToList())
        {
            entry.State = EntityState.Detached;
        }
    }
}
