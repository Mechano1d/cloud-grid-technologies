using Polly.CircuitBreaker;
using Polly.Timeout;

namespace OnlineBanking.ServiceChassis.Http;

public sealed class DownstreamServiceException(
    string serviceName,
    string message,
    Exception? innerException = null) : Exception(message, innerException)
{
    public string ServiceName { get; } = serviceName;

    public static bool IsTransientFailure(Exception exception, CancellationToken callerCancellationToken = default) =>
        exception is DownstreamServiceException
            or HttpRequestException
            or TimeoutRejectedException
            or BrokenCircuitException ||
        (exception is TaskCanceledException && !callerCancellationToken.IsCancellationRequested);
}
