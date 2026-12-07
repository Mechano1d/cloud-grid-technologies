extern alias AccountService;
extern alias ClientService;
extern alias NotificationService;
extern alias TransactionService;

using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using OnlineBanking.Infrastructure.Messaging;
using OnlineBanking.IntegrationTests.Infrastructure;
using OnlineBanking.ServiceChassis.InternalAuth;
using OnlineBanking.ServiceChassis.Messaging;
using OnlineBanking.Shared.Contracts;
using OnlineBanking.Shared.Events;
using OnlineBanking.Shared.Time;
using RabbitMQ.Client;
using NotificationsServiceDbContext = NotificationService::OnlineBanking.NotificationService.Data.NotificationsDbContext;
using TransactionsServiceDbContext = TransactionService::OnlineBanking.TransactionService.Data.TransactionsDbContext;

namespace OnlineBanking.IntegrationTests.Microservices;

[Collection(MicroservicesSuite.Name)]
public sealed class MicroservicesEndToEndTests(MicroservicesHarness harness)
{
    [Fact]
    public async Task EndToEnd_TransferAcrossServices_UpdatesLedgerAggregatesAndNotificationInbox()
    {
        var senderAuth = await harness.RegisterClientAsync($"e2e-sender-{Guid.NewGuid():N}");
        var receiverAuth = await harness.RegisterClientAsync($"e2e-recv-{Guid.NewGuid():N}");

        using var senderAccountsClient = MicroservicesHarness.CreateAuthorizedClient(harness.AccountService, senderAuth.AccessToken);
        using var receiverAccountsClient = MicroservicesHarness.CreateAuthorizedClient(harness.AccountService, receiverAuth.AccessToken);
        using var senderTxClient = MicroservicesHarness.CreateAuthorizedClient(harness.TransactionService, senderAuth.AccessToken);
        using var senderNotifClient = MicroservicesHarness.CreateAuthorizedClient(harness.NotificationService, senderAuth.AccessToken);
        using var receiverNotifClient = MicroservicesHarness.CreateAuthorizedClient(harness.NotificationService, receiverAuth.AccessToken);

        using var openFromResp = await senderAccountsClient.PostAsJsonAsync(
            new Uri("/api/v1/accounts", UriKind.Relative),
            new { currency = "UAH", initialDeposit = 2000.00m, accountType = "Checking" });
        openFromResp.EnsureSuccessStatusCode();
        var fromAccount = (await openFromResp.Content.ReadFromJsonAsync<AccountPayload>(MicroservicesHarness.JsonOptions))!;

        using var openToResp = await receiverAccountsClient.PostAsJsonAsync(
            new Uri("/api/v1/accounts", UriKind.Relative),
            new { currency = "UAH", initialDeposit = 500.00m, accountType = "Checking" });
        openToResp.EnsureSuccessStatusCode();
        var toAccount = (await openToResp.Content.ReadFromJsonAsync<AccountPayload>(MicroservicesHarness.JsonOptions))!;

        var idempotencyKey = $"ms-idem-{Guid.NewGuid():N}";
        using var firstReq = new HttpRequestMessage(HttpMethod.Post, new Uri("/api/v1/transactions/transfers", UriKind.Relative))
        {
            Content = JsonContent.Create(new
            {
                fromAccountId = fromAccount.Id,
                toIban = toAccount.Iban,
                amount = 300.00m,
                description = "Silpo groceries"
            })
        };
        firstReq.Headers.Add("Idempotency-Key", idempotencyKey);

        using var firstResp = await senderTxClient.SendAsync(firstReq);
        Assert.Equal(HttpStatusCode.Created, firstResp.StatusCode);
        var createdTx = (await firstResp.Content.ReadFromJsonAsync<TransactionPayload>(MicroservicesHarness.JsonOptions))!;
        Assert.Equal("Completed", createdTx.Status);
        Assert.Equal("GROCERIES", createdTx.CategoryCode);

        using var replayReq = new HttpRequestMessage(HttpMethod.Post, new Uri("/api/v1/transactions/transfers", UriKind.Relative))
        {
            Content = JsonContent.Create(new
            {
                fromAccountId = fromAccount.Id,
                toIban = toAccount.Iban,
                amount = 300.00m,
                description = "Silpo groceries"
            })
        };
        replayReq.Headers.Add("Idempotency-Key", idempotencyKey);

        using var replayResp = await senderTxClient.SendAsync(replayReq);
        Assert.Equal(HttpStatusCode.Created, replayResp.StatusCode);
        var replayedTx = (await replayResp.Content.ReadFromJsonAsync<TransactionPayload>(MicroservicesHarness.JsonOptions))!;
        Assert.Equal(createdTx.Id, replayedTx.Id);

        var updatedFrom = await senderAccountsClient.GetFromJsonAsync<AccountPayload>(
            new Uri($"/api/v1/accounts/{fromAccount.Id}", UriKind.Relative),
            MicroservicesHarness.JsonOptions);
        var updatedTo = await receiverAccountsClient.GetFromJsonAsync<AccountPayload>(
            new Uri($"/api/v1/accounts/{toAccount.Id}", UriKind.Relative),
            MicroservicesHarness.JsonOptions);

        Assert.NotNull(updatedFrom);
        Assert.NotNull(updatedTo);
        Assert.Equal(1700.00m, updatedFrom.Balance);
        Assert.Equal(800.00m, updatedTo.Balance);

        var ledger = await senderAccountsClient.GetFromJsonAsync<BalanceLedgerPagePayload>(
            new Uri($"/api/v1/accounts/{fromAccount.Id}/ledger", UriKind.Relative),
            MicroservicesHarness.JsonOptions);
        Assert.NotNull(ledger);
        Assert.Contains(ledger.Items, e => e.TransactionId == createdTx.Id && e.EntryType == "Debit" && e.Amount == 300.00m);

        var aggregates = await senderTxClient.GetFromJsonAsync<AccountAggregatesPayload>(
            new Uri($"/api/v1/accounts/{fromAccount.Id}/aggregates?periodMonths=12", UriKind.Relative),
            MicroservicesHarness.JsonOptions);
        Assert.NotNull(aggregates);
        Assert.Equal(300.00m, aggregates.TotalExpense);
        Assert.Equal(1, aggregates.CompletedTransactionCount);

        NotificationLogPayload? senderPaymentNotification = null;
        var deadline = DateTimeOffset.UtcNow.AddSeconds(20);
        while (senderPaymentNotification is null && DateTimeOffset.UtcNow < deadline)
        {
            var page = await senderNotifClient.GetFromJsonAsync<NotificationPagePayload>(
                new Uri("/api/v1/notifications?unreadOnly=true", UriKind.Relative),
                MicroservicesHarness.JsonOptions);
            senderPaymentNotification = page?.Items.FirstOrDefault(n => n.EventType == "PaymentCompleted");
            if (senderPaymentNotification is null)
            {
                await Task.Delay(150);
            }
        }

        Assert.NotNull(senderPaymentNotification);

        using var readResp = await senderNotifClient.PatchAsync(
            new Uri($"/api/v1/notifications/{senderPaymentNotification.Id}/read", UriKind.Relative),
            content: null);
        readResp.EnsureSuccessStatusCode();

        NotificationLogPayload? receiverPaymentNotification = null;
        while (receiverPaymentNotification is null && DateTimeOffset.UtcNow < deadline)
        {
            var page = await receiverNotifClient.GetFromJsonAsync<NotificationPagePayload>(
                new Uri("/api/v1/notifications", UriKind.Relative),
                MicroservicesHarness.JsonOptions);
            receiverPaymentNotification = page?.Items.FirstOrDefault(n => n.EventType == "PaymentReceived");
            if (receiverPaymentNotification is null)
            {
                await Task.Delay(150);
            }
        }

        Assert.NotNull(receiverPaymentNotification);
    }

