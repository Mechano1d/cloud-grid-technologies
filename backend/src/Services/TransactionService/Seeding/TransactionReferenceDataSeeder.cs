using Microsoft.EntityFrameworkCore;
using OnlineBanking.Module.Transactions.Domain;
using OnlineBanking.Shared.Time;
using OnlineBanking.TransactionService.Data;

namespace OnlineBanking.TransactionService.Seeding;

public static class TransactionReferenceDataSeeder
{
    public static async Task SeedAsync(
        TransactionsDbContext dbContext,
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

        await dbContext.SaveChangesAsync(cancellationToken);
    }
}
