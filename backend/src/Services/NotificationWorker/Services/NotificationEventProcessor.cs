using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using OnlineBanking.Module.Notifications.Domain;
using OnlineBanking.NotificationWorker.Data;
using OnlineBanking.Shared.Events;
using OnlineBanking.Shared.Time;

namespace OnlineBanking.NotificationWorker.Services;

public sealed partial class NotificationEventProcessor(
    NotificationsWorkerDbContext dbContext,
    IDateTimeProvider dateTimeProvider,
    ILogger<NotificationEventProcessor> logger)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task ProcessMessageAsync(
        string? eventType,
        string routingKey,
        string payloadJson,
        string? correlationId,
        CancellationToken cancellationToken = default)
    {
        var effectiveType = string.IsNullOrWhiteSpace(eventType) ? routingKey : eventType.Trim();

        switch (effectiveType)
        {
            case "ClientRegistered":
            case EventRoutingKeys.ClientRegistered:
                await HandleClientRegisteredAsync(Deserialize<ClientRegisteredEvent>(payloadJson), correlationId, cancellationToken);
                break;

            case "ClientStatusChanged":
            case EventRoutingKeys.ClientStatusChanged:
                await HandleClientStatusChangedAsync(Deserialize<ClientStatusChangedEvent>(payloadJson), correlationId, cancellationToken);
                break;

            case "ClientKycReviewed":
            case EventRoutingKeys.ClientKycReviewed:
                await HandleClientKycReviewedAsync(Deserialize<ClientKycReviewedEvent>(payloadJson), correlationId, cancellationToken);
                break;

            case "AccountStatusChanged":
            case EventRoutingKeys.AccountStatusChanged:
                await HandleAccountStatusChangedAsync(Deserialize<AccountStatusChangedEvent>(payloadJson), correlationId, cancellationToken);
                break;

            case "AccountHoldChanged":
            case EventRoutingKeys.AccountHoldChanged:
                await HandleAccountHoldChangedAsync(Deserialize<AccountHoldChangedEvent>(payloadJson), correlationId, cancellationToken);
                break;

            case "PaymentCompleted":
            case EventRoutingKeys.PaymentCompleted:
                await HandlePaymentCompletedAsync(Deserialize<PaymentCompletedEvent>(payloadJson), correlationId, cancellationToken);
                break;

            case "PaymentFailed":
            case EventRoutingKeys.PaymentFailed:
                await HandlePaymentFailedAsync(Deserialize<PaymentFailedEvent>(payloadJson), correlationId, cancellationToken);
                break;

            default:
                LogUnknownEvent(logger, effectiveType, routingKey);
                break;
        }
    }

    private async Task HandleClientRegisteredAsync(
        ClientRegisteredEvent evt,
        string? correlationId,
        CancellationToken cancellationToken)
    {
        var now = dateTimeProvider.UtcNow;
        var isActive = string.Equals(evt.Status, "Active", StringComparison.OrdinalIgnoreCase);
        var pref = await dbContext.ClientNotificationPreferences
            .FirstOrDefaultAsync(p => p.ClientId == evt.ClientId, cancellationToken);

        if (pref is null)
        {
            pref = ClientNotificationPreference.CreateDefault(evt.ClientId, evt.Email, evt.Phone, isActive, now);
            await dbContext.ClientNotificationPreferences.AddAsync(pref, cancellationToken);
        }
        else
        {
            pref.UpdateContactProjection(evt.Email, evt.Phone, isActive, now);
        }

        await SavePreferenceUpsertSafeAsync(cancellationToken);

        await DispatchNotificationsAsync(
            evt.EventId,
            evt.ClientId,
            "ClientRegistered",
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["fullName"] = evt.FullName,
                ["status"] = evt.Status,
                ["kycStatus"] = evt.KycStatus
            },
            amount: null,
            correlationId,
            cancellationToken);
    }

    private async Task HandleClientStatusChangedAsync(
        ClientStatusChangedEvent evt,
        string? correlationId,
        CancellationToken cancellationToken)
    {
        var now = dateTimeProvider.UtcNow;
        var isActive = string.Equals(evt.NewStatus, "Active", StringComparison.OrdinalIgnoreCase);
        var pref = await EnsurePreferenceAsync(evt.ClientId, isActive, now, cancellationToken);
        pref.UpdateStatusProjection(isActive, now);
        await dbContext.SaveChangesAsync(cancellationToken);

        await DispatchNotificationsAsync(
            evt.EventId,
            evt.ClientId,
            "ClientStatusChanged",
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["previousStatus"] = evt.PreviousStatus,
                ["newStatus"] = evt.NewStatus,
                ["reason"] = evt.Reason ?? "No reason specified"
            },
            amount: null,
            correlationId,
            cancellationToken);
    }

    private Task HandleClientKycReviewedAsync(
        ClientKycReviewedEvent evt,
        string? correlationId,
        CancellationToken cancellationToken) =>
        DispatchNotificationsAsync(
            evt.EventId,
            evt.ClientId,
            "ClientKycReviewed",
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["kycStatus"] = evt.KycStatus,
                ["reviewNote"] = evt.ReviewNote ?? string.Empty
            },
            amount: null,
            correlationId,
            cancellationToken);

    private Task HandleAccountStatusChangedAsync(
        AccountStatusChangedEvent evt,
        string? correlationId,
        CancellationToken cancellationToken) =>
        DispatchNotificationsAsync(
            evt.EventId,
            evt.ClientId,
            "AccountStatusChanged",
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["iban"] = evt.Iban,
                ["previousStatus"] = evt.PreviousStatus,
                ["newStatus"] = evt.NewStatus,
                ["reason"] = evt.Reason ?? string.Empty
            },
            amount: null,
            correlationId,
            cancellationToken);

    private Task HandleAccountHoldChangedAsync(
        AccountHoldChangedEvent evt,
        string? correlationId,
        CancellationToken cancellationToken) =>
        DispatchNotificationsAsync(
            evt.EventId,
            evt.ClientId,
            "AccountHoldChanged",
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["accountId"] = evt.AccountId.ToString("D"),
                ["action"] = evt.Action,
                ["amount"] = evt.Amount.ToString("F2", CultureInfo.InvariantCulture),
                ["currency"] = evt.Currency,
                ["reason"] = evt.Reason ?? string.Empty
            },
            amount: evt.Amount,
            correlationId,
            cancellationToken);

    private async Task HandlePaymentCompletedAsync(
        PaymentCompletedEvent evt,
        string? correlationId,
        CancellationToken cancellationToken)
    {
        var tokens = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["transactionId"] = evt.TransactionId.ToString("D"),
            ["toIban"] = evt.ToIban,
            ["amount"] = evt.Amount.ToString("F2", CultureInfo.InvariantCulture),
            ["feeAmount"] = evt.FeeAmount.ToString("F2", CultureInfo.InvariantCulture),
            ["currency"] = evt.Currency,
            ["description"] = evt.Description ?? string.Empty
        };

        await DispatchNotificationsAsync(
            evt.EventId,
            evt.FromClientId,
            "PaymentCompleted",
            tokens,
            evt.Amount,
            correlationId,
            cancellationToken);

        if (evt.ToClientId != evt.FromClientId)
        {
            await DispatchNotificationsAsync(
                evt.EventId,
                evt.ToClientId,
                "PaymentReceived",
                tokens,
                evt.Amount,
                correlationId,
                cancellationToken);
        }
    }

    private Task HandlePaymentFailedAsync(
        PaymentFailedEvent evt,
        string? correlationId,
        CancellationToken cancellationToken) =>
        DispatchNotificationsAsync(
            evt.EventId,
            evt.FromClientId,
            "PaymentFailed",
            new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["transactionId"] = evt.TransactionId.ToString("D"),
                ["toIban"] = evt.ToIban,
                ["amount"] = evt.Amount.ToString("F2", CultureInfo.InvariantCulture),
                ["currency"] = evt.Currency,
                ["failureCode"] = evt.FailureCode,
                ["failureReason"] = evt.FailureReason
            },
            evt.Amount,
            correlationId,
            cancellationToken);

    private async Task DispatchNotificationsAsync(
        Guid eventId,
        Guid clientId,
        string templateEventType,
        IReadOnlyDictionary<string, string> tokens,
        decimal? amount,
        string? correlationId,
        CancellationToken cancellationToken)
    {
        var templates = await dbContext.NotificationTemplates
            .AsNoTracking()
            .Where(t => t.EventType == templateEventType && t.IsActive)
            .ToListAsync(cancellationToken);

        if (templates.Count == 0)
        {
            return;
        }

        var now = dateTimeProvider.UtcNow;
        var preference = await EnsurePreferenceAsync(clientId, true, now, cancellationToken);

        foreach (var template in templates)
        {
            var alreadyLogged = await dbContext.NotificationLogs.AnyAsync(
                l => l.EventId == eventId && l.ClientId == clientId && l.Channel == template.Channel,
                cancellationToken);

            if (alreadyLogged)
            {
                LogIdempotentSkip(logger, eventId, clientId, template.Channel);
                continue;
            }

            var subject = TemplateRenderer.Render(template.SubjectTemplate, tokens);
            var body = TemplateRenderer.Render(template.BodyTemplate, tokens);

            NotificationLog logEntry;
            if (!preference.IsChannelEnabled(template.Channel))
            {
                logEntry = NotificationLog.CreateSkipped(
                    eventId,
                    clientId,
                    templateEventType,
                    template.Channel,
                    template.Id,
                    subject,
                    body,
                    "Channel disabled by client preference.",
                    now);
            }
            else if (amount.HasValue && amount.Value < preference.MinAmountThreshold)
            {
                logEntry = NotificationLog.CreateSkipped(
                    eventId,
                    clientId,
                    templateEventType,
                    template.Channel,
                    template.Id,
                    subject,
                    body,
                    "Amount below client notification threshold.",
                    now);
            }
            else
            {
                logEntry = NotificationLog.CreateSent(
                    eventId,
                    clientId,
                    templateEventType,
                    template.Channel,
                    template.Id,
                    subject,
                    body,
                    now);

                LogNotificationDispatched(
                    logger,
                    template.Channel,
                    clientId,
                    templateEventType,
                    eventId,
                    correlationId ?? string.Empty);
            }

            await dbContext.NotificationLogs.AddAsync(logEntry, cancellationToken);

            try
            {
                await dbContext.SaveChangesAsync(cancellationToken);
            }
            catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
            {
                dbContext.Entry(logEntry).State = EntityState.Detached;
                LogIdempotentSkip(logger, eventId, clientId, template.Channel);
            }
        }
    }

    private async Task<ClientNotificationPreference> EnsurePreferenceAsync(
        Guid clientId,
        bool isActive,
        DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        var preference = await dbContext.ClientNotificationPreferences
            .FirstOrDefaultAsync(p => p.ClientId == clientId, cancellationToken);

        if (preference is not null)
        {
            return preference;
        }

        preference = ClientNotificationPreference.CreateDefault(clientId, null, null, isActive, now);
        await dbContext.ClientNotificationPreferences.AddAsync(preference, cancellationToken);
        await SavePreferenceUpsertSafeAsync(cancellationToken);
        return (await dbContext.ClientNotificationPreferences
            .FirstOrDefaultAsync(p => p.ClientId == clientId, cancellationToken))!;
    }

    private async Task SavePreferenceUpsertSafeAsync(CancellationToken cancellationToken)
    {
        try
        {
            await dbContext.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (ex.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            foreach (var entry in dbContext.ChangeTracker.Entries<ClientNotificationPreference>()
                         .Where(e => e.State == EntityState.Added)
                         .ToList())
            {
                entry.State = EntityState.Detached;
            }
        }
    }

    private static TEvent Deserialize<TEvent>(string payloadJson)
    {
        var result = JsonSerializer.Deserialize<TEvent>(payloadJson, JsonOptions);
        return result ?? throw new JsonException($"Deserialized {typeof(TEvent).Name} was null.");
    }

    [LoggerMessage(EventId = 5001, Level = LogLevel.Information, Message = "Dispatched {Channel} notification to client {ClientId} for {EventType} ({EventId}) [CorrelationId={CorrelationId}]")]
    private static partial void LogNotificationDispatched(
        ILogger logger,
        NotificationChannel channel,
        Guid clientId,
        string eventType,
        Guid eventId,
        string correlationId);

    [LoggerMessage(EventId = 5002, Level = LogLevel.Debug, Message = "Idempotent skip for event {EventId}, client {ClientId}, channel {Channel}")]
    private static partial void LogIdempotentSkip(
        ILogger logger,
        Guid eventId,
        Guid clientId,
        NotificationChannel channel);

    [LoggerMessage(EventId = 5003, Level = LogLevel.Warning, Message = "Ignored unknown event type {EventType} on routing key {RoutingKey}")]
    private static partial void LogUnknownEvent(ILogger logger, string eventType, string routingKey);
}