    [Fact]
    public async Task EndToEnd_InsufficientFundsTransfer_MarksFailed_AndPublishesPaymentFailedNotification()
    {
        var senderAuth = await harness.RegisterClientAsync($"fail-sender-{Guid.NewGuid():N}");
        var receiverAuth = await harness.RegisterClientAsync($"fail-recv-{Guid.NewGuid():N}");

        using var senderAcc = MicroservicesHarness.CreateAuthorizedClient(harness.AccountService, senderAuth.AccessToken);
        using var receiverAcc = MicroservicesHarness.CreateAuthorizedClient(harness.AccountService, receiverAuth.AccessToken);
        using var senderTx = MicroservicesHarness.CreateAuthorizedClient(harness.TransactionService, senderAuth.AccessToken);
        using var senderNotif = MicroservicesHarness.CreateAuthorizedClient(harness.NotificationService, senderAuth.AccessToken);

        using var openFrom = await senderAcc.PostAsJsonAsync(
            new Uri("/api/v1/accounts", UriKind.Relative),
            new { currency = "UAH", initialDeposit = 50.00m });
        openFrom.EnsureSuccessStatusCode();
        var fromAccount = (await openFrom.Content.ReadFromJsonAsync<AccountPayload>(MicroservicesHarness.JsonOptions))!;

        using var openTo = await receiverAcc.PostAsJsonAsync(
            new Uri("/api/v1/accounts", UriKind.Relative),
            new { currency = "UAH", initialDeposit = 10.00m });
        openTo.EnsureSuccessStatusCode();
        var toAccount = (await openTo.Content.ReadFromJsonAsync<AccountPayload>(MicroservicesHarness.JsonOptions))!;

        using var transferResp = await senderTx.PostAsJsonAsync(
            new Uri("/api/v1/transactions/transfers", UriKind.Relative),
            new { fromAccountId = fromAccount.Id, toIban = toAccount.Iban, amount = 500.00m, description = "Overdraft" });
        Assert.Equal(HttpStatusCode.Conflict, transferResp.StatusCode);

        NotificationLogPayload? failedNotif = null;
        var deadline = DateTimeOffset.UtcNow.AddSeconds(20);
        while (failedNotif is null && DateTimeOffset.UtcNow < deadline)
        {
            var page = await senderNotif.GetFromJsonAsync<NotificationPagePayload>(
                new Uri("/api/v1/notifications", UriKind.Relative),
                MicroservicesHarness.JsonOptions);
            failedNotif = page?.Items.FirstOrDefault(n => n.EventType == "PaymentFailed");
            if (failedNotif is null)
            {
                await Task.Delay(150);
            }
        }

        Assert.NotNull(failedNotif);
    }

