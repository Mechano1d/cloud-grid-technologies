using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using OnlineBanking.Shared.Events;

namespace OnlineBanking.ServiceChassis.Persistence;

public sealed class EfServiceOutbox<TDbContext>(TDbContext dbContext) : IIntegrationEventOutbox
    where TDbContext : DbContext, IOutboxDbContext
{
    private static readonly JsonSerializerOptions SerializerOptions = new(JsonSerializerDefaults.Web);

    public Task EnqueueAsync(IIntegrationEvent integrationEvent, CancellationToken cancellationToken = default)
    {
        var payloadJson = JsonSerializer.Serialize(integrationEvent, integrationEvent.GetType(), SerializerOptions);
        var outboxMessage = ServiceOutboxMessage.Create(
            integrationEvent.EventId,
            integrationEvent.EventType,
            integrationEvent.RoutingKey,
            payloadJson,
            integrationEvent.CorrelationId,
            integrationEvent.OccurredAtUtc);

        return dbContext.OutboxMessages.AddAsync(outboxMessage, cancellationToken).AsTask();
    }
}
