using System.Net;
using System.Net.Http.Json;
using OnlineBanking.IntegrationTests.Infrastructure;

namespace OnlineBanking.IntegrationTests;

[Collection(BankingApiSuite.Name)]
public sealed class KycAndSessionsTests(BankingApiFactory factory) : IAsyncLifetime
{
    public Task InitializeAsync() => factory.ResetDatabaseAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task RefreshToken_RotatesSession_AndRejectsReuseAndBlockedClient()
    {
        var auth = await factory.RegisterClientAsync(Guid.NewGuid().ToString("N")[..10]);
        Assert.False(string.IsNullOrWhiteSpace(auth.RefreshToken));

        using var anonClient = factory.CreateClient();
        var refreshRes = await anonClient.PostAsJsonAsync(
            new Uri("/api/v1/auth/refresh", UriKind.Relative),
            new { refreshToken = auth.RefreshToken });
        Assert.Equal(HttpStatusCode.OK, refreshRes.StatusCode);

        var rotated = await refreshRes.Content.ReadFromJsonAsync<AuthPayload>(BankingApiFactory.JsonOptions);
        Assert.NotNull(rotated);
        Assert.NotEqual(auth.RefreshToken, rotated.RefreshToken);

        var reuseOld = await anonClient.PostAsJsonAsync(
            new Uri("/api/v1/auth/refresh", UriKind.Relative),
            new { refreshToken = auth.RefreshToken });
        Assert.Equal(HttpStatusCode.Unauthorized, reuseOld.StatusCode);

        using var userClient = factory.CreateAuthorizedClient(rotated.AccessToken);
        var sessions = await userClient.GetFromJsonAsync<List<ClientSessionPayload>>(
            new Uri("/api/v1/auth/sessions", UriKind.Relative),
            BankingApiFactory.JsonOptions);
        Assert.NotNull(sessions);
        Assert.Contains(sessions, s => s.IsActive);

        var adminAuth = await factory.CreateAdminAsync(Guid.NewGuid().ToString("N")[..10]);
        using var adminClient = factory.CreateAuthorizedClient(adminAuth.AccessToken);
        var blockRes = await adminClient.PatchAsJsonAsync(
            new Uri($"/api/v1/clients/{auth.ClientId}/status", UriKind.Relative),
            new { status = "Blocked", reason = "Compliance review" });
        Assert.Equal(HttpStatusCode.OK, blockRes.StatusCode);

        var history = await adminClient.GetFromJsonAsync<List<ClientStatusHistoryPayload>>(
            new Uri($"/api/v1/clients/{auth.ClientId}/status-history", UriKind.Relative),
            BankingApiFactory.JsonOptions);
        Assert.NotNull(history);
        var entry = Assert.Single(history);
        Assert.Equal("Active", entry.PreviousStatus);
        Assert.Equal("Blocked", entry.NewStatus);

        var refreshAfterBlock = await anonClient.PostAsJsonAsync(
            new Uri("/api/v1/auth/refresh", UriKind.Relative),
            new { refreshToken = rotated.RefreshToken });
        Assert.Equal(HttpStatusCode.Unauthorized, refreshAfterBlock.StatusCode);
    }

    [Fact]
    public async Task KycVerification_ApprovesDocument_AndUnlocksVerifiedLimitCeilings()
    {
        var userAuth = await factory.RegisterClientAsync(Guid.NewGuid().ToString("N")[..10]);
        var adminAuth = await factory.CreateAdminAsync(Guid.NewGuid().ToString("N")[..10]);

        using var userClient = factory.CreateAuthorizedClient(userAuth.AccessToken);
        using var adminClient = factory.CreateAuthorizedClient(adminAuth.AccessToken);

        var account = await (await userClient.PostAsJsonAsync(
            new Uri("/api/v1/accounts", UriKind.Relative),
            new { currency = "UAH", initialDeposit = 0m }))
            .Content.ReadFromJsonAsync<AccountPayload>(BankingApiFactory.JsonOptions);
        Assert.NotNull(account);

        var unverifiedLimitAttempt = await userClient.PutAsJsonAsync(
            new Uri($"/api/v1/accounts/{account.Id}/limits", UriKind.Relative),
            new { singleTransferLimit = 100_000m, dailyTransferLimit = 200_000m });
        Assert.Equal(HttpStatusCode.Conflict, unverifiedLimitAttempt.StatusCode);

        var submitRes = await userClient.PostAsJsonAsync(
            new Uri("/api/v1/clients/me/kyc", UriKind.Relative),
            new { documentType = "Passport", documentNumber = "KM998877" });
        Assert.Equal(HttpStatusCode.Created, submitRes.StatusCode);
        var submitted = await submitRes.Content.ReadFromJsonAsync<KycDocumentPayload>(BankingApiFactory.JsonOptions);
        Assert.NotNull(submitted);
        Assert.Equal("Pending", submitted.Status);

        var pendingList = await adminClient.GetFromJsonAsync<List<KycDocumentPayload>>(
            new Uri("/api/v1/clients/kyc/pending", UriKind.Relative),
            BankingApiFactory.JsonOptions);
        Assert.NotNull(pendingList);
        Assert.Contains(pendingList, d => d.Id == submitted.Id);

        var reviewRes = await adminClient.PatchAsJsonAsync(
            new Uri($"/api/v1/clients/kyc/{submitted.Id}/review", UriKind.Relative),
            new { approved = true, note = "Verified" });
        Assert.Equal(HttpStatusCode.OK, reviewRes.StatusCode);

        var profile = await userClient.GetFromJsonAsync<ClientPayload>(
            new Uri("/api/v1/clients/me", UriKind.Relative),
            BankingApiFactory.JsonOptions);
        Assert.NotNull(profile);
        Assert.Equal("Verified", profile.KycStatus);

        var verifiedLimitUpdate = await userClient.PutAsJsonAsync(
            new Uri($"/api/v1/accounts/{account.Id}/limits", UriKind.Relative),
            new { singleTransferLimit = 120_000m, dailyTransferLimit = 300_000m });
        Assert.Equal(HttpStatusCode.OK, verifiedLimitUpdate.StatusCode);
        var updatedLimits = await verifiedLimitUpdate.Content.ReadFromJsonAsync<AccountLimitPayload>(BankingApiFactory.JsonOptions);
        Assert.NotNull(updatedLimits);
        Assert.Equal(120_000m, updatedLimits.SingleTransferLimit);
    }
}
