namespace OnlineBanking.Module.Notifications.Domain;

public sealed class NotificationLog
{
    private NotificationLog()
    {
    }

    private NotificationLog(
        Guid id,
        Guid eventId,
        Guid clientId,
        string eventType,
        NotificationChannel channel,
        Guid? templateId,
        string subject,
        string body,
        NotificationStatus status,
        string? errorMessage,
        DateTimeOffset createdAtUtc,
        DateTimeOffset? sentAtUtc)
    {
        Id = id;
        EventId = eventId;
        ClientId = clientId;
        EventType = eventType;
        Channel = channel;
        TemplateId = templateId;
        Subject = subject;
        Body = body;
        Status = status;
        ErrorMessage = errorMessage;
        CreatedAtUtc = createdAtUtc;
        SentAtUtc = sentAtUtc;
    }

    public Guid Id { get; private set; }
    public Guid EventId { get; private set; }
    public Guid ClientId { get; private set; }
    public string EventType { get; private set; } = string.Empty;
    public NotificationChannel Channel { get; private set; }
    public Guid? TemplateId { get; private set; }
    public string Subject { get; private set; } = string.Empty;
    public string Body { get; private set; } = string.Empty;
    public NotificationStatus Status { get; private set; }
    public string? ErrorMessage { get; private set; }
    public DateTimeOffset CreatedAtUtc { get; private set; }
    public DateTimeOffset? SentAtUtc { get; private set; }
    public DateTimeOffset? ReadAtUtc { get; private set; }

    public static NotificationLog CreateSent(
        Guid eventId,
        Guid clientId,
        string eventType,
        NotificationChannel channel,
        Guid? templateId,
        string subject,
        string body,
        DateTimeOffset createdAtUtc,
        Guid? id = null) =>
        new(
            id ?? Guid.NewGuid(),
            eventId,
            clientId,
            eventType,
            channel,
            templateId,
            Truncate(subject, 200),
            Truncate(body, 2000),
            NotificationStatus.Sent,
            null,
            createdAtUtc,
            createdAtUtc);

    public static NotificationLog CreateSkipped(
        Guid eventId,
        Guid clientId,
        string eventType,
        NotificationChannel channel,
        Guid? templateId,
        string subject,
        string body,
        string reason,
        DateTimeOffset createdAtUtc,
        Guid? id = null) =>
        new(
            id ?? Guid.NewGuid(),
            eventId,
            clientId,
            eventType,
            channel,
            templateId,
            Truncate(subject, 200),
            Truncate(body, 2000),
            NotificationStatus.Skipped,
            Truncate(reason, 500),
            createdAtUtc,
            null);

    public void MarkRead(DateTimeOffset readAtUtc)
    {
        ReadAtUtc ??= readAtUtc;
    }

    private static string Truncate(string value, int maxLength)
    {
        var trimmed = string.IsNullOrWhiteSpace(value) ? string.Empty : value.Trim();
        return trimmed.Length <= maxLength ? trimmed : trimmed[..maxLength];
    }
}
