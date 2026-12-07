using Microsoft.EntityFrameworkCore;
using OnlineBanking.Module.Notifications.Domain;
using OnlineBanking.Module.Transactions.Domain;
using OnlineBanking.Shared.Time;

namespace OnlineBanking.Persistence.Seeding;

public static class SystemReferenceDataSeeder
{
    public static async Task SeedAsync(
        OnlineBankingDbContext dbContext,
        IDateTimeProvider dateTimeProvider,
        CancellationToken cancellationToken = default)
    {
        var now = dateTimeProvider.UtcNow;

        var existingCodes = await dbContext.TransactionCategories
            .AsNoTracking()
            .Select(c => c.Code)
            .ToListAsync(cancellationToken);
        var codeSet = existingCodes.ToHashSet(StringComparer.Ordinal);

        foreach (var (id, code, name) in CategoryClassifier.SystemCategoryDefinitions)
        {
            if (codeSet.Contains(code))
            {
                continue;
            }

            var category = TransactionCategory.Create(code, name, true, now, id).Value;
            await dbContext.TransactionCategories.AddAsync(category, cancellationToken);
        }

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
