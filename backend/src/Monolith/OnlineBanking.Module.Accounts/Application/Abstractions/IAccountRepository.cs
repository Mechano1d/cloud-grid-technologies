using OnlineBanking.Module.Accounts.Domain;
using OnlineBanking.Shared.Contracts;
using OnlineBanking.Shared.Results;

namespace OnlineBanking.Module.Accounts.Application.Abstractions;

public sealed record AccountHoldMutationResult(AccountHold Hold, Account Account);

public interface IAccountRepository
{
    Task<Account?> GetByIdAsNoTrackingAsync(Guid id, CancellationToken cancellationToken = default);
    Task<Account?> GetByIbanAsNoTrackingAsync(string normalizedIban, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<Account>> ListByClientIdAsync(Guid clientId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<Guid>> GetAccountIdsByClientIdAsync(Guid clientId, CancellationToken cancellationToken = default);
    Task<bool> ExistsByIbanAsync(string normalizedIban, CancellationToken cancellationToken = default);
    Task AddAsync(Account account, CancellationToken cancellationToken = default);
    Task SaveChangesAsync(CancellationToken cancellationToken = default);
    Task<Result<(Account Account, AccountStatus PreviousStatus)>> CloseAccountAtomicAsync(
        Guid accountId,
        Guid ownerClientId,
        DateTimeOffset closedAtUtc,
        CancellationToken cancellationToken = default);
    Task<Result<Account>> FreezeAccountAtomicAsync(
        Guid accountId,
        Guid actorClientId,
        bool isAdmin,
        string reason,
        CancellationToken cancellationToken = default);
    Task<Result<Account>> UnfreezeAccountAtomicAsync(
        Guid accountId,
        Guid actorClientId,
        bool isAdmin,
        CancellationToken cancellationToken = default);
    Task<Result<AccountHoldMutationResult>> PlaceHoldAtomicAsync(
        Guid accountId,
        decimal amount,
        string reason,
        DateTimeOffset createdAtUtc,
        DateTimeOffset? expiresAtUtc,
        CancellationToken cancellationToken = default);
    Task<Result<AccountHoldMutationResult>> CaptureHoldAtomicAsync(
        Guid accountId,
        Guid holdId,
        DateTimeOffset resolvedAtUtc,
        CancellationToken cancellationToken = default);
    Task<Result<AccountHoldMutationResult>> ReleaseHoldAtomicAsync(
        Guid accountId,
        Guid holdId,
        DateTimeOffset resolvedAtUtc,
        CancellationToken cancellationToken = default);
    Task<Result<TransferExecutionResult>> ExecuteAtomicTransferAsync(
        TransferExecutionRequest request,
        CancellationToken cancellationToken = default);
}

public interface IAccountLimitRepository
{
    Task<AccountLimit?> GetByAccountIdAsync(Guid accountId, CancellationToken cancellationToken = default);
    Task<AccountLimit?> GetByAccountIdAsNoTrackingAsync(Guid accountId, CancellationToken cancellationToken = default);
    Task AddAsync(AccountLimit limit, CancellationToken cancellationToken = default);
    Task SaveChangesAsync(CancellationToken cancellationToken = default);
    Task<bool> TrySaveChangesAsync(CancellationToken cancellationToken = default);
}

public interface IAccountHoldRepository
{
    Task<IReadOnlyList<AccountHold>> ListByAccountIdAsync(Guid accountId, CancellationToken cancellationToken = default);
}

public interface IBalanceEntryRepository
{
    Task<(IReadOnlyList<BalanceEntry> Items, int TotalCount)> ListPageByAccountIdAsync(
        Guid accountId,
        int page,
        int pageSize,
        CancellationToken cancellationToken = default);
    Task AddAsync(BalanceEntry entry, CancellationToken cancellationToken = default);
}
