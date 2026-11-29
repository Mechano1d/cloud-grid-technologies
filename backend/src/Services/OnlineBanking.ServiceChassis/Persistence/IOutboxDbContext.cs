using Microsoft.EntityFrameworkCore;
using OnlineBanking.Shared.Events;

namespace OnlineBanking.ServiceChassis.Persistence;

public interface IOutboxDbContext
{
    DbSet<ServiceOutboxMessage> OutboxMessages { get; }
    string OutboxSchema { get; }
    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);
}
