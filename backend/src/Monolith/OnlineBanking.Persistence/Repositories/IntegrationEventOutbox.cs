using System.Text.Json;
using OnlineBanking.Module.Transactions.Domain;
using OnlineBanking.Shared.Events;

namespace OnlineBanking.Persistence.Repositories;

internal sealed class IntegrationEventOutbox(OnlineBankingDbContext dbContext) : IIntegrationEventOutbox
{
    private static readonly JsonSerializerOptions SerializerOptions = new(JsonSerializerDefaults.Web);

    public Task EnqueueAsync(IIntegrationEvent integrationEvent, CancellationToken cancellationToken = default)
    {
        var payloadJson = JsonSerializer.Serialize(integrationEvent, integrationEvent.GetType(), SerializerOptions);
        var outboxMessage = OutboxMessage.Create(
            integrationEvent.EventId,
            integrationEvent.EventType,
            integrationEvent.RoutingKey,
            payloadJson,
            integrationEvent.CorrelationId,
            integrationEvent.OccurredAtUtc);

        return dbContext.OutboxMessages.AddAsync(outboxMessage, cancellationToken).AsTask();
    }
}
