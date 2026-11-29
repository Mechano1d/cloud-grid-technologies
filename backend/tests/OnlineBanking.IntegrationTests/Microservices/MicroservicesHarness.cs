extern alias AccountService;
extern alias ClientService;
extern alias NotificationService;
extern alias TransactionService;

using System.Globalization;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using OnlineBanking.Infrastructure.Auth;
using OnlineBanking.IntegrationTests.Infrastructure;
using OnlineBanking.Module.Clients.Domain;
using OnlineBanking.Shared.Contracts;
using OnlineBanking.Shared.Time;
using Testcontainers.PostgreSql;
using Testcontainers.RabbitMq;
using AccountProgram = AccountService::OnlineBanking.AccountService.AccountServiceProgram;
using ClientProgram = ClientService::OnlineBanking.ClientService.ClientServiceProgram;
using ClientsServiceDbContext = ClientService::OnlineBanking.ClientService.Data.ClientsDbContext;
using NotificationConsumer = NotificationService::OnlineBanking.NotificationService.Messaging.RabbitMqNotificationConsumer;
using NotificationProgram = NotificationService::OnlineBanking.NotificationService.NotificationServiceProgram;
using TransactionProgram = TransactionService::OnlineBanking.TransactionService.TransactionServiceProgram;

namespace OnlineBanking.IntegrationTests.Microservices;

public sealed class MicroservicesHarness : IAsyncLifetime
{
    public const string InternalApiKey = "integration-test-internal-api-key-2026";
    public static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder("postgres:17-alpine").Build();
    private readonly RabbitMqContainer _rabbitMq = new RabbitMqBuilder("rabbitmq:4-management-alpine")
        .WithUsername("rabbitmq")
        .WithPassword("rabbitmq")
        .Build();

    private long _taxIdSequence = 6_000_000_000;

    public ClientServiceFactory ClientService { get; private set; } = null!;
    public AccountServiceFactory AccountService { get; private set; } = null!;
    public TransactionServiceFactory TransactionService { get; private set; } = null!;
    public NotificationServiceFactory NotificationService { get; private set; } = null!;
    public RabbitMqTestSettings RabbitMqSettings { get; private set; } = null!;
    public string PostgresConnectionString { get; private set; } = string.Empty;

    public string NextTaxId() =>
        Interlocked.Increment(ref _taxIdSequence).ToString(CultureInfo.InvariantCulture);

    public async Task InitializeAsync()
    {
        try
        {
            await Task.WhenAll(_postgres.StartAsync(), _rabbitMq.StartAsync());

            PostgresConnectionString = _postgres.GetConnectionString();
            await CreateDatabasesAsync(PostgresConnectionString, "clients_db", "accounts_db", "transactions_db", "notifications_db");

            var amqpUri = new Uri(_rabbitMq.GetConnectionString());
            RabbitMqSettings = new RabbitMqTestSettings(amqpUri.Host, amqpUri.Port, "rabbitmq", "rabbitmq");

            ClientService = new ClientServiceFactory(WithDatabase(PostgresConnectionString, "clients_db"), RabbitMqSettings);
            using var _ = ClientService.CreateClient();

            AccountService = new AccountServiceFactory(
                WithDatabase(PostgresConnectionString, "accounts_db"),
                RabbitMqSettings,
                () => ClientService.Server.CreateHandler());
            using var __ = AccountService.CreateClient();

            TransactionService = new TransactionServiceFactory(
                WithDatabase(PostgresConnectionString, "transactions_db"),
                RabbitMqSettings,
                () => ClientService.Server.CreateHandler(),
                () => AccountService.Server.CreateHandler());
            using var ___ = TransactionService.CreateClient();

            NotificationService = new NotificationServiceFactory(
                WithDatabase(PostgresConnectionString, "notifications_db"),
                RabbitMqSettings,
                () => ClientService.Server.CreateHandler());
            using var ____ = NotificationService.CreateClient();

            var consumer = NotificationService.Services.GetRequiredService<NotificationConsumer>();
            var deadline = DateTimeOffset.UtcNow.AddSeconds(20);
            while (!consumer.IsConnected && DateTimeOffset.UtcNow < deadline)
            {
                await Task.Delay(100);
            }

            Assert.True(consumer.IsConnected);
        }
        catch
        {
            await DisposeAsync();
            throw;
        }
    }

