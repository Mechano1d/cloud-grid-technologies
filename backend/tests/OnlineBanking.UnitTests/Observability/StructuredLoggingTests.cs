using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using OnlineBanking.Infrastructure.Http;
using OnlineBanking.Infrastructure.Observability;

namespace OnlineBanking.UnitTests.Observability;

public sealed class StructuredLoggingTests
{
    [Theory]
    [InlineData("Development", null, false)]
    [InlineData("Production", null, true)]
    [InlineData("Staging", null, true)]
    [InlineData("Development", "true", true)]
    [InlineData("Production", "false", false)]
    public void ShouldUseJsonConsole_RespectsEnvironmentAndExplicitOverride(
        string environmentName,
        string? configuredValue,
        bool expected)
    {
        var values = new Dictionary<string, string?>(StringComparer.Ordinal);
        if (configuredValue is not null)
        {
            values[ObservabilityOptions.UseJsonConsoleConfigKey] = configuredValue;
        }

        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(values)
            .Build();
        var environment = new StubHostEnvironment(environmentName);

        var actual = ObservabilityOptions.ShouldUseJsonConsole(configuration, environment);

        Assert.Equal(expected, actual);
    }

    [Fact]
    public async Task CorrelationIdMiddleware_PopulatesCorrelationIdTraceIdAndServiceNameInLogScope()
    {
        var logger = new ScopeCapturingLogger<CorrelationIdMiddleware>();
        var services = new ServiceCollection()
            .AddSingleton(new ServiceIdentity("online-banking-transaction-service"))
            .BuildServiceProvider();

        var context = new DefaultHttpContext
        {
            RequestServices = services,
            TraceIdentifier = "trace-fallback-1"
        };
        context.Request.Headers[CorrelationIdMiddleware.HeaderName] = "corr-lab4-observability";

        var middleware = new CorrelationIdMiddleware(_ => Task.CompletedTask, logger);
        await middleware.InvokeAsync(context);

        var scope = Assert.IsAssignableFrom<IReadOnlyDictionary<string, object>>(logger.LastScopeState);
        Assert.Equal("corr-lab4-observability", scope["CorrelationId"]);
        Assert.False(string.IsNullOrWhiteSpace(scope["TraceId"]?.ToString()));
        Assert.Equal("online-banking-transaction-service", scope["ServiceName"]);
    }

    private sealed class StubHostEnvironment(string environmentName) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = environmentName;
        public string ApplicationName { get; set; } = "OnlineBanking.Tests";
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }

    private sealed class ScopeCapturingLogger<T> : ILogger<T>
    {
        public object? LastScopeState { get; private set; }

        public IDisposable BeginScope<TState>(TState state) where TState : notnull
        {
            LastScopeState = state;
            return NullDisposable.Instance;
        }

        public bool IsEnabled(LogLevel logLevel) => false;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
        }

        private sealed class NullDisposable : IDisposable
        {
            public static readonly NullDisposable Instance = new();
            public void Dispose()
            {
            }
        }
    }
}