    [Fact]
    public async Task EndToEnd_IdempotencyKeyMismatch_ReturnsConflict()
    {
        var senderAuth = await harness.RegisterClientAsync($"mismatch-s-{Guid.NewGuid():N}");
        var receiverAuth = await harness.RegisterClientAsync($"mismatch-r-{Guid.NewGuid():N}");

        using var senderAcc = MicroservicesHarness.CreateAuthorizedClient(harness.AccountService, senderAuth.AccessToken);
        using var receiverAcc = MicroservicesHarness.CreateAuthorizedClient(harness.AccountService, receiverAuth.AccessToken);
        using var senderTx = MicroservicesHarness.CreateAuthorizedClient(harness.TransactionService, senderAuth.AccessToken);

        using var openFrom = await senderAcc.PostAsJsonAsync(
            new Uri("/api/v1/accounts", UriKind.Relative),
            new { currency = "UAH", initialDeposit = 1000.00m });
        openFrom.EnsureSuccessStatusCode();
        var fromAccount = (await openFrom.Content.ReadFromJsonAsync<AccountPayload>(MicroservicesHarness.JsonOptions))!;

        using var openTo = await receiverAcc.PostAsJsonAsync(
            new Uri("/api/v1/accounts", UriKind.Relative),
            new { currency = "UAH", initialDeposit = 100.00m });
        openTo.EnsureSuccessStatusCode();
        var toAccount = (await openTo.Content.ReadFromJsonAsync<AccountPayload>(MicroservicesHarness.JsonOptions))!;

        var idemKey = $"ms-mismatch-{Guid.NewGuid():N}";
        using var req1 = new HttpRequestMessage(HttpMethod.Post, new Uri("/api/v1/transactions/transfers", UriKind.Relative))
        {
            Content = JsonContent.Create(new { fromAccountId = fromAccount.Id, toIban = toAccount.Iban, amount = 100.00m })
        };
        req1.Headers.Add("Idempotency-Key", idemKey);
        using var resp1 = await senderTx.SendAsync(req1);
        Assert.Equal(HttpStatusCode.Created, resp1.StatusCode);

        using var req2 = new HttpRequestMessage(HttpMethod.Post, new Uri("/api/v1/transactions/transfers", UriKind.Relative))
        {
            Content = JsonContent.Create(new { fromAccountId = fromAccount.Id, toIban = toAccount.Iban, amount = 200.00m })
        };
        req2.Headers.Add("Idempotency-Key", idemKey);
        using var resp2 = await senderTx.SendAsync(req2);
        Assert.Equal(HttpStatusCode.Conflict, resp2.StatusCode);
    }

