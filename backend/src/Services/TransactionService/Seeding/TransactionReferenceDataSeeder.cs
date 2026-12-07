using Microsoft.EntityFrameworkCore;
using Npgsql;
using OnlineBanking.Module.Transactions.Domain;
using OnlineBanking.ServiceChassis.Persistence;
using OnlineBanking.Shared.Time;
using OnlineBanking.TransactionService.Data;

namespace OnlineBanking.TransactionService.Seeding;

public static class TransactionReferenceDataSeeder
{
    private const long SeedLockKey = 4_001_001;

    public static Task SeedAsync(
        TransactionsDbContext dbContext,
        IDateTimeProvider dateTimeProvider,
        CancellationToken cancellationToken = default) =>
        dbContext.ExecuteWithSeedLockAsync(
            SeedLockKey,
            async ct =>
            {
                var now = dateTimeProvider.UtcNow;

                var existingCodes = await dbContext.TransactionCategories
                    .AsNoTracking()
                    .Select(c => c.Code)
                    .ToListAsync(ct);
                var codeSet = existingCodes.ToHashSet(StringComparer.Ordinal);

                var addedAny = false;
                foreach (var (id, code, name) in CategoryClassifier.SystemCategoryDefinitions)
                {
                    if (codeSet.Contains(code))
                    {
                        continue;
                    }

                    var category = TransactionCategory.Create(code, name, true, now, id).Value;
                    await dbContext.TransactionCategories.AddAsync(category, ct);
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
                    foreach (var entry in dbContext.ChangeTracker.Entries<TransactionCategory>()
                                 .Where(e => e.State == EntityState.Added)
                                 .ToList())
                    {
                        entry.State = EntityState.Detached;
                    }
                }
            },
            cancellationToken);
}
