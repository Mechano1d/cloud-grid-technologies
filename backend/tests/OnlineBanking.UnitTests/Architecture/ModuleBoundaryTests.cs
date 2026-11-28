extern alias NotificationWorker;

using System.Reflection;
using NetArchTest.Rules;
using OnlineBanking.Module.Accounts.Domain;
using OnlineBanking.Module.Clients.Domain;
using OnlineBanking.Module.Notifications.Domain;
using OnlineBanking.Module.Transactions.Domain;
using OnlineBanking.Shared.Results;

namespace OnlineBanking.UnitTests.Architecture;

public sealed class ModuleBoundaryTests
{
    private static readonly Assembly SharedAssembly = typeof(Result).Assembly;
    private static readonly Assembly ClientsAssembly = typeof(Client).Assembly;
    private static readonly Assembly AccountsAssembly = typeof(Account).Assembly;
    private static readonly Assembly TransactionsAssembly = typeof(Transaction).Assembly;
    private static readonly Assembly NotificationsAssembly = typeof(NotificationLog).Assembly;
    private static readonly Assembly InfrastructureAssembly = Assembly.Load("OnlineBanking.Infrastructure");
    private static readonly Assembly PersistenceAssembly = Assembly.Load("OnlineBanking.Persistence");
    private static readonly Assembly ApiAssembly = typeof(Program).Assembly;
    private static readonly Assembly NotificationWorkerAssembly =
        typeof(NotificationWorker::OnlineBanking.NotificationWorker.Services.NotificationEventProcessor).Assembly;

    private static readonly Assembly[] AllMonolithAssemblies =
    [
        SharedAssembly,
        InfrastructureAssembly,
        PersistenceAssembly,
        ClientsAssembly,
        AccountsAssembly,
        TransactionsAssembly,
        NotificationsAssembly,
        ApiAssembly,
        NotificationWorkerAssembly
    ];

    [Fact]
    public void Shared_MustNotDependOnAspNetCore_EfCore_RabbitMq_OrModules()
    {
        var sharedTypes = Types.InAssembly(SharedAssembly).GetTypes();
        Assert.NotEmpty(sharedTypes);

        var result = Types.InAssembly(SharedAssembly)
            .ShouldNot()
            .HaveDependencyOnAny(
                "Microsoft.AspNetCore",
                "Microsoft.EntityFrameworkCore",
                "Npgsql",
                "RabbitMQ.Client",
                "OnlineBanking.Infrastructure",
                "OnlineBanking.Persistence",
                "OnlineBanking.Module.Clients",
                "OnlineBanking.Module.Accounts",
                "OnlineBanking.Module.Transactions",
                "OnlineBanking.Module.Notifications")
            .GetResult();

        Assert.True(result.IsSuccessful, FormatFailingTypes(result));
    }

    [Fact]
    public void ClientsModule_MustNotDependOnOtherModulesOrPersistence()
    {
        var result = Types.InAssembly(ClientsAssembly)
            .ShouldNot()
            .HaveDependencyOnAny(
                "OnlineBanking.Module.Accounts",
                "OnlineBanking.Module.Transactions",
                "OnlineBanking.Module.Notifications",
                "OnlineBanking.Persistence")
            .GetResult();

        Assert.True(result.IsSuccessful, FormatFailingTypes(result));
    }

    [Fact]
    public void AccountsModule_MustNotDependOnOtherModulesOrPersistence()
    {
        var result = Types.InAssembly(AccountsAssembly)
            .ShouldNot()
            .HaveDependencyOnAny(
                "OnlineBanking.Module.Clients",
                "OnlineBanking.Module.Transactions",
                "OnlineBanking.Module.Notifications",
                "OnlineBanking.Persistence")
            .GetResult();

        Assert.True(result.IsSuccessful, FormatFailingTypes(result));
    }

    [Fact]
    public void TransactionsModule_MustNotDependOnOtherModulesOrPersistence()
    {
        var result = Types.InAssembly(TransactionsAssembly)
            .ShouldNot()
            .HaveDependencyOnAny(
                "OnlineBanking.Module.Clients",
                "OnlineBanking.Module.Accounts",
                "OnlineBanking.Module.Notifications",
                "OnlineBanking.Persistence")
            .GetResult();

        Assert.True(result.IsSuccessful, FormatFailingTypes(result));
    }

