namespace OnlineBanking.AccountService.Data;

public sealed class ProcessedTransfer
{
    private ProcessedTransfer()
    {
    }

    public ProcessedTransfer(
        Guid transactionId,
        Guid fromAccountId,
        Guid toAccountId,
        Guid fromClientId,
        Guid toClientId,
        string currency,
        decimal amount,
        decimal feeAmount,
        DateTimeOffset processedAtUtc)
    {
        TransactionId = transactionId;
        FromAccountId = fromAccountId;
        ToAccountId = toAccountId;
        FromClientId = fromClientId;
        ToClientId = toClientId;
        Currency = currency;
        Amount = amount;
        FeeAmount = feeAmount;
        ProcessedAtUtc = processedAtUtc;
    }

    public Guid TransactionId { get; private set; }
    public Guid FromAccountId { get; private set; }
    public Guid ToAccountId { get; private set; }
    public Guid FromClientId { get; private set; }
    public Guid ToClientId { get; private set; }
    public string Currency { get; private set; } = string.Empty;
    public decimal Amount { get; private set; }
    public decimal FeeAmount { get; private set; }
    public DateTimeOffset ProcessedAtUtc { get; private set; }
}
