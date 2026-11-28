using Microsoft.EntityFrameworkCore;
using OnlineBanking.Module.Notifications.Domain;
using OnlineBanking.NotificationService.Data;
using OnlineBanking.Shared.Time;

namespace OnlineBanking.NotificationService.Seeding;

public static class NotificationReferenceDataSeeder
{
    public static async Task SeedAsync(
        NotificationsDbContext dbContext,
        IDateTimeProvider dateTimeProvider,
        CancellationToken cancellationToken = default)
    {
        var now = dateTimeProvider.UtcNow;

        var existingTemplates = await dbContext.NotificationTemplates
            .AsNoTracking()
            .Select(t => new { t.EventType, t.Channel })
            .ToListAsync(cancellationToken);
        var templateSet = existingTemplates
            .Select(t => (t.EventType, t.Channel))
            .ToHashSet();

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
            await dbContext.NotificationTemplates.AddAsync(template, cancellationToken);
        }

        await dbContext.SaveChangesAsync(cancellationToken);
    }
}
