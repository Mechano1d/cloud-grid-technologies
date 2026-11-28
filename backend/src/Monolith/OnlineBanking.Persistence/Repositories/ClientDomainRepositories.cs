using Microsoft.EntityFrameworkCore;
using OnlineBanking.Module.Clients.Application.Abstractions;
using OnlineBanking.Module.Clients.Domain;

namespace OnlineBanking.Persistence.Repositories;

internal sealed class ClientKycRepository(OnlineBankingDbContext dbContext) : IClientKycRepository
{
    public Task<ClientKycDocument?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default) =>
        dbContext.ClientKycDocuments.FirstOrDefaultAsync(d => d.Id == id, cancellationToken);

    public async Task<IReadOnlyList<ClientKycDocument>> ListByClientIdAsync(
        Guid clientId,
        CancellationToken cancellationToken = default) =>
        await dbContext.ClientKycDocuments
            .AsNoTracking()
            .Where(d => d.ClientId == clientId)
            .OrderByDescending(d => d.SubmittedAtUtc)
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<ClientKycDocument>> ListPendingAsync(CancellationToken cancellationToken = default) =>
        await dbContext.ClientKycDocuments
            .AsNoTracking()
            .Where(d => d.Status == KycDocumentStatus.Pending)
            .OrderBy(d => d.SubmittedAtUtc)
            .ToListAsync(cancellationToken);

    public Task AddAsync(ClientKycDocument document, CancellationToken cancellationToken = default) =>
        dbContext.ClientKycDocuments.AddAsync(document, cancellationToken).AsTask();

    public Task SaveChangesAsync(CancellationToken cancellationToken = default) =>
        dbContext.SaveChangesAsync(cancellationToken);
}

internal sealed class ClientSessionRepository(OnlineBankingDbContext dbContext) : IClientSessionRepository
{
    public Task<ClientSession?> GetByRefreshTokenHashAsync(
        string refreshTokenHash,
        CancellationToken cancellationToken = default) =>
        dbContext.ClientSessions.FirstOrDefaultAsync(s => s.RefreshTokenHash == refreshTokenHash, cancellationToken);

    public async Task<IReadOnlyList<ClientSession>> ListByClientIdAsync(
        Guid clientId,
        CancellationToken cancellationToken = default) =>
        await dbContext.ClientSessions
            .AsNoTracking()
            .Where(s => s.ClientId == clientId)
            .OrderByDescending(s => s.CreatedAtUtc)
            .Take(20)
            .ToListAsync(cancellationToken);

    public Task AddAsync(ClientSession session, CancellationToken cancellationToken = default) =>
        dbContext.ClientSessions.AddAsync(session, cancellationToken).AsTask();

    public async Task RevokeAllActiveForClientAsync(
        Guid clientId,
        DateTimeOffset revokedAtUtc,
        CancellationToken cancellationToken = default)
    {
        var activeSessions = await dbContext.ClientSessions
            .Where(s => s.ClientId == clientId && s.RevokedAtUtc == null)
            .ToListAsync(cancellationToken);

        foreach (var session in activeSessions)
        {
            session.Revoke(revokedAtUtc);
        }
    }

    public Task SaveChangesAsync(CancellationToken cancellationToken = default) =>
        dbContext.SaveChangesAsync(cancellationToken);
}

internal sealed class ClientStatusHistoryRepository(OnlineBankingDbContext dbContext) : IClientStatusHistoryRepository
{
    public async Task<IReadOnlyList<ClientStatusHistory>> ListByClientIdAsync(
        Guid clientId,
        CancellationToken cancellationToken = default) =>
        await dbContext.ClientStatusHistory
            .AsNoTracking()
            .Where(h => h.ClientId == clientId)
            .OrderByDescending(h => h.ChangedAtUtc)
            .ToListAsync(cancellationToken);

    public Task AddAsync(ClientStatusHistory entry, CancellationToken cancellationToken = default) =>
        dbContext.ClientStatusHistory.AddAsync(entry, cancellationToken).AsTask();
}
