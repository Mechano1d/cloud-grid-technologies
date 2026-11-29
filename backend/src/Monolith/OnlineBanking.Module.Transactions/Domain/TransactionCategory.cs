using OnlineBanking.Shared.Results;

namespace OnlineBanking.Module.Transactions.Domain;

public sealed class TransactionCategory
{
    private TransactionCategory()
    {
    }

    private TransactionCategory(
        Guid id,
        string code,
        string name,
        bool isSystem,
        DateTimeOffset createdAtUtc)
    {
        Id = id;
        Code = code;
        Name = name;
        IsSystem = isSystem;
        CreatedAtUtc = createdAtUtc;
    }

    public Guid Id { get; private set; }
    public string Code { get; private set; } = string.Empty;
    public string Name { get; private set; } = string.Empty;
    public bool IsSystem { get; private set; }
    public DateTimeOffset CreatedAtUtc { get; private set; }

    public static Result<TransactionCategory> Create(
        string code,
        string name,
        bool isSystem,
        DateTimeOffset createdAtUtc,
        Guid? id = null)
    {
        var normalizedCode = code?.Trim().ToUpperInvariant() ?? string.Empty;
        if (normalizedCode.Length is < 2 or > 40)
        {
            return Result.Failure<TransactionCategory>(DomainError.Validation(
                "Transactions.InvalidCategoryCode",
                "Category code must be between 2 and 40 characters."));
        }

        var trimmedName = name?.Trim() ?? string.Empty;
        if (trimmedName.Length is < 2 or > 100)
        {
            return Result.Failure<TransactionCategory>(DomainError.Validation(
                "Transactions.InvalidCategoryName",
                "Category name must be between 2 and 100 characters."));
        }

        return Result.Success(new TransactionCategory(
            id ?? Guid.NewGuid(),
            normalizedCode,
            trimmedName,
            isSystem,
            createdAtUtc));
    }
}

public static class CategoryClassifier
{
    public const string TransfersCode = "TRANSFERS";
    public const string GroceriesCode = "GROCERIES";
    public const string UtilitiesCode = "UTILITIES";
    public const string TransportCode = "TRANSPORT";
    public const string SalaryCode = "SALARY";
    public const string EntertainmentCode = "ENTERTAINMENT";
    public const string OtherCode = "OTHER";

    public static IReadOnlyList<(Guid Id, string Code, string Name)> SystemCategoryDefinitions { get; } =
    [
        (Guid.Parse("33333333-3333-3333-3333-333333333301"), TransfersCode, "Transfers"),
        (Guid.Parse("33333333-3333-3333-3333-333333333302"), GroceriesCode, "Groceries & Food"),
        (Guid.Parse("33333333-3333-3333-3333-333333333303"), UtilitiesCode, "Utilities & Bills"),
        (Guid.Parse("33333333-3333-3333-3333-333333333304"), TransportCode, "Transport & Fuel"),
        (Guid.Parse("33333333-3333-3333-3333-333333333305"), SalaryCode, "Salary & Income"),
        (Guid.Parse("33333333-3333-3333-3333-333333333306"), EntertainmentCode, "Entertainment & Media"),
        (Guid.Parse("33333333-3333-3333-3333-333333333307"), OtherCode, "Other")
    ];

    public static string ResolveCode(string? explicitCode, string? description)
    {
        if (!string.IsNullOrWhiteSpace(explicitCode))
        {
            return explicitCode.Trim().ToUpperInvariant();
        }

        if (string.IsNullOrWhiteSpace(description))
        {
            return TransfersCode;
        }

        var normalized = description.Trim().ToUpperInvariant();
        if (ContainsAny(normalized, "FOOD", "GROCER", "SILPO", "ATB", "CAFE", "COFFEE", "RESTAURANT"))
        {
            return GroceriesCode;
        }

        if (ContainsAny(normalized, "UTILITY", "UTILITIES", "RENT", "ELECTRIC", "WATER", "GAS", "INTERNET"))
        {
            return UtilitiesCode;
        }

        if (ContainsAny(normalized, "TAXI", "UBER", "UKLON", "FUEL", "METRO", "TRAIN", "BUS"))
        {
            return TransportCode;
        }

        if (ContainsAny(normalized, "SALARY", "PAYROLL", "BONUS", "STIPEND"))
        {
            return SalaryCode;
        }

        if (ContainsAny(normalized, "CINEMA", "NETFLIX", "SPOTIFY", "STEAM", "GAME", "MUSIC"))
        {
            return EntertainmentCode;
        }

        return TransfersCode;
    }

    private static bool ContainsAny(string text, params string[] terms)
    {
        foreach (var term in terms)
        {
            if (text.Contains(term, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }
}
