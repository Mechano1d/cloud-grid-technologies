using System.Text.RegularExpressions;
using OnlineBanking.Shared.Results;

namespace OnlineBanking.Module.Notifications.Domain;

public sealed class NotificationTemplate
{
    private NotificationTemplate()
    {
    }

    private NotificationTemplate(
        Guid id,
        string eventType,
        NotificationChannel channel,
        string subjectTemplate,
        string bodyTemplate,
        bool isActive,
        DateTimeOffset updatedAtUtc)
    {
        Id = id;
        EventType = eventType;
        Channel = channel;
        SubjectTemplate = subjectTemplate;
        BodyTemplate = bodyTemplate;
        IsActive = isActive;
        UpdatedAtUtc = updatedAtUtc;
    }

    public Guid Id { get; private set; }
    public string EventType { get; private set; } = string.Empty;
    public NotificationChannel Channel { get; private set; }
    public string SubjectTemplate { get; private set; } = string.Empty;
    public string BodyTemplate { get; private set; } = string.Empty;
    public bool IsActive { get; private set; }
    public DateTimeOffset UpdatedAtUtc { get; private set; }

    public static Result<NotificationTemplate> Create(
        string eventType,
        NotificationChannel channel,
        string subjectTemplate,
        string bodyTemplate,
        bool isActive,
        DateTimeOffset updatedAtUtc,
        Guid? id = null)
    {
        var trimmedEventType = eventType?.Trim() ?? string.Empty;
        if (trimmedEventType.Length is < 2 or > 100)
        {
            return Result.Failure<NotificationTemplate>(DomainError.Validation(
                "Notifications.InvalidEventType",
                "Event type must be between 2 and 100 characters."));
        }

        var trimmedSubject = subjectTemplate?.Trim() ?? string.Empty;
        if (trimmedSubject.Length is < 1 or > 200)
        {
            return Result.Failure<NotificationTemplate>(DomainError.Validation(
                "Notifications.InvalidSubjectTemplate",
                "Subject template must be between 1 and 200 characters."));
        }

        var trimmedBody = bodyTemplate?.Trim() ?? string.Empty;
        if (trimmedBody.Length is < 1 or > 2000)
        {
            return Result.Failure<NotificationTemplate>(DomainError.Validation(
                "Notifications.InvalidBodyTemplate",
                "Body template must be between 1 and 2000 characters."));
        }

        return Result.Success(new NotificationTemplate(
            id ?? Guid.NewGuid(),
            trimmedEventType,
            channel,
            trimmedSubject,
            trimmedBody,
            isActive,
            updatedAtUtc));
    }
}

public static partial class TemplateRenderer
{
    public static string Render(string template, IReadOnlyDictionary<string, string> tokens)
    {
        if (string.IsNullOrEmpty(template) || tokens.Count == 0)
        {
            return template;
        }

        return PlaceholderRegex().Replace(template, match =>
            tokens.TryGetValue(match.Groups[1].Value, out var value)
                ? value ?? string.Empty
                : match.Value);
    }

    [GeneratedRegex(@"\{\{([A-Za-z0-9_]+)\}\}", RegexOptions.CultureInvariant)]
    private static partial Regex PlaceholderRegex();
}

public sealed record NotificationTemplateSeed(
    Guid Id,
    string EventType,
    NotificationChannel Channel,
    string SubjectTemplate,
    string BodyTemplate);

public static class DefaultNotificationTemplates
{
    public static IReadOnlyList<NotificationTemplateSeed> All { get; } =
    [
        new(
            Guid.Parse("44444444-4444-4444-4444-444444444401"),
            "PaymentCompleted",
            NotificationChannel.InApp,
            "Transfer {{amount}} {{currency}} completed",
            "Transfer to {{toIban}} for {{amount}} {{currency}} (fee {{feeAmount}} {{currency}}) completed. {{description}}"),
        new(
            Guid.Parse("44444444-4444-4444-4444-444444444402"),
            "PaymentCompleted",
            NotificationChannel.Email,
            "Online Banking: Payment {{amount}} {{currency}} completed",
            "Your payment of {{amount}} {{currency}} to {{toIban}} has been completed. Transaction ID: {{transactionId}}."),
        new(
            Guid.Parse("44444444-4444-4444-4444-444444444403"),
            "PaymentReceived",
            NotificationChannel.InApp,
            "Incoming transfer {{amount}} {{currency}}",
            "You received {{amount}} {{currency}} to {{toIban}}. {{description}}"),
        new(
            Guid.Parse("44444444-4444-4444-4444-444444444404"),
            "PaymentFailed",
            NotificationChannel.InApp,
            "Transfer {{amount}} {{currency}} failed",
            "Transfer to {{toIban}} for {{amount}} {{currency}} failed ({{failureCode}}): {{failureReason}}"),
        new(
            Guid.Parse("44444444-4444-4444-4444-444444444405"),
            "ClientRegistered",
            NotificationChannel.InApp,
            "Welcome to Online Banking, {{fullName}}",
            "Your client profile is active. Complete KYC verification to unlock higher transfer limits."),
        new(
            Guid.Parse("44444444-4444-4444-4444-444444444406"),
            "ClientStatusChanged",
            NotificationChannel.InApp,
            "Account profile status: {{newStatus}}",
            "Your client profile status changed from {{previousStatus}} to {{newStatus}}. Reason: {{reason}}"),
        new(
            Guid.Parse("44444444-4444-4444-4444-444444444407"),
            "ClientKycReviewed",
            NotificationChannel.InApp,
            "KYC verification {{kycStatus}}",
            "Your KYC verification status is now {{kycStatus}}. {{reviewNote}}"),
        new(
            Guid.Parse("44444444-4444-4444-4444-444444444408"),
            "AccountStatusChanged",
            NotificationChannel.InApp,
            "Bank account {{iban}} is {{newStatus}}",
            "Status of account {{iban}} changed from {{previousStatus}} to {{newStatus}}. {{reason}}"),
        new(
            Guid.Parse("44444444-4444-4444-4444-444444444409"),
            "AccountHoldChanged",
            NotificationChannel.InApp,
            "Account hold {{action}}: {{amount}} {{currency}}",
            "Hold on account {{accountId}} was {{action}} for {{amount}} {{currency}}. {{reason}}")
    ];
}
