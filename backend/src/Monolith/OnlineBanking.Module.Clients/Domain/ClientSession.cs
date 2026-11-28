using OnlineBanking.Shared.Results;

namespace OnlineBanking.Module.Clients.Domain;

public sealed class ClientSession
{
    private ClientSession()
    {
    }

    private ClientSession(
        Guid id,
        Guid clientId,
        string refreshTokenHash,
        DateTimeOffset createdAtUtc,
        DateTimeOffset expiresAtUtc)
    {
        Id = id;
        ClientId = clientId;
        RefreshTokenHash = refreshTokenHash;
        CreatedAtUtc = createdAtUtc;
        ExpiresAtUtc = expiresAtUtc;
    }

    public Guid Id { get; private set; }
    public Guid ClientId { get; private set; }
    public string RefreshTokenHash { get; private set; } = string.Empty;
    public DateTimeOffset CreatedAtUtc { get; private set; }
    public DateTimeOffset ExpiresAtUtc { get; private set; }
    public DateTimeOffset? RevokedAtUtc { get; private set; }

    public static Result<ClientSession> Create(
        Guid clientId,
        string refreshTokenHash,
        DateTimeOffset createdAtUtc,
        DateTimeOffset expiresAtUtc,
        Guid? id = null)
    {
        if (clientId == Guid.Empty)
        {
            return Result.Failure<ClientSession>(DomainError.Validation(
                "Auth.InvalidClientId",
                "Client ID is required."));
        }

        if (string.IsNullOrWhiteSpace(refreshTokenHash))
        {
            return Result.Failure<ClientSession>(DomainError.Validation(
                "Auth.InvalidRefreshTokenHash",
                "Refresh token hash cannot be empty."));
        }

        if (expiresAtUtc <= createdAtUtc)
        {
            return Result.Failure<ClientSession>(DomainError.Validation(
                "Auth.InvalidSessionExpiry",
                "Session expiration must be in the future."));
        }

        return Result.Success(new ClientSession(
            id ?? Guid.NewGuid(),
            clientId,
            refreshTokenHash,
            createdAtUtc,
            expiresAtUtc));
    }

    public bool IsActive(DateTimeOffset nowUtc) =>
        RevokedAtUtc is null && ExpiresAtUtc > nowUtc;

    public void Revoke(DateTimeOffset revokedAtUtc)
    {
        RevokedAtUtc ??= revokedAtUtc;
    }
}
