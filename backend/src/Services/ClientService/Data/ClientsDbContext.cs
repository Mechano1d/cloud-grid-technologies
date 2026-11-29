using Microsoft.EntityFrameworkCore;
using OnlineBanking.Module.Clients.Domain;
using OnlineBanking.ServiceChassis.Persistence;
using OnlineBanking.Shared.Events;

namespace OnlineBanking.ClientService.Data;

public sealed class ClientsDbContext(DbContextOptions<ClientsDbContext> options)
    : DbContext(options), IOutboxDbContext
{
    public const string SchemaName = "clients";

    public string OutboxSchema => SchemaName;

    public DbSet<Client> Clients => Set<Client>();
    public DbSet<ClientKycDocument> ClientKycDocuments => Set<ClientKycDocument>();
    public DbSet<ClientStatusHistory> ClientStatusHistory => Set<ClientStatusHistory>();
    public DbSet<ClientSession> ClientSessions => Set<ClientSession>();
    public DbSet<ServiceOutboxMessage> OutboxMessages => Set<ServiceOutboxMessage>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(ClientsDbContext).Assembly);
        modelBuilder.ApplyConfiguration(new ServiceOutboxConfiguration(SchemaName));
    }
}
