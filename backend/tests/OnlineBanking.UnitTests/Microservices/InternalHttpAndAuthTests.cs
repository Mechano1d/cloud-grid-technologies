extern alias TransactionService;

using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using OnlineBanking.Infrastructure.Http;
using OnlineBanking.ServiceChassis.Http;
using OnlineBanking.ServiceChassis.InternalAuth;
using OnlineBanking.Shared.Contracts;
using OnlineBanking.Shared.Events;
using OnlineBanking.Shared.Results;
using HttpAccountsApiClient = TransactionService::OnlineBanking.TransactionService.Clients.HttpAccountsApi;

namespace OnlineBanking.UnitTests.Microservices;

public sealed class InternalHttpAndAuthTests
{
    [Theory]
    [InlineData(null, false)]
    [InlineData("", false)]
    [InlineData("wrong-key", false)]
    [InlineData("super-secret-internal-key-2026", true)]
    public async Task InternalApiKeyMiddleware_EnforcesKeyOnlyOnInternalRoutes(string? providedKey, bool shouldAllow)
    {
        var nextCalled = false;
        var middleware = new InternalApiKeyMiddleware(
            ctx =>
            {
                nextCalled = true;
                ctx.Response.StatusCode = StatusCodes.Status200OK;
                return Task.CompletedTask;
            },
            Options.Create(new InternalAuthOptions { ApiKey = "super-secret-internal-key-2026" }),
            NullLogger<InternalApiKeyMiddleware>.Instance);

        var context = new DefaultHttpContext();
        context.Request.Path = "/internal/accounts/transfer";
        context.Response.Body = new MemoryStream();
        if (providedKey is not null)
        {
            context.Request.Headers[InternalAuthOptions.DefaultHeaderName] = providedKey;
        }

        await middleware.InvokeAsync(context);

        Assert.Equal(shouldAllow, nextCalled);
        Assert.Equal(shouldAllow ? StatusCodes.Status200OK : StatusCodes.Status401Unauthorized, context.Response.StatusCode);

        if (!shouldAllow)
        {
            context.Response.Body.Position = 0;
            using var doc = await JsonDocument.ParseAsync(context.Response.Body);
            Assert.Equal("InternalAuth.InvalidApiKey", doc.RootElement.GetProperty("code").GetString());
        }
    }

    [Fact]
    public async Task InternalApiKeyMiddleware_BypassesPublicApiRoutes()
    {
        var nextCalled = false;
        var middleware = new InternalApiKeyMiddleware(
            ctx =>
            {
                nextCalled = true;
                ctx.Response.StatusCode = StatusCodes.Status200OK;
                return Task.CompletedTask;
            },
            Options.Create(new InternalAuthOptions { ApiKey = "super-secret-internal-key-2026" }),
            NullLogger<InternalApiKeyMiddleware>.Instance);

        var context = new DefaultHttpContext();
        context.Request.Path = "/api/v1/accounts";

        await middleware.InvokeAsync(context);

        Assert.True(nextCalled);
        Assert.Equal(StatusCodes.Status200OK, context.Response.StatusCode);
    }

