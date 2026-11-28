using Microsoft.EntityFrameworkCore;
using Npgsql;
using OnlineBanking.Module.Transactions.Application.Abstractions;
using OnlineBanking.Module.Transactions.Domain;

namespace OnlineBanking.TransactionService.Data.Repositories;

internal sealed class TransactionRepository(TransactionsDbContext dbContext) : ITransactionRepository
{
    public Task<Transaction?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default) =>
        dbContext.Transactions.AsNoTracking().FirstOrDefaultAsync(t => t.Id == id, cancellationToken);

    public Task<Transaction?> GetByIdForUpdateAsync(Guid id, CancellationToken cancellationToken = default) =>
        dbContext.Database.IsNpgsql()
            ? dbContext.Transactions
                .FromSqlInterpolated($"SELECT * FROM transactions.transactions WHERE id = {id} FOR UPDATE")
                .FirstOrDefaultAsync(cancellationToken)
            : dbContext.Transactions.FirstOrDefaultAsync(t => t.Id == id, cancellationToken);

    public Task<Transaction?> GetByIdempotencyKeyAsync(
        Guid initiatedByClientId,
        string idempotencyKey,
        CancellationToken cancellationToken = default) =>
        dbContext.Transactions
            .AsNoTracking()
            .FirstOrDefaultAsync(
                t => t.InitiatedByClientId == initiatedByClientId && t.IdempotencyKey == idempotencyKey,
                cancellationToken);

    public async Task<(IReadOnlyList<Transaction> Items, int TotalCount)> ListPageAsync(
        IReadOnlyCollection<Guid>? accountIds,
        int page,
        int pageSize,
        CancellationToken cancellationToken = default)
    {
        var query = dbContext.Transactions.AsNoTracking().AsQueryable();

        if (accountIds is not null)
        {
            if (accountIds.Count == 0)
            {
                return ([], 0);
            }

            query = query.Where(t => accountIds.Contains(t.FromAccountId) || accountIds.Contains(t.ToAccountId));
        }

        var totalCount = await query.CountAsync(cancellationToken);
        var offset = checked((int)((long)(page - 1) * pageSize));
        var items = await query
            .OrderByDescending(t => t.CreatedAtUtc)
            .ThenByDescending(t => t.Id)
            .Skip(offset)
            .Take(pageSize)
            .ToListAsync(cancellationToken);

        return (items, totalCount);
    }

    public async Task<AccountAggregatesResult> GetAccountAggregatesAsync(
        Guid accountId,
        DateTimeOffset fromUtc,
        DateTimeOffset toUtc,
        CancellationToken cancellationToken = default)
    {
        var summary = await dbContext.Transactions
            .AsNoTracking()
            .Where(t =>
                t.CreatedAtUtc >= fromUtc &&
                t.CreatedAtUtc <= toUtc &&
                (t.FromAccountId == accountId || t.ToAccountId == accountId))
            .GroupBy(_ => 1)
            .Select(g => new
            {
                TotalIncome = g.Sum(t =>
                    t.Status == TransactionStatus.Completed && t.ToAccountId == accountId
                        ? t.Amount
                        : 0m),
                TotalExpense = g.Sum(t =>
                    t.Status == TransactionStatus.Completed && t.FromAccountId == accountId
                        ? t.Amount
                        : 0m),
                TotalFees = g.Sum(t =>
                    t.Status == TransactionStatus.Completed && t.FromAccountId == accountId
                        ? t.FeeAmount
                        : 0m),
                CompletedCount = g.Count(t => t.Status == TransactionStatus.Completed),
                FailedCount = g.Count(t => t.Status == TransactionStatus.Failed)
            })
            .FirstOrDefaultAsync(cancellationToken);

        var categoryBreakdown = await (
                from t in dbContext.Transactions.AsNoTracking()
                join c in dbContext.TransactionCategories.AsNoTracking()
                    on t.CategoryId equals c.Id into categories
                from c in categories.DefaultIfEmpty()
                where t.FromAccountId == accountId &&
                      t.Status == TransactionStatus.Completed &&
                      t.CreatedAtUtc >= fromUtc &&
                      t.CreatedAtUtc <= toUtc
                group t by new
                {
                    Code = c != null ? c.Code : CategoryClassifier.OtherCode,
                    Name = c != null ? c.Name : "Other"
                }
                into g
                orderby g.Sum(x => x.Amount) descending
                select new CategorySpendingAggregateResult(
                    g.Key.Code,
                    g.Key.Name,
                    g.Sum(x => x.Amount),
                    g.Count()))
            .ToListAsync(cancellationToken);

        return new AccountAggregatesResult(
            summary?.TotalIncome ?? 0m,
            summary?.TotalExpense ?? 0m,
            summary?.TotalFees ?? 0m,
            summary?.CompletedCount ?? 0,
            summary?.FailedCount ?? 0,
            categoryBreakdown);
    }

    public Task AddAsync(Transaction transaction, CancellationToken cancellationToken = default) =>
        dbContext.Transactions.AddAsync(transaction, cancellationToken).AsTask();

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
            foreach (var entry in dbContext.ChangeTracker.Entries()
                         .Where(e => e.State == EntityState.Added)
                         .ToList())
            {
                entry.State = EntityState.Detached;
            }

            return false;
        }
    }
}
