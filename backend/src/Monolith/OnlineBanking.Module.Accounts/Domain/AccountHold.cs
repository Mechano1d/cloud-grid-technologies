using OnlineBanking.Shared.Results;
using OnlineBanking.Shared.Validation;

namespace OnlineBanking.Module.Accounts.Domain;

public sealed class AccountHold
{
    private AccountHold()
    {
    }

    private AccountHold(
        Guid id,
        Guid accountId,
        decimal amount,
        string reason,
        DateTimeOffset createdAtUtc,
        DateTimeOffset? expiresAtUtc)
    {
        Id = id;
        AccountId = accountId;
        Amount = amount;
        Reason = reason;
        Status = HoldStatus.Active;
        CreatedAtUtc = createdAtUtc;
        ExpiresAtUtc = expiresAtUtc;
    }

    public Guid Id { get; private set; }
    public Guid AccountId { get; private set; }
    public decimal Amount { get; private set; }
    public string Reason { get; private set; } = string.Empty;
    public HoldStatus Status { get; private set; }
    public DateTimeOffset CreatedAtUtc { get; private set; }
    public DateTimeOffset? ExpiresAtUtc { get; private set; }
    public DateTimeOffset? ResolvedAtUtc { get; private set; }

    public static Result<AccountHold> Create(
        Guid accountId,
        decimal amount,
        string reason,
        DateTimeOffset createdAtUtc,
        DateTimeOffset? expiresAtUtc = null,
        Guid? id = null)
    {
        if (accountId == Guid.Empty)
        {
            return Result.Failure<AccountHold>(DomainError.Validation(
                "Accounts.InvalidAccountId",
                "Account ID is required."));
        }

        if (!MoneyValidation.IsValidPositiveAmount(amount))
        {
            return Result.Failure<AccountHold>(DomainError.Validation(
                "Accounts.InvalidAmount",
                "Hold amount must be greater than zero with at most 2 decimal places."));
        }

        var trimmedReason = reason?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(trimmedReason) || trimmedReason.Length > 250)
        {
            return Result.Failure<AccountHold>(DomainError.Validation(
                "Accounts.InvalidHoldReason",
                "Hold reason must be between 1 and 250 characters."));
        }

        if (expiresAtUtc.HasValue && expiresAtUtc.Value <= createdAtUtc)
        {
            return Result.Failure<AccountHold>(DomainError.Validation(
                "Accounts.InvalidHoldExpiry",
                "Hold expiration must be in the future."));
        }

        return Result.Success(new AccountHold(
            id ?? Guid.NewGuid(),
            accountId,
            amount,
            trimmedReason,
            createdAtUtc,
            expiresAtUtc));
    }

    public Result Capture(DateTimeOffset resolvedAtUtc)
    {
        if (Status != HoldStatus.Active)
        {
            return Result.Failure(DomainError.Conflict(
                "Accounts.HoldNotActive",
                "Only active holds can be captured."));
        }

        if (ExpiresAtUtc.HasValue && resolvedAtUtc >= ExpiresAtUtc.Value)
        {
            return Result.Failure(DomainError.Conflict(
                "Accounts.HoldExpired",
                "Expired holds cannot be captured."));
        }

        Status = HoldStatus.Captured;
        ResolvedAtUtc = resolvedAtUtc;
        return Result.Success();
    }

    public Result Release(DateTimeOffset resolvedAtUtc)
    {
        if (Status != HoldStatus.Active)
        {
            return Result.Failure(DomainError.Conflict(
                "Accounts.HoldNotActive",
                "Only active holds can be released."));
        }

        Status = HoldStatus.Released;
        ResolvedAtUtc = resolvedAtUtc;
        return Result.Success();
    }

    public Result Expire(DateTimeOffset resolvedAtUtc)
    {
        if (Status != HoldStatus.Active)
        {
            return Result.Failure(DomainError.Conflict(
                "Accounts.HoldNotActive",
                "Only active holds can expire."));
        }

        Status = HoldStatus.Expired;
        ResolvedAtUtc = resolvedAtUtc;
        return Result.Success();
    }
}
