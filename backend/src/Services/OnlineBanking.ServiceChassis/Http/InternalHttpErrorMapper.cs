using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using OnlineBanking.Shared.Results;

namespace OnlineBanking.ServiceChassis.Http;

public static class InternalHttpErrorMapper
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public static async Task<DomainError> MapToDomainErrorAsync(
        HttpResponseMessage response,
        string defaultCode,
        string defaultMessage,
        CancellationToken cancellationToken = default)
    {
        ProblemPayload? payload = null;
        if (response.Content is not null)
        {
            try
            {
                payload = await response.Content.ReadFromJsonAsync<ProblemPayload>(JsonOptions, cancellationToken);
            }
            catch (JsonException)
            {
            }
            catch (NotSupportedException)
            {
            }
        }

        var errorType = response.StatusCode switch
        {
            HttpStatusCode.BadRequest => ErrorType.Validation,
            HttpStatusCode.Unauthorized => ErrorType.Unauthorized,
            HttpStatusCode.Forbidden => ErrorType.Forbidden,
            HttpStatusCode.NotFound => ErrorType.NotFound,
            HttpStatusCode.Conflict => ErrorType.Conflict,
            HttpStatusCode.ServiceUnavailable => ErrorType.Unavailable,
            _ => ErrorType.Conflict
        };

        var code = string.IsNullOrWhiteSpace(payload?.Code) ? defaultCode : payload.Code;
        var detail = string.IsNullOrWhiteSpace(payload?.Detail) ? defaultMessage : payload.Detail;
        return new DomainError(code, detail, errorType);
    }

    private sealed record ProblemPayload(string? Code, string? Detail);
}
