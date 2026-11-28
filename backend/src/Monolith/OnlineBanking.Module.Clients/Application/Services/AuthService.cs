using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using OnlineBanking.Infrastructure.Auth;
using OnlineBanking.Module.Clients.Application.Abstractions;
using OnlineBanking.Module.Clients.Application.Dtos;
using OnlineBanking.Module.Clients.Domain;
using OnlineBanking.Shared.Events;
using OnlineBanking.Shared.Results;
using OnlineBanking.Shared.Time;

namespace OnlineBanking.Module.Clients.Application.Services;

public sealed partial class AuthService(
    IClientRepository clientRepository,
    IClientSessionRepository sessionRepository,
    IIntegrationEventOutbox outbox,
    ICorrelationContext correlationContext,
    ICurrentUser currentUser,
    IPasswordHasherService passwordHasher,
    IJwtTokenGenerator jwtTokenGenerator,
    IRefreshTokenGenerator refreshTokenGenerator,
    IOptions<JwtOptions> jwtOptions,
    IDateTimeProvider dateTimeProvider,
    ILogger<AuthService> logger)
{
    public async Task<Result<AuthResponse>> RegisterAsync(
        RegisterRequest request,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(request.Password) || request.Password.Length < 8)
        {
            return Result.Failure<AuthResponse>(DomainError.Validation(
                "Auth.WeakPassword",
                "Password must be at least 8 characters long."));
        }

        var normalizedEmail = request.Email?.Trim().ToLowerInvariant() ?? string.Empty;
        var normalizedTaxId = request.TaxId?.Trim() ?? string.Empty;

        if (await clientRepository.ExistsByEmailOrTaxIdAsync(normalizedEmail, normalizedTaxId, cancellationToken))
        {
            return Result.Failure<AuthResponse>(DomainError.Conflict(
                "Clients.AlreadyExists",
                "A client with the specified email or tax ID already exists."));
        }

        var now = dateTimeProvider.UtcNow;
        var passwordHash = passwordHasher.Hash(request.Password);
        var clientResult = Client.Create(
            request.FullName,
            normalizedEmail,
            request.Phone,
            request.BirthDate,
            normalizedTaxId,
            passwordHash,
            now,
            ClientRole.Client);

        if (clientResult.IsFailure)
        {
            return Result.Failure<AuthResponse>(clientResult.Error);
        }

        var client = clientResult.Value;
        var (rawRefreshToken, sessionResult) = CreateSession(client.Id, now);
        if (sessionResult.IsFailure)
        {
            return Result.Failure<AuthResponse>(sessionResult.Error);
        }

        await clientRepository.AddAsync(client, cancellationToken);
        await sessionRepository.AddAsync(sessionResult.Value, cancellationToken);
        await outbox.EnqueueAsync(
            new ClientRegisteredEvent(
                Guid.NewGuid(),
                now,
                correlationContext.CorrelationId,
                client.Id,
                client.FullName,
                client.Email,
                client.Phone,
                client.Status.ToString(),
                client.KycStatus.ToString()),
            cancellationToken);

        if (!await clientRepository.TrySaveChangesAsync(cancellationToken))
        {
            return Result.Failure<AuthResponse>(DomainError.Conflict(
                "Clients.AlreadyExists",
                "A client with the specified email or tax ID already exists."));
        }

        LogClientRegistered(logger, client.Id, client.Role);
        return Result.Success(BuildAuthResponse(client, rawRefreshToken));
    }

    public async Task<Result<AuthResponse>> LoginAsync(
        LoginRequest request,
        CancellationToken cancellationToken = default)
    {
        var normalizedEmail = request.Email?.Trim().ToLowerInvariant() ?? string.Empty;
        var client = string.IsNullOrWhiteSpace(normalizedEmail)
            ? null
            : await clientRepository.GetByEmailAsync(normalizedEmail, cancellationToken);

        var passwordMatches = passwordHasher.Verify(
            request.Password ?? string.Empty,
            client?.PasswordHash ?? passwordHasher.DummyHash);

        if (client is null || !passwordMatches || string.IsNullOrEmpty(request.Password))
        {
            LogLoginFailed(logger, client?.Id);
            return Result.Failure<AuthResponse>(DomainError.Unauthorized(
                "Auth.InvalidCredentials",
                "Invalid email or password."));
        }

        if (client.Status == ClientStatus.Blocked)
        {
            LogBlockedLoginAttempt(logger, client.Id);
            return Result.Failure<AuthResponse>(DomainError.Unauthorized(
                "Auth.ClientBlocked",
                "Client account is blocked."));
        }

        var now = dateTimeProvider.UtcNow;
        var (rawRefreshToken, sessionResult) = CreateSession(client.Id, now);
        if (sessionResult.IsFailure)
        {
            return Result.Failure<AuthResponse>(sessionResult.Error);
        }

        await sessionRepository.AddAsync(sessionResult.Value, cancellationToken);
        await sessionRepository.SaveChangesAsync(cancellationToken);

        return Result.Success(BuildAuthResponse(client, rawRefreshToken));
    }

    public async Task<Result<AuthResponse>> RefreshAsync(
        RefreshTokenRequest request,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(request.RefreshToken))
        {
            return Result.Failure<AuthResponse>(DomainError.Unauthorized(
                "Auth.InvalidRefreshToken",
                "Refresh token is invalid or expired."));
        }

        var hash = refreshTokenGenerator.HashToken(request.RefreshToken.Trim());
        var now = dateTimeProvider.UtcNow;
        var refreshDays = Math.Clamp(jwtOptions.Value.RefreshTokenExpirationDays, 1, 90);
        var nextRawToken = refreshTokenGenerator.GenerateToken();
        var nextHash = refreshTokenGenerator.HashToken(nextRawToken);

        var rotation = await sessionRepository.RotateSessionAtomicAsync(
            hash,
            nextHash,
            now,
            now.AddDays(refreshDays),
            cancellationToken);

        switch (rotation.Status)
        {
            case SessionRotationStatus.Reused:
                LogRefreshTokenReuseDetected(logger, rotation.Client?.Id);
                return Result.Failure<AuthResponse>(DomainError.Unauthorized(
                    "Auth.RefreshTokenReused",
                    "Refresh token reuse detected; all active sessions have been revoked."));

            case SessionRotationStatus.ClientBlocked:
                return Result.Failure<AuthResponse>(DomainError.Unauthorized(
                    "Auth.ClientBlocked",
                    "Client account is blocked."));

            case SessionRotationStatus.Rotated when rotation.Client is not null:
                return Result.Success(BuildAuthResponse(rotation.Client, nextRawToken));

            default:
                return Result.Failure<AuthResponse>(DomainError.Unauthorized(
                    "Auth.InvalidRefreshToken",
                    "Refresh token is invalid or expired."));
        }
    }

    public async Task<Result> LogoutAsync(
        RefreshTokenRequest request,
        CancellationToken cancellationToken = default)
    {
        if (!currentUser.TryGetClientId(out var clientId))
        {
            return Result.Failure(DomainError.Unauthorized(
                "Auth.Unauthenticated",
                "Authentication is required."));
        }

        if (string.IsNullOrWhiteSpace(request.RefreshToken))
        {
            return Result.Failure(DomainError.Validation(
                "Auth.InvalidRefreshToken",
                "Refresh token is required."));
        }

        var hash = refreshTokenGenerator.HashToken(request.RefreshToken.Trim());
        var session = await sessionRepository.GetByRefreshTokenHashAsync(hash, cancellationToken);
        if (session is null || session.ClientId != clientId)
        {
            return Result.Failure(DomainError.NotFound(
                "Auth.SessionNotFound",
                "Session was not found."));
        }

        session.Revoke(dateTimeProvider.UtcNow);
        await sessionRepository.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }

    public async Task<Result> LogoutAllAsync(CancellationToken cancellationToken = default)
    {
        if (!currentUser.TryGetClientId(out var clientId))
        {
            return Result.Failure(DomainError.Unauthorized(
                "Auth.Unauthenticated",
                "Authentication is required."));
        }

        await sessionRepository.RevokeAllActiveForClientAsync(clientId, dateTimeProvider.UtcNow, cancellationToken);
        await sessionRepository.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }

    public async Task<Result<IReadOnlyList<ClientSessionResponse>>> ListSessionsAsync(
        CancellationToken cancellationToken = default)
    {
        if (!currentUser.TryGetClientId(out var clientId))
        {
            return Result.Failure<IReadOnlyList<ClientSessionResponse>>(DomainError.Unauthorized(
                "Auth.Unauthenticated",
                "Authentication is required."));
        }

        var now = dateTimeProvider.UtcNow;
        var sessions = await sessionRepository.ListByClientIdAsync(clientId, cancellationToken);
        IReadOnlyList<ClientSessionResponse> response = sessions
            .Select(s => new ClientSessionResponse(
                s.Id,
                s.CreatedAtUtc,
                s.ExpiresAtUtc,
                s.RevokedAtUtc,
                s.IsActive(now)))
            .ToList();

        return Result.Success(response);
    }

    private (string RawToken, Result<ClientSession> Session) CreateSession(Guid clientId, DateTimeOffset now)
    {
        var rawToken = refreshTokenGenerator.GenerateToken();
        var hash = refreshTokenGenerator.HashToken(rawToken);
        var refreshDays = Math.Clamp(jwtOptions.Value.RefreshTokenExpirationDays, 1, 90);
        var session = ClientSession.Create(clientId, hash, now, now.AddDays(refreshDays));
        return (rawToken, session);
    }

    private AuthResponse BuildAuthResponse(Client client, string rawRefreshToken)
    {
        var token = jwtTokenGenerator.Generate(client.Id, client.Email, client.Role.ToString());
        var refreshDays = Math.Clamp(jwtOptions.Value.RefreshTokenExpirationDays, 1, 90);
        var refreshSeconds = checked(refreshDays * 24 * 60 * 60);

        return new AuthResponse(
            token.AccessToken,
            token.ExpiresInSeconds,
            client.Id,
            client.Role.ToString(),
            rawRefreshToken,
            refreshSeconds);
    }

    [LoggerMessage(EventId = 2001, Level = LogLevel.Information, Message = "Client {ClientId} registered with role {Role}")]
    private static partial void LogClientRegistered(ILogger logger, Guid clientId, ClientRole role);

    [LoggerMessage(EventId = 2002, Level = LogLevel.Warning, Message = "Failed login attempt for client {ClientId}")]
    private static partial void LogLoginFailed(ILogger logger, Guid? clientId);

    [LoggerMessage(EventId = 2003, Level = LogLevel.Warning, Message = "Blocked client {ClientId} attempted to log in")]
    private static partial void LogBlockedLoginAttempt(ILogger logger, Guid clientId);

    [LoggerMessage(EventId = 2007, Level = LogLevel.Warning, Message = "Refresh token reuse detected for client {ClientId}; all sessions revoked")]
    private static partial void LogRefreshTokenReuseDetected(ILogger logger, Guid? clientId);
}
