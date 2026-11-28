namespace OnlineBanking.ServiceChassis.Http;

public sealed class DownstreamServiceException(
    string serviceName,
    string message,
    Exception? innerException = null) : Exception(message, innerException)
{
    public string ServiceName { get; } = serviceName;
}
