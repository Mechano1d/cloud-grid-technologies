using Microsoft.EntityFrameworkCore;

namespace OnlineBanking.ServiceChassis.Persistence;

public interface IServiceDatabaseHealthChecker
{
    Task<bool> CanConnectAsync(CancellationToken cancellationToken = default);
}

public sealed class ServiceDatabaseHealthChecker<TDbContext>(TDbContext dbContext) : IServiceDatabaseHealthChecker
    where TDbContext : DbContext
{
    public Task<bool> CanConnectAsync(CancellationToken cancellationToken = default) =>
        dbContext.Database.CanConnectAsync(cancellationToken);
}
