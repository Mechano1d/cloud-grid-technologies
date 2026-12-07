namespace OnlineBanking.Shared.Contracts;

public sealed record ClientStatusSnapshot(
    Guid ClientId,
    bool IsActive,
    bool IsKycVerified);

public interface IClientsApi
{
    Task<bool> IsActiveClientAsync(Guid clientId, CancellationToken cancellationToken = default);
    Task<ClientStatusSnapshot?> GetClientStatusAsync(Guid clientId, CancellationToken cancellationToken = default);
}
