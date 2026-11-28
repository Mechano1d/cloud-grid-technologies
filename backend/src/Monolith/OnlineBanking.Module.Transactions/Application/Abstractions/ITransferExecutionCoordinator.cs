using OnlineBanking.Module.Transactions.Domain;
using OnlineBanking.Shared.Results;

namespace OnlineBanking.Module.Transactions.Application.Abstractions;

public interface ITransferExecutionCoordinator
{
    bool SupportsConcurrentReads => false;

    Task<bool> TryReconcilePendingAsync(Transaction pendingTransaction, CancellationToken cancellationToken = default) =>
        Task.FromResult(false);

    Task<Result> ExecuteAsync(
        Transaction transaction,
        Guid clientId,
        Guid fromAccountId,
        Guid toAccountId,
        decimal amount,
        string currency,
        decimal feeAmount,
        CancellationToken cancellationToken = default);
}
