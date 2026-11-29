extern alias NotificationWorker;

using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using NotificationWorker::OnlineBanking.NotificationWorker.Data;
using NotificationWorker::OnlineBanking.NotificationWorker.Services;
using OnlineBanking.IntegrationTests.Infrastructure;
using OnlineBanking.Persistence;
using OnlineBanking.Shared.Events;
using OnlineBanking.Shared.Time;

namespace OnlineBanking.IntegrationTests;

[Collection(BankingApiSuite.Name)]
public sealed class TemplatesAggregatesAndNotificationsTests(BankingApiFactory factory) : IAsyncLifetime
{
    public Task InitializeAsync() => factory.ResetDatabaseAsync();

    public Task DisposeAsync() => Task.CompletedTask;

    [Fact]
    public async Task TemplatesAggregatesFeesAndOutbox_WorkEndToEnd()
    {
        var senderAuth = await factory.RegisterClientAsync(Guid.NewGuid().ToString("N")[..10]);
        var recipientAuth = await factory.RegisterClientAsync(Guid.NewGuid().ToString("N")[..10]);

        using var senderClient = factory.CreateAuthorizedClient(senderAuth.AccessToken);
        using var recipientClient = factory.CreateAuthorizedClient(recipientAuth.AccessToken);

        var categories = await senderClient.GetFromJsonAsync<List<TransactionCategoryPayload>>(
            new Uri("/api/v1/transactions/categories", UriKind.Relative),
            BankingApiFactory.JsonOptions);
        Assert.NotNull(categories);
        Assert.True(categories.Count >= 7);

        var senderAcc = await (await senderClient.PostAsJsonAsync(
            new Uri("/api/v1/accounts", UriKind.Relative),
            new { currency = "UAH", initialDeposit = 30_000m }))
            .Content.ReadFromJsonAsync<AccountPayload>(BankingApiFactory.JsonOptions);

        var recipientAcc = await (await recipientClient.PostAsJsonAsync(
            new Uri("/api/v1/accounts", UriKind.Relative),
            new { currency = "UAH", initialDeposit = 0m }))
            .Content.ReadFromJsonAsync<AccountPayload>(BankingApiFactory.JsonOptions);

        Assert.NotNull(senderAcc);
        Assert.NotNull(recipientAcc);

        var templateRes = await senderClient.PostAsJsonAsync(
            new Uri("/api/v1/transactions/templates", UriKind.Relative),
            new
            {
                name = "Monthly Rent",
                toIban = recipientAcc.Iban,
                defaultAmount = 12_000m,
                description = "Apartment rent",
                categoryCode = "UTILITIES"
            });
        Assert.Equal(HttpStatusCode.Created, templateRes.StatusCode);
        var template = await templateRes.Content.ReadFromJsonAsync<PaymentTemplatePayload>(BankingApiFactory.JsonOptions);
        Assert.NotNull(template);

        var execRes = await senderClient.PostAsJsonAsync(
            new Uri($"/api/v1/transactions/templates/{template.Id}/execute", UriKind.Relative),
            new { fromAccountId = senderAcc.Id });
        Assert.Equal(HttpStatusCode.Created, execRes.StatusCode);
        var tx = await execRes.Content.ReadFromJsonAsync<TransactionPayload>(BankingApiFactory.JsonOptions);
        Assert.NotNull(tx);
        Assert.Equal("TemplateTransfer", tx.Type);
        Assert.Equal("UTILITIES", tx.CategoryCode);
        Assert.Equal(60.00m, tx.FeeAmount);

        var agg = await senderClient.GetFromJsonAsync<AccountAggregatesPayload>(
            new Uri($"/api/v1/accounts/{senderAcc.Id}/aggregates?periodMonths=12", UriKind.Relative),
            BankingApiFactory.JsonOptions);
        Assert.NotNull(agg);
        Assert.Equal(12_000m, agg.TotalExpense);
        Assert.Equal(60.00m, agg.TotalFees);
        Assert.Equal(1, agg.CompletedTransactionCount);
        Assert.Contains(agg.CategoryBreakdown, c => c.CategoryCode == "UTILITIES" && c.TotalAmount == 12_000m);

        var outboxOptions = new DbContextOptionsBuilder<NotificationsWorkerDbContext>()
            .UseNpgsql(factory.ConnectionString)
            .Options;

        await using var scope = factory.Services.CreateAsyncScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<OnlineBankingDbContext>();
        var dateTimeProvider = scope.ServiceProvider.GetRequiredService<IDateTimeProvider>();

        var outboxEvents = await dbContext.OutboxMessages
            .AsNoTracking()
            .OrderBy(m => m.Id)
            .ToListAsync();
        Assert.True(outboxEvents.Count >= 3);

        await using var workerDb = new NotificationsWorkerDbContext(outboxOptions);
        var processor = new NotificationEventProcessor(
            workerDb,
            dateTimeProvider,
            NullLogger<NotificationEventProcessor>.Instance);

        foreach (var outboxMsg in outboxEvents)
        {
            await processor.ProcessMessageAsync(
                outboxMsg.EventType,
                outboxMsg.RoutingKey,
                outboxMsg.PayloadJson,
                outboxMsg.CorrelationId);

            await processor.ProcessMessageAsync(
                outboxMsg.EventType,
                outboxMsg.RoutingKey,
                outboxMsg.PayloadJson,
                outboxMsg.CorrelationId);
        }

        var senderInbox = await senderClient.GetFromJsonAsync<NotificationPagePayload>(
            new Uri("/api/v1/notifications?unreadOnly=true&page=1&pageSize=20", UriKind.Relative),
            BankingApiFactory.JsonOptions);
        Assert.NotNull(senderInbox);
        Assert.Contains(senderInbox.Items, n => n.EventType == "ClientRegistered");
        Assert.Contains(senderInbox.Items, n => n.EventType == "PaymentCompleted");
        Assert.Single(senderInbox.Items, n => n.EventType == "PaymentCompleted");

        var recipientInbox = await recipientClient.GetFromJsonAsync<NotificationPagePayload>(
            new Uri("/api/v1/notifications?unreadOnly=true&page=1&pageSize=20", UriKind.Relative),
            BankingApiFactory.JsonOptions);
        Assert.NotNull(recipientInbox);
        Assert.Contains(recipientInbox.Items, n => n.EventType == "PaymentReceived");

        var firstNotification = senderInbox.Items[0];
        var readRes = await senderClient.PatchAsync(
            new Uri($"/api/v1/notifications/{firstNotification.Id}/read", UriKind.Relative),
            null);
        Assert.Equal(HttpStatusCode.OK, readRes.StatusCode);

        var prefUpdateRes = await senderClient.PutAsJsonAsync(
            new Uri("/api/v1/notifications/preferences", UriKind.Relative),
            new
            {
                emailEnabled = true,
                smsEnabled = true,
                pushEnabled = false,
                inAppEnabled = true,
                minAmountThreshold = 500m
            });
        Assert.Equal(HttpStatusCode.OK, prefUpdateRes.StatusCode);
        var updatedPref = await prefUpdateRes.Content.ReadFromJsonAsync<NotificationPreferencePayload>(BankingApiFactory.JsonOptions);
        Assert.NotNull(updatedPref);
        Assert.Equal(500m, updatedPref.MinAmountThreshold);
    }

