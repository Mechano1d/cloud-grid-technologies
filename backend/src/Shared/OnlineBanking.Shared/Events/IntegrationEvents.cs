namespace OnlineBanking.Shared.Events;

public static class EventTypes
{
    public const string PaymentCompleted = "PaymentCompleted";
    public const string PaymentReceived = "PaymentReceived";
    public const string PaymentFailed = "PaymentFailed";
    public const string ClientRegistered = "ClientRegistered";
    public const string ClientStatusChanged = "ClientStatusChanged";
    public const string ClientKycReviewed = "ClientKycReviewed";
    public const string AccountStatusChanged = "AccountStatusChanged";
    public const string AccountHoldChanged = "AccountHoldChanged";
}

public static class EventRoutingKeys
{
    public const string PaymentCompleted = "payment.completed";
    public const string PaymentFailed = "payment.failed";
    public const string ClientRegistered = "client.registered";
    public const string ClientStatusChanged = "client.status_changed";
    public const string ClientKycReviewed = "client.kyc_reviewed";
    public const string AccountStatusChanged = "account.status_changed";
    public const string AccountHoldChanged = "account.hold_changed";
}

public interface IIntegrationEvent
{
    Guid EventId { get; }
    DateTimeOffset OccurredAtUtc { get; }
    string EventType { get; }
    string RoutingKey { get; }
    string? CorrelationId { get; }
}

public interface IIntegrationEventOutbox
{
    Task EnqueueAsync(IIntegrationEvent integrationEvent, CancellationToken cancellationToken = default);
}

public interface ICorrelationContext
{
    string CorrelationId { get; }
}

public sealed record PaymentCompletedEvent(
    Guid EventId,
    DateTimeOffset OccurredAtUtc,
    string? CorrelationId,
    Guid TransactionId,
    Guid FromAccountId,
    Guid ToAccountId,
    Guid FromClientId,
    Guid ToClientId,
    string ToIban,
    decimal Amount,
    decimal FeeAmount,
    string Currency,
    string? Description) : IIntegrationEvent
{
    public string EventType => EventTypes.PaymentCompleted;
    public string RoutingKey => EventRoutingKeys.PaymentCompleted;
}

public sealed record PaymentFailedEvent(
    Guid EventId,
    DateTimeOffset OccurredAtUtc,
    string? CorrelationId,
    Guid TransactionId,
    Guid FromAccountId,
    Guid ToAccountId,
    Guid FromClientId,
    string ToIban,
    decimal Amount,
    string Currency,
    string FailureCode,
    string FailureReason) : IIntegrationEvent
{
    public string EventType => EventTypes.PaymentFailed;
    public string RoutingKey => EventRoutingKeys.PaymentFailed;
}

public sealed record ClientRegisteredEvent(
    Guid EventId,
    DateTimeOffset OccurredAtUtc,
    string? CorrelationId,
    Guid ClientId,
    string FullName,
    string Email,
    string Phone,
    string Status,
    string KycStatus) : IIntegrationEvent
{
    public string EventType => EventTypes.ClientRegistered;
    public string RoutingKey => EventRoutingKeys.ClientRegistered;
}

public sealed record ClientStatusChangedEvent(
    Guid EventId,
    DateTimeOffset OccurredAtUtc,
    string? CorrelationId,
    Guid ClientId,
    string PreviousStatus,
    string NewStatus,
    string? Reason,
    Guid ChangedByClientId) : IIntegrationEvent
{
    public string EventType => EventTypes.ClientStatusChanged;
    public string RoutingKey => EventRoutingKeys.ClientStatusChanged;
}

public sealed record ClientKycReviewedEvent(
    Guid EventId,
    DateTimeOffset OccurredAtUtc,
    string? CorrelationId,
    Guid ClientId,
    Guid DocumentId,
    string KycStatus,
    string? ReviewNote) : IIntegrationEvent
{
    public string EventType => EventTypes.ClientKycReviewed;
    public string RoutingKey => EventRoutingKeys.ClientKycReviewed;
}

public sealed record AccountStatusChangedEvent(
    Guid EventId,
    DateTimeOffset OccurredAtUtc,
    string? CorrelationId,
    Guid AccountId,
    Guid ClientId,
    string Iban,
    string PreviousStatus,
    string NewStatus,
    string? Reason) : IIntegrationEvent
{
    public string EventType => EventTypes.AccountStatusChanged;
    public string RoutingKey => EventRoutingKeys.AccountStatusChanged;
}

public sealed record AccountHoldChangedEvent(
    Guid EventId,
    DateTimeOffset OccurredAtUtc,
    string? CorrelationId,
    Guid HoldId,
    Guid AccountId,
    Guid ClientId,
    string Action,
    decimal Amount,
    string Currency,
    string? Reason) : IIntegrationEvent
{
    public string EventType => EventTypes.AccountHoldChanged;
    public string RoutingKey => EventRoutingKeys.AccountHoldChanged;
}
