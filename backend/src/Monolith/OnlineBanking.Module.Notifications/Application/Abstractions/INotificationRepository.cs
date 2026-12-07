using OnlineBanking.Module.Notifications.Domain;

namespace OnlineBanking.Module.Notifications.Application.Abstractions;

public interface INotificationRepository
{
    Task<NotificationLog?> GetLogByIdAsync(Guid id, CancellationToken cancellationToken = default);
    Task<(IReadOnlyList<NotificationLog> Items, int TotalCount)> ListLogsPageAsync(
        Guid clientId,
        bool unreadOnly,
        int page,
        int pageSize,
        CancellationToken cancellationToken = default);
    Task<ClientNotificationPreference?> GetPreferenceByClientIdAsync(
        Guid clientId,
        CancellationToken cancellationToken = default);
    Task<ClientNotificationPreference?> GetPreferenceByClientIdAsNoTrackingAsync(
        Guid clientId,
        CancellationToken cancellationToken = default);
    Task AddPreferenceAsync(
        ClientNotificationPreference preference,
        CancellationToken cancellationToken = default);
    Task SaveChangesAsync(CancellationToken cancellationToken = default);
    Task<bool> TrySaveChangesAsync(CancellationToken cancellationToken = default);
}
