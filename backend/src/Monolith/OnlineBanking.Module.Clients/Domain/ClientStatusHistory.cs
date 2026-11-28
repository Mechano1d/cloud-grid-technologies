namespace OnlineBanking.Module.Clients.Domain;

public sealed class ClientStatusHistory
{
    private ClientStatusHistory()
    {
    }

    private ClientStatusHistory(
        Guid id,
        Guid clientId,
        ClientStatus previousStatus,
        ClientStatus newStatus,
        string? reason,
        Guid changedByClientId,
        DateTimeOffset changedAtUtc)
    {
        Id = id;
        ClientId = clientId;
        PreviousStatus = previousStatus;
        NewStatus = newStatus;
        Reason = reason;
        ChangedByClientId = changedByClientId;
        ChangedAtUtc = changedAtUtc;
    }

    public Guid Id { get; private set; }
    public Guid ClientId { get; private set; }
    public ClientStatus PreviousStatus { get; private set; }
    public ClientStatus NewStatus { get; private set; }
    public string? Reason { get; private set; }
    public Guid ChangedByClientId { get; private set; }
    public DateTimeOffset ChangedAtUtc { get; private set; }

    public static ClientStatusHistory Record(
        Guid clientId,
        ClientStatus previousStatus,
        ClientStatus newStatus,
        string? reason,
        Guid changedByClientId,
        DateTimeOffset changedAtUtc,
        Guid? id = null) =>
        new(
            id ?? Guid.NewGuid(),
            clientId,
            previousStatus,
            newStatus,
            string.IsNullOrWhiteSpace(reason) ? null : reason.Trim(),
            changedByClientId,
            changedAtUtc);
}
