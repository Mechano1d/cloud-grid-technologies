using System.ComponentModel.DataAnnotations;

namespace OnlineBanking.Module.Clients.Application.Dtos;

public sealed record RegisterRequest(
    [Required, MinLength(2), MaxLength(200)] string FullName,
    [Required, EmailAddress, MaxLength(256)] string Email,
    [Required, MaxLength(30)] string Phone,
    [Required] DateOnly BirthDate,
    [Required, MinLength(8), MaxLength(20)] string TaxId,
    [Required, MinLength(8), MaxLength(128)] string Password);

public sealed record LoginRequest(
    [Required, EmailAddress] string Email,
    [Required] string Password);

public sealed record RefreshTokenRequest(
    [Required, MaxLength(256)] string RefreshToken);

public sealed record AuthResponse(
    string AccessToken,
    int ExpiresInSeconds,
    Guid ClientId,
    string Role,
    string? RefreshToken = null,
    int RefreshTokenExpiresInSeconds = 0);

public sealed record ClientSessionResponse(
    Guid Id,
    DateTimeOffset CreatedAtUtc,
    DateTimeOffset ExpiresAtUtc,
    DateTimeOffset? RevokedAtUtc,
    bool IsActive);

public sealed record ClientResponse(
    Guid Id,
    string FullName,
    string Email,
    string Phone,
    DateOnly BirthDate,
    string TaxId,
    string Role,
    string Status,
    DateTimeOffset CreatedAtUtc,
    string KycStatus = "Unverified");

public sealed record UpdateClientStatusRequest(
    [Required] string Status,
    [MaxLength(500)] string? Reason);

public sealed record ClientStatusHistoryResponse(
    Guid Id,
    Guid ClientId,
    string PreviousStatus,
    string NewStatus,
    string? Reason,
    Guid ChangedByClientId,
    DateTimeOffset ChangedAtUtc);

public sealed record SubmitKycRequest(
    [Required] string DocumentType,
    [Required, MinLength(5), MaxLength(64)] string DocumentNumber);

public sealed record ReviewKycRequest(
    bool Approved,
    [MaxLength(500)] string? Note);

public sealed record KycDocumentResponse(
    Guid Id,
    Guid ClientId,
    string DocumentType,
    string DocumentNumber,
    string Status,
    DateTimeOffset SubmittedAtUtc,
    DateTimeOffset? ReviewedAtUtc,
    Guid? ReviewedByClientId,
    string? ReviewNote);
