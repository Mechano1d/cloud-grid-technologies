using Microsoft.Extensions.Logging;
using OnlineBanking.Infrastructure.Auth;
using OnlineBanking.Module.Accounts.Application.Abstractions;
using OnlineBanking.Module.Accounts.Application.Dtos;
using OnlineBanking.Module.Accounts.Domain;
using OnlineBanking.Shared.Contracts;
using OnlineBanking.Shared.Events;
using OnlineBanking.Shared.Results;
using OnlineBanking.Shared.Time;

namespace OnlineBanking.Module.Accounts.Application.Services;

public sealed partial class AccountsService(
    IAccountRepository accountRepository,
    IAccountLimitRepository limitRepository,
    IBalanceEntryRepository balanceEntryRepository,
    IClientsApi clientsApi,
    IIntegrationEventOutbox outbox,
    IUnitOfWork unitOfWork,
    ICorrelationContext correlationContext,
    ICurrentUser currentUser,
    IDateTimeProvider dateTimeProvider,
    ILogger<AccountsService> logger)
{
    public async Task<Result<IReadOnlyList<AccountResponse>>> ListMyAccountsAsync(
        CancellationToken cancellationToken = default)
    {
        if (!currentUser.TryGetClientId(out var clientId))
        {
            return Result.Failure<IReadOnlyList<AccountResponse>>(DomainError.Unauthorized(
                "Auth.Unauthenticated",
                "Authentication is required."));
        }

        var accounts = await accountRepository.ListByClientIdAsync(clientId, cancellationToken);
        IReadOnlyList<AccountResponse> response = accounts.Select(MapToResponse).ToList();
        return Result.Success(response);
    }

    public async Task<Result<AccountResponse>> OpenAccountAsync(
        OpenAccountRequest request,
        CancellationToken cancellationToken = default)
    {
        if (!currentUser.TryGetClientId(out var clientId))
        {
            return Result.Failure<AccountResponse>(DomainError.Unauthorized(
                "Auth.Unauthenticated",
                "Authentication is required."));
        }

        var clientStatus = await clientsApi.GetClientStatusAsync(clientId, cancellationToken);
        if (clientStatus is not { IsActive: true })
        {
            return Result.Failure<AccountResponse>(DomainError.Forbidden(
                "Clients.Inactive",
                "Client account is not active."));
        }

        var currencyText = string.IsNullOrWhiteSpace(request.Currency)
            ? nameof(Currency.UAH)
            : request.Currency.Trim().ToUpperInvariant();

        Currency? parsedCurrency = currencyText switch
        {
            nameof(Currency.UAH) => Currency.UAH,
            nameof(Currency.USD) => Currency.USD,
            nameof(Currency.EUR) => Currency.EUR,
            _ => null
        };

        if (parsedCurrency is not { } currency)
        {
            return Result.Failure<AccountResponse>(DomainError.Validation(
                "Accounts.InvalidCurrency",
                "Currency must be one of: UAH, USD, EUR."));
        }

        var accountTypeText = string.IsNullOrWhiteSpace(request.AccountType)
            ? nameof(AccountType.Checking)
            : request.AccountType.Trim().ToUpperInvariant();

        AccountType? parsedAccountType = accountTypeText switch
        {
            "CHECKING" => AccountType.Checking,
            "SAVINGS" => AccountType.Savings,
            _ => null
        };

        if (parsedAccountType is not { } accountType)
        {
            return Result.Failure<AccountResponse>(DomainError.Validation(
                "Accounts.InvalidAccountType",
                "Account type must be Checking or Savings."));
        }

        var now = dateTimeProvider.UtcNow;
        var iban = await GenerateUniqueIbanAsync(cancellationToken);
        var accountResult = Account.Open(
            clientId,
            iban,
            currency,
            request.InitialDeposit,
            now,
            accountType: accountType);

        if (accountResult.IsFailure)
        {
            return Result.Failure<AccountResponse>(accountResult.Error);
        }

        var account = accountResult.Value;
        var defaultLimit = AccountLimit.CreateDefault(account.Id, clientStatus.IsKycVerified, now);

        await accountRepository.AddAsync(account, cancellationToken);
        await limitRepository.AddAsync(defaultLimit, cancellationToken);

        if (request.InitialDeposit > 0m)
        {
            var initialEntry = BalanceEntry.Record(
                account.Id,
                null,
                BalanceEntryType.InitialDeposit,
                request.InitialDeposit,
                account.Balance,
                now);
            await balanceEntryRepository.AddAsync(initialEntry, cancellationToken);
        }

        await accountRepository.SaveChangesAsync(cancellationToken);

        LogAccountOpened(logger, account.Id, clientId, account.Currency);
        return Result.Success(MapToResponse(account));
    }

    public async Task<Result<AccountResponse>> GetByIdAsync(
        Guid accountId,
        CancellationToken cancellationToken = default)
    {
        if (!currentUser.TryGetClientId(out var clientId))
        {
            return Result.Failure<AccountResponse>(DomainError.Unauthorized(
                "Auth.Unauthenticated",
                "Authentication is required."));
        }

        var account = await accountRepository.GetByIdAsNoTrackingAsync(accountId, cancellationToken);
        if (account is null)
        {
            return Result.Failure<AccountResponse>(DomainError.NotFound(
                "Accounts.NotFound",
                "Account was not found."));
        }

        if (!currentUser.IsAdmin && account.ClientId != clientId)
        {
            return Result.Failure<AccountResponse>(DomainError.Forbidden(
                "Accounts.Forbidden",
                "You do not have access to this account."));
        }

        return Result.Success(MapToResponse(account));
    }

    public async Task<Result<AccountResponse>> CloseAccountAsync(
        Guid accountId,
        CancellationToken cancellationToken = default)
    {
        if (!currentUser.TryGetClientId(out var clientId))
        {
            return Result.Failure<AccountResponse>(DomainError.Unauthorized(
                "Auth.Unauthenticated",
                "Authentication is required."));
        }

        if (!await clientsApi.IsActiveClientAsync(clientId, cancellationToken))
        {
            return Result.Failure<AccountResponse>(DomainError.Forbidden(
                "Clients.Inactive",
                "Client account is not active."));
        }

        var now = dateTimeProvider.UtcNow;
        await using var tx = await unitOfWork.BeginTransactionAsync(cancellationToken);

        var closeResult = await accountRepository.CloseAccountAtomicAsync(accountId, clientId, now, cancellationToken);
        if (closeResult.IsFailure)
        {
            await tx.RollbackAsync(cancellationToken);
            return Result.Failure<AccountResponse>(closeResult.Error);
        }

        var (closedAccount, previousStatus) = closeResult.Value;
        await outbox.EnqueueAsync(
            new AccountStatusChangedEvent(
                Guid.NewGuid(),
                now,
                correlationContext.CorrelationId,
                closedAccount.Id,
                closedAccount.ClientId,
                closedAccount.Iban,
                previousStatus.ToString(),
                closedAccount.Status.ToString(),
                "Account closed by owner"),
            cancellationToken);
        await accountRepository.SaveChangesAsync(cancellationToken);
        await tx.CommitAsync(cancellationToken);

        LogAccountClosed(logger, accountId, clientId);
        return Result.Success(MapToResponse(closedAccount));
    }

    public async Task<Result<AccountResponse>> FreezeAccountAsync(
        Guid accountId,
        FreezeAccountRequest request,
        CancellationToken cancellationToken = default)
    {
        if (!currentUser.TryGetClientId(out var actorClientId))
        {
            return Result.Failure<AccountResponse>(DomainError.Unauthorized(
                "Auth.Unauthenticated",
                "Authentication is required."));
        }

        if (!await clientsApi.IsActiveClientAsync(actorClientId, cancellationToken))
        {
            return Result.Failure<AccountResponse>(DomainError.Forbidden(
                "Clients.Inactive",
                "Client account is not active."));
        }

        await using var tx = await unitOfWork.BeginTransactionAsync(cancellationToken);

        var freezeResult = await accountRepository.FreezeAccountAtomicAsync(
            accountId,
            actorClientId,
            currentUser.IsAdmin,
            request.Reason,
            cancellationToken);

        if (freezeResult.IsFailure)
        {
            await tx.RollbackAsync(cancellationToken);
            return Result.Failure<AccountResponse>(freezeResult.Error);
        }

        var frozenAccount = freezeResult.Value;
        await outbox.EnqueueAsync(
            new AccountStatusChangedEvent(
                Guid.NewGuid(),
                dateTimeProvider.UtcNow,
                correlationContext.CorrelationId,
                frozenAccount.Id,
                frozenAccount.ClientId,
                frozenAccount.Iban,
                nameof(AccountStatus.Active),
                frozenAccount.Status.ToString(),
                frozenAccount.FrozenReason),
            cancellationToken);
        await accountRepository.SaveChangesAsync(cancellationToken);
        await tx.CommitAsync(cancellationToken);

        LogAccountFrozen(logger, accountId, actorClientId);
        return Result.Success(MapToResponse(frozenAccount));
    }

    public async Task<Result<AccountResponse>> UnfreezeAccountAsync(
        Guid accountId,
        CancellationToken cancellationToken = default)
    {
        if (!currentUser.TryGetClientId(out var actorClientId))
        {
            return Result.Failure<AccountResponse>(DomainError.Unauthorized(
                "Auth.Unauthenticated",
                "Authentication is required."));
        }

        if (!await clientsApi.IsActiveClientAsync(actorClientId, cancellationToken))
        {
            return Result.Failure<AccountResponse>(DomainError.Forbidden(
                "Clients.Inactive",
                "Client account is not active."));
        }

        await using var tx = await unitOfWork.BeginTransactionAsync(cancellationToken);

        var unfreezeResult = await accountRepository.UnfreezeAccountAtomicAsync(
            accountId,
            actorClientId,
            currentUser.IsAdmin,
            cancellationToken);

        if (unfreezeResult.IsFailure)
        {
            await tx.RollbackAsync(cancellationToken);
            return Result.Failure<AccountResponse>(unfreezeResult.Error);
        }

        var account = unfreezeResult.Value;
        await outbox.EnqueueAsync(
            new AccountStatusChangedEvent(
                Guid.NewGuid(),
                dateTimeProvider.UtcNow,
                correlationContext.CorrelationId,
                account.Id,
                account.ClientId,
                account.Iban,
                nameof(AccountStatus.Frozen),
                account.Status.ToString(),
                "Account unfrozen"),
            cancellationToken);
        await accountRepository.SaveChangesAsync(cancellationToken);
        await tx.CommitAsync(cancellationToken);

        LogAccountUnfrozen(logger, accountId, actorClientId);
        return Result.Success(MapToResponse(account));
    }

    public async Task<Result<AccountLimitResponse>> GetLimitsAsync(
        Guid accountId,
        CancellationToken cancellationToken = default)
    {
        if (!currentUser.TryGetClientId(out var clientId))
        {
            return Result.Failure<AccountLimitResponse>(DomainError.Unauthorized(
                "Auth.Unauthenticated",
                "Authentication is required."));
        }

        var account = await accountRepository.GetByIdAsNoTrackingAsync(accountId, cancellationToken);
        if (account is null)
        {
            return Result.Failure<AccountLimitResponse>(DomainError.NotFound(
                "Accounts.NotFound",
                "Account was not found."));
        }

        if (!currentUser.IsAdmin && account.ClientId != clientId)
        {
            return Result.Failure<AccountLimitResponse>(DomainError.Forbidden(
                "Accounts.Forbidden",
                "You do not have access to this account."));
        }

        var ownerStatus = await clientsApi.GetClientStatusAsync(account.ClientId, cancellationToken);
        var isKycVerified = ownerStatus?.IsKycVerified == true;
        var limit = await limitRepository.GetByAccountIdAsNoTrackingAsync(accountId, cancellationToken)
            ?? AccountLimit.CreateDefault(accountId, isKycVerified, account.OpenedAtUtc);

        return Result.Success(MapLimitResponse(limit, isKycVerified));
    }

    public async Task<Result<AccountLimitResponse>> UpdateLimitsAsync(
        Guid accountId,
        UpdateAccountLimitsRequest request,
        CancellationToken cancellationToken = default)
    {
        if (!currentUser.TryGetClientId(out var actorClientId))
        {
            return Result.Failure<AccountLimitResponse>(DomainError.Unauthorized(
                "Auth.Unauthenticated",
                "Authentication is required."));
        }

        var actorStatus = await clientsApi.GetClientStatusAsync(actorClientId, cancellationToken);
        if (actorStatus is not { IsActive: true })
        {
            return Result.Failure<AccountLimitResponse>(DomainError.Forbidden(
                "Clients.Inactive",
                "Client account is not active."));
        }

        var account = await accountRepository.GetByIdAsNoTrackingAsync(accountId, cancellationToken);
        if (account is null)
        {
            return Result.Failure<AccountLimitResponse>(DomainError.NotFound(
                "Accounts.NotFound",
                "Account was not found."));
        }

        if (!currentUser.IsAdmin && account.ClientId != actorClientId)
        {
            return Result.Failure<AccountLimitResponse>(DomainError.Forbidden(
                "Accounts.Forbidden",
                "You do not own this account."));
        }

        if (account.Status == AccountStatus.Closed)
        {
            return Result.Failure<AccountLimitResponse>(DomainError.Conflict(
                "Accounts.AlreadyClosed",
                "Cannot update limits for a closed account."));
        }

        var ownerStatus = account.ClientId == actorClientId
            ? actorStatus
            : await clientsApi.GetClientStatusAsync(account.ClientId, cancellationToken);
        var isKycVerified = ownerStatus?.IsKycVerified == true;
        var now = dateTimeProvider.UtcNow;

        var limit = await limitRepository.GetByAccountIdAsync(accountId, cancellationToken);
        var isNew = limit is null;
        limit ??= AccountLimit.CreateDefault(accountId, isKycVerified, now);

        var updateResult = limit.Update(
            request.SingleTransferLimit,
            request.DailyTransferLimit,
            isKycVerified,
            now);

        if (updateResult.IsFailure)
        {
            return Result.Failure<AccountLimitResponse>(updateResult.Error);
        }

        if (isNew)
        {
            await limitRepository.AddAsync(limit, cancellationToken);
            if (!await limitRepository.TrySaveChangesAsync(cancellationToken))
            {
                limit = await limitRepository.GetByAccountIdAsync(accountId, cancellationToken);
                if (limit is null)
                {
                    return Result.Failure<AccountLimitResponse>(DomainError.Conflict(
                        "Accounts.LimitConflict",
                        "Unable to update account limits due to concurrent update."));
                }

                var retryResult = limit.Update(
                    request.SingleTransferLimit,
                    request.DailyTransferLimit,
                    isKycVerified,
                    now);

                if (retryResult.IsFailure)
                {
                    return Result.Failure<AccountLimitResponse>(retryResult.Error);
                }

                await limitRepository.SaveChangesAsync(cancellationToken);
            }
        }
        else
        {
            await limitRepository.SaveChangesAsync(cancellationToken);
        }

        return Result.Success(MapLimitResponse(limit, isKycVerified));
    }

    public async Task<Result<BalanceLedgerPageResponse>> GetLedgerAsync(
        Guid accountId,
        int page,
        int pageSize,
        CancellationToken cancellationToken = default)
    {
        if (!currentUser.TryGetClientId(out var clientId))
        {
            return Result.Failure<BalanceLedgerPageResponse>(DomainError.Unauthorized(
                "Auth.Unauthenticated",
                "Authentication is required."));
        }

        if (page < 1)
        {
            return Result.Failure<BalanceLedgerPageResponse>(DomainError.Validation(
                "Accounts.InvalidPage",
                "Page must be at least 1."));
        }

        if (pageSize is < 1 or > 100)
        {
            return Result.Failure<BalanceLedgerPageResponse>(DomainError.Validation(
                "Accounts.InvalidPageSize",
                "Page size must be between 1 and 100."));
        }

        if ((long)(page - 1) * pageSize > int.MaxValue)
        {
            return Result.Failure<BalanceLedgerPageResponse>(DomainError.Validation(
                "Accounts.PageOverflow",
                "Requested page exceeds maximum pagination range."));
        }

        var account = await accountRepository.GetByIdAsNoTrackingAsync(accountId, cancellationToken);
        if (account is null)
        {
            return Result.Failure<BalanceLedgerPageResponse>(DomainError.NotFound(
                "Accounts.NotFound",
                "Account was not found."));
        }

        if (!currentUser.IsAdmin && account.ClientId != clientId)
        {
            return Result.Failure<BalanceLedgerPageResponse>(DomainError.Forbidden(
                "Accounts.Forbidden",
                "You do not have access to this account's ledger."));
        }

        var (items, totalCount) = await balanceEntryRepository.ListPageByAccountIdAsync(
            accountId,
            page,
            pageSize,
            cancellationToken);

        return Result.Success(new BalanceLedgerPageResponse(
            items.Select(e => new BalanceEntryResponse(
                e.Id,
                e.AccountId,
                e.TransactionId,
                e.EntryType.ToString(),
                e.Amount,
                e.BalanceAfter,
                e.CreatedAtUtc)).ToList(),
            page,
            pageSize,
            totalCount));
    }

    private async Task<string> GenerateUniqueIbanAsync(CancellationToken cancellationToken)
    {
        for (var attempt = 0; attempt < 5; attempt++)
        {
            var candidate = IbanGenerator.Generate();
            if (!await accountRepository.ExistsByIbanAsync(candidate, cancellationToken))
            {
                return candidate;
            }
        }

        throw new InvalidOperationException("Failed to generate a unique IBAN after 5 attempts.");
    }

    private static AccountResponse MapToResponse(Account account) =>
        new(
            account.Id,
            account.ClientId,
            account.Iban,
            account.Currency.ToString(),
            account.Balance,
            account.BlockedAmount,
            account.AvailableBalance,
            account.Status.ToString(),
            account.OpenedAtUtc,
            account.AccountType.ToString(),
            account.FrozenReason,
            account.ClosedAtUtc);

    private static AccountLimitResponse MapLimitResponse(AccountLimit limit, bool isKycVerified)
    {
        var (maxSingle, maxDaily) = AccountLimit.GetCeilings(isKycVerified);
        return new AccountLimitResponse(
            limit.AccountId,
            limit.SingleTransferLimit,
            limit.DailyTransferLimit,
            maxSingle,
            maxDaily,
            limit.UpdatedAtUtc);
    }

    [LoggerMessage(
        EventId = 3001,
        Level = LogLevel.Information,
        Message = "Account {AccountId} opened for client {ClientId} in {Currency}")]
    private static partial void LogAccountOpened(ILogger logger, Guid accountId, Guid clientId, Currency currency);

    [LoggerMessage(
        EventId = 3002,
        Level = LogLevel.Information,
        Message = "Account {AccountId} closed by client {ClientId}")]
    private static partial void LogAccountClosed(ILogger logger, Guid accountId, Guid clientId);

    [LoggerMessage(
        EventId = 3003,
        Level = LogLevel.Information,
        Message = "Account {AccountId} frozen by actor {ActorClientId}")]
    private static partial void LogAccountFrozen(ILogger logger, Guid accountId, Guid actorClientId);

    [LoggerMessage(
        EventId = 3004,
        Level = LogLevel.Information,
        Message = "Account {AccountId} unfrozen by actor {ActorClientId}")]
    private static partial void LogAccountUnfrozen(ILogger logger, Guid accountId, Guid actorClientId);
}
