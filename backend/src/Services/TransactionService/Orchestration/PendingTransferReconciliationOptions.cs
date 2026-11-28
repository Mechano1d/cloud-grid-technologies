namespace OnlineBanking.TransactionService.Orchestration;

public sealed class PendingTransferReconciliationOptions
{
    public const string SectionName = "Reconciliation";

    public bool Enabled { get; set; } = true;
    public int PollIntervalSeconds { get; set; } = 15;
    public int GracePeriodSeconds { get; set; } = 15;
    public int MaxPendingAgeSeconds { get; set; } = 300;
    public int BatchSize { get; set; } = 20;
}
