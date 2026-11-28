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
        var tag = Guid.NewGuid().ToString("N")[..10];
        var auth = await factory.RegisterClientAsync(tag);
        Assert.False(string.IsNullOrWhiteSpace(auth.RefreshToken));

        using var anonClient = factory.CreateClient();
        var refreshRes = await anonClient.PostAsJsonAsync(
            new Uri("/api/v1/auth/refresh", UriKind.Relative),
            new { refreshToken = auth.RefreshToken });
        Assert.Equal(HttpStatusCode.OK, refreshRes.StatusCode);

        var rotated = await refreshRes.Content.ReadFromJsonAsync<AuthPayload>(BankingApiFactory.JsonOptions);
        Assert.NotNull(rotated);
        Assert.NotEqual(auth.RefreshToken, rotated.RefreshToken);

        using var userClient = factory.CreateAuthorizedClient(rotated.AccessToken);
        var sessionsBeforeReuse = await userClient.GetFromJsonAsync<List<ClientSessionPayload>>(
            new Uri("/api/v1/auth/sessions", UriKind.Relative),
            BankingApiFactory.JsonOptions);
        Assert.NotNull(sessionsBeforeReuse);
        Assert.Contains(sessionsBeforeReuse, s => s.IsActive);

        var reuseOld = await anonClient.PostAsJsonAsync(
            new Uri("/api/v1/auth/refresh", UriKind.Relative),
            new { refreshToken = auth.RefreshToken });
        Assert.Equal(HttpStatusCode.Unauthorized, reuseOld.StatusCode);

        var sessionsAfterReuse = await userClient.GetFromJsonAsync<List<ClientSessionPayload>>(
            new Uri("/api/v1/auth/sessions", UriKind.Relative),
            BankingApiFactory.JsonOptions);
        Assert.NotNull(sessionsAfterReuse);
        Assert.All(sessionsAfterReuse, s => Assert.False(s.IsActive));

        var rotatedAfterReuse = await anonClient.PostAsJsonAsync(
            new Uri("/api/v1/auth/refresh", UriKind.Relative),
            new { refreshToken = rotated.RefreshToken });
        Assert.Equal(HttpStatusCode.Unauthorized, rotatedAfterReuse.StatusCode);

        var reloginRes = await anonClient.PostAsJsonAsync(
            new Uri("/api/v1/auth/login", UriKind.Relative),
            new { email = $"user-{tag}@example.com", password = "Password#2026!" });
        Assert.Equal(HttpStatusCode.OK, reloginRes.StatusCode);
        var freshAuth = await reloginRes.Content.ReadFromJsonAsync<AuthPayload>(BankingApiFactory.JsonOptions);
        Assert.NotNull(freshAuth);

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
            new { refreshToken = freshAuth.RefreshToken });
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

    [Fact]
    public async Task RefreshReuseRevokesAllSessions_LogoutAndKycRejectionWorkWithRbac()
    {
        var tag = Guid.NewGuid().ToString("N")[..10];
        var auth1 = await factory.RegisterClientAsync(tag);
        var otherAuth = await factory.RegisterClientAsync(Guid.NewGuid().ToString("N")[..10]);
        var adminAuth = await factory.CreateAdminAsync(Guid.NewGuid().ToString("N")[..10]);

        using var anonClient = factory.CreateClient();
        var rotatedRes = await anonClient.PostAsJsonAsync(
            new Uri("/api/v1/auth/refresh", UriKind.Relative),
            new { refreshToken = auth1.RefreshToken });
        Assert.Equal(HttpStatusCode.OK, rotatedRes.StatusCode);
        var rotated = await rotatedRes.Content.ReadFromJsonAsync<AuthPayload>(BankingApiFactory.JsonOptions);
        Assert.NotNull(rotated);

        var replayOldRes = await anonClient.PostAsJsonAsync(
            new Uri("/api/v1/auth/refresh", UriKind.Relative),
            new { refreshToken = auth1.RefreshToken });
        Assert.Equal(HttpStatusCode.Unauthorized, replayOldRes.StatusCode);

        var activeRotatedAfterReuse = await anonClient.PostAsJsonAsync(
            new Uri("/api/v1/auth/refresh", UriKind.Relative),
            new { refreshToken = rotated.RefreshToken });
        Assert.Equal(HttpStatusCode.Unauthorized, activeRotatedAfterReuse.StatusCode);

        var loginARes = await anonClient.PostAsJsonAsync(
            new Uri("/api/v1/auth/login", UriKind.Relative),
            new { email = $"user-{tag}@example.com", password = "Password#2026!" });
        var loginBRes = await anonClient.PostAsJsonAsync(
            new Uri("/api/v1/auth/login", UriKind.Relative),
            new { email = $"user-{tag}@example.com", password = "Password#2026!" });
        var loginA = await loginARes.Content.ReadFromJsonAsync<AuthPayload>(BankingApiFactory.JsonOptions);
        var loginB = await loginBRes.Content.ReadFromJsonAsync<AuthPayload>(BankingApiFactory.JsonOptions);
        Assert.NotNull(loginA);
        Assert.NotNull(loginB);

        using var userClient = factory.CreateAuthorizedClient(loginA.AccessToken);
        var logoutSingleRes = await userClient.PostAsJsonAsync(
            new Uri("/api/v1/auth/logout", UriKind.Relative),
            new { refreshToken = loginA.RefreshToken });
        Assert.Equal(HttpStatusCode.NoContent, logoutSingleRes.StatusCode);

        var refreshLoggedOut = await anonClient.PostAsJsonAsync(
            new Uri("/api/v1/auth/refresh", UriKind.Relative),
            new { refreshToken = loginA.RefreshToken });
        Assert.Equal(HttpStatusCode.Unauthorized, refreshLoggedOut.StatusCode);

        var logoutAllRes = await userClient.PostAsync(new Uri("/api/v1/auth/logout-all", UriKind.Relative), null);
        Assert.Equal(HttpStatusCode.NoContent, logoutAllRes.StatusCode);

        var refreshAfterLogoutAll = await anonClient.PostAsJsonAsync(
            new Uri("/api/v1/auth/refresh", UriKind.Relative),
            new { refreshToken = loginB.RefreshToken });
        Assert.Equal(HttpStatusCode.Unauthorized, refreshAfterLogoutAll.StatusCode);

        var kycSubmit = await userClient.PostAsJsonAsync(
            new Uri("/api/v1/clients/me/kyc", UriKind.Relative),
            new { documentType = "IdCard", documentNumber = "ID112233" });
        Assert.Equal(HttpStatusCode.Created, kycSubmit.StatusCode);
        var kycDoc = await kycSubmit.Content.ReadFromJsonAsync<KycDocumentPayload>(BankingApiFactory.JsonOptions);
        Assert.NotNull(kycDoc);

        using var nonAdminClient = factory.CreateAuthorizedClient(otherAuth.AccessToken);
        var forbiddenReview = await nonAdminClient.PatchAsJsonAsync(
            new Uri($"/api/v1/clients/kyc/{kycDoc.Id}/review", UriKind.Relative),
            new { approved = true, note = "Unauthorized attempt" });
        Assert.Equal(HttpStatusCode.Forbidden, forbiddenReview.StatusCode);

        using var adminClient = factory.CreateAuthorizedClient(adminAuth.AccessToken);
        var rejectRes = await adminClient.PatchAsJsonAsync(
            new Uri($"/api/v1/clients/kyc/{kycDoc.Id}/review", UriKind.Relative),
            new { approved = false, note = "Document photo blurry" });
        Assert.Equal(HttpStatusCode.OK, rejectRes.StatusCode);

        var rejectedProfile = await userClient.GetFromJsonAsync<ClientPayload>(
            new Uri("/api/v1/clients/me", UriKind.Relative),
            BankingApiFactory.JsonOptions);
        Assert.Equal("Rejected", rejectedProfile?.KycStatus);
    }
}
