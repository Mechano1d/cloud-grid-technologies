using Microsoft.EntityFrameworkCore;
using Npgsql;
using OnlineBanking.AccountService.Data;
using OnlineBanking.Module.Accounts.Domain;
using OnlineBanking.ServiceChassis.Persistence;
using OnlineBanking.Shared.Time;

namespace OnlineBanking.AccountService.Seeding;

public static class AccountDevDataSeeder
{
    private const long SeedLockKey = 4_002_001;

    public static readonly Guid AliceClientId = Guid.Parse("11111111-1111-1111-1111-111111111102");
    public static readonly Guid BobClientId = Guid.Parse("11111111-1111-1111-1111-111111111103");

    public static readonly Guid AliceAccountId = Guid.Parse("22222222-2222-2222-2222-222222222201");
    public static readonly Guid BobAccountId = Guid.Parse("22222222-2222-2222-2222-222222222202");

    public static Task SeedAsync(
        AccountsDbContext dbContext,
        IDateTimeProvider dateTimeProvider,
        CancellationToken cancellationToken = default) =>
        dbContext.ExecuteWithSeedLockAsync(
            SeedLockKey,
            async ct =>
            {
                var now = dateTimeProvider.UtcNow;

                await EnsureAccountAsync(
                    dbContext,
                    AliceAccountId,
                    AliceClientId,
                    IbanGenerator.CreateFromBban(IbanGenerator.DefaultBankCode, "0000026007233566001"),
                    Currency.UAH,
                    10000.00m,
                    now,
                    ct);

                await EnsureAccountAsync(
                    dbContext,
                    BobAccountId,
                    BobClientId,
                    IbanGenerator.CreateFromBban(IbanGenerator.DefaultBankCode, "0000026007233566002"),
                    Currency.UAH,
                    5000.00m,
                    now,
                    ct);

                try
                {
                    await dbContext.SaveChangesAsync(ct);
                }
                catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
                {
                    foreach (var entry in dbContext.ChangeTracker.Entries()
                                 .Where(e => e.State == EntityState.Added)
                                 .ToList())
                    {
                        entry.State = EntityState.Detached;
                    }
                }
            },
            cancellationToken);

    private static async Task EnsureAccountAsync(
        AccountsDbContext dbContext,
        Guid id,
        Guid clientId,
        string iban,
        Currency currency,
        decimal initialDeposit,
        DateTimeOffset openedAtUtc,
        CancellationToken cancellationToken)
    {
        var exists = await dbContext.Accounts.AnyAsync(
            a => a.Id == id || a.Iban == iban,
            cancellationToken);

        if (!exists)
        {
            var account = Account.Open(clientId, iban, currency, initialDeposit, openedAtUtc, id).Value;
            await dbContext.Accounts.AddAsync(account, cancellationToken);
        }

        var limitExists = await dbContext.AccountLimits.AnyAsync(
            l => l.AccountId == id,
            cancellationToken);

        if (!limitExists)
        {
            var limit = AccountLimit.CreateDefault(id, false, openedAtUtc);
            await dbContext.AccountLimits.AddAsync(limit, cancellationToken);
        }

        var ledgerExists = await dbContext.BalanceEntries.AnyAsync(
            e => e.AccountId == id && e.EntryType == BalanceEntryType.InitialDeposit,
            cancellationToken);

        if (!ledgerExists && initialDeposit > 0m)
        {
            var entry = BalanceEntry.Record(id, null, BalanceEntryType.InitialDeposit, initialDeposit, initialDeposit, openedAtUtc);
            await dbContext.BalanceEntries.AddAsync(entry, cancellationToken);
        }
    }
}
