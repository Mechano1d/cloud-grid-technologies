using System.Data;
using Microsoft.EntityFrameworkCore;
using OnlineBanking.Module.Clients.Application.Abstractions;
using OnlineBanking.Module.Clients.Domain;

namespace OnlineBanking.Persistence.Repositories;

internal sealed class ClientKycRepository(OnlineBankingDbContext dbContext) : IClientKycRepository
{
    private const int MaxPendingLimit = 200;

    public Task<ClientKycDocument?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default) =>
        dbContext.ClientKycDocuments.FirstOrDefaultAsync(d => d.Id == id, cancellationToken);

    public Task<ClientKycDocument?> GetByIdForUpdateAsync(Guid id, CancellationToken cancellationToken = default) =>
        dbContext.ClientKycDocuments
            .FromSqlInterpolated($"SELECT * FROM clients.client_kyc_documents WHERE id = {id} FOR UPDATE")
            .FirstOrDefaultAsync(cancellationToken);

    public async Task<IReadOnlyList<ClientKycDocument>> ListByClientIdAsync(
        Guid clientId,
        CancellationToken cancellationToken = default) =>
        await dbContext.ClientKycDocuments
            .AsNoTracking()
            .Where(d => d.ClientId == clientId)
            .OrderByDescending(d => d.SubmittedAtUtc)
            .Take(MaxPendingLimit)
            .ToListAsync(cancellationToken);

    public async Task<IReadOnlyList<ClientKycDocument>> ListPendingAsync(CancellationToken cancellationToken = default) =>
        await dbContext.ClientKycDocuments
            .AsNoTracking()
            .Where(d => d.Status == KycDocumentStatus.Pending)
            .OrderBy(d => d.SubmittedAtUtc)
            .Take(MaxPendingLimit)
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

    public async Task<SessionRotationResult> RotateSessionAtomicAsync(
        string refreshTokenHash,
        string nextRefreshTokenHash,
        DateTimeOffset nowUtc,
        DateTimeOffset nextExpiresAtUtc,
        CancellationToken cancellationToken = default)
    {
        await using var transaction = await dbContext.Database
            .BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);

        var session = await dbContext.ClientSessions
            .FromSqlInterpolated($"SELECT * FROM clients.client_sessions WHERE refresh_token_hash = {refreshTokenHash} FOR UPDATE")
            .FirstOrDefaultAsync(cancellationToken);

        if (session is null)
        {
            await transaction.RollbackAsync(cancellationToken);
            return new SessionRotationResult(SessionRotationStatus.NotFound, null, null);
        }

        var client = await dbContext.Clients
            .AsNoTracking()
            .FirstOrDefaultAsync(c => c.Id == session.ClientId, cancellationToken);

        if (session.RevokedAtUtc is not null)
        {
            await RevokeAllActiveForClientAsync(session.ClientId, nowUtc, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return new SessionRotationResult(SessionRotationStatus.Reused, client, null);
        }

        if (session.ExpiresAtUtc <= nowUtc)
        {
            await transaction.RollbackAsync(cancellationToken);
            return new SessionRotationResult(SessionRotationStatus.Expired, client, null);
        }

        if (client is null || client.Status == ClientStatus.Blocked)
        {
            session.Revoke(nowUtc);
            await dbContext.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return new SessionRotationResult(SessionRotationStatus.ClientBlocked, client, null);
        }

        session.Revoke(nowUtc);
        var nextSessionResult = ClientSession.Create(client.Id, nextRefreshTokenHash, nowUtc, nextExpiresAtUtc);
        if (nextSessionResult.IsFailure)
        {
            await transaction.RollbackAsync(cancellationToken);
            return new SessionRotationResult(SessionRotationStatus.NotFound, client, null);
        }

        var nextSession = nextSessionResult.Value;
        await dbContext.ClientSessions.AddAsync(nextSession, cancellationToken);
        await dbContext.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        return new SessionRotationResult(SessionRotationStatus.Rotated, client, nextSession);
    }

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

    public Task RevokeAllActiveForClientAsync(
        Guid clientId,
        DateTimeOffset revokedAtUtc,
        CancellationToken cancellationToken = default) =>
        dbContext.ClientSessions
            .Where(s => s.ClientId == clientId && s.RevokedAtUtc == null)
            .ExecuteUpdateAsync(
                s => s.SetProperty(x => x.RevokedAtUtc, revokedAtUtc),
                cancellationToken);

    public Task SaveChangesAsync(CancellationToken cancellationToken = default) =>
        dbContext.SaveChangesAsync(cancellationToken);
}

internal sealed class ClientStatusHistoryRepository(OnlineBankingDbContext dbContext) : IClientStatusHistoryRepository
{
    private const int MaxHistoryLimit = 200;

    public async Task<IReadOnlyList<ClientStatusHistory>> ListByClientIdAsync(
        Guid clientId,
        CancellationToken cancellationToken = default) =>
        await dbContext.ClientStatusHistory
            .AsNoTracking()
            .Where(h => h.ClientId == clientId)
            .OrderByDescending(h => h.ChangedAtUtc)
            .Take(MaxHistoryLimit)
            .ToListAsync(cancellationToken);

    public Task AddAsync(ClientStatusHistory entry, CancellationToken cancellationToken = default) =>
        dbContext.ClientStatusHistory.AddAsync(entry, cancellationToken).AsTask();
}
