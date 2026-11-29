using System.Diagnostics;
using System.Diagnostics.Metrics;

namespace OnlineBanking.Infrastructure.Observability;

public sealed class BankingMetrics : IDisposable
{
    public const string MeterName = "OnlineBanking.Metrics";

    private readonly Meter _meter;
    private readonly bool _ownsMeter;
    private readonly Counter<long> _transfersTotal;
    private readonly Histogram<double> _transferDurationSeconds;
    private readonly Counter<long> _outboxPublishedTotal;
    private readonly Counter<long> _outboxFailedTotal;
    private readonly Counter<long> _notificationsProcessedTotal;

    public BankingMetrics(IMeterFactory? meterFactory = null)
    {
        _ownsMeter = meterFactory is null;
        _meter = meterFactory?.Create(MeterName, "1.0.0") ?? new Meter(MeterName, "1.0.0");

        _transfersTotal = _meter.CreateCounter<long>(
            "banking_transfers_total",
            description: "Total number of transfer attempts partitioned by outcome status and currency.");

        _transferDurationSeconds = _meter.CreateHistogram<double>(
            "banking_transfer_duration_seconds",
            unit: "s",
            description: "Transfer execution duration in seconds.");

        _outboxPublishedTotal = _meter.CreateCounter<long>(
            "banking_outbox_published_total",
            description: "Total number of outbox events successfully published to the message broker.");

        _outboxFailedTotal = _meter.CreateCounter<long>(
            "banking_outbox_failed_total",
            description: "Total number of failed outbox publish attempts.");

        _notificationsProcessedTotal = _meter.CreateCounter<long>(
            "banking_notifications_processed_total",
            description: "Total number of notification dispatches and consumer deliveries by outcome status.");
    }

    public void RecordTransfer(string status, string currency, double durationSeconds)
    {
        var normalizedStatus = NormalizeTag(status, "unknown");
        var normalizedCurrency = string.IsNullOrWhiteSpace(currency)
            ? "UNKNOWN"
            : currency.Trim().ToUpperInvariant();

        var tags = new TagList
        {
            { "status", normalizedStatus },
            { "currency", normalizedCurrency }
        };

        _transfersTotal.Add(1, tags);
        _transferDurationSeconds.Record(Math.Max(0d, durationSeconds), tags);
    }

    public void RecordOutboxPublished(string eventType)
    {
        var tags = new TagList
        {
            { "event_type", NormalizeTag(eventType, "unknown") }
        };

        _outboxPublishedTotal.Add(1, tags);
    }

    public void RecordOutboxFailed(string eventType, bool deadLettered)
    {
        var tags = new TagList
        {
            { "event_type", NormalizeTag(eventType, "unknown") },
            { "dead_lettered", deadLettered ? "true" : "false" }
        };

        _outboxFailedTotal.Add(1, tags);
    }

    public void RecordNotificationProcessed(string status)
    {
        var tags = new TagList
        {
            { "status", NormalizeTag(status, "unknown") }
        };

        _notificationsProcessedTotal.Add(1, tags);
    }

    public void Dispose()
    {
        if (_ownsMeter)
        {
            _meter.Dispose();
        }
    }

    private static string NormalizeTag(string? value, string fallback) =>
        string.IsNullOrWhiteSpace(value) ? fallback : value.Trim();
}
