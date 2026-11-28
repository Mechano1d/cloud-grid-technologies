using Microsoft.EntityFrameworkCore;
using OnlineBanking.Module.Notifications.Domain;
using OnlineBanking.NotificationService.Data;
using OnlineBanking.Shared.Time;

namespace OnlineBanking.NotificationService.Seeding;

public static class NotificationDevDataSeeder
{
    public static readonly Guid AdminClientId = Guid.Parse("11111111-1111-1111-1111-111111111101");
    public static readonly Guid AliceClientId = Guid.Parse("11111111-1111-1111-1111-111111111102");
    public static readonly Guid BobClientId = Guid.Parse("11111111-1111-1111-1111-111111111103");

    public static async Task SeedAsync(
        NotificationsDbContext dbContext,
        IDateTimeProvider dateTimeProvider,
        CancellationToken cancellationToken = default)
    {
        var now = dateTimeProvider.UtcNow;

        await EnsurePreferenceAsync(dbContext, AdminClientId, "admin@onlinebanking.local", "+380670000001", now, cancellationToken);
        await EnsurePreferenceAsync(dbContext, AliceClientId, "alice@onlinebanking.local", "+380671110001", now, cancellationToken);
        await EnsurePreferenceAsync(dbContext, BobClientId, "bob@onlinebanking.local", "+380671110002", now, cancellationToken);

        await dbContext.SaveChangesAsync(cancellationToken);
    }

    private static async Task EnsurePreferenceAsync(
        NotificationsDbContext dbContext,
        Guid clientId,
        string email,
        string phone,
        DateTimeOffset createdAtUtc,
        CancellationToken cancellationToken)
    {
        var exists = await dbContext.ClientNotificationPreferences.AnyAsync(p => p.ClientId == clientId, cancellationToken);
        if (exists)
        {
            return;
        }

        var pref = ClientNotificationPreference.CreateDefault(clientId, email, phone, true, createdAtUtc);
        await dbContext.ClientNotificationPreferences.AddAsync(pref, cancellationToken);
    }
}
