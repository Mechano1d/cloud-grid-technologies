using Microsoft.EntityFrameworkCore;
using Npgsql;
using OnlineBanking.Module.Notifications.Application.Abstractions;
using OnlineBanking.Module.Notifications.Domain;

namespace OnlineBanking.NotificationService.Data.Repositories;

internal sealed class NotificationRepository(NotificationsDbContext dbContext) : INotificationRepository
{
    public Task<NotificationLog?> GetLogByIdAsync(Guid id, CancellationToken cancellationToken = default) =>
        dbContext.NotificationLogs.FirstOrDefaultAsync(l => l.Id == id, cancellationToken);

    public async Task<(IReadOnlyList<NotificationLog> Items, int TotalCount)> ListLogsPageAsync(
        Guid clientId,
        bool unreadOnly,
        int page,
        int pageSize,
        CancellationToken cancellationToken = default)
    {
        var query = dbContext.NotificationLogs
            .AsNoTracking()
            .Where(l =>
                l.ClientId == clientId &&
                l.Channel == NotificationChannel.InApp &&
                l.Status == NotificationStatus.Sent);

        if (unreadOnly)
        {
            query = query.Where(l => l.ReadAtUtc == null);
        }

        var totalCount = await query.CountAsync(cancellationToken);
        var offset = checked((int)((long)(page - 1) * pageSize));
        var items = await query
            .OrderByDescending(l => l.CreatedAtUtc)
            .ThenByDescending(l => l.Id)
            .Skip(offset)
            .Take(pageSize)
            .ToListAsync(cancellationToken);

        return (items, totalCount);
    }

    public Task<ClientNotificationPreference?> GetPreferenceByClientIdAsync(
        Guid clientId,
        CancellationToken cancellationToken = default) =>
        dbContext.ClientNotificationPreferences.FirstOrDefaultAsync(p => p.ClientId == clientId, cancellationToken);

    public Task<ClientNotificationPreference?> GetPreferenceByClientIdAsNoTrackingAsync(
        Guid clientId,
        CancellationToken cancellationToken = default) =>
        dbContext.ClientNotificationPreferences
            .AsNoTracking()
            .FirstOrDefaultAsync(p => p.ClientId == clientId, cancellationToken);

    public Task AddPreferenceAsync(
        ClientNotificationPreference preference,
        CancellationToken cancellationToken = default) =>
        dbContext.ClientNotificationPreferences.AddAsync(preference, cancellationToken).AsTask();

    public Task SaveChangesAsync(CancellationToken cancellationToken = default) =>
        dbContext.SaveChangesAsync(cancellationToken);

    public async Task<bool> TrySaveChangesAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            await dbContext.SaveChangesAsync(cancellationToken);
            return true;
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            foreach (var entry in dbContext.ChangeTracker.Entries<ClientNotificationPreference>()
                         .Where(e => e.State == EntityState.Added)
                         .ToList())
            {
                entry.State = EntityState.Detached;
            }

            return false;
        }
    }
}
