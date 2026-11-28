using OnlineBanking.Shared.Results;

namespace OnlineBanking.Module.Clients.Domain;

public sealed class Client
{
    private Client()
    {
    }

    private Client(
        Guid id,
        string fullName,
        string email,
        string phone,
        DateOnly birthDate,
        string taxId,
        string passwordHash,
        ClientRole role,
        ClientStatus status,
        DateTimeOffset createdAtUtc)
    {
        Id = id;
        FullName = fullName;
        Email = email;
        Phone = phone;
        BirthDate = birthDate;
        TaxId = taxId;
        PasswordHash = passwordHash;
        Role = role;
        Status = status;
        KycStatus = KycStatus.Unverified;
        CreatedAtUtc = createdAtUtc;
        UpdatedAtUtc = createdAtUtc;
    }

    public Guid Id { get; private set; }
    public string FullName { get; private set; } = string.Empty;
    public string Email { get; private set; } = string.Empty;
    public string Phone { get; private set; } = string.Empty;
    public DateOnly BirthDate { get; private set; }
    public string TaxId { get; private set; } = string.Empty;
    public string PasswordHash { get; private set; } = string.Empty;
    public ClientRole Role { get; private set; }
    public ClientStatus Status { get; private set; }
    public string? StatusReason { get; private set; }
    public KycStatus KycStatus { get; private set; }
    public DateTimeOffset CreatedAtUtc { get; private set; }
    public DateTimeOffset UpdatedAtUtc { get; private set; }

    public static Result<Client> Create(
        string fullName,
        string email,
        string phone,
        DateOnly birthDate,
        string taxId,
        string passwordHash,
        DateTimeOffset createdAtUtc,
        ClientRole role = ClientRole.Client,
        Guid? id = null)
    {
        var trimmedName = fullName?.Trim() ?? string.Empty;
        if (trimmedName.Length is < 2 or > 200)
        {
            return Result.Failure<Client>(DomainError.Validation(
                "Clients.InvalidFullName",
                "Full name must be between 2 and 200 characters."));
        }

        var normalizedEmail = email?.Trim().ToLowerInvariant() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(normalizedEmail) || !normalizedEmail.Contains('@', StringComparison.Ordinal))
        {
            return Result.Failure<Client>(DomainError.Validation(
                "Clients.InvalidEmail",
                "A valid email address is required."));
        }

        var trimmedPhone = phone?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(trimmedPhone) || trimmedPhone.Length > 30)
        {
            return Result.Failure<Client>(DomainError.Validation(
                "Clients.InvalidPhone",
                "Phone number must be between 1 and 30 characters."));
        }

        var referenceDate = DateOnly.FromDateTime(createdAtUtc.UtcDateTime);
        if (birthDate > referenceDate.AddYears(-14) || birthDate < referenceDate.AddYears(-120))
        {
            return Result.Failure<Client>(DomainError.Validation(
                "Clients.InvalidBirthDate",
                "Client age must be between 14 and 120 years."));
        }

        var trimmedTaxId = taxId?.Trim() ?? string.Empty;
        if (trimmedTaxId.Length is < 8 or > 20 || !trimmedTaxId.All(char.IsAsciiDigit))
        {
            return Result.Failure<Client>(DomainError.Validation(
                "Clients.InvalidTaxId",
                "Tax ID must contain between 8 and 20 digits."));
        }

        if (string.IsNullOrWhiteSpace(passwordHash))
        {
            return Result.Failure<Client>(DomainError.Validation(
                "Clients.InvalidPasswordHash",
                "Password hash cannot be empty."));
        }

        var client = new Client(
            id ?? Guid.NewGuid(),
            trimmedName,
            normalizedEmail,
            trimmedPhone,
            birthDate,
            trimmedTaxId,
            passwordHash,
            role,
            ClientStatus.Active,
            createdAtUtc);

        return Result.Success(client);
    }

    public Result UpdateStatus(ClientStatus status, string? reason = null, DateTimeOffset? updatedAtUtc = null)
    {
        var trimmedReason = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim();
        if (trimmedReason is { Length: > 500 })
        {
            return Result.Failure(DomainError.Validation(
                "Clients.InvalidStatusReason",
                "Status reason must not exceed 500 characters."));
        }

        Status = status;
        StatusReason = trimmedReason;
        if (updatedAtUtc.HasValue)
        {
            UpdatedAtUtc = updatedAtUtc.Value;
        }

        return Result.Success();
    }

    public Result MarkKycPending(DateTimeOffset updatedAtUtc)
    {
        if (Status != ClientStatus.Active)
        {
            return Result.Failure(DomainError.Forbidden(
                "Clients.Inactive",
                "Blocked clients cannot submit KYC documents."));
        }

        if (KycStatus == KycStatus.Verified)
        {
            return Result.Failure(DomainError.Conflict(
                "Clients.AlreadyKycVerified",
                "Client is already KYC verified."));
        }

        if (KycStatus == KycStatus.Pending)
        {
            return Result.Failure(DomainError.Conflict(
                "Clients.KycAlreadyPending",
                "A KYC verification request is already pending."));
        }

        KycStatus = KycStatus.Pending;
        UpdatedAtUtc = updatedAtUtc;
        return Result.Success();
    }

    public Result ApplyKycDecision(bool approved, DateTimeOffset updatedAtUtc)
    {
        if (KycStatus == KycStatus.Verified && !approved)
        {
            return Result.Failure(DomainError.Conflict(
                "Clients.AlreadyKycVerified",
                "Verified KYC status cannot be downgraded."));
        }

        KycStatus = approved ? KycStatus.Verified : KycStatus.Rejected;
        UpdatedAtUtc = updatedAtUtc;
        return Result.Success();
    }
}
