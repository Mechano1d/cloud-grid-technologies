using System.Diagnostics.Metrics;
using OnlineBanking.Infrastructure.Observability;

namespace OnlineBanking.UnitTests.Observability;

public sealed class BankingMetricsTests
{
    [Fact]
    public void RecordMethods_EmitExpectedInstrumentNamesTagsAndValues()
    {
        using var meterFactory = new TestMeterFactory();
        using var metrics = new BankingMetrics(meterFactory);

        var longMeasurements = new List<(string Name, long Value, Dictionary<string, object?> Tags)>();
        var doubleMeasurements = new List<(string Name, double Value, Dictionary<string, object?> Tags)>();

        using var listener = new MeterListener
        {
            InstrumentPublished = (instrument, meterListener) =>
            {
                if (ReferenceEquals(instrument.Meter, meterFactory.CreatedMeter))
                {
                    meterListener.EnableMeasurementEvents(instrument);
                }
            }
        };

        listener.SetMeasurementEventCallback<long>((instrument, measurement, tags, _) =>
            longMeasurements.Add((instrument.Name, measurement, ToDictionary(tags))));

        listener.SetMeasurementEventCallback<double>((instrument, measurement, tags, _) =>
            doubleMeasurements.Add((instrument.Name, measurement, ToDictionary(tags))));

        listener.Start();

        metrics.RecordTransfer("completed", "uah", 0.125);
        metrics.RecordTransfer("failed", "usd", 0.05);
        metrics.RecordTransfer("indeterminate", "eur", -1.0);
        metrics.RecordOutboxPublished("PaymentCompleted");
        metrics.RecordOutboxFailed("PaymentFailed", deadLettered: false);
        metrics.RecordOutboxFailed("PaymentFailed", deadLettered: true);
        metrics.RecordNotificationProcessed("sent");
        metrics.RecordNotificationProcessed("skipped");
        metrics.RecordNotificationProcessed("dlq");

        Assert.Collection(
            longMeasurements.Where(m => m.Name == "banking_transfers_total"),
            m =>
            {
                Assert.Equal(1, m.Value);
                Assert.Equal("completed", m.Tags["status"]);
                Assert.Equal("UAH", m.Tags["currency"]);
            },
            m =>
            {
                Assert.Equal(1, m.Value);
                Assert.Equal("failed", m.Tags["status"]);
                Assert.Equal("USD", m.Tags["currency"]);
            },
            m =>
            {
                Assert.Equal(1, m.Value);
                Assert.Equal("indeterminate", m.Tags["status"]);
                Assert.Equal("EUR", m.Tags["currency"]);
            });

        Assert.Collection(
            doubleMeasurements.Where(m => m.Name == "banking_transfer_duration_seconds"),
            m =>
            {
                Assert.Equal(0.125, m.Value, 5);
                Assert.Equal("completed", m.Tags["status"]);
                Assert.Equal("UAH", m.Tags["currency"]);
            },
            m =>
            {
                Assert.Equal(0.05, m.Value, 5);
                Assert.Equal("failed", m.Tags["status"]);
                Assert.Equal("USD", m.Tags["currency"]);
            },
            m =>
            {
                Assert.Equal(0d, m.Value, 5);
                Assert.Equal("indeterminate", m.Tags["status"]);
                Assert.Equal("EUR", m.Tags["currency"]);
            });

        var outboxPublished = Assert.Single(longMeasurements, m => m.Name == "banking_outbox_published_total");
        Assert.Equal("PaymentCompleted", outboxPublished.Tags["event_type"]);

        Assert.Collection(
            longMeasurements.Where(m => m.Name == "banking_outbox_failed_total"),
            m =>
            {
                Assert.Equal("PaymentFailed", m.Tags["event_type"]);
                Assert.Equal("false", m.Tags["dead_lettered"]);
            },
            m =>
            {
                Assert.Equal("PaymentFailed", m.Tags["event_type"]);
                Assert.Equal("true", m.Tags["dead_lettered"]);
            });

        var notificationStatuses = longMeasurements
            .Where(m => m.Name == "banking_notifications_processed_total")
            .Select(m => m.Tags["status"]?.ToString() ?? string.Empty)
            .ToArray();
        Assert.Equal(["sent", "skipped", "dlq"], notificationStatuses);
    }

    private static Dictionary<string, object?> ToDictionary(ReadOnlySpan<KeyValuePair<string, object?>> tags)
    {
        var dict = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var tag in tags)
        {
            dict[tag.Key] = tag.Value;
        }

        return dict;
    }

    private sealed class TestMeterFactory : IMeterFactory
    {
        public Meter? CreatedMeter { get; private set; }

        public Meter Create(MeterOptions options)
        {
            CreatedMeter = new Meter(options);
            return CreatedMeter;
        }

        public void Dispose() => CreatedMeter?.Dispose();
    }
}