    [Fact]
    public async Task InternalEndpoints_RejectMissingOrInvalidApiKey_AndDeduplicateTransferByTransactionId()
    {
        using var clientRaw = harness.ClientService.CreateClient();
        using var missingKeyResp = await clientRaw.GetAsync(
            new Uri($"/internal/clients/{Guid.NewGuid():D}/status", UriKind.Relative));
        Assert.Equal(HttpStatusCode.Unauthorized, missingKeyResp.StatusCode);

        using var accountRaw = harness.AccountService.CreateClient();
        accountRaw.DefaultRequestHeaders.Add(InternalAuthOptions.DefaultHeaderName, "invalid-key");
        using var wrongKeyResp = await accountRaw.GetAsync(
            new Uri($"/internal/accounts/{Guid.NewGuid():D}", UriKind.Relative));
        Assert.Equal(HttpStatusCode.Unauthorized, wrongKeyResp.StatusCode);

        var userA = await harness.RegisterClientAsync($"idem-a-{Guid.NewGuid():N}");
        var userB = await harness.RegisterClientAsync($"idem-b-{Guid.NewGuid():N}");
        using var authA = MicroservicesHarness.CreateAuthorizedClient(harness.AccountService, userA.AccessToken);
        using var authB = MicroservicesHarness.CreateAuthorizedClient(harness.AccountService, userB.AccessToken);

        using var accAResp = await authA.PostAsJsonAsync(
            new Uri("/api/v1/accounts", UriKind.Relative),
            new { currency = "UAH", initialDeposit = 1000.00m });
        accAResp.EnsureSuccessStatusCode();
        var accA = (await accAResp.Content.ReadFromJsonAsync<AccountPayload>(MicroservicesHarness.JsonOptions))!;

        using var accBResp = await authB.PostAsJsonAsync(
            new Uri("/api/v1/accounts", UriKind.Relative),
            new { currency = "UAH", initialDeposit = 100.00m });
        accBResp.EnsureSuccessStatusCode();
        var accB = (await accBResp.Content.ReadFromJsonAsync<AccountPayload>(MicroservicesHarness.JsonOptions))!;

        using var internalAccountClient = harness.AccountService.CreateClient();
        internalAccountClient.DefaultRequestHeaders.Add(InternalAuthOptions.DefaultHeaderName, MicroservicesHarness.InternalApiKey);

        var txId = Guid.NewGuid();
        var transferRequest = new TransferExecutionRequest(txId, accA.Id, accB.Id, 200.00m, "UAH", 0m);

        using var firstExec = await internalAccountClient.PostAsJsonAsync(
            new Uri("/internal/accounts/transfer", UriKind.Relative),
            transferRequest);
        firstExec.EnsureSuccessStatusCode();

        using var secondExec = await internalAccountClient.PostAsJsonAsync(
            new Uri("/internal/accounts/transfer", UriKind.Relative),
            transferRequest);
        secondExec.EnsureSuccessStatusCode();

        var reconciled = await internalAccountClient.GetFromJsonAsync<TransferExecutionResult>(
            new Uri($"/internal/accounts/transfers/{txId:D}", UriKind.Relative),
            MicroservicesHarness.JsonOptions);
        Assert.NotNull(reconciled);
        Assert.Equal(200.00m, reconciled.Amount);

        var afterA = await authA.GetFromJsonAsync<AccountPayload>(
            new Uri($"/api/v1/accounts/{accA.Id}", UriKind.Relative),
            MicroservicesHarness.JsonOptions);
        Assert.NotNull(afterA);
        Assert.Equal(800.00m, afterA.Balance);
    }

