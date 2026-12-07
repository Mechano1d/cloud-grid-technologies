using OnlineBanking.Shared.Results;
using OnlineBanking.Shared.Validation;

namespace OnlineBanking.Module.Notifications.Domain;

public sealed class ClientNotificationPreference
{
    private ClientNotificationPreference()
    {
    }

    private ClientNotificationPreference(
        Guid clientId,
        string? email,
        string? phone,
        bool isClientActive,
        bool emailEnabled,
        bool smsEnabled,
        bool pushEnabled,
        bool inAppEnabled,
        decimal minAmountThreshold,
        DateTimeOffset updatedAtUtc)
    {
        ClientId = clientId;
        Email = email;
        Phone = phone;
        IsClientActive = isClientActive;
        EmailEnabled = emailEnabled;
        SmsEnabled = smsEnabled;
        PushEnabled = pushEnabled;
        InAppEnabled = inAppEnabled;
        MinAmountThreshold = minAmountThreshold;
        UpdatedAtUtc = updatedAtUtc;
    }

    public Guid ClientId { get; private set; }
    public string? Email { get; private set; }
    public string? Phone { get; private set; }
    public bool IsClientActive { get; private set; }
    public bool EmailEnabled { get; private set; }
    public bool SmsEnabled { get; private set; }
    public bool PushEnabled { get; private set; }
    public bool InAppEnabled { get; private set; }
    public decimal MinAmountThreshold { get; private set; }
    public DateTimeOffset UpdatedAtUtc { get; private set; }

    public static ClientNotificationPreference CreateDefault(
        Guid clientId,
        string? email,
        string? phone,
        bool isClientActive,
        DateTimeOffset updatedAtUtc) =>
        new(
            clientId,
            string.IsNullOrWhiteSpace(email) ? null : email.Trim().ToLowerInvariant(),
            string.IsNullOrWhiteSpace(phone) ? null : phone.Trim(),
            isClientActive,
            emailEnabled: true,
            smsEnabled: false,
            pushEnabled: true,
            inAppEnabled: true,
            minAmountThreshold: 0m,
            updatedAtUtc);

    public void UpdateContactProjection(string? email, string? phone, bool isClientActive, DateTimeOffset updatedAtUtc)
    {
        if (!string.IsNullOrWhiteSpace(email))
        {
            Email = email.Trim().ToLowerInvariant();
        }

        if (!string.IsNullOrWhiteSpace(phone))
        {
            Phone = phone.Trim();
        }

        IsClientActive = isClientActive;
        UpdatedAtUtc = updatedAtUtc;
    }

    public void UpdateStatusProjection(bool isClientActive, DateTimeOffset updatedAtUtc)
    {
        IsClientActive = isClientActive;
        UpdatedAtUtc = updatedAtUtc;
    }

    public Result UpdatePreferences(
        bool emailEnabled,
        bool smsEnabled,
        bool pushEnabled,
        bool inAppEnabled,
        decimal minAmountThreshold,
        DateTimeOffset updatedAtUtc)
    {
        if (!MoneyValidation.IsValidNonNegativeAmount(minAmountThreshold))
        {
            return Result.Failure(DomainError.Validation(
                "Notifications.InvalidThreshold",
                "Minimum amount threshold must be non-negative with at most 2 decimal places."));
        }

        EmailEnabled = emailEnabled;
        SmsEnabled = smsEnabled;
        PushEnabled = pushEnabled;
        InAppEnabled = inAppEnabled;
        MinAmountThreshold = minAmountThreshold;
        UpdatedAtUtc = updatedAtUtc;
        return Result.Success();
    }

    public bool IsChannelEnabled(NotificationChannel channel) =>
        channel switch
        {
            NotificationChannel.Email => EmailEnabled,
            NotificationChannel.Sms => SmsEnabled,
            NotificationChannel.Push => PushEnabled,
            NotificationChannel.InApp => InAppEnabled,
            _ => false
        };
}
