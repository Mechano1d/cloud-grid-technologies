using Microsoft.EntityFrameworkCore;
using Npgsql;
using OnlineBanking.Module.Accounts.Application.Abstractions;
using OnlineBanking.Module.Accounts.Domain;

namespace OnlineBanking.Persistence.Repositories;

internal sealed class AccountLimitRepository(OnlineBankingDbContext dbContext) : IAccountLimitRepository
{
    public Task<AccountLimit?> GetByAccountIdAsync(Guid accountId, CancellationToken cancellationToken = default) =>
        dbContext.AccountLimits.FirstOrDefaultAsync(l => l.AccountId == accountId, cancellationToken);

    public Task<AccountLimit?> GetByAccountIdAsNoTrackingAsync(Guid accountId, CancellationToken cancellationToken = default) =>
        dbContext.AccountLimits.AsNoTracking().FirstOrDefaultAsync(l => l.AccountId == accountId, cancellationToken);

    public Task AddAsync(AccountLimit limit, CancellationToken cancellationToken = default) =>
        dbContext.AccountLimits.AddAsync(limit, cancellationToken).AsTask();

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
            foreach (var entry in dbContext.ChangeTracker.Entries<AccountLimit>()
                         .Where(e => e.State == EntityState.Added)
                         .ToList())
            {
                entry.State = EntityState.Detached;
            }

            return false;
        }
    }
}

internal sealed class AccountHoldRepository(OnlineBankingDbContext dbContext) : IAccountHoldRepository
{
    private const int MaxHoldsLimit = 200;

    public async Task<IReadOnlyList<AccountHold>> ListByAccountIdAsync(
        Guid accountId,
        CancellationToken cancellationToken = default) =>
        await dbContext.AccountHolds
            .AsNoTracking()
            .Where(h => h.AccountId == accountId)
            .OrderByDescending(h => h.CreatedAtUtc)
            .Take(MaxHoldsLimit)
            .ToListAsync(cancellationToken);
}

internal sealed class BalanceEntryRepository(OnlineBankingDbContext dbContext) : IBalanceEntryRepository
{
    public async Task<(IReadOnlyList<BalanceEntry> Items, int TotalCount)> ListPageByAccountIdAsync(
        Guid accountId,
        int page,
        int pageSize,
        CancellationToken cancellationToken = default)
    {
        var query = dbContext.BalanceEntries
            .AsNoTracking()
            .Where(e => e.AccountId == accountId);

        var totalCount = await query.CountAsync(cancellationToken);
        var offset = checked((int)((long)(page - 1) * pageSize));
        var items = await query
            .OrderByDescending(e => e.CreatedAtUtc)
            .ThenByDescending(e => e.Id)
            .Skip(offset)
            .Take(pageSize)
            .ToListAsync(cancellationToken);

        return (items, totalCount);
    }

    public Task AddAsync(BalanceEntry entry, CancellationToken cancellationToken = default) =>
        dbContext.BalanceEntries.AddAsync(entry, cancellationToken).AsTask();
}
