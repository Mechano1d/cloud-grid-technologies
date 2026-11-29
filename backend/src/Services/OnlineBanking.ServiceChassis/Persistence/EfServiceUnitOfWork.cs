using System.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using OnlineBanking.Shared.Contracts;

namespace OnlineBanking.ServiceChassis.Persistence;

public sealed class EfServiceUnitOfWork<TDbContext>(TDbContext dbContext) : IUnitOfWork
    where TDbContext : DbContext
{
    public async Task<ITransactionScope> BeginTransactionAsync(CancellationToken cancellationToken = default)
    {
        if (dbContext.Database.CurrentTransaction is { } existing)
        {
            return new EfTransactionScope(existing, ownsTransaction: false);
        }

        var transaction = await dbContext.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);
        return new EfTransactionScope(transaction, ownsTransaction: true);
    }

    private sealed class EfTransactionScope(IDbContextTransaction transaction, bool ownsTransaction) : ITransactionScope
    {
        private bool _completed;

        public async Task CommitAsync(CancellationToken cancellationToken = default)
        {
            if (ownsTransaction && !_completed)
            {
                await transaction.CommitAsync(cancellationToken);
                _completed = true;
            }
        }

        public async Task RollbackAsync(CancellationToken cancellationToken = default)
        {
            if (ownsTransaction && !_completed)
            {
                await transaction.RollbackAsync(cancellationToken);
                _completed = true;
            }
        }

        public async ValueTask DisposeAsync()
        {
            if (!ownsTransaction)
            {
                return;
            }

            try
            {
                if (!_completed)
                {
                    await transaction.RollbackAsync(CancellationToken.None);
                    _completed = true;
                }
            }
            finally
            {
                await transaction.DisposeAsync();
            }
        }
    }
}
