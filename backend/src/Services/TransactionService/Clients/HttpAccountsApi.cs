using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using OnlineBanking.ServiceChassis.Http;
using OnlineBanking.Shared.Contracts;
using OnlineBanking.Shared.Results;
using Polly.CircuitBreaker;
using Polly.Timeout;

namespace OnlineBanking.TransactionService.Clients;

public sealed class HttpAccountsApi(HttpClient httpClient) : IAccountsApi
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task<AccountSummaryDto?> GetByIdAsync(Guid accountId, CancellationToken cancellationToken = default)
    {
        try
        {
            using var response = await httpClient.GetAsync(
                new Uri($"/internal/accounts/{accountId:D}", UriKind.Relative),
                cancellationToken);

            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                return null;
            }

            if (!response.IsSuccessStatusCode)
            {
                throw new DownstreamServiceException(
                    "AccountService",
                    $"AccountService returned HTTP {(int)response.StatusCode} for GetById.");
            }

            return await response.Content.ReadFromJsonAsync<AccountSummaryDto>(JsonOptions, cancellationToken);
        }
        catch (Exception ex) when (IsTransientDownstreamException(ex, cancellationToken))
        {
            throw new DownstreamServiceException("AccountService", "AccountService is unavailable for GetById.", ex);
        }
    }

    public async Task<AccountSummaryDto?> GetByIbanAsync(string iban, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(iban))
        {
            return null;
        }

        var normalized = iban.Trim().ToUpperInvariant();
        try
        {
            using var response = await httpClient.GetAsync(
                new Uri($"/internal/accounts/by-iban/{Uri.EscapeDataString(normalized)}", UriKind.Relative),
                cancellationToken);

            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                return null;
            }

            if (!response.IsSuccessStatusCode)
            {
                throw new DownstreamServiceException(
                    "AccountService",
                    $"AccountService returned HTTP {(int)response.StatusCode} for GetByIban.");
            }

            return await response.Content.ReadFromJsonAsync<AccountSummaryDto>(JsonOptions, cancellationToken);
        }
        catch (Exception ex) when (IsTransientDownstreamException(ex, cancellationToken))
        {
            throw new DownstreamServiceException("AccountService", "AccountService is unavailable for GetByIban.", ex);
        }
    }

    public async Task<IReadOnlyList<Guid>> GetAccountIdsByClientAsync(
        Guid clientId,
        CancellationToken cancellationToken = default)
    {
        try
        {
            using var response = await httpClient.GetAsync(
                new Uri($"/internal/accounts/by-client/{clientId:D}", UriKind.Relative),
                cancellationToken);

            if (!response.IsSuccessStatusCode)
            {
                throw new DownstreamServiceException(
                    "AccountService",
                    $"AccountService returned HTTP {(int)response.StatusCode} for GetAccountIdsByClient.");
            }

            return await response.Content.ReadFromJsonAsync<IReadOnlyList<Guid>>(JsonOptions, cancellationToken)
                ?? [];
        }
        catch (Exception ex) when (IsTransientDownstreamException(ex, cancellationToken))
        {
            throw new DownstreamServiceException(
                "AccountService",
                "AccountService is unavailable for GetAccountIdsByClient.",
                ex);
        }
    }

    public async Task<Result<TransferExecutionResult>> ExecuteTransferAsync(
        TransferExecutionRequest request,
        CancellationToken cancellationToken = default)
    {
        try
        {
            using var response = await httpClient.PostAsJsonAsync(
                new Uri("/internal/accounts/transfer", UriKind.Relative),
                request,
                JsonOptions,
                cancellationToken);

            if (response.IsSuccessStatusCode)
            {
                var result = await response.Content.ReadFromJsonAsync<TransferExecutionResult>(JsonOptions, cancellationToken);
                return result is not null
                    ? Result.Success(result)
                    : throw new DownstreamServiceException("AccountService", "Empty response from AccountService transfer.");
            }

            var status = (int)response.StatusCode;
            if (status >= 500)
            {
                throw new DownstreamServiceException(
                    "AccountService",
                    $"AccountService returned HTTP {status} during transfer execution.");
            }

            var domainError = await InternalHttpErrorMapper.MapToDomainErrorAsync(
                response,
                "Accounts.TransferRejected",
                "Transfer was rejected by AccountService.",
                cancellationToken);

            return Result.Failure<TransferExecutionResult>(domainError);
        }
        catch (Exception ex) when (IsTransientDownstreamException(ex, cancellationToken))
        {
            throw new DownstreamServiceException(
                "AccountService",
                "AccountService failed or timed out during transfer execution.",
                ex);
        }
    }

    public async Task<TransferExecutionResult?> GetExecutedTransferAsync(
        Guid transactionId,
        CancellationToken cancellationToken = default)
    {
        try
        {
            using var response = await httpClient.GetAsync(
                new Uri($"/internal/accounts/transfers/{transactionId:D}", UriKind.Relative),
                cancellationToken);

            if (response.StatusCode == HttpStatusCode.NotFound)
            {
                return null;
            }

            if (!response.IsSuccessStatusCode)
            {
                throw new DownstreamServiceException(
                    "AccountService",
                    $"AccountService returned HTTP {(int)response.StatusCode} during transfer reconciliation.");
            }

            return await response.Content.ReadFromJsonAsync<TransferExecutionResult>(JsonOptions, cancellationToken);
        }
        catch (Exception ex) when (IsTransientDownstreamException(ex, cancellationToken))
        {
            throw new DownstreamServiceException(
                "AccountService",
                "AccountService is unavailable during transfer reconciliation.",
                ex);
        }
    }

    private static bool IsTransientDownstreamException(Exception ex, CancellationToken callerCancellationToken) =>
        ex is HttpRequestException or TimeoutRejectedException or BrokenCircuitException ||
        (ex is TaskCanceledException && !callerCancellationToken.IsCancellationRequested);
}
