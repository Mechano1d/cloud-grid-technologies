namespace OnlineBanking.Shared.Events;

public sealed class ServiceOutboxMessage
{
    private ServiceOutboxMessage()
    {
    }

    private ServiceOutboxMessage(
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
    public DateTimeOffset? NextRetryAtUtc { get; private set; }
    public DateTimeOffset? DeadLetteredAtUtc { get; private set; }
    public string? LastError { get; private set; }

    public static ServiceOutboxMessage Create(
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
        NextRetryAtUtc = null;
        LastError = null;
    }

    public void MarkFailed(string errorMessage, DateTimeOffset nowUtc, int maxRetryCount = 5)
    {
        RetryCount++;
        var normalized = string.IsNullOrWhiteSpace(errorMessage) ? "Unknown error" : errorMessage.Trim();
        LastError = normalized.Length <= 1000 ? normalized : normalized[..1000];

        if (RetryCount >= Math.Max(1, maxRetryCount))
        {
            DeadLetteredAtUtc = nowUtc;
            NextRetryAtUtc = null;
            return;
        }

        var shift = Math.Min(Math.Max(RetryCount, 0), 8);
        var backoffSeconds = Math.Min(300, (1 << shift) * 2);
        NextRetryAtUtc = nowUtc.AddSeconds(backoffSeconds);
    }
}