    [Fact]
    public async Task BlockedClientJwt_IsRejectedAcrossAccountTransactionAndNotificationServices()
    {
        var adminAuth = await harness.CreateAdminAsync($"block-{Guid.NewGuid():N}");
        var victimAuth = await harness.RegisterClientAsync($"victim-{Guid.NewGuid():N}");

        using var adminClient = MicroservicesHarness.CreateAuthorizedClient(harness.ClientService, adminAuth.AccessToken);
        using var blockResp = await adminClient.PatchAsJsonAsync(
            new Uri($"/api/v1/clients/{victimAuth.ClientId:D}/status", UriKind.Relative),
            new { status = "Blocked", reason = "Compliance test block" });
        blockResp.EnsureSuccessStatusCode();

        using var accClient = MicroservicesHarness.CreateAuthorizedClient(harness.AccountService, victimAuth.AccessToken);
        using var openAccResp = await accClient.PostAsJsonAsync(
            new Uri("/api/v1/accounts", UriKind.Relative),
            new { currency = "UAH", initialDeposit = 100.00m });
        Assert.Equal(HttpStatusCode.Forbidden, openAccResp.StatusCode);

        using var txClient = MicroservicesHarness.CreateAuthorizedClient(harness.TransactionService, victimAuth.AccessToken);
        using var transferResp = await txClient.PostAsJsonAsync(
            new Uri("/api/v1/transactions/transfers", UriKind.Relative),
            new { fromAccountId = Guid.NewGuid(), toIban = "UA213223130000026007233566002", amount = 10.00m });
        Assert.Equal(HttpStatusCode.Forbidden, transferResp.StatusCode);

        using var notifClient = MicroservicesHarness.CreateAuthorizedClient(harness.NotificationService, victimAuth.AccessToken);
        using var prefResp = await notifClient.PutAsJsonAsync(
            new Uri("/api/v1/notifications/preferences", UriKind.Relative),
            new { emailEnabled = true, smsEnabled = false, pushEnabled = false, inAppEnabled = true, minAmountThreshold = 0m });
        Assert.Equal(HttpStatusCode.Forbidden, prefResp.StatusCode);
    }

