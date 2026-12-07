using OnlineBanking.Module.Transactions.Domain;

namespace OnlineBanking.Module.Transactions.Application.Abstractions;

public sealed record CategorySpendingAggregateResult(
    string CategoryCode,
    string CategoryName,
    decimal TotalAmount,
    int TransactionCount);

public sealed record AccountAggregatesResult(
    decimal TotalIncome,
    decimal TotalExpense,
    decimal TotalFees,
    int CompletedTransactionCount,
    int FailedTransactionCount,
    IReadOnlyList<CategorySpendingAggregateResult> CategoryBreakdown);

public interface ITransactionRepository
{
    Task<Transaction?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default);
    Task<Transaction?> GetByIdForUpdateAsync(Guid id, CancellationToken cancellationToken = default) =>
        GetByIdAsync(id, cancellationToken);
    Task<Transaction?> GetByIdempotencyKeyAsync(
        Guid initiatedByClientId,
        string idempotencyKey,
        CancellationToken cancellationToken = default);
    Task<(IReadOnlyList<Transaction> Items, int TotalCount)> ListPageAsync(
        IReadOnlyCollection<Guid>? accountIds,
        int page,
        int pageSize,
        CancellationToken cancellationToken = default);
    Task<AccountAggregatesResult> GetAccountAggregatesAsync(
        Guid accountId,
        DateTimeOffset fromUtc,
        DateTimeOffset toUtc,
        CancellationToken cancellationToken = default);
    Task AddAsync(Transaction transaction, CancellationToken cancellationToken = default);
    Task SaveChangesAsync(CancellationToken cancellationToken = default);
    Task<bool> TrySaveChangesAsync(CancellationToken cancellationToken = default);
}

public interface ITransactionCategoryRepository
{
    Task<IReadOnlyList<TransactionCategory>> ListAllAsync(CancellationToken cancellationToken = default);
    Task<TransactionCategory?> GetByCodeAsync(string normalizedCode, CancellationToken cancellationToken = default);
    Task<IReadOnlyDictionary<Guid, string>> GetCodeMapByIdsAsync(
        IReadOnlyCollection<Guid> categoryIds,
        CancellationToken cancellationToken = default);
}

public interface IPaymentTemplateRepository
{
    Task<IReadOnlyList<PaymentTemplate>> ListByClientIdAsync(Guid clientId, CancellationToken cancellationToken = default);
    Task<PaymentTemplate?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default);
    Task AddAsync(PaymentTemplate template, CancellationToken cancellationToken = default);
    void Remove(PaymentTemplate template);
    Task SaveChangesAsync(CancellationToken cancellationToken = default);
}
