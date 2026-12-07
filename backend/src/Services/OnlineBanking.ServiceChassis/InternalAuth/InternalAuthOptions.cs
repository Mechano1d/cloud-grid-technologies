namespace OnlineBanking.ServiceChassis.InternalAuth;

public sealed class InternalAuthOptions
{
    public const string SectionName = "InternalAuth";
    public const string DefaultHeaderName = "X-Internal-Api-Key";

    public string HeaderName { get; init; } = DefaultHeaderName;
    public string ApiKey { get; init; } = string.Empty;
}
