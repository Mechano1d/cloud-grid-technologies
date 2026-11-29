using System.Net;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Http.Resilience;
using OnlineBanking.ServiceChassis.InternalAuth;
using Polly;
using Polly.Timeout;

namespace OnlineBanking.ServiceChassis.Http;

public static class ServiceHttpClientExtensions
{
    public static IHttpClientBuilder AddInternalServiceClient<TClient, TImplementation>(
        this IServiceCollection services,
        IConfiguration configuration,
        string serviceKey,
        bool allowUnsafeMethodRetries = false)
        where TClient : class
        where TImplementation : class, TClient
    {
        services.TryAddTransient<InternalServiceAuthHandler>();

        var rawBaseUrl = configuration[$"Services:{serviceKey}:BaseUrl"];
        var baseUrl = string.IsNullOrWhiteSpace(rawBaseUrl)
            ? $"http://{ToKebabCase(serviceKey)}:8080"
            : rawBaseUrl.Trim();

        if (!Uri.TryCreate(baseUrl, UriKind.Absolute, out var baseUri))
        {
            throw new InvalidOperationException($"Services:{serviceKey}:BaseUrl ('{baseUrl}') must be a valid absolute URI.");
        }

        var builder = services.AddHttpClient<TClient, TImplementation>(client =>
            {
                client.BaseAddress = baseUri;
                client.Timeout = TimeSpan.FromSeconds(15);
            })
            .AddHttpMessageHandler<InternalServiceAuthHandler>();

        builder.AddStandardResilienceHandler(options =>
        {
            options.AttemptTimeout.Timeout = TimeSpan.FromSeconds(3);
            options.TotalRequestTimeout.Timeout = TimeSpan.FromSeconds(10);
            options.Retry.MaxRetryAttempts = 2;
            options.Retry.Delay = TimeSpan.FromMilliseconds(200);
            options.Retry.BackoffType = DelayBackoffType.Exponential;
            options.Retry.UseJitter = true;
            options.CircuitBreaker.SamplingDuration = TimeSpan.FromSeconds(30);
            options.CircuitBreaker.FailureRatio = 0.5;
            options.CircuitBreaker.MinimumThroughput = 5;
            options.CircuitBreaker.BreakDuration = TimeSpan.FromSeconds(15);

            if (allowUnsafeMethodRetries)
            {
                options.Retry.ShouldHandle = args =>
                {
                    if (args.Outcome.Exception is HttpRequestException or TimeoutRejectedException)
                    {
                        return ValueTask.FromResult(true);
                    }

                    if (args.Outcome.Result is not { } response)
                    {
                        return ValueTask.FromResult(false);
                    }

                    var status = (int)response.StatusCode;
                    return ValueTask.FromResult(
                        status >= 500 ||
                        response.StatusCode == HttpStatusCode.RequestTimeout ||
                        response.StatusCode == HttpStatusCode.TooManyRequests);
                };
            }
            else
            {
                options.Retry.DisableForUnsafeHttpMethods();
            }
        });

        return builder;
    }

    private static string ToKebabCase(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return value;
        }

        var chars = new List<char>(value.Length + 4);
        for (var i = 0; i < value.Length; i++)
        {
            var c = value[i];
            if (char.IsUpper(c) && i > 0)
            {
                chars.Add('-');
            }

            chars.Add(char.ToLowerInvariant(c));
        }

        return new string(chars.ToArray());
    }
}
