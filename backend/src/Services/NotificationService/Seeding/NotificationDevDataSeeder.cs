using Microsoft.EntityFrameworkCore;
using Npgsql;
using OnlineBanking.Module.Notifications.Domain;
using OnlineBanking.NotificationService.Data;
using OnlineBanking.ServiceChassis.Persistence;
using OnlineBanking.Shared.Time;

namespace OnlineBanking.NotificationService.Seeding;

public static class NotificationDevDataSeeder
{
    private const long SeedLockKey = 4_003_002;

    public static readonly Guid AdminClientId = Guid.Parse("11111111-1111-1111-1111-111111111101");
    public static readonly Guid AliceClientId = Guid.Parse("11111111-1111-1111-1111-111111111102");
    public static readonly Guid BobClientId = Guid.Parse("11111111-1111-1111-1111-111111111103");

    public static Task SeedAsync(
        NotificationsDbContext dbContext,
        IDateTimeProvider dateTimeProvider,
        CancellationToken cancellationToken = default) =>
        dbContext.ExecuteWithSeedLockAsync(
            SeedLockKey,
            async ct =>
            {
                var now = dateTimeProvider.UtcNow;

                await EnsurePreferenceAsync(dbContext, AdminClientId, "admin@onlinebanking.local", "+380670000001", now, ct);
                await EnsurePreferenceAsync(dbContext, AliceClientId, "alice@onlinebanking.local", "+380671110001", now, ct);
                await EnsurePreferenceAsync(dbContext, BobClientId, "bob@onlinebanking.local", "+380671110002", now, ct);

                try
                {
                    await dbContext.SaveChangesAsync(ct);
                }
                catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
                {
                    foreach (var entry in dbContext.ChangeTracker.Entries<ClientNotificationPreference>()
                                 .Where(e => e.State == EntityState.Added)
                                 .ToList())
                    {
                        entry.State = EntityState.Detached;
                    }
                }
            },
            cancellationToken);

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
