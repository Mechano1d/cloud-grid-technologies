using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;

namespace OnlineBanking.Infrastructure.Observability;

public sealed record ServiceIdentity(string ServiceName);

public static class ObservabilityOptions
{
    public const string UseJsonConsoleConfigKey = "Logging:UseJsonConsole";

    public static bool ShouldUseJsonConsole(IConfiguration configuration, IHostEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(environment);

        var configured = configuration.GetValue<bool?>(UseJsonConsoleConfigKey);
        return configured ?? !environment.IsDevelopment();
    }
}
