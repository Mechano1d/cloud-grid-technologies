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

public sealed partial class AccountHoldsService(
    IAccountRepository accountRepository,
    IAccountHoldRepository holdRepository,
    IClientsApi clientsApi,
    IIntegrationEventOutbox outbox,
    IUnitOfWork unitOfWork,
    ICorrelationContext correlationContext,
    ICurrentUser currentUser,
    IDateTimeProvider dateTimeProvider,
    ILogger<AccountHoldsService> logger)
{
    public async Task<Result<IReadOnlyList<AccountHoldResponse>>> ListHoldsAsync(
        Guid accountId,
        CancellationToken cancellationToken = default)
    {
        if (!currentUser.TryGetClientId(out var clientId))
        {
            return Result.Failure<IReadOnlyList<AccountHoldResponse>>(DomainError.Unauthorized(
                "Auth.Unauthenticated",
                "Authentication is required."));
        }

        var account = await accountRepository.GetByIdAsNoTrackingAsync(accountId, cancellationToken);
        if (account is null)
        {
            return Result.Failure<IReadOnlyList<AccountHoldResponse>>(DomainError.NotFound(
                "Accounts.NotFound",
                "Account was not found."));
        }

        if (!currentUser.IsAdmin && account.ClientId != clientId)
        {
            return Result.Failure<IReadOnlyList<AccountHoldResponse>>(DomainError.Forbidden(
                "Accounts.Forbidden",
                "You do not have access to this account's holds."));
        }

        var holds = await holdRepository.ListByAccountIdAsync(accountId, cancellationToken);
        IReadOnlyList<AccountHoldResponse> response = holds.Select(MapToResponse).ToList();
        return Result.Success(response);
    }

    public async Task<Result<AccountHoldResponse>> PlaceHoldAsync(
        Guid accountId,
        PlaceHoldRequest request,
        CancellationToken cancellationToken = default)
    {
        if (!currentUser.TryGetClientId(out var actorClientId))
        {
            return Result.Failure<AccountHoldResponse>(DomainError.Unauthorized(
                "Auth.Unauthenticated",
                "Authentication is required."));
        }

        if (!await clientsApi.IsActiveClientAsync(actorClientId, cancellationToken))
        {
            return Result.Failure<AccountHoldResponse>(DomainError.Forbidden(
                "Clients.Inactive",
                "Actor client account is not active."));
        }

        var now = dateTimeProvider.UtcNow;
        await using var tx = await unitOfWork.BeginTransactionAsync(cancellationToken);

        var result = await accountRepository.PlaceHoldAtomicAsync(
            accountId,
            request.Amount,
            request.Reason,
            now,
            request.ExpiresAtUtc,
            cancellationToken);

        if (result.IsFailure)
        {
            await tx.RollbackAsync(cancellationToken);
            return Result.Failure<AccountHoldResponse>(result.Error);
        }

        var (hold, account) = result.Value;
        await outbox.EnqueueAsync(
            new AccountHoldChangedEvent(
                Guid.NewGuid(),
                now,
                correlationContext.CorrelationId,
                hold.Id,
                account.Id,
                account.ClientId,
                "Placed",
                hold.Amount,
                account.Currency.ToString(),
                hold.Reason),
            cancellationToken);
        await accountRepository.SaveChangesAsync(cancellationToken);
        await tx.CommitAsync(cancellationToken);

        LogHoldChanged(logger, hold.Id, account.Id, "Placed", hold.Amount);
        return Result.Success(MapToResponse(hold));
    }

    public async Task<Result<AccountHoldResponse>> CaptureHoldAsync(
        Guid accountId,
        Guid holdId,
        CancellationToken cancellationToken = default)
    {
        if (!currentUser.TryGetClientId(out var actorClientId))
        {
            return Result.Failure<AccountHoldResponse>(DomainError.Unauthorized(
                "Auth.Unauthenticated",
                "Authentication is required."));
        }

        if (!await clientsApi.IsActiveClientAsync(actorClientId, cancellationToken))
        {
            return Result.Failure<AccountHoldResponse>(DomainError.Forbidden(
                "Clients.Inactive",
                "Actor client account is not active."));
        }

        var now = dateTimeProvider.UtcNow;
        await using var tx = await unitOfWork.BeginTransactionAsync(cancellationToken);

        var result = await accountRepository.CaptureHoldAtomicAsync(accountId, holdId, now, cancellationToken);
        if (result.IsFailure)
        {
            await tx.RollbackAsync(cancellationToken);
            return Result.Failure<AccountHoldResponse>(result.Error);
        }

        var (hold, account) = result.Value;
        await outbox.EnqueueAsync(
            new AccountHoldChangedEvent(
                Guid.NewGuid(),
                now,
                correlationContext.CorrelationId,
                hold.Id,
                account.Id,
                account.ClientId,
                "Captured",
                hold.Amount,
                account.Currency.ToString(),
                hold.Reason),
            cancellationToken);
        await accountRepository.SaveChangesAsync(cancellationToken);
        await tx.CommitAsync(cancellationToken);

        LogHoldChanged(logger, hold.Id, account.Id, "Captured", hold.Amount);
        return Result.Success(MapToResponse(hold));
    }

    public async Task<Result<AccountHoldResponse>> ReleaseHoldAsync(
        Guid accountId,
        Guid holdId,
        CancellationToken cancellationToken = default)
    {
        if (!currentUser.TryGetClientId(out var actorClientId))
        {
            return Result.Failure<AccountHoldResponse>(DomainError.Unauthorized(
                "Auth.Unauthenticated",
                "Authentication is required."));
        }

        if (!await clientsApi.IsActiveClientAsync(actorClientId, cancellationToken))
        {
            return Result.Failure<AccountHoldResponse>(DomainError.Forbidden(
                "Clients.Inactive",
                "Actor client account is not active."));
        }

        var now = dateTimeProvider.UtcNow;
        await using var tx = await unitOfWork.BeginTransactionAsync(cancellationToken);

        var result = await accountRepository.ReleaseHoldAtomicAsync(accountId, holdId, now, cancellationToken);
        if (result.IsFailure)
        {
            await tx.RollbackAsync(cancellationToken);
            return Result.Failure<AccountHoldResponse>(result.Error);
        }

        var (hold, account) = result.Value;
        await outbox.EnqueueAsync(
            new AccountHoldChangedEvent(
                Guid.NewGuid(),
                now,
                correlationContext.CorrelationId,
                hold.Id,
                account.Id,
                account.ClientId,
                "Released",
                hold.Amount,
                account.Currency.ToString(),
                hold.Reason),
            cancellationToken);
        await accountRepository.SaveChangesAsync(cancellationToken);
        await tx.CommitAsync(cancellationToken);

        LogHoldChanged(logger, hold.Id, account.Id, "Released", hold.Amount);
        return Result.Success(MapToResponse(hold));
    }

    private static AccountHoldResponse MapToResponse(AccountHold hold) =>
        new(
            hold.Id,
            hold.AccountId,
            hold.Amount,
            hold.Reason,
            hold.Status.ToString(),
            hold.CreatedAtUtc,
            hold.ExpiresAtUtc,
            hold.ResolvedAtUtc);

    [LoggerMessage(
        EventId = 3005,
        Level = LogLevel.Information,
        Message = "Account hold {HoldId} on account {AccountId} {Action} for {Amount}")]
    private static partial void LogHoldChanged(
        ILogger logger,
        Guid holdId,
        Guid accountId,
        string action,
        decimal amount);
}
