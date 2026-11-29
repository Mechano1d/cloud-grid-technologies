extern alias AccountService;
extern alias ClientService;
extern alias NotificationService;
extern alias TransactionService;

using System.Reflection;
using NetArchTest.Rules;
using OnlineBanking.ServiceChassis.InternalAuth;
using OnlineBanking.Shared.Results;

namespace OnlineBanking.UnitTests.Architecture;

public sealed class MicroserviceBoundaryTests
{
    private static readonly Assembly SharedAssembly = typeof(Result).Assembly;
    private static readonly Assembly ServiceChassisAssembly = typeof(InternalApiKeyMiddleware).Assembly;
    private static readonly Assembly ClientServiceAssembly = typeof(ClientService::OnlineBanking.ClientService.ClientServiceProgram).Assembly;
    private static readonly Assembly AccountServiceAssembly = typeof(AccountService::OnlineBanking.AccountService.AccountServiceProgram).Assembly;
    private static readonly Assembly TransactionServiceAssembly = typeof(TransactionService::OnlineBanking.TransactionService.TransactionServiceProgram).Assembly;
    private static readonly Assembly NotificationServiceAssembly = typeof(NotificationService::OnlineBanking.NotificationService.NotificationServiceProgram).Assembly;

    private static readonly Assembly[] AllMicroserviceAssemblies =
    [
        ServiceChassisAssembly,
        ClientServiceAssembly,
        AccountServiceAssembly,
        TransactionServiceAssembly,
        NotificationServiceAssembly
    ];

    [Fact]
    public void Shared_MustNotDependOnServiceChassisOrMicroservices()
    {
        var sharedTypes = Types.InAssembly(SharedAssembly).GetTypes();
        Assert.NotEmpty(sharedTypes);

        var result = Types.InAssembly(SharedAssembly)
            .ShouldNot()
            .HaveDependencyOnAny(
                "Microsoft.Extensions.Http.Resilience",
                "Polly",
                "OnlineBanking.ServiceChassis",
                "OnlineBanking.ClientService",
                "OnlineBanking.AccountService",
                "OnlineBanking.TransactionService",
                "OnlineBanking.NotificationService")
            .GetResult();

        Assert.True(result.IsSuccessful, FormatFailingTypes(result));
    }

    [Fact]
    public void ServiceChassis_MustNotDependOnPersistenceApiWorkerOrDomainModules()
    {
        var chassisTypes = Types.InAssembly(ServiceChassisAssembly).GetTypes();
        Assert.NotEmpty(chassisTypes);

        var result = Types.InAssembly(ServiceChassisAssembly)
            .ShouldNot()
            .HaveDependencyOnAny(
                "OnlineBanking.Persistence",
                "OnlineBanking.Api",
                "OnlineBanking.NotificationWorker",
                "OnlineBanking.Module.Clients",
                "OnlineBanking.Module.Accounts",
                "OnlineBanking.Module.Transactions",
                "OnlineBanking.Module.Notifications")
            .GetResult();

        Assert.True(result.IsSuccessful, FormatFailingTypes(result));
    }

    [Theory]
    [MemberData(nameof(MicroserviceIsolationCases))]
    public void Microservice_MustBeStrictlyIsolatedFromPersistenceAndOtherDomains(
        Assembly serviceAssembly,
        string[] forbiddenDependencies)
    {
        var serviceTypes = Types.InAssembly(serviceAssembly).GetTypes();
        Assert.NotEmpty(serviceTypes);

        var referencedAssemblies = serviceAssembly
            .GetReferencedAssemblies()
            .Select(a => a.Name ?? string.Empty)
            .ToHashSet(StringComparer.Ordinal);

        foreach (var forbidden in forbiddenDependencies)
        {
            Assert.DoesNotContain(forbidden, referencedAssemblies);
        }

        var result = Types.InAssembly(serviceAssembly)
            .ShouldNot()
            .HaveDependencyOnAny(forbiddenDependencies)
            .GetResult();

        Assert.True(result.IsSuccessful, FormatFailingTypes(result));
    }

    [Fact]
    public void MicroservicesAndChassis_MustNotReferenceMediatROrAutoMapper()
    {
        foreach (var assembly in AllMicroserviceAssemblies)
        {
            var referenced = assembly.GetReferencedAssemblies().Select(a => a.Name ?? string.Empty).ToList();
            Assert.DoesNotContain(referenced, name => name.StartsWith("MediatR", StringComparison.OrdinalIgnoreCase));
            Assert.DoesNotContain(referenced, name => name.StartsWith("AutoMapper", StringComparison.OrdinalIgnoreCase));
        }

        var typeCheck = Types.InAssemblies(AllMicroserviceAssemblies)
            .ShouldNot()
            .HaveDependencyOnAny("MediatR", "AutoMapper")
            .GetResult();

        Assert.True(typeCheck.IsSuccessful, FormatFailingTypes(typeCheck));
    }

    public static TheoryData<Assembly, string[]> MicroserviceIsolationCases() => new()
    {
        {
            ClientServiceAssembly,
            [
                "OnlineBanking.Persistence",
                "OnlineBanking.Api",
                "OnlineBanking.NotificationWorker",
                "OnlineBanking.Module.Accounts",
                "OnlineBanking.Module.Transactions",
                "OnlineBanking.Module.Notifications",
                "OnlineBanking.AccountService",
                "OnlineBanking.TransactionService",
                "OnlineBanking.NotificationService"
            ]
        },
        {
            AccountServiceAssembly,
            [
                "OnlineBanking.Persistence",
                "OnlineBanking.Api",
                "OnlineBanking.NotificationWorker",
                "OnlineBanking.Module.Clients",
                "OnlineBanking.Module.Transactions",
                "OnlineBanking.Module.Notifications",
                "OnlineBanking.ClientService",
                "OnlineBanking.TransactionService",
                "OnlineBanking.NotificationService"
            ]
        },
        {
            TransactionServiceAssembly,
            [
                "OnlineBanking.Persistence",
                "OnlineBanking.Api",
                "OnlineBanking.NotificationWorker",
                "OnlineBanking.Module.Clients",
                "OnlineBanking.Module.Accounts",
                "OnlineBanking.Module.Notifications",
                "OnlineBanking.ClientService",
                "OnlineBanking.AccountService",
                "OnlineBanking.NotificationService"
            ]
        },
        {
            NotificationServiceAssembly,
            [
                "OnlineBanking.Persistence",
                "OnlineBanking.Api",
                "OnlineBanking.NotificationWorker",
                "OnlineBanking.Module.Clients",
                "OnlineBanking.Module.Accounts",
                "OnlineBanking.Module.Transactions",
                "OnlineBanking.ClientService",
                "OnlineBanking.AccountService",
                "OnlineBanking.TransactionService"
            ]
        }
    };

    private static string FormatFailingTypes(TestResult result) =>
        result.FailingTypeNames is { Count: > 0 }
            ? $"Failing types: {string.Join(", ", result.FailingTypeNames)}"
            : string.Empty;
}
