using Microsoft.EntityFrameworkCore;
using OnlineBanking.Module.Transactions.Application.Abstractions;
using OnlineBanking.Module.Transactions.Domain;

namespace OnlineBanking.TransactionService.Data.Repositories;

internal sealed class TransactionCategoryRepository(TransactionsDbContext dbContext) : ITransactionCategoryRepository
{
    public async Task<IReadOnlyList<TransactionCategory>> ListAllAsync(CancellationToken cancellationToken = default) =>
        await dbContext.TransactionCategories
            .AsNoTracking()
            .OrderByDescending(c => c.IsSystem)
            .ThenBy(c => c.Name)
            .ToListAsync(cancellationToken);

    public Task<TransactionCategory?> GetByCodeAsync(string normalizedCode, CancellationToken cancellationToken = default) =>
        dbContext.TransactionCategories
            .AsNoTracking()
            .FirstOrDefaultAsync(c => c.Code == normalizedCode, cancellationToken);

    public async Task<IReadOnlyDictionary<Guid, string>> GetCodeMapByIdsAsync(
        IReadOnlyCollection<Guid> categoryIds,
        CancellationToken cancellationToken = default) =>
        await dbContext.TransactionCategories
            .AsNoTracking()
            .Where(c => categoryIds.Contains(c.Id))
            .ToDictionaryAsync(c => c.Id, c => c.Code, cancellationToken);
}

internal sealed class PaymentTemplateRepository(TransactionsDbContext dbContext) : IPaymentTemplateRepository
{
    private const int MaxTemplatesLimit = 200;

    public async Task<IReadOnlyList<PaymentTemplate>> ListByClientIdAsync(
        Guid clientId,
        CancellationToken cancellationToken = default) =>
        await dbContext.PaymentTemplates
            .AsNoTracking()
            .Where(t => t.ClientId == clientId)
            .OrderByDescending(t => t.CreatedAtUtc)
            .Take(MaxTemplatesLimit)
            .ToListAsync(cancellationToken);

    public Task<PaymentTemplate?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default) =>
        dbContext.PaymentTemplates.FirstOrDefaultAsync(t => t.Id == id, cancellationToken);

    public Task AddAsync(PaymentTemplate template, CancellationToken cancellationToken = default) =>
        dbContext.PaymentTemplates.AddAsync(template, cancellationToken).AsTask();

    public void Remove(PaymentTemplate template) =>
        dbContext.PaymentTemplates.Remove(template);

    public Task SaveChangesAsync(CancellationToken cancellationToken = default) =>
        dbContext.SaveChangesAsync(cancellationToken);
}
