using OnlineBanking.Module.Accounts.Domain;

namespace OnlineBanking.UnitTests.Domain;

public sealed class AccountHoldAndLimitTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 28, 1, 0, 0, TimeSpan.Zero);
    private const string ValidIban = "UA213223130000026007233566001";

    [Fact]
    public void Holds_PlaceCaptureAndRelease_UpdateBlockedAndAvailableBalance()
    {
        var account = Account.Open(Guid.NewGuid(), ValidIban, Currency.UAH, 1000m, Now).Value;

        Assert.True(account.PlaceHold(300m).IsSuccess);
        Assert.Equal(1000m, account.Balance);
        Assert.Equal(300m, account.BlockedAmount);
        Assert.Equal(700m, account.AvailableBalance);

        Assert.Equal("Accounts.InsufficientFunds", account.Debit(800m).Error.Code);

        var hold = AccountHold.Create(account.Id, 300m, "Card pre-auth", Now).Value;
        Assert.True(hold.Capture(Now.AddMinutes(5)).IsSuccess);
        Assert.True(account.CaptureHold(300m).IsSuccess);
        Assert.Equal(700m, account.Balance);
        Assert.Equal(0m, account.BlockedAmount);
        Assert.Equal(HoldStatus.Captured, hold.Status);

        Assert.True(account.PlaceHold(200m).IsSuccess);
        Assert.True(account.ReleaseHold(200m).IsSuccess);
        Assert.Equal(700m, account.AvailableBalance);
    }

    [Fact]
    public void FreezeAndUnfreeze_BlocksDebitsUntilUnfrozen()
    {
        var account = Account.Open(Guid.NewGuid(), ValidIban, Currency.UAH, 500m, Now).Value;

        Assert.True(account.Freeze("Suspected compromise").IsSuccess);
        Assert.Equal(AccountStatus.Frozen, account.Status);
        Assert.Equal("Accounts.NotActive", account.Debit(50m).Error.Code);
        Assert.Equal("Accounts.NotActive", account.PlaceHold(50m).Error.Code);

        Assert.True(account.Unfreeze().IsSuccess);
        Assert.Equal(AccountStatus.Active, account.Status);
        Assert.Null(account.FrozenReason);
        Assert.True(account.Debit(50m).IsSuccess);
    }

    [Fact]
    public void AccountLimit_EnforcesKycCeilingsAndRangeValidation()
    {
        var limit = AccountLimit.CreateDefault(Guid.NewGuid(), false, Now);

        Assert.Equal(AccountLimit.DefaultUnverifiedSingleLimit, limit.SingleTransferLimit);
        Assert.Equal(
            "Accounts.InvalidLimitRange",
            limit.Update(40_000m, 20_000m, false, Now).Error.Code);
        Assert.Equal(
            "Accounts.LimitExceedsKycCeiling",
            limit.Update(60_000m, 100_000m, false, Now).Error.Code);

        Assert.True(limit.Update(120_000m, 300_000m, true, Now.AddMinutes(1)).IsSuccess);
        Assert.Equal(120_000m, limit.SingleTransferLimit);
        Assert.Equal(300_000m, limit.DailyTransferLimit);
    }

    [Fact]
    public void AdminFreeze_CannotBeUnfrozenByClient_ButCanBeUnfrozenByAdmin()
    {
        var account = Account.Open(Guid.NewGuid(), ValidIban, Currency.UAH, 500m, Now).Value;

        Assert.True(account.Freeze("AML hold", frozenByAdmin: true).IsSuccess);
        Assert.True(account.FrozenByAdmin);

        var clientAttempt = account.Unfreeze(isAdmin: false);
        Assert.True(clientAttempt.IsFailure);
        Assert.Equal("Accounts.AdminFreezeRequired", clientAttempt.Error.Code);
        Assert.Equal(AccountStatus.Frozen, account.Status);

        var adminAttempt = account.Unfreeze(isAdmin: true);
        Assert.True(adminAttempt.IsSuccess);
        Assert.Equal(AccountStatus.Active, account.Status);
        Assert.False(account.FrozenByAdmin);
    }

    [Fact]
    public void AccountHold_CaptureWhenExpired_FailsAndCanBeMarkedExpired()
    {
        var hold = AccountHold.Create(Guid.NewGuid(), 100m, "Pending auth", Now, Now.AddMinutes(10)).Value;

        var expiredCapture = hold.Capture(Now.AddMinutes(15));
        Assert.True(expiredCapture.IsFailure);
        Assert.Equal("Accounts.HoldExpired", expiredCapture.Error.Code);
        Assert.Equal(HoldStatus.Active, hold.Status);

        var expireResult = hold.Expire(Now.AddMinutes(15));
        Assert.True(expireResult.IsSuccess);
        Assert.Equal(HoldStatus.Expired, hold.Status);
    }
}
