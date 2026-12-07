using System.Diagnostics;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;

namespace OnlineBanking.ServiceChassis.Http;

public sealed partial class DownstreamServiceExceptionHandler(
    IProblemDetailsService problemDetailsService,
    ILogger<DownstreamServiceExceptionHandler> logger) : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(
        HttpContext httpContext,
        Exception exception,
        CancellationToken cancellationToken)
    {
        if (exception is not DownstreamServiceException downstreamException)
        {
            return false;
        }

        LogDownstreamUnavailable(
            logger,
            downstreamException,
            downstreamException.ServiceName,
            httpContext.Request.Method,
            httpContext.Request.Path.Value ?? "/");

        var problemDetails = new ProblemDetails
        {
            Type = "https://httpstatuses.com/503",
            Title = "Service unavailable",
            Status = StatusCodes.Status503ServiceUnavailable,
            Detail = $"Downstream service '{downstreamException.ServiceName}' is currently unavailable.",
            Instance = httpContext.Request.Path.Value
        };
        problemDetails.Extensions["code"] = "Service.DownstreamUnavailable";
        problemDetails.Extensions["service"] = downstreamException.ServiceName;
        problemDetails.Extensions["traceId"] = Activity.Current?.Id ?? httpContext.TraceIdentifier;

        httpContext.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
        if (await problemDetailsService.TryWriteAsync(new ProblemDetailsContext
            {
                HttpContext = httpContext,
                ProblemDetails = problemDetails,
                Exception = exception
            }))
        {
            return true;
        }

        await httpContext.Response.WriteAsJsonAsync(
            problemDetails,
            options: null,
            contentType: "application/problem+json",
            cancellationToken: cancellationToken);

        return true;
    }

    [LoggerMessage(
        EventId = 6001,
        Level = LogLevel.Warning,
        Message = "Downstream service {ServiceName} failed during {Method} {Path}")]
    private static partial void LogDownstreamUnavailable(
        ILogger logger,
        Exception exception,
        string serviceName,
        string method,
        string path);
}
