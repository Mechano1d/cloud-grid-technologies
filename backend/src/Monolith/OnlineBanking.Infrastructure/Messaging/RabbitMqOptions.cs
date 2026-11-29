namespace OnlineBanking.Infrastructure.Messaging;

public sealed class RabbitMqOptions
{
    public const string SectionName = "RabbitMq";

    public bool Enabled { get; init; }
    public string Host { get; init; } = "localhost";
    public int Port { get; init; } = 5672;
    public string VirtualHost { get; init; } = "/";
    public string UserName { get; init; } = "guest";
    public string Password { get; init; } = "guest";
    public string ExchangeName { get; init; } = "onlinebanking.events";
    public string DeadLetterExchangeName { get; init; } = "onlinebanking.events.dlx";
    public string NotificationsQueueName { get; init; } = "notifications.events";
    public string DeadLetterQueueName { get; init; } = "notifications.dlq";
    public int OutboxPollIntervalSeconds { get; init; } = 2;
    public int OutboxBatchSize { get; init; } = 50;
    public int MaxRetryCount { get; init; } = 5;
}
