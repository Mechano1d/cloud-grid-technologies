using System.ComponentModel.DataAnnotations;

namespace OnlineBanking.Module.Transactions.Application.Dtos;

public sealed record CreateTransferRequest(
    [Required] Guid FromAccountId,
    [Required, MaxLength(34)] string ToIban,
    [Required, Range(typeof(decimal), "0.01", "1000000000", ParseLimitsInInvariantCulture = true)] decimal Amount,
    [MaxLength(250)] string? Description,
    [MaxLength(40)] string? CategoryCode = null);

public sealed record TransactionResponse(
    Guid Id,
    Guid FromAccountId,
    Guid ToAccountId,
    string ToIban,
    decimal Amount,
    string Currency,
    string Status,
    string Type,
    string? Description,
    string? IdempotencyKey,
    DateTimeOffset CreatedAtUtc,
    decimal FeeAmount = 0m,
    string? CategoryCode = null);

public sealed record TransactionPageResponse(
    IReadOnlyList<TransactionResponse> Items,
    int Page,
    int PageSize,
    int TotalCount);

public sealed record TransactionCategoryResponse(
    Guid Id,
    string Code,
    string Name,
    bool IsSystem);

public sealed record CreatePaymentTemplateRequest(
    [Required, MinLength(1), MaxLength(100)] string Name,
    [Required, MaxLength(34)] string ToIban,
    [Range(typeof(decimal), "0.01", "1000000000", ParseLimitsInInvariantCulture = true)] decimal? DefaultAmount,
    [MaxLength(250)] string? Description,
    [MaxLength(40)] string? CategoryCode);

public sealed record ExecutePaymentTemplateRequest(
    [Required] Guid FromAccountId,
    [Range(typeof(decimal), "0.01", "1000000000", ParseLimitsInInvariantCulture = true)] decimal? Amount = null,
    [MaxLength(250)] string? Description = null);

public sealed record PaymentTemplateResponse(
    Guid Id,
    string Name,
    string ToIban,
    decimal? DefaultAmount,
    string? Description,
    string? CategoryCode,
    DateTimeOffset CreatedAtUtc);

public sealed record CategorySpendingAggregate(
    string CategoryCode,
    string CategoryName,
    decimal TotalAmount,
    int TransactionCount);

public sealed record AccountAggregatesResponse(
    Guid AccountId,
    int PeriodMonths,
    DateTimeOffset FromUtc,
    DateTimeOffset ToUtc,
    decimal TotalIncome,
    decimal TotalExpense,
    decimal TotalFees,
    decimal AverageMonthlyTurnover,
    int CompletedTransactionCount,
    int FailedTransactionCount,
    IReadOnlyList<CategorySpendingAggregate> CategoryBreakdown);
