using Microsoft.EntityFrameworkCore;
using Npgsql;
using OnlineBanking.Module.Notifications.Domain;
using OnlineBanking.NotificationService.Data;
using OnlineBanking.ServiceChassis.Persistence;
using OnlineBanking.Shared.Time;

namespace OnlineBanking.NotificationService.Seeding;

public static class NotificationReferenceDataSeeder
{
    private const long SeedLockKey = 4_003_001;

    public static Task SeedAsync(
        NotificationsDbContext dbContext,
        IDateTimeProvider dateTimeProvider,
        CancellationToken cancellationToken = default) =>
        dbContext.ExecuteWithSeedLockAsync(
            SeedLockKey,
            async ct =>
            {
                var now = dateTimeProvider.UtcNow;

                var existingTemplates = await dbContext.NotificationTemplates
                    .AsNoTracking()
                    .Select(t => new { t.EventType, t.Channel })
                    .ToListAsync(ct);
                var templateSet = existingTemplates
                    .Select(t => (t.EventType, t.Channel))
                    .ToHashSet();

                var addedAny = false;
                foreach (var seed in DefaultNotificationTemplates.All)
                {
                    if (templateSet.Contains((seed.EventType, seed.Channel)))
                    {
                        continue;
                    }

                    var template = NotificationTemplate.Create(
                        seed.EventType,
                        seed.Channel,
                        seed.SubjectTemplate,
                        seed.BodyTemplate,
                        true,
                        now,
                        seed.Id).Value;
                    await dbContext.NotificationTemplates.AddAsync(template, ct);
                    addedAny = true;
                }

                if (!addedAny)
                {
                    return;
                }

                try
                {
                    await dbContext.SaveChangesAsync(ct);
                }
                catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
                {
                    foreach (var entry in dbContext.ChangeTracker.Entries<NotificationTemplate>()
                                 .Where(e => e.State == EntityState.Added)
                                 .ToList())
                    {
                        entry.State = EntityState.Detached;
                    }
                }
            },
            cancellationToken);
}
