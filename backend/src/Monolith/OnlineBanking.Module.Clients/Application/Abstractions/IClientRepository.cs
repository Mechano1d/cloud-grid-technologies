using OnlineBanking.Module.Clients.Domain;
using OnlineBanking.Shared.Contracts;

namespace OnlineBanking.Module.Clients.Application.Abstractions;

public interface IClientRepository
{
    Task<Client?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default);
    Task<Client?> GetByIdAsNoTrackingAsync(Guid id, CancellationToken cancellationToken = default);
    Task<bool> IsActiveAsync(Guid id, CancellationToken cancellationToken = default);
    Task<ClientStatusSnapshot?> GetStatusSnapshotAsync(Guid id, CancellationToken cancellationToken = default);
    Task<Client?> GetByEmailAsync(string normalizedEmail, CancellationToken cancellationToken = default);
    Task<bool> ExistsByEmailOrTaxIdAsync(string normalizedEmail, string taxId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<Client>> ListAllAsync(CancellationToken cancellationToken = default);
    Task AddAsync(Client client, CancellationToken cancellationToken = default);
    Task SaveChangesAsync(CancellationToken cancellationToken = default);
    Task<bool> TrySaveChangesAsync(CancellationToken cancellationToken = default);
}

public enum SessionRotationStatus
{
    Rotated = 0,
    NotFound = 1,
    Expired = 2,
    Reused = 3,
    ClientBlocked = 4
}

public sealed record SessionRotationResult(
    SessionRotationStatus Status,
    Client? Client,
    ClientSession? NewSession);

public interface IClientKycRepository
{
    Task<ClientKycDocument?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default);
    Task<ClientKycDocument?> GetByIdForUpdateAsync(Guid id, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<ClientKycDocument>> ListByClientIdAsync(Guid clientId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<ClientKycDocument>> ListPendingAsync(CancellationToken cancellationToken = default);
    Task AddAsync(ClientKycDocument document, CancellationToken cancellationToken = default);
    Task SaveChangesAsync(CancellationToken cancellationToken = default);
}

public interface IClientSessionRepository
{
    Task<ClientSession?> GetByRefreshTokenHashAsync(string refreshTokenHash, CancellationToken cancellationToken = default);
    Task<SessionRotationResult> RotateSessionAtomicAsync(
        string refreshTokenHash,
        string nextRefreshTokenHash,
        DateTimeOffset nowUtc,
        DateTimeOffset nextExpiresAtUtc,
        CancellationToken cancellationToken = default);
    Task<IReadOnlyList<ClientSession>> ListByClientIdAsync(Guid clientId, CancellationToken cancellationToken = default);
    Task AddAsync(ClientSession session, CancellationToken cancellationToken = default);
    Task RevokeAllActiveForClientAsync(Guid clientId, DateTimeOffset revokedAtUtc, CancellationToken cancellationToken = default);
    Task SaveChangesAsync(CancellationToken cancellationToken = default);
}

public interface IClientStatusHistoryRepository
{
    Task<IReadOnlyList<ClientStatusHistory>> ListByClientIdAsync(Guid clientId, CancellationToken cancellationToken = default);
    Task AddAsync(ClientStatusHistory entry, CancellationToken cancellationToken = default);
}
