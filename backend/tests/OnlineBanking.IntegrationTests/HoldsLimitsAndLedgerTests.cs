using System.Net;
using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using OnlineBanking.IntegrationTests.Infrastructure;
using OnlineBanking.Module.Accounts.Domain;
using OnlineBanking.Persistence;
using OnlineBanking.Shared.Time;

namespace OnlineBanking.IntegrationTests;

[Collection(BankingApiSuite.Name)]
public sealed class HoldsLimitsAndLedgerTests(BankingApiFactory factory) : IAsyncLifetime
{
    public Task InitializeAsync() => factory.ResetDatabaseAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task HoldsLifecycle_AndBalanceLedger_MaintainExactBalances()
    {
        var userAuth = await factory.RegisterClientAsync(Guid.NewGuid().ToString("N")[..10]);
        var adminAuth = await factory.CreateAdminAsync(Guid.NewGuid().ToString("N")[..10]);

        using var userClient = factory.CreateAuthorizedClient(userAuth.AccessToken);
        using var adminClient = factory.CreateAuthorizedClient(adminAuth.AccessToken);

        var account = await (await userClient.PostAsJsonAsync(
            new Uri("/api/v1/accounts", UriKind.Relative),
            new { currency = "UAH", initialDeposit = 1000m, accountType = "Savings" }))
            .Content.ReadFromJsonAsync<AccountPayload>(BankingApiFactory.JsonOptions);
        Assert.NotNull(account);
        Assert.Equal("Savings", account.AccountType);

        var placeHoldRes = await adminClient.PostAsJsonAsync(
            new Uri($"/api/v1/accounts/{account.Id}/holds", UriKind.Relative),
            new { amount = 300m, reason = "Hotel pre-authorization" });
        Assert.Equal(HttpStatusCode.Created, placeHoldRes.StatusCode);
        var hold = await placeHoldRes.Content.ReadFromJsonAsync<AccountHoldPayload>(BankingApiFactory.JsonOptions);
        Assert.NotNull(hold);

        var duringHold = await userClient.GetFromJsonAsync<AccountPayload>(
            new Uri($"/api/v1/accounts/{account.Id}", UriKind.Relative),
            BankingApiFactory.JsonOptions);
        Assert.NotNull(duringHold);
        Assert.Equal(1000m, duringHold.Balance);
        Assert.Equal(300m, duringHold.BlockedAmount);
        Assert.Equal(700m, duringHold.AvailableBalance);

        var captureRes = await adminClient.PostAsync(
            new Uri($"/api/v1/accounts/{account.Id}/holds/{hold.Id}/capture", UriKind.Relative),
            null);
        Assert.Equal(HttpStatusCode.OK, captureRes.StatusCode);

        var afterCapture = await userClient.GetFromJsonAsync<AccountPayload>(
            new Uri($"/api/v1/accounts/{account.Id}", UriKind.Relative),
            BankingApiFactory.JsonOptions);
        Assert.NotNull(afterCapture);
        Assert.Equal(700m, afterCapture.Balance);
        Assert.Equal(0m, afterCapture.BlockedAmount);

        var ledger = await userClient.GetFromJsonAsync<BalanceLedgerPagePayload>(
            new Uri($"/api/v1/accounts/{account.Id}/ledger?page=1&pageSize=10", UriKind.Relative),
            BankingApiFactory.JsonOptions);
        Assert.NotNull(ledger);
        Assert.Equal(2, ledger.TotalCount);
        Assert.Contains(ledger.Items, e => e.EntryType == "InitialDeposit" && e.Amount == 1000m);
        Assert.Contains(ledger.Items, e => e.EntryType == "HoldCapture" && e.Amount == 300m && e.BalanceAfter == 700m);
    }