    public async Task DisposeAsync()
    {
        if (NotificationService is not null)
        {
            await NotificationService.DisposeAsync();
        }

        if (TransactionService is not null)
        {
            await TransactionService.DisposeAsync();
        }

        if (AccountService is not null)
        {
            await AccountService.DisposeAsync();
        }

        if (ClientService is not null)
        {
            await ClientService.DisposeAsync();
        }

        await Task.WhenAll(_postgres.DisposeAsync().AsTask(), _rabbitMq.DisposeAsync().AsTask());
    }

    public static HttpClient CreateAuthorizedClient(WebApplicationFactory<ClientProgram> factory, string accessToken) =>
        AttachBearer(factory.CreateClient(), accessToken);

    public static HttpClient CreateAuthorizedClient(WebApplicationFactory<AccountProgram> factory, string accessToken) =>
        AttachBearer(factory.CreateClient(), accessToken);

    public static HttpClient CreateAuthorizedClient(WebApplicationFactory<TransactionProgram> factory, string accessToken) =>
        AttachBearer(factory.CreateClient(), accessToken);

    public static HttpClient CreateAuthorizedClient(WebApplicationFactory<NotificationProgram> factory, string accessToken) =>
        AttachBearer(factory.CreateClient(), accessToken);

    public async Task<AuthPayload> RegisterClientAsync(string uniqueTag)
    {
        using var client = ClientService.CreateClient();
        var response = await client.PostAsJsonAsync(
            new Uri("/api/v1/auth/register", UriKind.Relative),
            new
            {
                fullName = $"MS User {uniqueTag}",
                email = $"ms-user-{uniqueTag}@example.com",
                phone = "+380671234567",
                birthDate = "1998-05-15",
                taxId = NextTaxId(),
                password = "Password#2026!"
            });
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<AuthPayload>(JsonOptions))!;
    }

    public async Task<AuthPayload> CreateAdminAsync(string uniqueTag)
    {
        var email = $"ms-admin-{uniqueTag}@example.com";
        const string password = "AdminPass#2026!";

        await using (var scope = ClientService.Services.CreateAsyncScope())
        {
            var dbContext = scope.ServiceProvider.GetRequiredService<ClientsServiceDbContext>();
            var passwordHasher = scope.ServiceProvider.GetRequiredService<IPasswordHasherService>();
            var dateTimeProvider = scope.ServiceProvider.GetRequiredService<IDateTimeProvider>();

            var admin = Client.Create(
                $"MS Admin {uniqueTag}",
                email,
                "+380670000001",
                new DateOnly(1990, 1, 1),
                NextTaxId(),
                passwordHasher.Hash(password),
                dateTimeProvider.UtcNow,
                ClientRole.Admin).Value;

            await dbContext.Clients.AddAsync(admin);
            await dbContext.SaveChangesAsync();
        }

        using var client = ClientService.CreateClient();
        var response = await client.PostAsJsonAsync(
            new Uri("/api/v1/auth/login", UriKind.Relative),
            new { email, password });
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<AuthPayload>(JsonOptions))!;
    }

    private static HttpClient AttachBearer(HttpClient client, string accessToken)
    {
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        return client;
    }

    public static string WithDatabase(string baseConnectionString, string databaseName)
    {
        var builder = new NpgsqlConnectionStringBuilder(baseConnectionString)
        {
            Database = databaseName
        };
        return builder.ConnectionString;
    }

    public static async Task CreateDatabasesAsync(string baseConnectionString, params string[] databaseNames)
    {
        await using var connection = new NpgsqlConnection(baseConnectionString);
        await connection.OpenAsync();
        foreach (var dbName in databaseNames)
        {
            await using var cmd = connection.CreateCommand();
            cmd.CommandText = $"CREATE DATABASE \"{dbName}\";";
            await cmd.ExecuteNonQueryAsync();
        }
    }

    internal static void ApplySharedSettings(
        IWebHostBuilder builder,
        string connectionString,
        RabbitMqTestSettings rabbit)
    {
        builder.UseEnvironment("Production");
        builder.UseSetting("ConnectionStrings:Default", connectionString);
        builder.UseSetting("Jwt:Issuer", "OnlineBanking.Api");
        builder.UseSetting("Jwt:Audience", "OnlineBanking.Web");
        builder.UseSetting("Jwt:SecretKey", "integration-test-jwt-secret-key-min-32-chars");
        builder.UseSetting("Jwt:ExpirationMinutes", "60");
        builder.UseSetting("Database:ApplyMigrationsOnStartup", "true");
        builder.UseSetting("Database:SeedOnStartup", "false");
        builder.UseSetting("InternalAuth:ApiKey", InternalApiKey);
        builder.UseSetting("RabbitMq:Enabled", "true");
        builder.UseSetting("RabbitMq:Host", rabbit.Host);
        builder.UseSetting("RabbitMq:Port", rabbit.Port.ToString(CultureInfo.InvariantCulture));
        builder.UseSetting("RabbitMq:UserName", rabbit.UserName);
        builder.UseSetting("RabbitMq:Password", rabbit.Password);
        builder.UseSetting("RabbitMq:OutboxPollIntervalSeconds", "1");
    }

    public sealed record RabbitMqTestSettings(string Host, int Port, string UserName, string Password);

    public sealed class ClientServiceFactory(string connectionString, RabbitMqTestSettings rabbit)
        : WebApplicationFactory<ClientProgram>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder) =>
            ApplySharedSettings(builder, connectionString, rabbit);
    }

    public sealed class AccountServiceFactory(
        string connectionString,
        RabbitMqTestSettings rabbit,
        Func<HttpMessageHandler> clientHandlerFactory)
        : WebApplicationFactory<AccountProgram>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            ApplySharedSettings(builder, connectionString, rabbit);
            builder.UseSetting("Services:ClientService:BaseUrl", "http://client-service:8080");
            builder.ConfigureTestServices(services =>
            {
                services.AddHttpClient(nameof(IClientsApi))
                    .ConfigurePrimaryHttpMessageHandler(clientHandlerFactory);
            });
        }
    }

    public sealed class TransactionServiceFactory(
        string connectionString,
        RabbitMqTestSettings rabbit,
        Func<HttpMessageHandler> clientHandlerFactory,
        Func<HttpMessageHandler> accountHandlerFactory)
        : WebApplicationFactory<TransactionProgram>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            ApplySharedSettings(builder, connectionString, rabbit);
            builder.UseSetting("Services:ClientService:BaseUrl", "http://client-service:8080");
            builder.UseSetting("Services:AccountService:BaseUrl", "http://account-service:8080");
            builder.ConfigureTestServices(services =>
            {
                services.AddHttpClient(nameof(IClientsApi))
                    .ConfigurePrimaryHttpMessageHandler(clientHandlerFactory);
                services.AddHttpClient(nameof(IAccountsApi))
                    .ConfigurePrimaryHttpMessageHandler(accountHandlerFactory);
            });
        }
    }

    public sealed class NotificationServiceFactory(
        string connectionString,
        RabbitMqTestSettings rabbit,
        Func<HttpMessageHandler> clientHandlerFactory)
        : WebApplicationFactory<NotificationProgram>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            ApplySharedSettings(builder, connectionString, rabbit);
            builder.UseSetting("Services:ClientService:BaseUrl", "http://client-service:8080");
            builder.ConfigureTestServices(services =>
            {
                services.AddHttpClient(nameof(IClientsApi))
                    .ConfigurePrimaryHttpMessageHandler(clientHandlerFactory);
            });
        }
    }
}

[CollectionDefinition(Name)]
public sealed class MicroservicesSuite : ICollectionFixture<MicroservicesHarness>
{
    public const string Name = "Microservices";
}
