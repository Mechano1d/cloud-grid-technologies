using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.EntityFrameworkCore;
using Microsoft.OpenApi;
using OnlineBanking.Api.Messaging;
using OnlineBanking.Infrastructure;
using OnlineBanking.Infrastructure.Auth;
using OnlineBanking.Infrastructure.Http;
using OnlineBanking.Infrastructure.Observability;
using OnlineBanking.Module.Accounts;
using OnlineBanking.Module.Clients;
using OnlineBanking.Module.Notifications;
using OnlineBanking.Module.Transactions;
using OnlineBanking.Persistence;
using OnlineBanking.Persistence.Seeding;
using OnlineBanking.Shared.Time;
using Scalar.AspNetCore;

if (args.Contains("--healthcheck", StringComparer.OrdinalIgnoreCase))
{
    var rawPort = Environment.GetEnvironmentVariable("PORT")
        ?? Environment.GetEnvironmentVariable("ASPNETCORE_HTTP_PORTS")?.Split(';').FirstOrDefault();
    var port = int.TryParse(rawPort?.Trim(), out var parsedPort) ? parsedPort : 8080;

    using var httpClient = new HttpClient { Timeout = TimeSpan.FromSeconds(3) };
    try
    {
        var response = await httpClient.GetAsync(new Uri($"http://127.0.0.1:{port}/health"));
        return response.IsSuccessStatusCode ? 0 : 1;
    }
    catch (HttpRequestException)
    {
        return 1;
    }
    catch (TaskCanceledException)
    {
        return 1;
    }
}

var builder = WebApplication.CreateBuilder(args);

builder.AddBankingObservability("online-banking-monolith");
builder.Services.AddInfrastructure(builder.Configuration);
builder.Services.AddPersistence(builder.Configuration);
builder.Services.AddClientsModule();
builder.Services.AddAccountsModule();
builder.Services.AddTransactionsModule();
builder.Services.AddNotificationsModule();
builder.Services.AddScoped<OutboxBatchProcessor>();
builder.Services.AddHostedService<OutboxPublisherBackgroundService>();

builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    options.KnownIPNetworks.Clear();
    options.KnownProxies.Clear();
});

if (builder.Environment.IsProduction() && builder.Configuration.GetValue<bool>("RabbitMq:Enabled"))
{
    var rabbitUser = builder.Configuration["RabbitMq:UserName"];
    var rabbitPass = builder.Configuration["RabbitMq:Password"];
    if (string.Equals(rabbitUser, "guest", StringComparison.OrdinalIgnoreCase) &&
        string.Equals(rabbitPass, "guest", StringComparison.Ordinal))
    {
        throw new InvalidOperationException("Default RabbitMQ guest credentials cannot be used in Production.");
    }
}

builder.Services
    .AddControllers()
    .AddApplicationPart(typeof(ClientsModule).Assembly)
    .AddApplicationPart(typeof(AccountsModule).Assembly)
    .AddApplicationPart(typeof(TransactionsModule).Assembly)
    .AddApplicationPart(typeof(NotificationsModule).Assembly)
    .AddJsonOptions(options =>
    {
        options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter(allowIntegerValues: false));
    });

builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<GlobalExceptionHandler>();
builder.Services.AddOpenApi(options =>
{
    options.AddDocumentTransformer((document, _, _) =>
    {
        document.Info.Title = "Online Banking System — Lab 2 Monolith API";
        document.Info.Version = "2.0.0";

        document.Components ??= new OpenApiComponents();
        document.Components.SecuritySchemes ??= new Dictionary<string, IOpenApiSecurityScheme>();
        document.Components.SecuritySchemes["bearerAuth"] = new OpenApiSecurityScheme
        {
            Type = SecuritySchemeType.Http,
            Scheme = "bearer",
            BearerFormat = "JWT",
            In = ParameterLocation.Header,
            Description = "JWT Bearer token"
        };

        return Task.CompletedTask;
    });

    options.AddOperationTransformer((operation, context, _) =>
    {
        var metadata = context.Description.ActionDescriptor.EndpointMetadata;
        var requiresAuth = metadata.OfType<IAuthorizeData>().Any() && !metadata.OfType<IAllowAnonymous>().Any();
        if (requiresAuth)
        {
            operation.Security ??= [];
            operation.Security.Add(new OpenApiSecurityRequirement
            {
                [new OpenApiSecuritySchemeReference("bearerAuth", context.Document)] = []
            });
        }

        return Task.CompletedTask;
    });
});

var allowedOrigins = (builder.Configuration["Cors:AllowedOrigins"] ?? string.Empty)
    .Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

builder.Services.AddCors(options =>
{
    options.AddPolicy("Frontend", policy =>
    {
        if (allowedOrigins.Length > 0)
        {
            policy.WithOrigins(allowedOrigins)
                .AllowAnyHeader()
                .AllowAnyMethod();
        }
        else if (builder.Environment.IsDevelopment())
        {
            policy.AllowAnyOrigin()
                .AllowAnyHeader()
                .AllowAnyMethod();
        }
    });
});

var app = builder.Build();

var applyMigrations = app.Configuration.GetValue<bool>("Database:ApplyMigrationsOnStartup");
var seedDevData = app.Environment.IsDevelopment() && app.Configuration.GetValue<bool>("Database:SeedOnStartup");
var adminBootstrap = app.Configuration.GetSection(AdminBootstrapOptions.SectionName).Get<AdminBootstrapOptions>();
var hasAdminBootstrap = adminBootstrap is not null &&
    !string.IsNullOrWhiteSpace(adminBootstrap.Email) &&
    !string.IsNullOrWhiteSpace(adminBootstrap.Password);

if (applyMigrations || hasAdminBootstrap || seedDevData)
{
    await using var scope = app.Services.CreateAsyncScope();
    var dbContext = scope.ServiceProvider.GetRequiredService<OnlineBankingDbContext>();
    var dateTimeProvider = scope.ServiceProvider.GetRequiredService<IDateTimeProvider>();

    if (applyMigrations)
    {
        await dbContext.Database.MigrateAsync();
        await SystemReferenceDataSeeder.SeedAsync(dbContext, dateTimeProvider);
    }

    var passwordHasher = scope.ServiceProvider.GetRequiredService<IPasswordHasherService>();

    if (hasAdminBootstrap)
    {
        await AdminBootstrapper.BootstrapAsync(dbContext, adminBootstrap!, passwordHasher.Hash, dateTimeProvider);
    }

    if (seedDevData)
    {
        await DevDataSeeder.SeedAsync(dbContext, passwordHasher.Hash, dateTimeProvider);
    }
}

app.UseForwardedHeaders();
app.UseMiddleware<CorrelationIdMiddleware>();
app.UseExceptionHandler();
app.UseStatusCodePages();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
    app.MapScalarApiReference();
}

app.UseCors("Frontend");
app.UseAuthentication();
app.UseAuthorization();
app.MapControllers();
app.MapBankingMetrics();

app.Run();
return 0;

public partial class Program;
