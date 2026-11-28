using Microsoft.EntityFrameworkCore;
using OnlineBanking.AccountService.Data;
using OnlineBanking.Module.Accounts.Domain;
using OnlineBanking.Shared.Time;

namespace OnlineBanking.AccountService.Seeding;

public static class AccountDevDataSeeder
{
    public static readonly Guid AliceClientId = Guid.Parse("11111111-1111-1111-1111-111111111102");
    public static readonly Guid BobClientId = Guid.Parse("11111111-1111-1111-1111-111111111103");

    public static readonly Guid AliceAccountId = Guid.Parse("22222222-2222-2222-2222-222222222201");
    public static readonly Guid BobAccountId = Guid.Parse("22222222-2222-2222-2222-222222222202");

    public static async Task SeedAsync(
        AccountsDbContext dbContext,
        IDateTimeProvider dateTimeProvider,
        CancellationToken cancellationToken = default)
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
            cancellationToken);

        await EnsureAccountAsync(
            dbContext,
            BobAccountId,
            BobClientId,
            IbanGenerator.CreateFromBban(IbanGenerator.DefaultBankCode, "0000026007233566002"),
            Currency.UAH,
            5000.00m,
            now,
            cancellationToken);

        await dbContext.SaveChangesAsync(cancellationToken);
    }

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
            e => e.AccountId == id,
            cancellationToken);

        if (!ledgerExists && initialDeposit > 0m)
        {
            var entry = BalanceEntry.Record(id, null, BalanceEntryType.InitialDeposit, initialDeposit, initialDeposit, openedAtUtc);
            await dbContext.BalanceEntries.AddAsync(entry, cancellationToken);
        }
    }
}