    [Fact]
    public async Task FreezeAndLimits_EnforceTransferGuards()
    {
        var senderAuth = await factory.RegisterClientAsync(Guid.NewGuid().ToString("N")[..10]);
        var recipientAuth = await factory.RegisterClientAsync(Guid.NewGuid().ToString("N")[..10]);

        using var senderClient = factory.CreateAuthorizedClient(senderAuth.AccessToken);
        using var recipientClient = factory.CreateAuthorizedClient(recipientAuth.AccessToken);

        var fromAcc = await (await senderClient.PostAsJsonAsync(
            new Uri("/api/v1/accounts", UriKind.Relative),
            new { currency = "UAH", initialDeposit = 500m }))
            .Content.ReadFromJsonAsync<AccountPayload>(BankingApiFactory.JsonOptions);
        var toAcc = await (await recipientClient.PostAsJsonAsync(
            new Uri("/api/v1/accounts", UriKind.Relative),
            new { currency = "UAH", initialDeposit = 0m }))
            .Content.ReadFromJsonAsync<AccountPayload>(BankingApiFactory.JsonOptions);
        Assert.NotNull(fromAcc);
        Assert.NotNull(toAcc);

        var updateLimitsRes = await senderClient.PutAsJsonAsync(
            new Uri($"/api/v1/accounts/{fromAcc.Id}/limits", UriKind.Relative),
            new { singleTransferLimit = 100m, dailyTransferLimit = 150m });
        Assert.Equal(HttpStatusCode.OK, updateLimitsRes.StatusCode);

        var overSingleRes = await senderClient.PostAsJsonAsync(
            new Uri("/api/v1/transactions/transfers", UriKind.Relative),
            new { fromAccountId = fromAcc.Id, toIban = toAcc.Iban, amount = 120m });
        Assert.Equal(HttpStatusCode.Conflict, overSingleRes.StatusCode);
        var overSingleProblem = await overSingleRes.Content.ReadFromJsonAsync<ProblemPayload>(BankingApiFactory.JsonOptions);
        Assert.Equal("Accounts.SingleTransferLimitExceeded", overSingleProblem?.Code);

        var okTransfer = await senderClient.PostAsJsonAsync(
            new Uri("/api/v1/transactions/transfers", UriKind.Relative),
            new { fromAccountId = fromAcc.Id, toIban = toAcc.Iban, amount = 90m });
        Assert.Equal(HttpStatusCode.Created, okTransfer.StatusCode);

        var overDailyRes = await senderClient.PostAsJsonAsync(
            new Uri("/api/v1/transactions/transfers", UriKind.Relative),
            new { fromAccountId = fromAcc.Id, toIban = toAcc.Iban, amount = 80m });
        Assert.Equal(HttpStatusCode.Conflict, overDailyRes.StatusCode);
        var overDailyProblem = await overDailyRes.Content.ReadFromJsonAsync<ProblemPayload>(BankingApiFactory.JsonOptions);
        Assert.Equal("Accounts.DailyTransferLimitExceeded", overDailyProblem?.Code);

        var freezeRes = await senderClient.PostAsJsonAsync(
            new Uri($"/api/v1/accounts/{fromAcc.Id}/freeze", UriKind.Relative),
            new { reason = "Temporary card lock" });
        Assert.Equal(HttpStatusCode.OK, freezeRes.StatusCode);

        var transferWhileFrozen = await senderClient.PostAsJsonAsync(
            new Uri("/api/v1/transactions/transfers", UriKind.Relative),
            new { fromAccountId = fromAcc.Id, toIban = toAcc.Iban, amount = 10m });
        Assert.Equal(HttpStatusCode.Conflict, transferWhileFrozen.StatusCode);

        var unfreezeRes = await senderClient.PostAsync(
            new Uri($"/api/v1/accounts/{fromAcc.Id}/unfreeze", UriKind.Relative),
            null);
        Assert.Equal(HttpStatusCode.OK, unfreezeRes.StatusCode);

        var transferAfterUnfreeze = await senderClient.PostAsJsonAsync(
            new Uri("/api/v1/transactions/transfers", UriKind.Relative),
            new { fromAccountId = fromAcc.Id, toIban = toAcc.Iban, amount = 10m });
        Assert.Equal(HttpStatusCode.Created, transferAfterUnfreeze.StatusCode);
    }

