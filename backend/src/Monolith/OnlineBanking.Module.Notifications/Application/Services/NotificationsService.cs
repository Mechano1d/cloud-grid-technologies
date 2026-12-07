using OnlineBanking.Infrastructure.Auth;
using OnlineBanking.Module.Notifications.Application.Abstractions;
using OnlineBanking.Module.Notifications.Application.Dtos;
using OnlineBanking.Module.Notifications.Domain;
using OnlineBanking.Shared.Contracts;
using OnlineBanking.Shared.Results;
using OnlineBanking.Shared.Time;

namespace OnlineBanking.Module.Notifications.Application.Services;

public sealed class NotificationsService(
    INotificationRepository notificationRepository,
    IClientsApi clientsApi,
    ICurrentUser currentUser,
    IDateTimeProvider dateTimeProvider)
{
    public async Task<Result<NotificationPageResponse>> ListMyNotificationsAsync(
        bool unreadOnly,
        int page,
        int pageSize,
        CancellationToken cancellationToken = default)
    {
        if (!currentUser.TryGetClientId(out var clientId))
        {
            return Result.Failure<NotificationPageResponse>(DomainError.Unauthorized(
                "Auth.Unauthenticated",
                "Authentication is required."));
        }

        if (page < 1)
        {
            return Result.Failure<NotificationPageResponse>(DomainError.Validation(
                "Notifications.InvalidPage",
                "Page must be at least 1."));
        }

        if (pageSize is < 1 or > 100)
        {
            return Result.Failure<NotificationPageResponse>(DomainError.Validation(
                "Notifications.InvalidPageSize",
                "Page size must be between 1 and 100."));
        }

        if ((long)(page - 1) * pageSize > int.MaxValue)
        {
            return Result.Failure<NotificationPageResponse>(DomainError.Validation(
                "Notifications.PageOverflow",
                "Requested page exceeds maximum pagination range."));
        }

        var (items, totalCount) = await notificationRepository.ListLogsPageAsync(
            clientId,
            unreadOnly,
            page,
            pageSize,
            cancellationToken);

        return Result.Success(new NotificationPageResponse(
            items.Select(MapToResponse).ToList(),
            page,
            pageSize,
            totalCount));
    }

    public async Task<Result<NotificationLogResponse>> MarkAsReadAsync(
        Guid notificationId,
        CancellationToken cancellationToken = default)
    {
        if (!currentUser.TryGetClientId(out var clientId))
        {
            return Result.Failure<NotificationLogResponse>(DomainError.Unauthorized(
                "Auth.Unauthenticated",
                "Authentication is required."));
        }

        if (!await clientsApi.IsActiveClientAsync(clientId, cancellationToken))
        {
            return Result.Failure<NotificationLogResponse>(DomainError.Forbidden(
                "Clients.Inactive",
                "Client account is not active."));
        }

        var log = await notificationRepository.GetLogByIdAsync(notificationId, cancellationToken);
        if (log is null)
        {
            return Result.Failure<NotificationLogResponse>(DomainError.NotFound(
                "Notifications.NotFound",
                "Notification was not found."));
        }

        if (!currentUser.IsAdmin && log.ClientId != clientId)
        {
            return Result.Failure<NotificationLogResponse>(DomainError.Forbidden(
                "Notifications.Forbidden",
                "You do not have access to this notification."));
        }

        if (log.Status != NotificationStatus.Sent)
        {
            return Result.Failure<NotificationLogResponse>(DomainError.Conflict(
                "Notifications.NotReadable",
                "Only sent notifications can be marked as read."));
        }

        log.MarkRead(dateTimeProvider.UtcNow);
        await notificationRepository.SaveChangesAsync(cancellationToken);

        return Result.Success(MapToResponse(log));
    }

    public async Task<Result<NotificationPreferenceResponse>> GetMyPreferencesAsync(
        CancellationToken cancellationToken = default)
    {
        if (!currentUser.TryGetClientId(out var clientId))
        {
            return Result.Failure<NotificationPreferenceResponse>(DomainError.Unauthorized(
                "Auth.Unauthenticated",
                "Authentication is required."));
        }

        var pref = await notificationRepository.GetPreferenceByClientIdAsNoTrackingAsync(clientId, cancellationToken)
            ?? ClientNotificationPreference.CreateDefault(clientId, null, null, true, dateTimeProvider.UtcNow);

        return Result.Success(MapPreference(pref));
    }

    public async Task<Result<NotificationPreferenceResponse>> UpdateMyPreferencesAsync(
        UpdateNotificationPreferencesRequest request,
        CancellationToken cancellationToken = default)
    {
        if (!currentUser.TryGetClientId(out var clientId))
        {
            return Result.Failure<NotificationPreferenceResponse>(DomainError.Unauthorized(
                "Auth.Unauthenticated",
                "Authentication is required."));
        }

        if (!await clientsApi.IsActiveClientAsync(clientId, cancellationToken))
        {
            return Result.Failure<NotificationPreferenceResponse>(DomainError.Forbidden(
                "Clients.Inactive",
                "Client account is not active."));
        }

        var now = dateTimeProvider.UtcNow;
        var pref = await notificationRepository.GetPreferenceByClientIdAsync(clientId, cancellationToken);
        var isNew = pref is null;
        pref ??= ClientNotificationPreference.CreateDefault(clientId, null, null, true, now);

        var result = pref.UpdatePreferences(
            request.EmailEnabled,
            request.SmsEnabled,
            request.PushEnabled,
            request.InAppEnabled,
            request.MinAmountThreshold,
            now);

        if (result.IsFailure)
        {
            return Result.Failure<NotificationPreferenceResponse>(result.Error);
        }

        if (isNew)
        {
            await notificationRepository.AddPreferenceAsync(pref, cancellationToken);
            if (!await notificationRepository.TrySaveChangesAsync(cancellationToken))
            {
                pref = await notificationRepository.GetPreferenceByClientIdAsync(clientId, cancellationToken);
                if (pref is null)
                {
                    return Result.Failure<NotificationPreferenceResponse>(DomainError.Conflict(
                        "Notifications.PreferenceConflict",
                        "Unable to update notification preferences due to concurrent update."));
                }

                var retryResult = pref.UpdatePreferences(
                    request.EmailEnabled,
                    request.SmsEnabled,
                    request.PushEnabled,
                    request.InAppEnabled,
                    request.MinAmountThreshold,
                    now);

                if (retryResult.IsFailure)
                {
                    return Result.Failure<NotificationPreferenceResponse>(retryResult.Error);
                }

                await notificationRepository.SaveChangesAsync(cancellationToken);
            }
        }
        else
        {
            await notificationRepository.SaveChangesAsync(cancellationToken);
        }

        return Result.Success(MapPreference(pref));
    }

    private static NotificationLogResponse MapToResponse(NotificationLog log) =>
        new(
            log.Id,
            log.EventId,
            log.EventType,
            log.Channel.ToString(),
            log.Subject,
            log.Body,
            log.Status.ToString(),
            log.CreatedAtUtc,
            log.ReadAtUtc);

    private static NotificationPreferenceResponse MapPreference(ClientNotificationPreference pref) =>
        new(
            pref.ClientId,
            pref.EmailEnabled,
            pref.SmsEnabled,
            pref.PushEnabled,
            pref.InAppEnabled,
            pref.MinAmountThreshold,
            pref.UpdatedAtUtc);
}
