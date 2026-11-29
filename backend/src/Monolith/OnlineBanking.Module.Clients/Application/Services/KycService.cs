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

public sealed partial class KycService(
    IClientRepository clientRepository,
    IClientKycRepository kycRepository,
    IIntegrationEventOutbox outbox,
    IUnitOfWork unitOfWork,
    ICorrelationContext correlationContext,
    ICurrentUser currentUser,
    IDateTimeProvider dateTimeProvider,
    ILogger<KycService> logger)
{
    public async Task<Result<KycDocumentResponse>> SubmitDocumentAsync(
        SubmitKycRequest request,
        CancellationToken cancellationToken = default)
    {
        if (!currentUser.TryGetClientId(out var clientId))
        {
            return Result.Failure<KycDocumentResponse>(DomainError.Unauthorized(
                "Auth.Unauthenticated",
                "Authentication is required."));
        }

        KycDocumentType? parsedType = request.DocumentType?.Trim().ToUpperInvariant() switch
        {
            "PASSPORT" => KycDocumentType.Passport,
            "IDCARD" => KycDocumentType.IdCard,
            "DRIVERLICENSE" => KycDocumentType.DriverLicense,
            _ => null
        };

        if (parsedType is not { } documentType)
        {
            return Result.Failure<KycDocumentResponse>(DomainError.Validation(
                "Clients.InvalidDocumentType",
                "Document type must be Passport, IdCard, or DriverLicense."));
        }

        var client = await clientRepository.GetByIdAsync(clientId, cancellationToken);
        if (client is null)
        {
            return Result.Failure<KycDocumentResponse>(DomainError.NotFound(
                "Clients.NotFound",
                "Client was not found."));
        }

        var now = dateTimeProvider.UtcNow;
        var markPending = client.MarkKycPending(now);
        if (markPending.IsFailure)
        {
            return Result.Failure<KycDocumentResponse>(markPending.Error);
        }

        var documentResult = ClientKycDocument.Submit(client.Id, documentType, request.DocumentNumber, now);
        if (documentResult.IsFailure)
        {
            return Result.Failure<KycDocumentResponse>(documentResult.Error);
        }

        var document = documentResult.Value;
        await kycRepository.AddAsync(document, cancellationToken);
        await kycRepository.SaveChangesAsync(cancellationToken);

        LogKycSubmitted(logger, document.Id, client.Id, documentType);
        return Result.Success(MapToResponse(document));
    }

    public async Task<Result<IReadOnlyList<KycDocumentResponse>>> ListMyDocumentsAsync(
        CancellationToken cancellationToken = default)
    {
        if (!currentUser.TryGetClientId(out var clientId))
        {
            return Result.Failure<IReadOnlyList<KycDocumentResponse>>(DomainError.Unauthorized(
                "Auth.Unauthenticated",
                "Authentication is required."));
        }

        var documents = await kycRepository.ListByClientIdAsync(clientId, cancellationToken);
        IReadOnlyList<KycDocumentResponse> response = documents.Select(MapToResponse).ToList();
        return Result.Success(response);
    }

    public async Task<Result<IReadOnlyList<KycDocumentResponse>>> ListPendingAsync(
        CancellationToken cancellationToken = default)
    {
        var documents = await kycRepository.ListPendingAsync(cancellationToken);
        IReadOnlyList<KycDocumentResponse> response = documents.Select(MapToResponse).ToList();
        return Result.Success(response);
    }

    public async Task<Result<KycDocumentResponse>> ReviewDocumentAsync(
        Guid documentId,
        ReviewKycRequest request,
        CancellationToken cancellationToken = default)
    {
        if (!currentUser.TryGetClientId(out var reviewerId))
        {
            return Result.Failure<KycDocumentResponse>(DomainError.Unauthorized(
                "Auth.Unauthenticated",
                "Authentication is required."));
        }

        if (!await clientRepository.IsActiveAsync(reviewerId, cancellationToken))
        {
            return Result.Failure<KycDocumentResponse>(DomainError.Forbidden(
                "Clients.Inactive",
                "Actor client account is not active."));
        }

        await using var tx = await unitOfWork.BeginTransactionAsync(cancellationToken);

        var document = await kycRepository.GetByIdForUpdateAsync(documentId, cancellationToken);
        if (document is null)
        {
            await tx.RollbackAsync(cancellationToken);
            return Result.Failure<KycDocumentResponse>(DomainError.NotFound(
                "Clients.KycNotFound",
                "KYC document was not found."));
        }

        var client = await clientRepository.GetByIdAsync(document.ClientId, cancellationToken);
        if (client is null)
        {
            await tx.RollbackAsync(cancellationToken);
            return Result.Failure<KycDocumentResponse>(DomainError.NotFound(
                "Clients.NotFound",
                "Client was not found."));
        }

        var now = dateTimeProvider.UtcNow;
        var reviewResult = request.Approved
            ? document.Approve(reviewerId, request.Note, now)
            : document.Reject(reviewerId, request.Note, now);

        if (reviewResult.IsFailure)
        {
            await tx.RollbackAsync(cancellationToken);
            return Result.Failure<KycDocumentResponse>(reviewResult.Error);
        }

        var decisionResult = client.ApplyKycDecision(request.Approved, now);
        if (decisionResult.IsFailure)
        {
            await tx.RollbackAsync(cancellationToken);
            return Result.Failure<KycDocumentResponse>(decisionResult.Error);
        }

        await outbox.EnqueueAsync(
            new ClientKycReviewedEvent(
                Guid.NewGuid(),
                now,
                correlationContext.CorrelationId,
                client.Id,
                document.Id,
                client.KycStatus.ToString(),
                document.ReviewNote),
            cancellationToken);

        await kycRepository.SaveChangesAsync(cancellationToken);
        await tx.CommitAsync(cancellationToken);

        LogKycReviewed(logger, document.Id, client.Id, document.Status, reviewerId);
        return Result.Success(MapToResponse(document));
    }

    private static KycDocumentResponse MapToResponse(ClientKycDocument doc) =>
        new(
            doc.Id,
            doc.ClientId,
            doc.DocumentType.ToString(),
            doc.DocumentNumber,
            doc.Status.ToString(),
            doc.SubmittedAtUtc,
            doc.ReviewedAtUtc,
            doc.ReviewedByClientId,
            doc.ReviewNote);

    [LoggerMessage(EventId = 2005, Level = LogLevel.Information, Message = "KYC document {DocumentId} submitted by client {ClientId} ({DocumentType})")]
    private static partial void LogKycSubmitted(ILogger logger, Guid documentId, Guid clientId, KycDocumentType documentType);

    [LoggerMessage(EventId = 2006, Level = LogLevel.Information, Message = "KYC document {DocumentId} for client {ClientId} marked {Status} by admin {ReviewerId}")]
    private static partial void LogKycReviewed(ILogger logger, Guid documentId, Guid clientId, KycDocumentStatus status, Guid reviewerId);
}