    [Fact]
    public async Task AdminFreezeHoldReleaseExpiry_AndClosedAccountLimitUpdate_AreGuarded()
    {
        var userAuth = await factory.RegisterClientAsync(Guid.NewGuid().ToString("N")[..10]);
        var adminAuth = await factory.CreateAdminAsync(Guid.NewGuid().ToString("N")[..10]);

        using var userClient = factory.CreateAuthorizedClient(userAuth.AccessToken);
        using var adminClient = factory.CreateAuthorizedClient(adminAuth.AccessToken);

        var fundedAcc = await (await userClient.PostAsJsonAsync(
            new Uri("/api/v1/accounts", UriKind.Relative),
            new { currency = "UAH", initialDeposit = 500m }))
            .Content.ReadFromJsonAsync<AccountPayload>(BankingApiFactory.JsonOptions);

        var emptyAcc = await (await userClient.PostAsJsonAsync(
            new Uri("/api/v1/accounts", UriKind.Relative),
            new { currency = "USD", initialDeposit = 0m }))
            .Content.ReadFromJsonAsync<AccountPayload>(BankingApiFactory.JsonOptions);

        Assert.NotNull(fundedAcc);
        Assert.NotNull(emptyAcc);

        var adminFreezeRes = await adminClient.PostAsJsonAsync(
            new Uri($"/api/v1/accounts/{fundedAcc.Id}/freeze", UriKind.Relative),
            new { reason = "AML compliance lock" });
        Assert.Equal(HttpStatusCode.OK, adminFreezeRes.StatusCode);

        var clientUnfreezeRes = await userClient.PostAsync(
            new Uri($"/api/v1/accounts/{fundedAcc.Id}/unfreeze", UriKind.Relative),
            null);
        Assert.Equal(HttpStatusCode.Forbidden, clientUnfreezeRes.StatusCode);
        var unfreezeProblem = await clientUnfreezeRes.Content.ReadFromJsonAsync<ProblemPayload>(BankingApiFactory.JsonOptions);
        Assert.Equal("Accounts.AdminFreezeRequired", unfreezeProblem?.Code);

        var adminUnfreezeRes = await adminClient.PostAsync(
            new Uri($"/api/v1/accounts/{fundedAcc.Id}/unfreeze", UriKind.Relative),
            null);
        Assert.Equal(HttpStatusCode.OK, adminUnfreezeRes.StatusCode);

        var placeHoldRes = await adminClient.PostAsJsonAsync(
            new Uri($"/api/v1/accounts/{fundedAcc.Id}/holds", UriKind.Relative),
            new { amount = 150m, reason = "Reservation" });
        Assert.Equal(HttpStatusCode.Created, placeHoldRes.StatusCode);
        var hold = await placeHoldRes.Content.ReadFromJsonAsync<AccountHoldPayload>(BankingApiFactory.JsonOptions);
        Assert.NotNull(hold);

        var holdsList = await userClient.GetFromJsonAsync<List<AccountHoldPayload>>(
            new Uri($"/api/v1/accounts/{fundedAcc.Id}/holds", UriKind.Relative),
            BankingApiFactory.JsonOptions);
        Assert.NotNull(holdsList);
        Assert.Contains(holdsList, h => h.Id == hold.Id && h.Status == "Active");

        var releaseRes = await adminClient.PostAsync(
            new Uri($"/api/v1/accounts/{fundedAcc.Id}/holds/{hold.Id}/release", UriKind.Relative),
            null);
        Assert.Equal(HttpStatusCode.OK, releaseRes.StatusCode);

        var afterRelease = await userClient.GetFromJsonAsync<AccountPayload>(
            new Uri($"/api/v1/accounts/{fundedAcc.Id}", UriKind.Relative),
            BankingApiFactory.JsonOptions);
        Assert.NotNull(afterRelease);
        Assert.Equal(0m, afterRelease.BlockedAmount);
        Assert.Equal(500m, afterRelease.AvailableBalance);

        Guid expiredHoldId;
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var dbContext = scope.ServiceProvider.GetRequiredService<OnlineBankingDbContext>();
            var now = scope.ServiceProvider.GetRequiredService<IDateTimeProvider>().UtcNow;
            var trackedAccount = await dbContext.Accounts.FindAsync(fundedAcc.Id);
            Assert.NotNull(trackedAccount);
            Assert.True(trackedAccount.PlaceHold(50m).IsSuccess);

            var expiredHold = AccountHold.Create(
                fundedAcc.Id,
                50m,
                "Expired hold",
                now.AddHours(-2),
                now.AddHours(-1)).Value;
            expiredHoldId = expiredHold.Id;

            await dbContext.AccountHolds.AddAsync(expiredHold);
            await dbContext.SaveChangesAsync();
        }

        var expiredCaptureRes = await adminClient.PostAsync(
            new Uri($"/api/v1/accounts/{fundedAcc.Id}/holds/{expiredHoldId}/capture", UriKind.Relative),
            null);
        Assert.Equal(HttpStatusCode.Conflict, expiredCaptureRes.StatusCode);
        var expiredProblem = await expiredCaptureRes.Content.ReadFromJsonAsync<ProblemPayload>(BankingApiFactory.JsonOptions);
        Assert.Equal("Accounts.HoldExpired", expiredProblem?.Code);

        var closeRes = await userClient.PostAsync(
            new Uri($"/api/v1/accounts/{emptyAcc.Id}/close", UriKind.Relative),
            null);
        Assert.Equal(HttpStatusCode.OK, closeRes.StatusCode);

        var updateClosedLimitsRes = await userClient.PutAsJsonAsync(
            new Uri($"/api/v1/accounts/{emptyAcc.Id}/limits", UriKind.Relative),
            new { singleTransferLimit = 5000m, dailyTransferLimit = 10000m });
        Assert.Equal(HttpStatusCode.Conflict, updateClosedLimitsRes.StatusCode);
    }
}
