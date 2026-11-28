using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using OnlineBanking.Infrastructure.Messaging;
using OnlineBanking.ServiceChassis.Messaging;
using OnlineBanking.ServiceChassis.Persistence;
using OnlineBanking.Shared.Events;
using OnlineBanking.Shared.Time;

namespace OnlineBanking.UnitTests.Microservices;

public sealed class ServiceOutboxTests
{
    private static readonly DateTimeOffset BaseNow = new(2026, 11, 28, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public void MarkFailed_AppliesExponentialBackoff_AndDeadLettersAtMaxRetryCount()
    {
        var message = ServiceOutboxMessage.Create(
            Guid.NewGuid(),
            "ClientRegistered",
            "client.registered",
            "{}",
            "corr-service-1",
            BaseNow);

        message.MarkFailed("Transient #1", BaseNow, maxRetryCount: 3);
        Assert.Equal(1, message.RetryCount);
        Assert.Equal(BaseNow.AddSeconds(4), message.NextRetryAtUtc);
        Assert.Null(message.DeadLetteredAtUtc);

        message.MarkFailed("Transient #2", BaseNow.AddSeconds(5), maxRetryCount: 3);
        Assert.Equal(2, message.RetryCount);
        Assert.Equal(BaseNow.AddSeconds(13), message.NextRetryAtUtc);
        Assert.Null(message.DeadLetteredAtUtc);

        message.MarkFailed("Final failure", BaseNow.AddSeconds(20), maxRetryCount: 3);
        Assert.Equal(3, message.RetryCount);
        Assert.Null(message.NextRetryAtUtc);
        Assert.Equal(BaseNow.AddSeconds(20), message.DeadLetteredAtUtc);
        Assert.Equal("Final failure", message.LastError);
    }

    [Fact]
    public void MarkFailed_HighRetryCount_ClampsBackoffWithoutIntegerOverflow()
    {
        var message = ServiceOutboxMessage.Create(
            Guid.NewGuid(),
            "PaymentCompleted",
            "payment.completed",
            "{}",
            "corr-overflow-1",
            BaseNow);

        for (var i = 0; i < 35; i++)
        {
            message.MarkFailed("Transient outage", BaseNow, maxRetryCount: 100);
        }

        Assert.Equal(35, message.RetryCount);
        Assert.Null(message.DeadLetteredAtUtc);
        Assert.Equal(BaseNow.AddSeconds(300), message.NextRetryAtUtc);
    }

    [Fact]
    public async Task ProcessMessagesAsync_NonConnectivityFailure_DoesNotBlockSubsequentMessages()
    {
        var first = ServiceOutboxMessage.Create(Guid.NewGuid(), "PaymentFailed", "payment.failed", "{}", "corr-1", BaseNow);
        var second = ServiceOutboxMessage.Create(Guid.NewGuid(), "PaymentCompleted", "payment.completed", "{}", "corr-2", BaseNow);

        var publisher = new FakeRabbitMqEventPublisher(eventId =>
            eventId == first.EventId ? new InvalidOperationException("Unexpected payload error") : null);

        await using var dbContext = CreateUnusedDbContext();
        var processor = CreateProcessor(dbContext, publisher, new StubDateTimeProvider(BaseNow));

        var processed = await processor.ProcessMessagesAsync([first, second], maxRetryCount: 5);

        Assert.Equal(1, processed);
        Assert.Equal(2, publisher.AttemptedEventIds.Count);
        Assert.Null(first.ProcessedAtUtc);
        Assert.Equal(1, first.RetryCount);
        Assert.Equal(BaseNow, second.ProcessedAtUtc);
    }

    [Fact]
    public async Task ProcessMessagesAsync_BrokerConnectivityException_BreaksBatchAndDeadLettersWhenExhausted()
    {
        var first = ServiceOutboxMessage.Create(Guid.NewGuid(), "AccountStatusChanged", "account.status_changed", "{}", "corr-1", BaseNow);
        var second = ServiceOutboxMessage.Create(Guid.NewGuid(), "ClientRegistered", "client.registered", "{}", "corr-2", BaseNow);
        first.MarkFailed("Prior attempt", BaseNow.AddSeconds(-10), maxRetryCount: 2);

        var publisher = new FakeRabbitMqEventPublisher(_ => new TimeoutException("Broker socket timed out"));
        await using var dbContext = CreateUnusedDbContext();
        var processor = CreateProcessor(dbContext, publisher, new StubDateTimeProvider(BaseNow));

        var processed = await processor.ProcessMessagesAsync([first, second], maxRetryCount: 2);

        Assert.Equal(0, processed);
        Assert.Single(publisher.AttemptedEventIds);
        Assert.Equal(2, first.RetryCount);
        Assert.Equal(BaseNow, first.DeadLetteredAtUtc);
        Assert.Null(first.NextRetryAtUtc);
        Assert.Equal(0, second.RetryCount);
        Assert.Null(second.ProcessedAtUtc);
    }

    private static TestOutboxDbContext CreateUnusedDbContext() =>
        new(new DbContextOptionsBuilder<TestOutboxDbContext>()
            .UseNpgsql("Host=localhost;Database=unused")
            .Options);

    private static ServiceOutboxBatchProcessor<TestOutboxDbContext> CreateProcessor(
        TestOutboxDbContext dbContext,
        IRabbitMqEventPublisher publisher,
        IDateTimeProvider dateTimeProvider) =>
        new(
            dbContext,
            publisher,
            Options.Create(new RabbitMqOptions { Enabled = true, MaxRetryCount = 5 }),
            dateTimeProvider,
            NullLogger<ServiceOutboxBatchProcessor<TestOutboxDbContext>>.Instance);

    private sealed class TestOutboxDbContext(DbContextOptions<TestOutboxDbContext> options)
        : DbContext(options), IOutboxDbContext
    {
        public string OutboxSchema => "clients";
        public DbSet<ServiceOutboxMessage> OutboxMessages => Set<ServiceOutboxMessage>();
    }

    private sealed class StubDateTimeProvider(DateTimeOffset utcNow) : IDateTimeProvider
    {
        public DateTimeOffset UtcNow { get; } = utcNow;
    }

    private sealed class FakeRabbitMqEventPublisher(Func<Guid, Exception?> failureSelector) : IRabbitMqEventPublisher
    {
        public List<Guid> AttemptedEventIds { get; } = [];

        public Task PublishAsync(
            Guid eventId,
            string eventType,
            string routingKey,
            string payloadJson,
            string? correlationId,
            DateTimeOffset occurredAtUtc,
            CancellationToken cancellationToken = default)
        {
            AttemptedEventIds.Add(eventId);
            var failure = failureSelector(eventId);
            return failure is not null ? Task.FromException(failure) : Task.CompletedTask;
        }
    }
}
