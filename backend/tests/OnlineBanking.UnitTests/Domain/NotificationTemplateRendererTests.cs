using OnlineBanking.Module.Notifications.Domain;

namespace OnlineBanking.UnitTests.Domain;

public sealed class NotificationTemplateRendererTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 28, 1, 0, 0, TimeSpan.Zero);

    [Fact]
    public void TemplateRenderer_ReplacesAllKnownPlaceholders()
    {
        var rendered = TemplateRenderer.Render(
            "Transfer {{amount}} {{currency}} to {{toIban}}",
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["amount"] = "250.00",
                ["currency"] = "UAH",
                ["toIban"] = "UA213223130000026007233566001"
            });

        Assert.Equal("Transfer 250.00 UAH to UA213223130000026007233566001", rendered);
    }

    [Fact]
    public void ClientNotificationPreference_ValidatesThresholdAndChannelToggles()
    {
        var pref = ClientNotificationPreference.CreateDefault(
            Guid.NewGuid(),
            "user@example.com",
            "+380671234567",
            true,
            Now);

        var invalid = pref.UpdatePreferences(true, false, true, true, -1m, Now.AddMinutes(1));
        Assert.Equal("Notifications.InvalidThreshold", invalid.Error.Code);

        var valid = pref.UpdatePreferences(false, true, false, true, 100.50m, Now.AddMinutes(2));
        Assert.True(valid.IsSuccess);
        Assert.False(pref.IsChannelEnabled(NotificationChannel.Email));
        Assert.True(pref.IsChannelEnabled(NotificationChannel.Sms));
        Assert.Equal(100.50m, pref.MinAmountThreshold);
    }

    [Fact]
    public void NotificationLog_MarkRead_SetsTimestampOnce()
    {
        var log = NotificationLog.CreateSent(
            Guid.NewGuid(),
            Guid.NewGuid(),
            "PaymentCompleted",
            NotificationChannel.InApp,
            null,
            "Subject",
            "Body",
            Now);

        log.MarkRead(Now.AddMinutes(1));
        log.MarkRead(Now.AddMinutes(5));

        Assert.Equal(Now.AddMinutes(1), log.ReadAtUtc);
    }

    [Fact]
    public void TemplateRenderer_UsesSinglePass_IgnoringPlaceholderTextInsideValues()
    {
        var rendered = TemplateRenderer.Render(
            "Amount {{amount}} for {{description}}",
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["amount"] = "100.00",
                ["description"] = "Ref {{amount}}"
            });

        Assert.Equal("Amount 100.00 for Ref {{amount}}", rendered);
    }
}
