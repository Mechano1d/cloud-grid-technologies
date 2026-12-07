extern alias NotificationWorker;

using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NotificationWorker::OnlineBanking.NotificationWorker.Data;
using NotificationWorker::OnlineBanking.NotificationWorker.Messaging;
using NotificationWorker::OnlineBanking.NotificationWorker.Services;
using OnlineBanking.Api.Messaging;
using OnlineBanking.Infrastructure.Messaging;
using OnlineBanking.Module.Notifications.Domain;
using OnlineBanking.Module.Transactions.Domain;
using OnlineBanking.Persistence;
using OnlineBanking.Persistence.Seeding;
using OnlineBanking.Shared.Events;
using OnlineBanking.Shared.Time;
using RabbitMQ.Client;
using Testcontainers.PostgreSql;
using Testcontainers.RabbitMq;

namespace OnlineBanking.IntegrationTests;

public sealed class RabbitMqMessagingIntegrationTests : IAsyncLifetime
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:17-alpine").Build();
    private readonly RabbitMqContainer _rabbitMq = new RabbitMqBuilder("rabbitmq:4-management-alpine")
        .WithUsername("rabbitmq")
        .WithPassword("rabbitmq")
        .Build();

    public Task InitializeAsync() => Task.WhenAll(_postgres.StartAsync(), _rabbitMq.StartAsync());

    public async Task DisposeAsync()
    {
        await _postgres.DisposeAsync();
        await _rabbitMq.DisposeAsync();
    }

    [Fact]
    public async Task OutboxToRabbitMqToWorkerAndDlq_WorkEndToEnd()
    {
        var dbOptions = new DbContextOptionsBuilder<OnlineBankingDbContext>()
            .UseNpgsql(_postgres.GetConnectionString())
            .Options;
        var dateTimeProvider = new SystemDateTimeProvider();

        await using (var migrationDb = new OnlineBankingDbContext(dbOptions))
        {
            await migrationDb.Database.MigrateAsync();
            await SystemReferenceDataSeeder.SeedAsync(migrationDb, dateTimeProvider);
        }

        var amqpUri = new Uri(_rabbitMq.GetConnectionString());
        var rabbitOptions = Options.Create(new RabbitMqOptions
        {
            Enabled = true,
            Host = amqpUri.Host,
            Port = amqpUri.Port,
            VirtualHost = "/",
            UserName = "rabbitmq",
            Password = "rabbitmq",
            ExchangeName = "onlinebanking.events",
            DeadLetterExchangeName = "onlinebanking.events.dlx",
            NotificationsQueueName = "notifications.events",
            DeadLetterQueueName = "notifications.dlq",
            MaxRetryCount = 3
        });

        var workerServices = new ServiceCollection();
        workerServices.AddLogging();
        workerServices.AddSingleton<IDateTimeProvider>(dateTimeProvider);
        workerServices.AddSingleton(rabbitOptions);
        workerServices.AddDbContext<NotificationsWorkerDbContext>(opt => opt.UseNpgsql(_postgres.GetConnectionString()));
        workerServices.AddScoped<NotificationEventProcessor>();

        await using var workerProvider = workerServices.BuildServiceProvider();
        using var consumer = new RabbitMqNotificationConsumer(
            workerProvider.GetRequiredService<IServiceScopeFactory>(),
            rabbitOptions,
            NullLogger<RabbitMqNotificationConsumer>.Instance);

        await consumer.StartAsync(CancellationToken.None);

        try
        {
            var connectedDeadline = DateTimeOffset.UtcNow.AddSeconds(15);
            while (!consumer.IsConnected && DateTimeOffset.UtcNow < connectedDeadline)
            {
                await Task.Delay(100);
            }

            Assert.True(consumer.IsConnected);

            var clientId = Guid.NewGuid();
            var validEvent = new ClientRegisteredEvent(
                Guid.NewGuid(),
                DateTimeOffset.UtcNow,
                "corr-e2e-1",
                clientId,
                "Mariia Kovalenko",
                "mariia@example.com",
                "+380671234500",
                "Active",
                "Unverified");

            await using (var apiDb = new OnlineBankingDbContext(dbOptions))
            {
                var outboxMsg = OutboxMessage.Create(
                    validEvent.EventId,
                    validEvent.EventType,
                    validEvent.RoutingKey,
                    JsonSerializer.Serialize(validEvent, JsonOptions),
                    validEvent.CorrelationId,
                    validEvent.OccurredAtUtc);
                await apiDb.OutboxMessages.AddAsync(outboxMsg);
                await apiDb.SaveChangesAsync();
            }

            await using var publisher = new RabbitMqEventPublisher(rabbitOptions, NullLogger<RabbitMqEventPublisher>.Instance);

            await using (var batchDb = new OnlineBankingDbContext(dbOptions))
            {
                var processor = new OutboxBatchProcessor(
                    batchDb,
                    publisher,
                    rabbitOptions,
                    dateTimeProvider,
                    NullLogger<OutboxBatchProcessor>.Instance);

                var processedCount = await processor.ProcessBatchAsync(10);
                Assert.Equal(1, processedCount);
            }

            await using (var verifyDb = new NotificationsWorkerDbContext(
                             new DbContextOptionsBuilder<NotificationsWorkerDbContext>()
                                 .UseNpgsql(_postgres.GetConnectionString())
                                 .Options))
            {
                NotificationLog? deliveredLog = null;
                var deliveryDeadline = DateTimeOffset.UtcNow.AddSeconds(15);
                while (deliveredLog is null && DateTimeOffset.UtcNow < deliveryDeadline)
                {
                    deliveredLog = await verifyDb.NotificationLogs
                        .AsNoTracking()
                        .FirstOrDefaultAsync(l => l.EventId == validEvent.EventId && l.ClientId == clientId);
                    if (deliveredLog is null)
                    {
                        await Task.Delay(100);
                    }
                }

                Assert.NotNull(deliveredLog);
                Assert.Equal(NotificationStatus.Sent, deliveredLog.Status);
                Assert.Equal(EventTypes.ClientRegistered, deliveredLog.EventType);
            }

            var badEventId = Guid.NewGuid();
            await publisher.PublishAsync(
                badEventId,
                EventTypes.PaymentCompleted,
                EventRoutingKeys.PaymentCompleted,
                "{invalid-json",
                "corr-dlq-1",
                DateTimeOffset.UtcNow);

            var factory = new ConnectionFactory
            {
                HostName = amqpUri.Host,
                Port = amqpUri.Port,
                UserName = "rabbitmq",
                Password = "rabbitmq"
            };
            await using var dlqConn = await factory.CreateConnectionAsync();
            await using var dlqChannel = await dlqConn.CreateChannelAsync();

            BasicGetResult? dlqMessage = null;
            var dlqDeadline = DateTimeOffset.UtcNow.AddSeconds(10);
            while (dlqMessage is null && DateTimeOffset.UtcNow < dlqDeadline)
            {
                dlqMessage = await dlqChannel.BasicGetAsync("notifications.dlq", autoAck: true);
                if (dlqMessage is null)
                {
                    await Task.Delay(100);
                }
            }

            Assert.NotNull(dlqMessage);
            Assert.Equal(badEventId.ToString("D"), dlqMessage.BasicProperties.MessageId);
            Assert.Equal("{invalid-json", Encoding.UTF8.GetString(dlqMessage.Body.Span));
        }
        finally
        {
            await consumer.StopAsync(CancellationToken.None);
        }
    }
}
