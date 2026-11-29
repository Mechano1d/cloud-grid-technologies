using System.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using OnlineBanking.Infrastructure.Observability;
using OnlineBanking.Shared.Events;

namespace OnlineBanking.Infrastructure.Http;

public sealed class CorrelationIdMiddleware(
    RequestDelegate next,
    ILogger<CorrelationIdMiddleware> logger)
{
    public const string HeaderName = "X-Correlation-Id";
    internal const string HttpContextItemKey = "OnlineBanking.CorrelationId";

    public async Task InvokeAsync(HttpContext context)
    {
        var incoming = context.Request.Headers[HeaderName].FirstOrDefault()?.Trim();
        var correlationId = IsValidCorrelationId(incoming)
            ? incoming!
            : Guid.NewGuid().ToString("N");

        context.Items[HttpContextItemKey] = correlationId;
        context.Response.OnStarting(() =>
        {
            context.Response.Headers[HeaderName] = correlationId;
            return Task.CompletedTask;
        });

        var activityTraceId = Activity.Current?.TraceId;
        var traceId = activityTraceId is { } id && id != default
            ? id.ToHexString()
            : context.TraceIdentifier;
        var serviceName = context.RequestServices?.GetService<ServiceIdentity>()?.ServiceName ?? "online-banking";

        using (logger.BeginScope(new Dictionary<string, object>
        {
            ["CorrelationId"] = correlationId,
            ["TraceId"] = traceId,
            ["ServiceName"] = serviceName
        }))
        {
            await next(context);
        }
    }

    private static bool IsValidCorrelationId(string? value) =>
        !string.IsNullOrWhiteSpace(value) &&
        value.Length <= 64 &&
        value.All(ch => char.IsAsciiLetterOrDigit(ch) || ch is '-' or '_' or '.');
}

internal sealed class HttpCorrelationContext(IHttpContextAccessor httpContextAccessor) : ICorrelationContext
{
    public string CorrelationId
    {
        get
        {
            var httpContext = httpContextAccessor.HttpContext;
            if (httpContext?.Items.TryGetValue(CorrelationIdMiddleware.HttpContextItemKey, out var value) == true &&
                value is string correlationId &&
                !string.IsNullOrWhiteSpace(correlationId))
            {
                return correlationId;
            }

            return Guid.NewGuid().ToString("N");
        }
    }
}