    [Fact]
    public async Task ConcurrentOppositeTransfers_DoNotDeadlock_AndPreserveTotalBalance()
    {
        var userA = await harness.RegisterClientAsync($"conc-a-{Guid.NewGuid():N}");
        var userB = await harness.RegisterClientAsync($"conc-b-{Guid.NewGuid():N}");

        using var accClientA = MicroservicesHarness.CreateAuthorizedClient(harness.AccountService, userA.AccessToken);
        using var accClientB = MicroservicesHarness.CreateAuthorizedClient(harness.AccountService, userB.AccessToken);
        using var txClientA = MicroservicesHarness.CreateAuthorizedClient(harness.TransactionService, userA.AccessToken);
        using var txClientB = MicroservicesHarness.CreateAuthorizedClient(harness.TransactionService, userB.AccessToken);

        using var respA = await accClientA.PostAsJsonAsync(
            new Uri("/api/v1/accounts", UriKind.Relative),
            new { currency = "UAH", initialDeposit = 5000.00m });
        respA.EnsureSuccessStatusCode();
        var accA = (await respA.Content.ReadFromJsonAsync<AccountPayload>(MicroservicesHarness.JsonOptions))!;

        using var respB = await accClientB.PostAsJsonAsync(
            new Uri("/api/v1/accounts", UriKind.Relative),
            new { currency = "UAH", initialDeposit = 5000.00m });
        respB.EnsureSuccessStatusCode();
        var accB = (await respB.Content.ReadFromJsonAsync<AccountPayload>(MicroservicesHarness.JsonOptions))!;

        var tasks = new List<Task<HttpResponseMessage>>(10);
        for (var i = 0; i < 5; i++)
        {
            tasks.Add(txClientA.PostAsJsonAsync(
                new Uri("/api/v1/transactions/transfers", UriKind.Relative),
                new { fromAccountId = accA.Id, toIban = accB.Iban, amount = 100.00m, description = $"A->B #{i}" }));
            tasks.Add(txClientB.PostAsJsonAsync(
                new Uri("/api/v1/transactions/transfers", UriKind.Relative),
                new { fromAccountId = accB.Id, toIban = accA.Iban, amount = 50.00m, description = $"B->A #{i}" }));
        }

        var responses = await Task.WhenAll(tasks);
        foreach (var resp in responses)
        {
            Assert.Equal(HttpStatusCode.Created, resp.StatusCode);
            resp.Dispose();
        }

        var finalA = await accClientA.GetFromJsonAsync<AccountPayload>(
            new Uri($"/api/v1/accounts/{accA.Id}", UriKind.Relative),
            MicroservicesHarness.JsonOptions);
        var finalB = await accClientB.GetFromJsonAsync<AccountPayload>(
            new Uri($"/api/v1/accounts/{accB.Id}", UriKind.Relative),
            MicroservicesHarness.JsonOptions);

        Assert.NotNull(finalA);
        Assert.NotNull(finalB);
        Assert.Equal(4750.00m, finalA.Balance);
        Assert.Equal(5250.00m, finalB.Balance);
        Assert.Equal(10000.00m, finalA.Balance + finalB.Balance);
    }

    [Fact]
    public async Task NotificationService_MalformedJsonRoutesToDlq_AndDeduplicatesDuplicateEventId()
    {
        var factory = new ConnectionFactory
        {
            HostName = harness.RabbitMqSettings.Host,
            Port = harness.RabbitMqSettings.Port,
            UserName = harness.RabbitMqSettings.UserName,
            Password = harness.RabbitMqSettings.Password
        };

        await using var conn = await factory.CreateConnectionAsync();
        await using var channel = await conn.CreateChannelAsync();

        var badEventId = Guid.NewGuid();
        var badProps = new BasicProperties
        {
            MessageId = badEventId.ToString("D"),
            Type = EventTypes.PaymentCompleted,
            ContentType = "application/json",
            DeliveryMode = DeliveryModes.Persistent
        };
        await channel.BasicPublishAsync(
            exchange: "onlinebanking.events",
            routingKey: EventRoutingKeys.PaymentCompleted,
            mandatory: false,
            basicProperties: badProps,
            body: Encoding.UTF8.GetBytes("{malformed-json"));

        BasicGetResult? dlqMsg = null;
        var dlqDeadline = DateTimeOffset.UtcNow.AddSeconds(15);
        while (dlqMsg is null && DateTimeOffset.UtcNow < dlqDeadline)
        {
            dlqMsg = await channel.BasicGetAsync("notifications.dlq", autoAck: true);
            if (dlqMsg is null)
            {
                await Task.Delay(100);
            }
        }

        Assert.NotNull(dlqMsg);
        Assert.Equal("{malformed-json", Encoding.UTF8.GetString(dlqMsg.Body.Span));

        var duplicateEvent = new ClientRegisteredEvent(
            Guid.NewGuid(),
            DateTimeOffset.UtcNow,
            "corr-dup-e2e",
            Guid.NewGuid(),
            "Dedup User",
            $"dedup-{Guid.NewGuid():N}@example.com",
            "+380671230000",
            "Active",
            "Unverified");

        var payloadBytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(duplicateEvent, MicroservicesHarness.JsonOptions));
        for (var i = 0; i < 2; i++)
        {
            var props = new BasicProperties
            {
                MessageId = duplicateEvent.EventId.ToString("D"),
                Type = duplicateEvent.EventType,
                ContentType = "application/json",
                DeliveryMode = DeliveryModes.Persistent
            };
            await channel.BasicPublishAsync(
                exchange: "onlinebanking.events",
                routingKey: duplicateEvent.RoutingKey,
                mandatory: false,
                basicProperties: props,
                body: payloadBytes);
        }