    [Fact]
    public async Task InternalServiceAuthHandler_AttachesApiKeyAndCorrelationId()
    {
        HttpRequestMessage? captured = null;
        using var inner = new StubHttpMessageHandler((req, _) =>
        {
            captured = req;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK));
        });

        using var handler = new InternalServiceAuthHandler(
            Options.Create(new InternalAuthOptions { ApiKey = "internal-test-secret-key" }),
            new StubCorrelationContext("corr-xyz-999"))
        {
            InnerHandler = inner
        };

        using var client = new HttpClient(handler) { BaseAddress = new Uri("http://account-service:8080") };
        using var response = await client.GetAsync(new Uri("/internal/accounts/by-client/11111111-1111-1111-1111-111111111102", UriKind.Relative));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.NotNull(captured);
        Assert.Equal("internal-test-secret-key", captured.Headers.GetValues(InternalAuthOptions.DefaultHeaderName).Single());
        Assert.Equal("corr-xyz-999", captured.Headers.GetValues(CorrelationIdMiddleware.HeaderName).Single());
    }

    [Theory]
    [InlineData(HttpStatusCode.BadRequest, ErrorType.Validation)]
    [InlineData(HttpStatusCode.Unauthorized, ErrorType.Unauthorized)]
    [InlineData(HttpStatusCode.Forbidden, ErrorType.Forbidden)]
    [InlineData(HttpStatusCode.NotFound, ErrorType.NotFound)]
    [InlineData(HttpStatusCode.Conflict, ErrorType.Conflict)]
    [InlineData(HttpStatusCode.ServiceUnavailable, ErrorType.Unavailable)]
    public async Task InternalHttpErrorMapper_PreservesCodeDetailAndErrorType(
        HttpStatusCode statusCode,
        ErrorType expectedType)
    {
        using var response = new HttpResponseMessage(statusCode)
        {
            Content = new StringContent(
                """{"code":"Accounts.LimitExceeded","detail":"Transfer limit exceeded."}""",
                Encoding.UTF8,
                "application/problem+json")
        };

        var error = await InternalHttpErrorMapper.MapToDomainErrorAsync(response, "Fallback.Code", "Fallback");

        Assert.Equal(expectedType, error.Type);
        Assert.Equal("Accounts.LimitExceeded", error.Code);
        Assert.Equal("Transfer limit exceeded.", error.Message);
    }

    [Fact]
    public async Task InternalHttpErrorMapper_NonJsonBody_UsesDefaultCodeAndMessage()
    {
        using var response = new HttpResponseMessage(HttpStatusCode.BadRequest)
        {
            Content = new StringContent("bad-gateway-plain-text", Encoding.UTF8, "text/plain")
        };

        var error = await InternalHttpErrorMapper.MapToDomainErrorAsync(response, "Default.Code", "Default message");

        Assert.Equal(ErrorType.Validation, error.Type);
        Assert.Equal("Default.Code", error.Code);
        Assert.Equal("Default message", error.Message);
    }

    [Fact]
    public async Task HttpAccountsApi_MapsSuccessBusinessConflictNotFoundAndDownstreamFailures()
    {
        var txSuccessId = Guid.NewGuid();
        var txMissingId = Guid.NewGuid();
        var fromAccountId = Guid.NewGuid();
        var toAccountId = Guid.NewGuid();
        var fromClientId = Guid.NewGuid();
        var toClientId = Guid.NewGuid();
        var callCount = 0;

        using var handler = new StubHttpMessageHandler((req, _) =>
        {
            if (req.RequestUri?.AbsolutePath == "/internal/accounts/transfer")
            {
                callCount++;
                if (callCount == 1)
                {
                    return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                    {
                        Content = JsonContent.Create(new TransferExecutionResult(
                            fromAccountId,
                            toAccountId,
                            fromClientId,
                            toClientId,
                            "UAH",
                            220.00m,
                            0m))
                    });
                }

                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.Conflict)
                {
                    Content = new StringContent(
                        """{"code":"Accounts.InsufficientFunds","detail":"Insufficient balance."}""",
                        Encoding.UTF8,
                        "application/problem+json")
                });
            }

            if (req.RequestUri?.AbsolutePath == $"/internal/accounts/transfers/{txSuccessId:D}")
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = JsonContent.Create(new TransferExecutionResult(
                        fromAccountId,
                        toAccountId,
                        fromClientId,
                        toClientId,
                        "UAH",
                        150.00m,
                        0m))
                });
            }

            if (req.RequestUri?.AbsolutePath == $"/internal/accounts/transfers/{txMissingId:D}")
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));
        });

        using var httpClient = new HttpClient(handler) { BaseAddress = new Uri("http://account-service:8080") };
        var api = new HttpAccountsApiClient(httpClient);

        var successResult = await api.ExecuteTransferAsync(
            new TransferExecutionRequest(txSuccessId, fromAccountId, toAccountId, 220.00m, "UAH"));
        Assert.True(successResult.IsSuccess);
        Assert.Equal(220.00m, successResult.Value.Amount);

        var conflictResult = await api.ExecuteTransferAsync(
            new TransferExecutionRequest(txSuccessId, fromAccountId, toAccountId, 150.00m, "UAH"));
        Assert.True(conflictResult.IsFailure);
        Assert.Equal("Accounts.InsufficientFunds", conflictResult.Error.Code);
        Assert.Equal(ErrorType.Conflict, conflictResult.Error.Type);

        var reconciled = await api.GetExecutedTransferAsync(txSuccessId);
        Assert.NotNull(reconciled);
        Assert.Equal(150.00m, reconciled.Amount);

        var missingReconcile = await api.GetExecutedTransferAsync(txMissingId);
        Assert.Null(missingReconcile);

        await Assert.ThrowsAsync<DownstreamServiceException>(() => api.GetByIdAsync(fromAccountId));
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.Forbidden)]
    [InlineData(HttpStatusCode.RequestTimeout)]
    [InlineData(HttpStatusCode.TooManyRequests)]
    [InlineData(HttpStatusCode.InternalServerError)]
    public async Task HttpAccountsApi_ExecuteTransferAsync_ThrowsDownstreamExceptionForInfrastructureStatusCodes(
        HttpStatusCode statusCode)
    {
        using var handler = new StubHttpMessageHandler((_, _) =>
            Task.FromResult(new HttpResponseMessage(statusCode)
            {
                Content = new StringContent(
                    """{"code":"InternalAuth.InvalidApiKey","detail":"Secret detail must not leak."}""",
                    Encoding.UTF8,
                    "application/problem+json")
            }));

        using var httpClient = new HttpClient(handler) { BaseAddress = new Uri("http://account-service:8080") };
        var api = new HttpAccountsApiClient(httpClient);

        await Assert.ThrowsAsync<DownstreamServiceException>(() =>
            api.ExecuteTransferAsync(new TransferExecutionRequest(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 10m, "UAH")));
    }

    [Fact]
    public async Task HttpAccountsApi_ExecuteTransferAsync_ThrowsDownstreamExceptionOnTimeout()
    {
        using var handler = new StubHttpMessageHandler((_, _) =>
            Task.FromException<HttpResponseMessage>(new TaskCanceledException("Simulated HTTP timeout")));

        using var httpClient = new HttpClient(handler) { BaseAddress = new Uri("http://account-service:8080") };
        var api = new HttpAccountsApiClient(httpClient);

        await Assert.ThrowsAsync<DownstreamServiceException>(() =>
            api.ExecuteTransferAsync(new TransferExecutionRequest(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 10m, "UAH")));
    }

    [Fact]
    public async Task HttpClientsApi_MapsActiveInactiveNotFoundAndFailures()
    {
        var activeClientId = Guid.NewGuid();
        var inactiveClientId = Guid.NewGuid();
        var missingClientId = Guid.NewGuid();
        var failingClientId = Guid.NewGuid();

        using var handler = new StubHttpMessageHandler((req, _) =>
        {
            var path = req.RequestUri?.AbsolutePath;
            if (path == $"/internal/clients/{activeClientId:D}/status")
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = JsonContent.Create(new ClientStatusSnapshot(activeClientId, true, true))
                });
            }

            if (path == $"/internal/clients/{inactiveClientId:D}/status")
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = JsonContent.Create(new ClientStatusSnapshot(inactiveClientId, false, true))
                });
            }

            if (path == $"/internal/clients/{missingClientId:D}/status")
            {
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.BadGateway));
        });

        using var httpClient = new HttpClient(handler) { BaseAddress = new Uri("http://client-service:8080") };
        var api = new HttpClientsApi(httpClient);

        Assert.True(await api.IsActiveClientAsync(activeClientId));
        Assert.False(await api.IsActiveClientAsync(inactiveClientId));
        Assert.Null(await api.GetClientStatusAsync(missingClientId));
        Assert.False(await api.IsActiveClientAsync(missingClientId));
        await Assert.ThrowsAsync<DownstreamServiceException>(() => api.GetClientStatusAsync(failingClientId));
    }

    [Fact]
    public async Task DownstreamServiceExceptionHandler_Returns503ProblemDetailsAndIgnoresOtherExceptions()
    {
        var handler = new DownstreamServiceExceptionHandler(
            new FailingProblemDetailsService(),
            NullLogger<DownstreamServiceExceptionHandler>.Instance);

        var otherContext = new DefaultHttpContext();
        Assert.False(await handler.TryHandleAsync(otherContext, new InvalidOperationException("boom"), CancellationToken.None));

        var context = new DefaultHttpContext();
        context.Request.Method = HttpMethods.Post;
        context.Request.Path = "/api/v1/transactions/transfers";
        context.Response.Body = new MemoryStream();

        var handled = await handler.TryHandleAsync(
            context,
            new DownstreamServiceException("AccountService", "Downstream timed out"),
            CancellationToken.None);

        Assert.True(handled);
        Assert.Equal(StatusCodes.Status503ServiceUnavailable, context.Response.StatusCode);

        context.Response.Body.Position = 0;
        using var doc = await JsonDocument.ParseAsync(context.Response.Body);
        Assert.Equal("Service.DownstreamUnavailable", doc.RootElement.GetProperty("code").GetString());
        Assert.Equal("AccountService", doc.RootElement.GetProperty("service").GetString());
    }

    private sealed class FailingProblemDetailsService : IProblemDetailsService
    {
        public ValueTask WriteAsync(ProblemDetailsContext context) => ValueTask.CompletedTask;

        public ValueTask<bool> TryWriteAsync(ProblemDetailsContext context) => ValueTask.FromResult(false);
    }

    private sealed class StubCorrelationContext(string correlationId) : ICorrelationContext
    {
        public string CorrelationId { get; } = correlationId;
    }

    private sealed class StubHttpMessageHandler(
        Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> handler) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            handler(request, cancellationToken);
    }
}
