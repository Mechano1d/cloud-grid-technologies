using OnlineBanking.Shared.Results;
using OnlineBanking.Shared.Validation;

namespace OnlineBanking.Module.Transactions.Domain;

public static class TransactionFeeCalculator
{
    public const decimal FeeFreeThreshold = 10_000.00m;
    public const decimal FeeRate = 0.005m;
    public const decimal MaxFee = 100.00m;

    public static decimal Calculate(decimal amount, bool isSameClient)
    {
        if (isSameClient || amount <= FeeFreeThreshold)
        {
            return 0m;
        }

        var fee = Math.Round(amount * FeeRate, 2, MidpointRounding.AwayFromZero);
        return Math.Min(MaxFee, fee);
    }
}

public sealed class Transaction
{
    private Transaction()
    {
    }

    private Transaction(
        Guid id,
        Guid initiatedByClientId,
        Guid fromAccountId,
        Guid toAccountId,
        string toIban,
        decimal amount,
        decimal feeAmount,
        string currency,
        TransactionType type,
        Guid? categoryId,
        string? description,
        string? idempotencyKey,
        DateTimeOffset createdAtUtc)
    {
        Id = id;
        InitiatedByClientId = initiatedByClientId;
        FromAccountId = fromAccountId;
        ToAccountId = toAccountId;
        ToIban = toIban;
        Amount = amount;
        FeeAmount = feeAmount;
        Currency = currency;
        Status = TransactionStatus.Pending;
        Type = type;
        CategoryId = categoryId;
        Description = description;
        IdempotencyKey = idempotencyKey;
        CreatedAtUtc = createdAtUtc;
    }

    public Guid Id { get; private set; }
    public Guid InitiatedByClientId { get; private set; }
    public Guid FromAccountId { get; private set; }
    public Guid ToAccountId { get; private set; }
    public string ToIban { get; private set; } = string.Empty;
    public decimal Amount { get; private set; }
    public decimal FeeAmount { get; private set; }
    public string Currency { get; private set; } = string.Empty;
    public TransactionStatus Status { get; private set; }
    public TransactionType Type { get; private set; }
    public Guid? CategoryId { get; private set; }
    public string? Description { get; private set; }
    public string? IdempotencyKey { get; private set; }
    public string? FailureCode { get; private set; }
    public ErrorType? FailureErrorType { get; private set; }
    public string? FailureReason { get; private set; }
    public DateTimeOffset CreatedAtUtc { get; private set; }
    public DateTimeOffset? CompletedAtUtc { get; private set; }

    public static Result<Transaction> CreatePending(
        Guid initiatedByClientId,
        Guid fromAccountId,
        Guid toAccountId,
        string toIban,
        decimal amount,
        string currency,
        string? description,
        string? idempotencyKey,
        DateTimeOffset createdAtUtc,
        Guid? id = null,
        TransactionType type = TransactionType.InternalTransfer,
        Guid? categoryId = null,
        decimal feeAmount = 0m)
    {
        if (initiatedByClientId == Guid.Empty || fromAccountId == Guid.Empty || toAccountId == Guid.Empty)
        {
            return Result.Failure<Transaction>(DomainError.Validation(
                "Transactions.InvalidParticipants",
                "Initiator, source, and destination account identifiers are required."));
        }

        if (fromAccountId == toAccountId)
        {
            return Result.Failure<Transaction>(DomainError.Validation(
                "Transactions.SameAccount",
                "Source and destination accounts must be different."));
        }

        if (string.IsNullOrWhiteSpace(toIban))
        {
            return Result.Failure<Transaction>(DomainError.Validation(
                "Transactions.InvalidDestinationIban",
                "Destination IBAN is required."));
        }

        if (!MoneyValidation.IsValidPositiveAmount(amount))
        {
            return Result.Failure<Transaction>(DomainError.Validation(
                "Transactions.InvalidAmount",
                "Transfer amount must be greater than zero with at most 2 decimal places."));
        }

        if (!MoneyValidation.IsValidNonNegativeAmount(feeAmount))
        {
            return Result.Failure<Transaction>(DomainError.Validation(
                "Transactions.InvalidFeeAmount",
                "Fee amount must be non-negative with at most 2 decimal places."));
        }

        if (string.IsNullOrWhiteSpace(currency))
        {
            return Result.Failure<Transaction>(DomainError.Validation(
                "Transactions.InvalidCurrency",
                "Currency is required."));
        }

        var trimmedDescription = string.IsNullOrWhiteSpace(description) ? null : description.Trim();
        if (trimmedDescription is { Length: > 250 })
        {
            return Result.Failure<Transaction>(DomainError.Validation(
                "Transactions.DescriptionTooLong",
                "Description must not exceed 250 characters."));
        }

        var trimmedKey = string.IsNullOrWhiteSpace(idempotencyKey) ? null : idempotencyKey.Trim();
        if (trimmedKey is { Length: > 100 })
        {
            return Result.Failure<Transaction>(DomainError.Validation(
                "Transactions.IdempotencyKeyTooLong",
                "Idempotency-Key must not exceed 100 characters."));
        }

        var transaction = new Transaction(
            id ?? Guid.NewGuid(),
            initiatedByClientId,
            fromAccountId,
            toAccountId,
            toIban.Trim().ToUpperInvariant(),
            amount,
            feeAmount,
            currency.Trim().ToUpperInvariant(),
            type,
            categoryId,
            trimmedDescription,
            trimmedKey,
            createdAtUtc);

        return Result.Success(transaction);
    }

    public Result MarkCompleted(DateTimeOffset completedAtUtc)
    {
        if (Status != TransactionStatus.Pending)
        {
            return Result.Failure(DomainError.Conflict(
                "Transactions.InvalidStateTransition",
                "Only pending transactions can be marked as completed."));
        }

        Status = TransactionStatus.Completed;
        CompletedAtUtc = completedAtUtc;
        return Result.Success();
    }

    public Result MarkFailed(DomainError error, DateTimeOffset completedAtUtc)
    {
        if (Status != TransactionStatus.Pending)
        {
            return Result.Failure(DomainError.Conflict(
                "Transactions.InvalidStateTransition",
                "Only pending transactions can be marked as failed."));
        }

        Status = TransactionStatus.Failed;
        FailureCode = string.IsNullOrWhiteSpace(error.Code) ? "Transactions.TransferFailed" : error.Code;
        FailureErrorType = error.Type == ErrorType.None ? ErrorType.Conflict : error.Type;
        FailureReason = string.IsNullOrWhiteSpace(error.Message) ? "Transfer failed." : error.Message.Trim();
        CompletedAtUtc = completedAtUtc;
        return Result.Success();
    }

    public DomainError GetFailureDomainError() =>
        new(
            FailureCode ?? "Transactions.TransferFailed",
            FailureReason ?? "Transfer failed.",
            FailureErrorType ?? ErrorType.Conflict);
}
