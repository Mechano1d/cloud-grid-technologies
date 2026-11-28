using System.ComponentModel.DataAnnotations;

namespace OnlineBanking.Module.Accounts.Application.Dtos;

public sealed record OpenAccountRequest(
    string? Currency = "UAH",
    [Range(typeof(decimal), "0", "1000000000", ParseLimitsInInvariantCulture = true)] decimal InitialDeposit = 0m,
    string? AccountType = "Checking");

public sealed record AccountResponse(
    Guid Id,
    Guid ClientId,
    string Iban,
    string Currency,
    decimal Balance,
    decimal BlockedAmount,
    decimal AvailableBalance,
    string Status,
    DateTimeOffset OpenedAtUtc,
    string AccountType = "Checking",
    string? FrozenReason = null,
    DateTimeOffset? ClosedAtUtc = null);

public sealed record FreezeAccountRequest(
    [Required, MaxLength(500)] string Reason);

public sealed record AccountLimitResponse(
    Guid AccountId,
    decimal SingleTransferLimit,
    decimal DailyTransferLimit,
    decimal MaxAllowedSingleLimit,
    decimal MaxAllowedDailyLimit,
    DateTimeOffset UpdatedAtUtc);

public sealed record UpdateAccountLimitsRequest(
    [Range(typeof(decimal), "0.01", "10000000", ParseLimitsInInvariantCulture = true)] decimal SingleTransferLimit,
    [Range(typeof(decimal), "0.01", "10000000", ParseLimitsInInvariantCulture = true)] decimal DailyTransferLimit);

public sealed record PlaceHoldRequest(
    [Range(typeof(decimal), "0.01", "1000000000", ParseLimitsInInvariantCulture = true)] decimal Amount,
    [Required, MaxLength(250)] string Reason,
    DateTimeOffset? ExpiresAtUtc = null);

public sealed record AccountHoldResponse(
    Guid Id,
    Guid AccountId,
    decimal Amount,
    string Reason,
    string Status,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset? ExpiresAtUtc,
    DateTimeOffset? ResolvedAtUtc);

public sealed record BalanceEntryResponse(
    Guid Id,
    Guid AccountId,
    Guid? TransactionId,
    string EntryType,
    decimal Amount,
    decimal BalanceAfter,
    DateTimeOffset CreatedAtUtc);

public sealed record BalanceLedgerPageResponse(
    IReadOnlyList<BalanceEntryResponse> Items,
    int Page,
    int PageSize,
    int TotalCount);
