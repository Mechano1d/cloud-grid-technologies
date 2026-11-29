using System.ComponentModel.DataAnnotations;

namespace OnlineBanking.Module.Notifications.Application.Dtos;

public sealed record NotificationLogResponse(
    Guid Id,
    Guid EventId,
    string EventType,
    string Channel,
    string Subject,
    string Body,
    string Status,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset? ReadAtUtc);

public sealed record NotificationPageResponse(
    IReadOnlyList<NotificationLogResponse> Items,
    int Page,
    int PageSize,
    int TotalCount);

public sealed record NotificationPreferenceResponse(
    Guid ClientId,
    bool EmailEnabled,
    bool SmsEnabled,
    bool PushEnabled,
    bool InAppEnabled,
    decimal MinAmountThreshold,
    DateTimeOffset UpdatedAtUtc);

public sealed record UpdateNotificationPreferencesRequest(
    bool EmailEnabled,
    bool SmsEnabled,
    bool PushEnabled,
    bool InAppEnabled,
    [Range(typeof(decimal), "0", "10000000", ParseLimitsInInvariantCulture = true)] decimal MinAmountThreshold);
