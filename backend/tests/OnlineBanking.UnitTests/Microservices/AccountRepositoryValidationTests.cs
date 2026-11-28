extern alias AccountService;

using Microsoft.EntityFrameworkCore;
using OnlineBanking.Shared.Contracts;
using OnlineBanking.Shared.Results;
using OnlineBanking.Shared.Time;
using AccountRepositoryImpl = AccountService::OnlineBanking.AccountService.Data.Repositories.AccountRepository;
using AccountsServiceDbContext = AccountService::OnlineBanking.AccountService.Data.AccountsDbContext;

namespace OnlineBanking.UnitTests.Microservices;

public sealed class AccountRepositoryValidationTests
{
    [Fact]
    public async Task ExecuteAtomicTransferAsync_EmptyTransactionId_FailsValidationBeforeDbAccess()
    {
        await using var dbContext = CreateUnusedDbContext();
        var repo = CreateRepository(dbContext);

        var result = await repo.ExecuteAtomicTransferAsync(
            new TransferExecutionRequest(Guid.Empty, Guid.NewGuid(), Guid.NewGuid(), 100.00m, "UAH", 0m));

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorType.Validation, result.Error.Type);
        Assert.Equal("Accounts.InvalidTransactionId", result.Error.Code);
    }

    [Fact]
    public async Task ExecuteAtomicTransferAsync_SameAccount_FailsValidationBeforeDbAccess()
    {
        await using var dbContext = CreateUnusedDbContext();
        var repo = CreateRepository(dbContext);
        var accountId = Guid.NewGuid();

        var result = await repo.ExecuteAtomicTransferAsync(
            new TransferExecutionRequest(Guid.NewGuid(), accountId, accountId, 100.00m, "UAH", 0m));

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorType.Validation, result.Error.Type);
        Assert.Equal("Accounts.SameAccount", result.Error.Code);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-50)]
    [InlineData(10.123)]
    public async Task ExecuteAtomicTransferAsync_InvalidAmount_FailsValidationBeforeDbAccess(decimal amount)
    {
        await using var dbContext = CreateUnusedDbContext();
        var repo = CreateRepository(dbContext);

        var result = await repo.ExecuteAtomicTransferAsync(
            new TransferExecutionRequest(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), amount, "UAH", 0m));

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorType.Validation, result.Error.Type);
        Assert.Equal("Accounts.InvalidAmount", result.Error.Code);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(1.999)]
    public async Task ExecuteAtomicTransferAsync_InvalidFeeAmount_FailsValidationBeforeDbAccess(decimal feeAmount)
    {
        await using var dbContext = CreateUnusedDbContext();
        var repo = CreateRepository(dbContext);

        var result = await repo.ExecuteAtomicTransferAsync(
            new TransferExecutionRequest(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), 100.00m, "UAH", feeAmount));

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorType.Validation, result.Error.Type);
        Assert.Equal("Accounts.InvalidFeeAmount", result.Error.Code);
    }

    private static AccountsServiceDbContext CreateUnusedDbContext() =>
        new(new DbContextOptionsBuilder<AccountsServiceDbContext>()
            .UseNpgsql("Host=localhost;Database=unused")
            .Options);

    private static AccountRepositoryImpl CreateRepository(AccountsServiceDbContext dbContext) =>
        new(dbContext, new StubDateTimeProvider(DateTimeOffset.UtcNow));

    private sealed class StubDateTimeProvider(DateTimeOffset utcNow) : IDateTimeProvider
    {
        public DateTimeOffset UtcNow { get; } = utcNow;
    }
}
