using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using OnlineBanking.ServiceChassis.Http;
using OnlineBanking.Shared.Contracts;
using Polly.CircuitBreaker;
using Polly.Timeout;

namespace OnlineBanking.NotificationService.Clients;

internal sealed class HttpClientsApi(HttpClient httpClient) : IClientsApi
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<bool> IsActiveClientAsync(Guid clientId, CancellationToken cancellationToken = default)
    {
        var snapshot = await GetClientStatusAsync(clientId, cancellationToken);
        return snapshot is { IsActive: true };
    }

    public async Task<ClientStatusSnapshot?> GetClientStatusAsync(Guid clientId, CancellationToken cancellationToken = default)
    {
        try
        {
            using var response = await httpClient.GetAsync(
                new Uri($"/internal/clients/{clientId:D}/status", UriKind.Relative),
                cancellationToken);

            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                return null;
            }

            if (!response.IsSuccessStatusCode)
            {
                throw new DownstreamServiceException(
                    "ClientService",
                    $"ClientService returned HTTP {(int)response.StatusCode} for client status check.");
            }

            return await response.Content.ReadFromJsonAsync<ClientStatusSnapshot>(JsonOptions, cancellationToken);
        }
        catch (Exception ex) when (
            ex is HttpRequestException or TimeoutRejectedException or BrokenCircuitException ||
            (ex is TaskCanceledException && !cancellationToken.IsCancellationRequested))
        {
            throw new DownstreamServiceException(
                "ClientService",
                "ClientService is unavailable while verifying client status.",
                ex);
        }
    }
}
