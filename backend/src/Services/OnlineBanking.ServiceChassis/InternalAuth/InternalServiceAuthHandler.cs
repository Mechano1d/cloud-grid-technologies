using System.Diagnostics;
using Microsoft.Extensions.Options;
using OnlineBanking.Infrastructure.Http;
using OnlineBanking.Shared.Events;

namespace OnlineBanking.ServiceChassis.InternalAuth;

public sealed class InternalServiceAuthHandler(
    IOptions<InternalAuthOptions> options,
    ICorrelationContext correlationContext) : DelegatingHandler
{
    protected override Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        var cfg = options.Value;
        var headerName = string.IsNullOrWhiteSpace(cfg.HeaderName)
            ? InternalAuthOptions.DefaultHeaderName
            : cfg.HeaderName.Trim();

        if (!string.IsNullOrWhiteSpace(cfg.ApiKey) && !request.Headers.Contains(headerName))
        {
            request.Headers.TryAddWithoutValidation(headerName, cfg.ApiKey.Trim());
        }

        if (!request.Headers.Contains(CorrelationIdMiddleware.HeaderName))
        {
            var correlationId = !string.IsNullOrWhiteSpace(correlationContext.CorrelationId)
                ? correlationContext.CorrelationId
                : Activity.Current?.Id ?? Guid.NewGuid().ToString("N");
            request.Headers.TryAddWithoutValidation(CorrelationIdMiddleware.HeaderName, correlationId);
        }

        return base.SendAsync(request, cancellationToken);
    }
}
