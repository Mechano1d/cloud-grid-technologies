using OnlineBanking.Shared.Results;
using OnlineBanking.Shared.Validation;

namespace OnlineBanking.Module.Transactions.Domain;

public sealed class PaymentTemplate
{
    private PaymentTemplate()
    {
    }

    private PaymentTemplate(
        Guid id,
        Guid clientId,
        string name,
        string toIban,
        decimal? defaultAmount,
        Guid? categoryId,
        string? description,
        DateTimeOffset createdAtUtc)
    {
        Id = id;
        ClientId = clientId;
        Name = name;
        ToIban = toIban;
        DefaultAmount = defaultAmount;
        CategoryId = categoryId;
        Description = description;
        CreatedAtUtc = createdAtUtc;
    }

    public Guid Id { get; private set; }
    public Guid ClientId { get; private set; }
    public string Name { get; private set; } = string.Empty;
    public string ToIban { get; private set; } = string.Empty;
    public decimal? DefaultAmount { get; private set; }
    public Guid? CategoryId { get; private set; }
    public string? Description { get; private set; }
    public DateTimeOffset CreatedAtUtc { get; private set; }

    public static Result<PaymentTemplate> Create(
        Guid clientId,
        string name,
        string toIban,
        decimal? defaultAmount,
        Guid? categoryId,
        string? description,
        DateTimeOffset createdAtUtc,
        Guid? id = null)
    {
        if (clientId == Guid.Empty)
        {
            return Result.Failure<PaymentTemplate>(DomainError.Validation(
                "Transactions.InvalidClientId",
                "Client ID is required."));
        }

        var trimmedName = name?.Trim() ?? string.Empty;
        if (trimmedName.Length is < 1 or > 100)
        {
            return Result.Failure<PaymentTemplate>(DomainError.Validation(
                "Transactions.InvalidTemplateName",
                "Template name must be between 1 and 100 characters."));
        }

        var normalizedIban = toIban?.Trim().ToUpperInvariant() ?? string.Empty;
        if (normalizedIban.Length is < 15 or > 34 || !normalizedIban.All(char.IsAsciiLetterOrDigit))
        {
            return Result.Failure<PaymentTemplate>(DomainError.Validation(
                "Transactions.InvalidDestinationIban",
                "Destination IBAN must contain 15 to 34 alphanumeric characters."));
        }

        if (defaultAmount.HasValue && !MoneyValidation.IsValidPositiveAmount(defaultAmount.Value))
        {
            return Result.Failure<PaymentTemplate>(DomainError.Validation(
                "Transactions.InvalidAmount",
                "Default template amount must be greater than zero with at most 2 decimal places."));
        }

        var trimmedDescription = string.IsNullOrWhiteSpace(description) ? null : description.Trim();
        if (trimmedDescription is { Length: > 250 })
        {
            return Result.Failure<PaymentTemplate>(DomainError.Validation(
                "Transactions.DescriptionTooLong",
                "Description must not exceed 250 characters."));
        }

        return Result.Success(new PaymentTemplate(
            id ?? Guid.NewGuid(),
            clientId,
            trimmedName,
            normalizedIban,
            defaultAmount,
            categoryId,
            trimmedDescription,
            createdAtUtc));
    }
}
