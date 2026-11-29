using OnlineBanking.Module.Transactions.Domain;

namespace OnlineBanking.UnitTests.Domain;

public sealed class CategoryAndOutboxTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 28, 1, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData(null, "Silpo groceries", CategoryClassifier.GroceriesCode)]
    [InlineData(null, "Monthly internet bill", CategoryClassifier.UtilitiesCode)]
    [InlineData(null, "Uklon taxi ride", CategoryClassifier.TransportCode)]
    [InlineData(null, "October salary", CategoryClassifier.SalaryCode)]
    [InlineData(null, "Netflix subscription", CategoryClassifier.EntertainmentCode)]
    [InlineData(null, "Gift for friend", CategoryClassifier.TransfersCode)]
    [InlineData("utilities", "Coffee shop", CategoryClassifier.UtilitiesCode)]
    public void CategoryClassifier_ResolvesExpectedCategoryCode(
        string? explicitCode,
        string? description,
        string expectedCode)
    {
        var resolved = CategoryClassifier.ResolveCode(explicitCode, description);
        Assert.Equal(expectedCode, resolved);
    }

    [Theory]
    [InlineData(500, false, 0)]
    [InlineData(10000, false, 0)]
    [InlineData(12000, false, 60)]
    [InlineData(50000, false, 100)]
    [InlineData(50000, true, 0)]
    public void TransactionFeeCalculator_AppliesTieredFeeRules(
        decimal amount,
        bool isSameClient,
        decimal expectedFee)
    {
        var fee = TransactionFeeCalculator.Calculate(amount, isSameClient);
        Assert.Equal(expectedFee, fee);
    }

    [Fact]
    public void OutboxMessage_TracksFailuresAndProcessedTimestamp()
    {
        var msg = OutboxMessage.Create(
            Guid.NewGuid(),
            "PaymentCompleted",
            "payment.completed",
            "{}",
            "corr-1",
            Now);

        msg.MarkFailed("Broker unreachable", Now);
        Assert.Equal(1, msg.RetryCount);
        Assert.Equal("Broker unreachable", msg.LastError);
        Assert.Equal(Now.AddSeconds(4), msg.NextRetryAtUtc);
        Assert.Null(msg.DeadLetteredAtUtc);
        Assert.Null(msg.ProcessedAtUtc);

        msg.MarkProcessed(Now.AddSeconds(5));
        Assert.Equal(Now.AddSeconds(5), msg.ProcessedAtUtc);
        Assert.Null(msg.LastError);
    }
}
