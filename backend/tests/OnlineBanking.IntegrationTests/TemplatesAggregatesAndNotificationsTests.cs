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
}
