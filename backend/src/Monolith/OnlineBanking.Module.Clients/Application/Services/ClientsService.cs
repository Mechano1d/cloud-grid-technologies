using Microsoft.Extensions.Logging;
using OnlineBanking.Infrastructure.Auth;
using OnlineBanking.Module.Clients.Application.Abstractions;
using OnlineBanking.Module.Clients.Application.Dtos;
using OnlineBanking.Module.Clients.Domain;
using OnlineBanking.Shared.Contracts;
using OnlineBanking.Shared.Events;
using OnlineBanking.Shared.Results;
using OnlineBanking.Shared.Time;

namespace OnlineBanking.Module.Clients.Application.Services;

public sealed partial class ClientsService(
    IClientRepository clientRepository,
    IClientStatusHistoryRepository statusHistoryRepository,
    IClientSessionRepository sessionRepository,
    IIntegrationEventOutbox outbox,
    IUnitOfWork unitOfWork,
    ICorrelationContext correlationContext,
    ICurrentUser currentUser,
    IDateTimeProvider dateTimeProvider,
    ILogger<ClientsService> logger)
{
    public async Task<Result<ClientResponse>> GetMeAsync(CancellationToken cancellationToken = default)
    {
        if (!currentUser.TryGetClientId(out var clientId))
        {
            return Result.Failure<ClientResponse>(DomainError.Unauthorized(
                "Auth.Unauthenticated",
                "Authentication is required."));
        }

        var client = await clientRepository.GetByIdAsNoTrackingAsync(clientId, cancellationToken);
        if (client is null)
        {
            return Result.Failure<ClientResponse>(DomainError.NotFound(
                "Clients.NotFound",
                "Client was not found."));
        }

        return Result.Success(MapToResponse(client));
    }

    public async Task<Result<IReadOnlyList<ClientResponse>>> ListAllAsync(CancellationToken cancellationToken = default)
    {
        var clients = await clientRepository.ListAllAsync(cancellationToken);
        IReadOnlyList<ClientResponse> response = clients.Select(MapToResponse).ToList();
        return Result.Success(response);
    }

    public async Task<Result<ClientResponse>> UpdateStatusAsync(
        Guid clientId,
        UpdateClientStatusRequest request,
        CancellationToken cancellationToken = default)
    {
        if (!currentUser.TryGetClientId(out var actorClientId))
        {
            return Result.Failure<ClientResponse>(DomainError.Unauthorized(
                "Auth.Unauthenticated",
                "Authentication is required."));
        }

        if (!await clientRepository.IsActiveAsync(actorClientId, cancellationToken))
        {
            return Result.Failure<ClientResponse>(DomainError.Forbidden(
                "Clients.Inactive",
                "Actor client account is not active."));
        }

        ClientStatus? parsedStatus = request.Status?.Trim().ToUpperInvariant() switch
        {
            "ACTIVE" => ClientStatus.Active,
            "BLOCKED" => ClientStatus.Blocked,
            _ => null
        };

        if (parsedStatus is not { } newStatus)
        {
            return Result.Failure<ClientResponse>(DomainError.Validation(
                "Clients.InvalidStatus",
                "Status must be Active or Blocked."));
        }

        if (actorClientId == clientId && newStatus == ClientStatus.Blocked)
        {
            return Result.Failure<ClientResponse>(DomainError.Conflict(
                "Clients.CannotBlockSelf",
                "Administrators cannot block their own account."));
        }

        await using var tx = await unitOfWork.BeginTransactionAsync(cancellationToken);

        var client = await clientRepository.GetByIdAsync(clientId, cancellationToken);
        if (client is null)
        {
            await tx.RollbackAsync(cancellationToken);
            return Result.Failure<ClientResponse>(DomainError.NotFound(
                "Clients.NotFound",
                "Client was not found."));
        }

        var now = dateTimeProvider.UtcNow;
        var previousStatus = client.Status;
        var updateResult = client.UpdateStatus(newStatus, request.Reason, now);
        if (updateResult.IsFailure)
        {
            await tx.RollbackAsync(cancellationToken);
            return Result.Failure<ClientResponse>(updateResult.Error);
        }

        var historyEntry = ClientStatusHistory.Record(
            client.Id,
            previousStatus,
            newStatus,
            client.StatusReason,
            actorClientId,
            now);

        await statusHistoryRepository.AddAsync(historyEntry, cancellationToken);

        if (newStatus == ClientStatus.Blocked)
        {
            await sessionRepository.RevokeAllActiveForClientAsync(client.Id, now, cancellationToken);
        }

        await outbox.EnqueueAsync(
            new ClientStatusChangedEvent(
                Guid.NewGuid(),
                now,
                correlationContext.CorrelationId,
                client.Id,
                previousStatus.ToString(),
                newStatus.ToString(),
                client.StatusReason,
                actorClientId),
            cancellationToken);

        await clientRepository.SaveChangesAsync(cancellationToken);
        await tx.CommitAsync(cancellationToken);

        LogClientStatusUpdated(logger, clientId, newStatus, actorClientId);
        return Result.Success(MapToResponse(client));
    }

    public async Task<Result<IReadOnlyList<ClientStatusHistoryResponse>>> GetStatusHistoryAsync(
        Guid clientId,
        CancellationToken cancellationToken = default)
    {
        var client = await clientRepository.GetByIdAsNoTrackingAsync(clientId, cancellationToken);
        if (client is null)
        {
            return Result.Failure<IReadOnlyList<ClientStatusHistoryResponse>>(DomainError.NotFound(
                "Clients.NotFound",
                "Client was not found."));
        }

        var entries = await statusHistoryRepository.ListByClientIdAsync(clientId, cancellationToken);
        IReadOnlyList<ClientStatusHistoryResponse> response = entries
            .Select(e => new ClientStatusHistoryResponse(
                e.Id,
                e.ClientId,
                e.PreviousStatus.ToString(),
                e.NewStatus.ToString(),
                e.Reason,
                e.ChangedByClientId,
                e.ChangedAtUtc))
            .ToList();

        return Result.Success(response);
    }

    private static ClientResponse MapToResponse(Client client) =>
        new(
            client.Id,
            client.FullName,
            client.Email,
            client.Phone,
            client.BirthDate,
            client.TaxId,
            client.Role.ToString(),
            client.Status.ToString(),
            client.CreatedAtUtc,
            client.KycStatus.ToString());

    [LoggerMessage(
        EventId = 2004,
        Level = LogLevel.Information,
        Message = "Client {ClientId} status changed to {Status} by admin {ActorClientId}")]
    private static partial void LogClientStatusUpdated(
        ILogger logger,
        Guid clientId,
        ClientStatus status,
        Guid actorClientId);
}
