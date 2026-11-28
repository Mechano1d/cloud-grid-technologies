using OnlineBanking.Shared.Results;

namespace OnlineBanking.Module.Clients.Domain;

public sealed class ClientKycDocument
{
    private ClientKycDocument()
    {
    }

    private ClientKycDocument(
        Guid id,
        Guid clientId,
        KycDocumentType documentType,
        string documentNumber,
        DateTimeOffset submittedAtUtc)
    {
        Id = id;
        ClientId = clientId;
        DocumentType = documentType;
        DocumentNumber = documentNumber;
        Status = KycDocumentStatus.Pending;
        SubmittedAtUtc = submittedAtUtc;
    }

    public Guid Id { get; private set; }
    public Guid ClientId { get; private set; }
    public KycDocumentType DocumentType { get; private set; }
    public string DocumentNumber { get; private set; } = string.Empty;
    public KycDocumentStatus Status { get; private set; }
    public DateTimeOffset SubmittedAtUtc { get; private set; }
    public DateTimeOffset? ReviewedAtUtc { get; private set; }
    public Guid? ReviewedByClientId { get; private set; }
    public string? ReviewNote { get; private set; }

    public static Result<ClientKycDocument> Submit(
        Guid clientId,
        KycDocumentType documentType,
        string documentNumber,
        DateTimeOffset submittedAtUtc,
        Guid? id = null)
    {
        if (clientId == Guid.Empty)
        {
            return Result.Failure<ClientKycDocument>(DomainError.Validation(
                "Clients.InvalidClientId",
                "Client ID is required."));
        }

        var normalizedNumber = documentNumber?.Trim().ToUpperInvariant() ?? string.Empty;
        if (normalizedNumber.Length is < 5 or > 64)
        {
            return Result.Failure<ClientKycDocument>(DomainError.Validation(
                "Clients.InvalidDocumentNumber",
                "Document number must be between 5 and 64 characters."));
        }

        return Result.Success(new ClientKycDocument(
            id ?? Guid.NewGuid(),
            clientId,
            documentType,
            normalizedNumber,
            submittedAtUtc));
    }

    public Result Approve(Guid reviewerId, string? note, DateTimeOffset reviewedAtUtc) =>
        Review(reviewerId, true, note, reviewedAtUtc);

    public Result Reject(Guid reviewerId, string? note, DateTimeOffset reviewedAtUtc) =>
        Review(reviewerId, false, note, reviewedAtUtc);

    private Result Review(Guid reviewerId, bool approved, string? note, DateTimeOffset reviewedAtUtc)
    {
        if (reviewerId == Guid.Empty)
        {
            return Result.Failure(DomainError.Validation(
                "Clients.InvalidReviewer",
                "Reviewer ID is required."));
        }

        if (Status != KycDocumentStatus.Pending)
        {
            return Result.Failure(DomainError.Conflict(
                "Clients.KycAlreadyReviewed",
                "KYC document has already been reviewed."));
        }

        var trimmedNote = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
        if (!approved && string.IsNullOrEmpty(trimmedNote))
        {
            return Result.Failure(DomainError.Validation(
                "Clients.ReviewNoteRequired",
                "A review note is required when rejecting a KYC document."));
        }

        if (trimmedNote is { Length: > 500 })
        {
            return Result.Failure(DomainError.Validation(
                "Clients.InvalidReviewNote",
                "Review note must not exceed 500 characters."));
        }

        Status = approved ? KycDocumentStatus.Approved : KycDocumentStatus.Rejected;
        ReviewedByClientId = reviewerId;
        ReviewNote = trimmedNote;
        ReviewedAtUtc = reviewedAtUtc;
        return Result.Success();
    }
}
