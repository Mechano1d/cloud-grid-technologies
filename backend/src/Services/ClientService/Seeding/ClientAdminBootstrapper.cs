using Microsoft.EntityFrameworkCore;
using Npgsql;
using OnlineBanking.ClientService.Data;
using OnlineBanking.Module.Clients.Domain;
using OnlineBanking.ServiceChassis.Persistence;
using OnlineBanking.Shared.Time;

namespace OnlineBanking.ClientService.Seeding;

public static class ClientAdminBootstrapper
{
    private const long SeedLockKey = 4_001_002;

    public static async Task<bool> BootstrapAsync(
        ClientsDbContext dbContext,
        ClientAdminBootstrapOptions options,
        Func<string, string> hashPassword,
        IDateTimeProvider dateTimeProvider,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(options.Email) || string.IsNullOrWhiteSpace(options.Password))
        {
            return false;
        }

        if (options.Password.Length < 8)
        {
            throw new InvalidOperationException("AdminBootstrap:Password must be at least 8 characters long.");
        }

        var created = false;
        await dbContext.ExecuteWithSeedLockAsync(
            SeedLockKey,
            async ct =>
            {
                var normalizedEmail = options.Email.Trim().ToLowerInvariant();
                var taxId = string.IsNullOrWhiteSpace(options.TaxId) ? "1000000000" : options.TaxId.Trim();

                var exists = await dbContext.Clients.AnyAsync(
                    c => c.Email == normalizedEmail || c.TaxId == taxId,
                    ct);

                if (exists)
                {
                    return;
                }

                var fullName = string.IsNullOrWhiteSpace(options.FullName) ? "System Administrator" : options.FullName.Trim();
                var phone = string.IsNullOrWhiteSpace(options.Phone) ? "+380670000000" : options.Phone.Trim();
                var birthDate = options.BirthDate ?? new DateOnly(1990, 1, 1);

                var result = Client.Create(
                    fullName,
                    normalizedEmail,
                    phone,
                    birthDate,
                    taxId,
                    hashPassword(options.Password),
                    dateTimeProvider.UtcNow,
                    ClientRole.Admin);

                if (result.IsFailure)
                {
                    throw new InvalidOperationException($"Invalid AdminBootstrap configuration: {result.Error.Message}");
                }

                await dbContext.Clients.AddAsync(result.Value, ct);
                try
                {
                    await dbContext.SaveChangesAsync(ct);
                    created = true;
                }
                catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
                {
                    dbContext.Entry(result.Value).State = EntityState.Detached;
                }
            },
            cancellationToken);

        return created;
    }
}
