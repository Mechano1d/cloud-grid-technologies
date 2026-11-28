using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace OnlineBanking.ServiceChassis.InternalAuth;

public sealed partial class InternalApiKeyMiddleware(
    RequestDelegate next,
    IOptions<InternalAuthOptions> options,
    ILogger<InternalApiKeyMiddleware> logger)
{
    public async Task InvokeAsync(HttpContext context)
    {
        if (!context.Request.Path.StartsWithSegments("/internal", StringComparison.OrdinalIgnoreCase))
        {
            await next(context);
            return;
        }

        var cfg = options.Value;
        var headerName = string.IsNullOrWhiteSpace(cfg.HeaderName)
            ? InternalAuthOptions.DefaultHeaderName
            : cfg.HeaderName.Trim();

        var providedKey = context.Request.Headers[headerName].FirstOrDefault();
        if (!IsValidKey(cfg.ApiKey, providedKey))
        {
            LogUnauthorizedInternalRequest(
                logger,
                context.Request.Method,
                context.Request.Path.Value ?? "/internal",
                Activity.Current?.Id ?? context.TraceIdentifier);
            await WriteUnauthorizedAsync(context);
            return;
        }

        await next(context);
    }

    public static bool IsValidKey(string? expectedKey, string? providedKey)
    {
        if (string.IsNullOrWhiteSpace(expectedKey) || string.IsNullOrWhiteSpace(providedKey))
        {
            return false;
        }

        // Hash both inputs so FixedTimeEquals compares fixed-length digests without leaking key length.
        var expectedHash = SHA256.HashData(Encoding.UTF8.GetBytes(expectedKey.Trim()));
        var providedHash = SHA256.HashData(Encoding.UTF8.GetBytes(providedKey.Trim()));
        return CryptographicOperations.FixedTimeEquals(expectedHash, providedHash);
    }

    private static async Task WriteUnauthorizedAsync(HttpContext context)
    {
        var problemDetails = new ProblemDetails
        {
            Type = "https://httpstatuses.com/401",
            Title = "Unauthorized",
            Status = StatusCodes.Status401Unauthorized,
            Detail = "A valid internal API key is required for internal service endpoints.",
            Instance = context.Request.Path.Value
        };
        problemDetails.Extensions["code"] = "InternalAuth.InvalidApiKey";
        problemDetails.Extensions["traceId"] = Activity.Current?.Id ?? context.TraceIdentifier;

        context.Response.StatusCode = StatusCodes.Status401Unauthorized;
        await context.Response.WriteAsJsonAsync(
            problemDetails,
            options: null,
            contentType: "application/problem+json",
            cancellationToken: context.RequestAborted);
    }

    [LoggerMessage(
        EventId = 6010,
        Level = LogLevel.Warning,
        Message = "Rejected unauthorized internal request {Method} {Path} [TraceId={TraceId}]")]
    private static partial void LogUnauthorizedInternalRequest(
        ILogger logger,
        string method,
        string path,
        string traceId);
}