        var count = 0;
        var notifDeadline = DateTimeOffset.UtcNow.AddSeconds(15);
        while (count == 0 && DateTimeOffset.UtcNow < notifDeadline)
        {
            await using var scope = harness.NotificationService.Services.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<NotificationsServiceDbContext>();
            count = await db.NotificationLogs
                .AsNoTracking()
                .CountAsync(l => l.EventId == duplicateEvent.EventId && l.ClientId == duplicateEvent.ClientId);
            if (count == 0)
            {
                await Task.Delay(100);
            }
        }

        // Wait briefly to ensure any second duplicate delivery has settled.
        await Task.Delay(500);
        await using (var finalScope = harness.NotificationService.Services.CreateAsyncScope())
        {
            var db = finalScope.ServiceProvider.GetRequiredService<NotificationsServiceDbContext>();
            var finalCount = await db.NotificationLogs
                .AsNoTracking()
                .CountAsync(l => l.EventId == duplicateEvent.EventId && l.ClientId == duplicateEvent.ClientId);
            Assert.Equal(count, finalCount);
            Assert.True(finalCount >= 1);
        }
    }

    [Fact]
    public async Task ServiceOutboxBatchProcessor_ConcurrentWorkers_ClaimDisjointBatchesWithoutDuplicatePublish()
    {
        var dbName = $"outbox_test_{Guid.NewGuid():N}";
        await MicroservicesHarness.CreateDatabasesAsync(harness.PostgresConnectionString, dbName);
        var dbOptions = new DbContextOptionsBuilder<TransactionsServiceDbContext>()
            .UseNpgsql(
                MicroservicesHarness.WithDatabase(harness.PostgresConnectionString, dbName),
                npgsql => npgsql.MigrationsHistoryTable("__EFMigrationsHistory", TransactionsServiceDbContext.SchemaName))
            .Options;

        var eventIds = Enumerable.Range(0, 6).Select(_ => Guid.NewGuid()).ToArray();
        var now = DateTimeOffset.UtcNow;

        await using (var seedDb = new TransactionsServiceDbContext(dbOptions))
        {
            await seedDb.Database.MigrateAsync();
            foreach (var eventId in eventIds)
            {
                await seedDb.OutboxMessages.AddAsync(ServiceOutboxMessage.Create(
                    eventId,
                    EventTypes.PaymentCompleted,
                    EventRoutingKeys.PaymentCompleted,
                    "{}",
                    "corr-skip-locked",
                    now));
            }

            await seedDb.SaveChangesAsync();
        }

        var publishedIds = new ConcurrentBag<Guid>();
        var recordingPublisher = new RecordingPublisher(publishedIds);
        var rabbitOptions = Options.Create(new RabbitMqOptions { Enabled = true, MaxRetryCount = 5 });

        async Task<int> RunWorkerAsync()
        {
            await using var db = new TransactionsServiceDbContext(dbOptions);
            var processor = new ServiceOutboxBatchProcessor<TransactionsServiceDbContext>(
                db,
                recordingPublisher,
                rabbitOptions,
                new SystemDateTimeProvider(),
                NullLogger<ServiceOutboxBatchProcessor<TransactionsServiceDbContext>>.Instance);
            return await processor.ProcessBatchAsync(3);
        }

        var results = await Task.WhenAll(RunWorkerAsync(), RunWorkerAsync());
        Assert.Equal(6, results.Sum());
        Assert.Equal(6, publishedIds.Count);
        Assert.Equal(6, publishedIds.Distinct().Count());
    }

    private sealed class RecordingPublisher(ConcurrentBag<Guid> publishedIds) : IRabbitMqEventPublisher
    {
        public Task PublishAsync(
            Guid eventId,
            string eventType,
            string routingKey,
            string payloadJson,
            string? correlationId,
            DateTimeOffset occurredAtUtc,
            CancellationToken cancellationToken = default)
        {
            publishedIds.Add(eventId);
            return Task.CompletedTask;
        }
    }
}
