namespace OnlineBanking.Module.Transactions.Domain;

public sealed class OutboxMessage
{
    private OutboxMessage()
    {
    }

    private OutboxMessage(
        Guid eventId,
        string eventType,
        string routingKey,
        string payloadJson,
        string? correlationId,
        DateTimeOffset occurredAtUtc)
    {
        EventId = eventId;
        EventType = eventType;
        RoutingKey = routingKey;
        PayloadJson = payloadJson;
        CorrelationId = correlationId;
        OccurredAtUtc = occurredAtUtc;
    }

    public long Id { get; private set; }
    public Guid EventId { get; private set; }
    public string EventType { get; private set; } = string.Empty;
    public string RoutingKey { get; private set; } = string.Empty;
    public string PayloadJson { get; private set; } = string.Empty;
    public string? CorrelationId { get; private set; }
    public DateTimeOffset OccurredAtUtc { get; private set; }
    public DateTimeOffset? ProcessedAtUtc { get; private set; }
    public int RetryCount { get; private set; }
    public string? LastError { get; private set; }

    public static OutboxMessage Create(
        Guid eventId,
        string eventType,
        string routingKey,
        string payloadJson,
        string? correlationId,
        DateTimeOffset occurredAtUtc) =>
        new(eventId, eventType, routingKey, payloadJson, correlationId, occurredAtUtc);

    public void MarkProcessed(DateTimeOffset processedAtUtc)
    {
        ProcessedAtUtc = processedAtUtc;
        LastError = null;
    }

    public void MarkFailed(string errorMessage)
    {
        RetryCount++;
        var normalized = string.IsNullOrWhiteSpace(errorMessage) ? "Unknown error" : errorMessage.Trim();
        LastError = normalized.Length <= 1000 ? normalized : normalized[..1000];
    }
}