    [Fact]
    public async Task InboxExcludesSkipped_PopulatesReadAtUtc_AndProcessesAllEventTypes()
    {
        var senderAuth = await factory.RegisterClientAsync(Guid.NewGuid().ToString("N")[..10]);
        var recipientAuth = await factory.RegisterClientAsync(Guid.NewGuid().ToString("N")[..10]);

        using var senderClient = factory.CreateAuthorizedClient(senderAuth.AccessToken);

        var disableInApp = await senderClient.PutAsJsonAsync(
            new Uri("/api/v1/notifications/preferences", UriKind.Relative),
            new
            {
                emailEnabled = true,
                smsEnabled = false,
                pushEnabled = false,
                inAppEnabled = false,
                minAmountThreshold = 0m
            });
        Assert.Equal(HttpStatusCode.OK, disableInApp.StatusCode);

        var dbOptions = new DbContextOptionsBuilder<NotificationsWorkerDbContext>()
            .UseNpgsql(factory.ConnectionString)
            .Options;

        await using var workerDb = new NotificationsWorkerDbContext(dbOptions);
        var now = DateTimeOffset.UtcNow;
        var processor = new NotificationEventProcessor(
            workerDb,
            new SystemDateTimeProvider(),
            NullLogger<NotificationEventProcessor>.Instance);

        var events = new IIntegrationEvent[]
        {
            new ClientRegisteredEvent(Guid.NewGuid(), now, "c1", senderAuth.ClientId, "Test User", "test@example.com", "+380670000000", "Active", "Unverified"),
            new ClientStatusChangedEvent(Guid.NewGuid(), now.AddSeconds(1), "c2", senderAuth.ClientId, "Active", "Blocked", "Compliance", Guid.NewGuid()),
            new ClientStatusChangedEvent(Guid.NewGuid(), now.AddSeconds(2), "c3", senderAuth.ClientId, "Blocked", "Active", "Cleared", Guid.NewGuid()),
            new ClientKycReviewedEvent(Guid.NewGuid(), now.AddSeconds(3), "c4", senderAuth.ClientId, Guid.NewGuid(), "Verified", "Approved"),
            new AccountStatusChangedEvent(Guid.NewGuid(), now.AddSeconds(4), "c5", Guid.NewGuid(), senderAuth.ClientId, "UA213223130000026007233566001", "Active", "Frozen", "Check"),
            new AccountHoldChangedEvent(Guid.NewGuid(), now.AddSeconds(5), "c6", Guid.NewGuid(), Guid.NewGuid(), senderAuth.ClientId, "Placed", 200m, "UAH", "Card hold"),
            new PaymentCompletedEvent(Guid.NewGuid(), now.AddSeconds(6), "c7", Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), senderAuth.ClientId, recipientAuth.ClientId, "UA213223130000026007233566001", 100m, 0m, "UAH", "Payment"),
            new PaymentFailedEvent(Guid.NewGuid(), now.AddSeconds(7), "c8", Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), senderAuth.ClientId, "UA213223130000026007233566001", 100m, "UAH", "Accounts.InsufficientFunds", "Not enough funds")
        };

        foreach (var evt in events)
        {
            var json = System.Text.Json.JsonSerializer.Serialize(evt, evt.GetType(), BankingApiFactory.JsonOptions);
            await processor.ProcessMessageAsync(evt.EventType, evt.RoutingKey, json, evt.CorrelationId);
        }

        var skippedInbox = await senderClient.GetFromJsonAsync<NotificationPagePayload>(
            new Uri("/api/v1/notifications?unreadOnly=false&page=1&pageSize=50", UriKind.Relative),
            BankingApiFactory.JsonOptions);
        Assert.NotNull(skippedInbox);
        Assert.DoesNotContain(skippedInbox.Items, n => n.EventType == "PaymentFailed" || n.Status == "Skipped");

        var enableInApp = await senderClient.PutAsJsonAsync(
            new Uri("/api/v1/notifications/preferences", UriKind.Relative),
            new
            {
                emailEnabled = true,
                smsEnabled = false,
                pushEnabled = false,
                inAppEnabled = true,
                minAmountThreshold = 0m
            });
        Assert.Equal(HttpStatusCode.OK, enableInApp.StatusCode);
        workerDb.ChangeTracker.Clear();

        var sentEvent = new PaymentFailedEvent(
            Guid.NewGuid(),
            now.AddSeconds(10),
            "c9",
            Guid.NewGuid(),
            Guid.NewGuid(),
            Guid.NewGuid(),
            senderAuth.ClientId,
            "UA213223130000026007233566001",
            300m,
            "UAH",
            "Accounts.NotActive",
            "Account frozen");
        await processor.ProcessMessageAsync(
            sentEvent.EventType,
            sentEvent.RoutingKey,
            System.Text.Json.JsonSerializer.Serialize(sentEvent, BankingApiFactory.JsonOptions),
            sentEvent.CorrelationId);

        var beforeRead = await senderClient.GetFromJsonAsync<NotificationPagePayload>(
            new Uri("/api/v1/notifications?unreadOnly=true&page=1&pageSize=50", UriKind.Relative),
            BankingApiFactory.JsonOptions);
        Assert.NotNull(beforeRead);
        var sentItem = Assert.Single(beforeRead.Items, n => n.EventId == sentEvent.EventId);
        Assert.Null(sentItem.ReadAtUtc);

        var markReadRes = await senderClient.PatchAsync(
            new Uri($"/api/v1/notifications/{sentItem.Id}/read", UriKind.Relative),
            null);
        Assert.Equal(HttpStatusCode.OK, markReadRes.StatusCode);

        var unreadAfter = await senderClient.GetFromJsonAsync<NotificationPagePayload>(
            new Uri("/api/v1/notifications?unreadOnly=true&page=1&pageSize=50", UriKind.Relative),
            BankingApiFactory.JsonOptions);
        Assert.NotNull(unreadAfter);
        Assert.DoesNotContain(unreadAfter.Items, n => n.Id == sentItem.Id);

        var allAfter = await senderClient.GetFromJsonAsync<NotificationPagePayload>(
            new Uri("/api/v1/notifications?unreadOnly=false&page=1&pageSize=50", UriKind.Relative),
            BankingApiFactory.JsonOptions);
        Assert.NotNull(allAfter);
        var readItem = Assert.Single(allAfter.Items, n => n.Id == sentItem.Id);
        Assert.NotNull(readItem.ReadAtUtc);
    }
}