    [Fact]
    public void NotificationsModule_MustNotDependOnOtherModulesOrPersistence()
    {
        var result = Types.InAssembly(NotificationsAssembly)
            .ShouldNot()
            .HaveDependencyOnAny(
                "OnlineBanking.Module.Clients",
                "OnlineBanking.Module.Accounts",
                "OnlineBanking.Module.Transactions",
                "OnlineBanking.Persistence")
            .GetResult();

        Assert.True(result.IsSuccessful, FormatFailingTypes(result));
    }

    [Fact]
    public void NotificationWorker_MustNotDependOnPersistenceOrUnrelatedModules()
    {
        var result = Types.InAssembly(NotificationWorkerAssembly)
            .ShouldNot()
            .HaveDependencyOnAny(
                "OnlineBanking.Persistence",
                "OnlineBanking.Module.Clients",
                "OnlineBanking.Module.Accounts",
                "OnlineBanking.Module.Transactions",
                "OnlineBanking.Api")
            .GetResult();

        Assert.True(result.IsSuccessful, FormatFailingTypes(result));
    }

    [Theory]
    [MemberData(nameof(ModuleDomainNamespaces))]
    public void DomainLayer_MustNotDependOnApi_Application_AspNetCore_OrEfCore(Assembly moduleAssembly, string domainNamespace)
    {
        var domainTypes = Types.InAssembly(moduleAssembly)
            .That()
            .ResideInNamespace(domainNamespace)
            .GetTypes();
        Assert.NotEmpty(domainTypes);

        var result = Types.InAssembly(moduleAssembly)
            .That()
            .ResideInNamespace(domainNamespace)
            .ShouldNot()
            .HaveDependencyOnAny(
                $"{moduleAssembly.GetName().Name}.Api",
                $"{moduleAssembly.GetName().Name}.Application",
                "Microsoft.AspNetCore",
                "Microsoft.EntityFrameworkCore")
            .GetResult();

        Assert.True(result.IsSuccessful, FormatFailingTypes(result));
    }

    [Theory]
    [MemberData(nameof(ModuleApplicationNamespaces))]
    public void ApplicationLayer_MustNotDependOnApi_AspNetCore_OrEfCore(Assembly moduleAssembly, string applicationNamespace)
    {
        var applicationTypes = Types.InAssembly(moduleAssembly)
            .That()
            .ResideInNamespace(applicationNamespace)
            .GetTypes();
        Assert.NotEmpty(applicationTypes);

        var result = Types.InAssembly(moduleAssembly)
            .That()
            .ResideInNamespace(applicationNamespace)
            .ShouldNot()
            .HaveDependencyOnAny(
                $"{moduleAssembly.GetName().Name}.Api",
                "Microsoft.AspNetCore",
                "Microsoft.EntityFrameworkCore")
            .GetResult();

        Assert.True(result.IsSuccessful, FormatFailingTypes(result));
    }

    [Fact]
    public void Solution_MustNotReferenceMediatROrAutoMapper()
    {
        foreach (var assembly in AllMonolithAssemblies)
        {
            var referenced = assembly.GetReferencedAssemblies().Select(a => a.Name ?? string.Empty).ToList();
            Assert.DoesNotContain(referenced, name => name.StartsWith("MediatR", StringComparison.OrdinalIgnoreCase));
            Assert.DoesNotContain(referenced, name => name.StartsWith("AutoMapper", StringComparison.OrdinalIgnoreCase));
        }

        var typeCheck = Types.InAssemblies(AllMonolithAssemblies)
            .ShouldNot()
            .HaveDependencyOnAny("MediatR", "AutoMapper")
            .GetResult();

        Assert.True(typeCheck.IsSuccessful, FormatFailingTypes(typeCheck));
    }

    public static TheoryData<Assembly, string> ModuleDomainNamespaces() => new()
    {
        { ClientsAssembly, "OnlineBanking.Module.Clients.Domain" },
        { AccountsAssembly, "OnlineBanking.Module.Accounts.Domain" },
        { TransactionsAssembly, "OnlineBanking.Module.Transactions.Domain" },
        { NotificationsAssembly, "OnlineBanking.Module.Notifications.Domain" }
    };

    public static TheoryData<Assembly, string> ModuleApplicationNamespaces() => new()
    {
        { ClientsAssembly, "OnlineBanking.Module.Clients.Application" },
        { AccountsAssembly, "OnlineBanking.Module.Accounts.Application" },
        { TransactionsAssembly, "OnlineBanking.Module.Transactions.Application" },
        { NotificationsAssembly, "OnlineBanking.Module.Notifications.Application" }
    };

    private static string FormatFailingTypes(TestResult result) =>
        result.FailingTypeNames is { Count: > 0 }
            ? $"Failing types: {string.Join(", ", result.FailingTypeNames)}"
            : string.Empty;
}
