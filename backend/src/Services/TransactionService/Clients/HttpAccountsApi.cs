using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using OnlineBanking.ServiceChassis.Http;
using OnlineBanking.Shared.Contracts;
using OnlineBanking.Shared.Results;

namespace OnlineBanking.TransactionService.Clients;

public sealed class HttpAccountsApi(HttpClient httpClient) : IAccountsApi
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public Task<AccountSummaryDto?> GetByIdAsync(Guid accountId, CancellationToken cancellationToken = default) =>
        GetJsonAsync<AccountSummaryDto>(
            $"/internal/accounts/{accountId:D}",
            "GetById",
            treatNotFoundAsNull: true,
            cancellationToken);

    public Task<AccountSummaryDto?> GetByIbanAsync(string iban, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(iban))
        {
            return Task.FromResult<AccountSummaryDto?>(null);
        }

        var normalized = iban.Trim().ToUpperInvariant();
        return GetJsonAsync<AccountSummaryDto>(
            $"/internal/accounts/by-iban/{Uri.EscapeDataString(normalized)}",
            "GetByIban",
            treatNotFoundAsNull: true,
            cancellationToken);
    }

    public async Task<IReadOnlyList<Guid>> GetAccountIdsByClientAsync(
        Guid clientId,
        CancellationToken cancellationToken = default) =>
        await GetJsonAsync<IReadOnlyList<Guid>>(
            $"/internal/accounts/by-client/{clientId:D}",
            "GetAccountIdsByClient",
            treatNotFoundAsNull: false,
            cancellationToken)
        ?? [];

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
            if (status >= 500 || response.StatusCode is
                HttpStatusCode.Unauthorized or
                HttpStatusCode.Forbidden or
                HttpStatusCode.RequestTimeout or
                HttpStatusCode.TooManyRequests)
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
        catch (Exception ex) when (
            ex is not DownstreamServiceException &&
            DownstreamServiceException.IsTransientFailure(ex, cancellationToken))
        {
            throw new DownstreamServiceException(
                "AccountService",
                "AccountService failed or timed out during transfer execution.",
                ex);
        }
    }

    public Task<TransferExecutionResult?> GetExecutedTransferAsync(
        Guid transactionId,
        CancellationToken cancellationToken = default) =>
        GetJsonAsync<TransferExecutionResult>(
            $"/internal/accounts/transfers/{transactionId:D}",
            "reconciliation",
            treatNotFoundAsNull: true,
            cancellationToken);

    private async Task<T?> GetJsonAsync<T>(
        string relativePath,
        string operationName,
        bool treatNotFoundAsNull,
        CancellationToken cancellationToken)
    {
        try
        {
            using var response = await httpClient.GetAsync(
                new Uri(relativePath, UriKind.Relative),
                cancellationToken);

            if (treatNotFoundAsNull && response.StatusCode == HttpStatusCode.NotFound)
            {
                return default;
            }

            if (!response.IsSuccessStatusCode)
            {
                throw new DownstreamServiceException(
                    "AccountService",
                    $"AccountService returned HTTP {(int)response.StatusCode} for {operationName}.");
            }

            return await response.Content.ReadFromJsonAsync<T>(JsonOptions, cancellationToken);
        }
        catch (Exception ex) when (
            ex is not DownstreamServiceException &&
            DownstreamServiceException.IsTransientFailure(ex, cancellationToken))
        {
            throw new DownstreamServiceException(
                "AccountService",
                $"AccountService is unavailable for {operationName}.",
                ex);
        }
    }
}
