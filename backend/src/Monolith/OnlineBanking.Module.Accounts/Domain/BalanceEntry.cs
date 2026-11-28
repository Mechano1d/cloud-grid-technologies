namespace OnlineBanking.Module.Accounts.Domain;

public sealed class BalanceEntry
{
    private BalanceEntry()
    {
    }

    private BalanceEntry(
        Guid id,
        Guid accountId,
        Guid? transactionId,
        BalanceEntryType entryType,
        decimal amount,
        decimal balanceAfter,
        DateTimeOffset createdAtUtc)
    {
        Id = id;
        AccountId = accountId;
        TransactionId = transactionId;
        EntryType = entryType;
        Amount = amount;
        BalanceAfter = balanceAfter;
        CreatedAtUtc = createdAtUtc;
    }

    public Guid Id { get; private set; }
    public Guid AccountId { get; private set; }
    public Guid? TransactionId { get; private set; }
    public BalanceEntryType EntryType { get; private set; }
    public decimal Amount { get; private set; }
    public decimal BalanceAfter { get; private set; }
    public DateTimeOffset CreatedAtUtc { get; private set; }

    public static BalanceEntry Record(
        Guid accountId,
        Guid? transactionId,
        BalanceEntryType entryType,
        decimal amount,
        decimal balanceAfter,
        DateTimeOffset createdAtUtc,
        Guid? id = null) =>
        new(
            id ?? Guid.NewGuid(),
            accountId,
            transactionId,
            entryType,
            amount,
            balanceAfter,
            createdAtUtc);
}
