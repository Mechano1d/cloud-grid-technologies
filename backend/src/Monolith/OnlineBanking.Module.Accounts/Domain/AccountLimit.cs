using System.Globalization;
using OnlineBanking.Shared.Results;
using OnlineBanking.Shared.Validation;

namespace OnlineBanking.Module.Accounts.Domain;

public sealed class AccountLimit
{
    public const decimal DefaultUnverifiedSingleLimit = 20_000m;
    public const decimal DefaultUnverifiedDailyLimit = 50_000m;
    public const decimal DefaultVerifiedSingleLimit = 100_000m;
    public const decimal DefaultVerifiedDailyLimit = 300_000m;

    public const decimal MaxUnverifiedSingleCeiling = 50_000m;
    public const decimal MaxUnverifiedDailyCeiling = 150_000m;
    public const decimal MaxVerifiedSingleCeiling = 500_000m;
    public const decimal MaxVerifiedDailyCeiling = 1_500_000m;

    private AccountLimit()
    {
    }

    private AccountLimit(
        Guid id,
        Guid accountId,
        decimal singleTransferLimit,
        decimal dailyTransferLimit,
        DateTimeOffset updatedAtUtc)
    {
        Id = id;
        AccountId = accountId;
        SingleTransferLimit = singleTransferLimit;
        DailyTransferLimit = dailyTransferLimit;
        UpdatedAtUtc = updatedAtUtc;
    }

    public Guid Id { get; private set; }
    public Guid AccountId { get; private set; }
    public decimal SingleTransferLimit { get; private set; }
    public decimal DailyTransferLimit { get; private set; }
    public DateTimeOffset UpdatedAtUtc { get; private set; }

    public static (decimal MaxSingle, decimal MaxDaily) GetCeilings(bool isKycVerified) =>
        isKycVerified
            ? (MaxVerifiedSingleCeiling, MaxVerifiedDailyCeiling)
            : (MaxUnverifiedSingleCeiling, MaxUnverifiedDailyCeiling);

    public static AccountLimit CreateDefault(
        Guid accountId,
        bool isKycVerified,
        DateTimeOffset updatedAtUtc,
        Guid? id = null)
    {
        var (single, daily) = isKycVerified
            ? (DefaultVerifiedSingleLimit, DefaultVerifiedDailyLimit)
            : (DefaultUnverifiedSingleLimit, DefaultUnverifiedDailyLimit);

        return new AccountLimit(id ?? Guid.NewGuid(), accountId, single, daily, updatedAtUtc);
    }

    public Result Update(
        decimal singleTransferLimit,
        decimal dailyTransferLimit,
        bool isKycVerified,
        DateTimeOffset updatedAtUtc)
    {
        if (!MoneyValidation.IsValidPositiveAmount(singleTransferLimit) ||
            !MoneyValidation.IsValidPositiveAmount(dailyTransferLimit))
        {
            return Result.Failure(DomainError.Validation(
                "Accounts.InvalidLimitAmount",
                "Transfer limits must be positive with at most 2 decimal places."));
        }

        if (singleTransferLimit > dailyTransferLimit)
        {
            return Result.Failure(DomainError.Validation(
                "Accounts.InvalidLimitRange",
                "Single transfer limit cannot exceed daily transfer limit."));
        }

        var (maxSingle, maxDaily) = GetCeilings(isKycVerified);
        if (singleTransferLimit > maxSingle || dailyTransferLimit > maxDaily)
        {
            return Result.Failure(DomainError.Conflict(
                "Accounts.LimitExceedsKycCeiling",
                string.Create(
                    CultureInfo.InvariantCulture,
                    $"Requested limits exceed allowed ceiling ({maxSingle:F2} single / {maxDaily:F2} daily).")));
        }

        SingleTransferLimit = singleTransferLimit;
        DailyTransferLimit = dailyTransferLimit;
        UpdatedAtUtc = updatedAtUtc;
        return Result.Success();
    }
}
