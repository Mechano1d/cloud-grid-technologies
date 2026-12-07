using System.Reflection;
using System.Text;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.OpenApi;
using OnlineBanking.Infrastructure;
using OnlineBanking.Infrastructure.Http;
using OnlineBanking.Infrastructure.Messaging;
using OnlineBanking.Infrastructure.Observability;
using OnlineBanking.ServiceChassis.Http;
using OnlineBanking.ServiceChassis.InternalAuth;
using OnlineBanking.ServiceChassis.Persistence;
using OnlineBanking.Shared.Time;
using Scalar.AspNetCore;

namespace OnlineBanking.ServiceChassis.Hosting;

public static class ServiceWebDefaults
{
    public static async Task<int?> RunHealthCheckCliAsync(string[] args, int defaultPort = 8080)
    {
        if (!args.Contains("--healthcheck", StringComparer.OrdinalIgnoreCase))
        {
            return null;
        }

        var rawPort = Environment.GetEnvironmentVariable("PORT")
            ?? Environment.GetEnvironmentVariable("ASPNETCORE_HTTP_PORTS")?.Split(';').FirstOrDefault();
        var port = int.TryParse(rawPort?.Trim(), out var parsedPort) ? parsedPort : defaultPort;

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

    public static WebApplicationBuilder AddServiceWebDefaults(
        this WebApplicationBuilder builder,
        string serviceName,
        string apiTitle,
        string apiVersion,
        params Assembly[] controllerAssemblies)
    {
        builder.AddBankingObservability(serviceName);
        builder.Services.AddInfrastructure(builder.Configuration);
        builder.Services.Configure<InternalAuthOptions>(builder.Configuration.GetSection(InternalAuthOptions.SectionName));

        if (!builder.Environment.IsDevelopment())
        {
            var internalApiKey = builder.Configuration["InternalAuth:ApiKey"] ?? string.Empty;
            if (string.IsNullOrWhiteSpace(internalApiKey) || Encoding.UTF8.GetByteCount(internalApiKey.Trim()) < 16)
            {
                throw new InvalidOperationException(
                    "InternalAuth:ApiKey must be configured and at least 16 UTF-8 bytes long outside Development.");
            }

            if (builder.Configuration.GetValue<bool>("RabbitMq:Enabled"))
            {
                var rabbitUser = builder.Configuration["RabbitMq:UserName"];
                var rabbitPass = builder.Configuration["RabbitMq:Password"];
                if (string.Equals(rabbitUser, "guest", StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(rabbitPass, "guest", StringComparison.Ordinal))
                {
                    throw new InvalidOperationException("Default RabbitMQ guest credentials cannot be used outside Development.");
                }
            }
        }

        builder.Services.Configure<ForwardedHeadersOptions>(options =>
        {
            options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
            options.KnownIPNetworks.Clear();
            options.KnownProxies.Clear();
        });

        var mvcBuilder = builder.Services.AddControllers();
        foreach (var assembly in controllerAssemblies)
        {
            mvcBuilder.AddApplicationPart(assembly);
        }

        mvcBuilder.AddJsonOptions(options =>
        {
            options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter(allowIntegerValues: false));
        });

        builder.Services.AddProblemDetails();
        builder.Services.AddExceptionHandler<DownstreamServiceExceptionHandler>();
        builder.Services.AddExceptionHandler<GlobalExceptionHandler>();

        builder.Services.AddOpenApi(options =>
        {
            options.AddDocumentTransformer((document, _, _) =>
            {
                document.Info.Title = apiTitle;
                document.Info.Version = apiVersion;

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

        return builder;
    }

    public static WebApplication UseServiceWebDefaults(this WebApplication app)
    {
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
        app.UseMiddleware<InternalApiKeyMiddleware>();
        app.UseAuthentication();
        app.UseAuthorization();
        app.MapControllers();
        app.MapBankingMetrics();

        return app;
    }

    public static IEndpointConventionBuilder MapServiceHealthEndpoint(
        this WebApplication app,
        string serviceName,
        Func<IServiceProvider, bool>? isRabbitConsumerHealthy = null)
    {
        app.MapGet("/health/live", (IDateTimeProvider dateTimeProvider) =>
            Results.Ok(new
            {
                status = "Healthy",
                service = serviceName,
                timestampUtc = dateTimeProvider.UtcNow
            })).AllowAnonymous();

        var readinessHandler = async (
            IServiceDatabaseHealthChecker databaseHealthChecker,
            IRabbitMqHealthChecker rabbitMqHealthChecker,
            Microsoft.Extensions.Options.IOptions<RabbitMqOptions> rabbitMqOptions,
            IDateTimeProvider dateTimeProvider,
            IServiceProvider serviceProvider,
            CancellationToken cancellationToken) =>
        {
            async Task<bool> CheckDatabaseAsync()
            {
                using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                timeoutCts.CancelAfter(TimeSpan.FromSeconds(2));
                try
                {
                    return await databaseHealthChecker.CanConnectAsync(timeoutCts.Token);
                }
                catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
                {
                    return false;
                }
            }

            var dbTask = CheckDatabaseAsync();
            var rabbitTask = rabbitMqHealthChecker.CheckAsync(cancellationToken);
            await Task.WhenAll(dbTask, rabbitTask);

            var dbHealthy = dbTask.Result;
            var rabbitResult = rabbitTask.Result;
            var rabbitEnabled = rabbitMqOptions.Value.Enabled;
            var consumerHealthy = !rabbitEnabled || isRabbitConsumerHealthy is null || isRabbitConsumerHealthy(serviceProvider);
            var overallHealthy = dbHealthy && rabbitResult.IsHealthy && consumerHealthy;
            var rabbitStatus = !rabbitEnabled
                ? rabbitResult.Status
                : (rabbitResult.IsHealthy && consumerHealthy ? "Healthy" : "Unhealthy");

            var payload = new
            {
                status = overallHealthy ? "Healthy" : "Unhealthy",
                service = serviceName,
                timestampUtc = dateTimeProvider.UtcNow,
                checks = new
                {
                    database = dbHealthy ? "Healthy" : "Unhealthy",
                    rabbitmq = rabbitStatus
                }
            };

            return overallHealthy
                ? Results.Ok(payload)
                : Results.Json(payload, statusCode: StatusCodes.Status503ServiceUnavailable);
        };

        app.MapGet("/health/ready", readinessHandler).AllowAnonymous();
        return app.MapGet("/health", readinessHandler).AllowAnonymous();
    }
}
