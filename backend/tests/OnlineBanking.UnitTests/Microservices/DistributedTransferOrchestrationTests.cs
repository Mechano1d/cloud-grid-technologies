extern alias TransactionService;

using Microsoft.Extensions.Logging.Abstractions;
using OnlineBanking.Module.Transactions.Application.Abstractions;
using OnlineBanking.Module.Transactions.Domain;
using OnlineBanking.ServiceChassis.Http;
using OnlineBanking.Shared.Contracts;
using OnlineBanking.Shared.Events;
using OnlineBanking.Shared.Results;
using OnlineBanking.Shared.Time;
using Polly.Timeout;
using DistributedCoordinator = TransactionService::OnlineBanking.TransactionService.Orchestration.DistributedTransferExecutionCoordinator;

namespace OnlineBanking.UnitTests.Microservices;

public sealed class DistributedTransferOrchestrationTests
{
    private static readonly DateTimeOffset BaseNow = new(2026, 11, 28, 14, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task ExecuteAsync_Success_CallsAccountServiceOutsideTransaction_AndCommitsCompletedEvent()
    {
        var txEntity = CreatePendingTransaction();
        var repo = new InMemoryTransactionRepository();
        var outbox = new RecordingOutbox();
        var unitOfWork = new TrackingUnitOfWork();
        var wasTransactionActiveDuringHttp = false;

        var accountsApi = new StubAccountsApi
        {
            OnExecuteTransfer = (req, _) =>
            {
                wasTransactionActiveDuringHttp = unitOfWork.ActiveTransactions > 0;
                return Task.FromResult(Result.Success(new TransferExecutionResult(
                    req.FromAccountId,
                    req.ToAccountId,
                    txEntity.InitiatedByClientId,
                    Guid.NewGuid(),
                    req.ExpectedCurrency,
                    req.Amount,
                    req.FeeAmount)));
            }
        };

        var coordinator = CreateCoordinator(repo, accountsApi, outbox, unitOfWork);
        var result = await coordinator.ExecuteAsync(
            txEntity,
            txEntity.InitiatedByClientId,
            txEntity.FromAccountId,
            txEntity.ToAccountId,
            txEntity.Amount,
            txEntity.Currency,
            txEntity.FeeAmount);

        Assert.True(result.IsSuccess);
        Assert.False(wasTransactionActiveDuringHttp);
        Assert.Equal(TransactionStatus.Completed, txEntity.Status);
        Assert.Equal(1, unitOfWork.CommittedTransactions);
        Assert.Equal(1, repo.SaveCount);
        var evt = Assert.Single(outbox.Events);
        var completed = Assert.IsType<PaymentCompletedEvent>(evt);
        Assert.Equal(txEntity.Id, completed.TransactionId);
        Assert.Equal("corr-test-1", completed.CorrelationId);
    }

    [Fact]
    public async Task ExecuteAsync_BusinessFailure_MarksFailedAndPreservesDomainError()
    {
        var txEntity = CreatePendingTransaction();
        var repo = new InMemoryTransactionRepository();
        var outbox = new RecordingOutbox();
        var unitOfWork = new TrackingUnitOfWork();
        var businessError = DomainError.Conflict("Accounts.InsufficientFunds", "Insufficient available funds.");

        var accountsApi = new StubAccountsApi
        {
            OnExecuteTransfer = (_, _) => Task.FromResult(Result.Failure<TransferExecutionResult>(businessError))
        };

        var coordinator = CreateCoordinator(repo, accountsApi, outbox, unitOfWork);
        var result = await coordinator.ExecuteAsync(
            txEntity,
            txEntity.InitiatedByClientId,
            txEntity.FromAccountId,
            txEntity.ToAccountId,
            txEntity.Amount,
            txEntity.Currency,
            txEntity.FeeAmount);

        Assert.True(result.IsFailure);
        Assert.Equal(businessError, result.Error);
        Assert.Equal(TransactionStatus.Failed, txEntity.Status);
        Assert.Equal("Accounts.InsufficientFunds", txEntity.FailureCode);
        Assert.Equal(1, unitOfWork.CommittedTransactions);
        var failed = Assert.IsType<PaymentFailedEvent>(Assert.Single(outbox.Events));
        Assert.Equal("Accounts.InsufficientFunds", failed.FailureCode);
    }

    [Fact]
    public async Task ExecuteAsync_AmbiguousTimeout_ReconcilesCommittedTransfer_ToCompleted()
    {
        var txEntity = CreatePendingTransaction();
        var repo = new InMemoryTransactionRepository();
        var outbox = new RecordingOutbox();
        var unitOfWork = new TrackingUnitOfWork();
        var toClientId = Guid.NewGuid();

        var accountsApi = new StubAccountsApi
        {
            OnExecuteTransfer = (_, _) => Task.FromException<Result<TransferExecutionResult>>(
                new DownstreamServiceException("AccountService", "Timeout waiting for transfer response.", new TimeoutRejectedException())),
            OnGetExecutedTransfer = (txId, _) => Task.FromResult<TransferExecutionResult?>(
                new TransferExecutionResult(
                    txEntity.FromAccountId,
                    txEntity.ToAccountId,
                    txEntity.InitiatedByClientId,
                    toClientId,
                    txEntity.Currency,
                    txEntity.Amount,
                    txEntity.FeeAmount))
        };

        var coordinator = CreateCoordinator(repo, accountsApi, outbox, unitOfWork);
        var result = await coordinator.ExecuteAsync(
            txEntity,
            txEntity.InitiatedByClientId,
            txEntity.FromAccountId,
            txEntity.ToAccountId,
            txEntity.Amount,
            txEntity.Currency,
            txEntity.FeeAmount);

        Assert.True(result.IsSuccess);
        Assert.Equal(TransactionStatus.Completed, txEntity.Status);
        Assert.Equal(1, unitOfWork.CommittedTransactions);
        var completed = Assert.IsType<PaymentCompletedEvent>(Assert.Single(outbox.Events));
        Assert.Equal(toClientId, completed.ToClientId);
    }

    [Fact]
    public async Task ExecuteAsync_AmbiguousTimeout_ConfirmedNotExecuted_MarksFailedUnavailable()
    {
        var txEntity = CreatePendingTransaction();
        var repo = new InMemoryTransactionRepository();
        var outbox = new RecordingOutbox();
        var unitOfWork = new TrackingUnitOfWork();

        var accountsApi = new StubAccountsApi
        {
            OnExecuteTransfer = (_, _) => Task.FromException<Result<TransferExecutionResult>>(
                new DownstreamServiceException("AccountService", "Downstream request failed.")),
            OnGetExecutedTransfer = (_, _) => Task.FromResult<TransferExecutionResult?>(null)
        };

        var coordinator = CreateCoordinator(repo, accountsApi, outbox, unitOfWork);
        var result = await coordinator.ExecuteAsync(
            txEntity,
            txEntity.InitiatedByClientId,
            txEntity.FromAccountId,
            txEntity.ToAccountId,
            txEntity.Amount,
            txEntity.Currency,
            txEntity.FeeAmount);

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorType.Unavailable, result.Error.Type);
        Assert.Equal("Transactions.AccountServiceUnavailable", result.Error.Code);
        Assert.Equal(TransactionStatus.Failed, txEntity.Status);
        Assert.Equal(ErrorType.Unavailable, txEntity.FailureErrorType);
        Assert.IsType<PaymentFailedEvent>(Assert.Single(outbox.Events));
    }

    [Fact]
    public async Task ExecuteAsync_ReconciliationAlsoUnavailable_NeverLeavesPending_AndMarksIndeterminate()
    {
        var txEntity = CreatePendingTransaction();
        var repo = new InMemoryTransactionRepository();
        var outbox = new RecordingOutbox();
        var unitOfWork = new TrackingUnitOfWork();

        var accountsApi = new StubAccountsApi
        {
            OnExecuteTransfer = (_, _) => Task.FromException<Result<TransferExecutionResult>>(
                new DownstreamServiceException("AccountService", "Primary call timed out.")),
            OnGetExecutedTransfer = (_, _) => Task.FromException<TransferExecutionResult?>(
                new DownstreamServiceException("AccountService", "Reconciliation also timed out."))
        };

        var coordinator = CreateCoordinator(repo, accountsApi, outbox, unitOfWork);
        var result = await coordinator.ExecuteAsync(
            txEntity,
            txEntity.InitiatedByClientId,
            txEntity.FromAccountId,
            txEntity.ToAccountId,
            txEntity.Amount,
            txEntity.Currency,
            txEntity.FeeAmount);

        Assert.True(result.IsFailure);
        Assert.Equal(ErrorType.Unavailable, result.Error.Type);
        Assert.Equal("Transactions.ExecutionIndeterminate", result.Error.Code);
        Assert.Equal(TransactionStatus.Failed, txEntity.Status);
        Assert.Equal(1, unitOfWork.CommittedTransactions);
        var failed = Assert.IsType<PaymentFailedEvent>(Assert.Single(outbox.Events));
        Assert.Equal("Transactions.ExecutionIndeterminate", failed.FailureCode);
    }

    private static Transaction CreatePendingTransaction() =>
        Transaction.CreatePending(
            Guid.NewGuid(),
            Guid.NewGuid(),
            Guid.NewGuid(),
            "UA213223130000026007233566002",
            250.00m,
            "UAH",
            "Test transfer",
            "idem-1",
            BaseNow).Value;

    private static DistributedCoordinator CreateCoordinator(
        ITransactionRepository repo,
        IAccountsApi accountsApi,
        IIntegrationEventOutbox outbox,
        IUnitOfWork unitOfWork) =>
        new(
            repo,
            accountsApi,
            outbox,
            unitOfWork,
            new StubCorrelationContext("corr-test-1"),
            new StubDateTimeProvider(BaseNow.AddSeconds(1)),
            NullLogger<DistributedCoordinator>.Instance);

    private sealed class StubCorrelationContext(string correlationId) : ICorrelationContext
    {
        public string CorrelationId { get; } = correlationId;
    }

    private sealed class StubDateTimeProvider(DateTimeOffset utcNow) : IDateTimeProvider
    {
        public DateTimeOffset UtcNow { get; } = utcNow;
    }

    private sealed class RecordingOutbox : IIntegrationEventOutbox
    {
        public List<IIntegrationEvent> Events { get; } = [];

        public Task EnqueueAsync(IIntegrationEvent integrationEvent, CancellationToken cancellationToken = default)
        {
            Events.Add(integrationEvent);
            return Task.CompletedTask;
        }
    }

    private sealed class TrackingUnitOfWork : IUnitOfWork
    {
        public int ActiveTransactions { get; private set; }
        public int CommittedTransactions { get; private set; }

        public Task<ITransactionScope> BeginTransactionAsync(CancellationToken cancellationToken = default)
        {
            ActiveTransactions++;
            return Task.FromResult<ITransactionScope>(new Scope(this));
        }

        private sealed class Scope(TrackingUnitOfWork owner) : ITransactionScope
        {
            private bool _finished;

            public Task CommitAsync(CancellationToken cancellationToken = default)
            {
                if (!_finished)
                {
                    _finished = true;
                    owner.ActiveTransactions--;
                    owner.CommittedTransactions++;
                }

                return Task.CompletedTask;
            }

            public Task RollbackAsync(CancellationToken cancellationToken = default)
            {
                if (!_finished)
                {
                    _finished = true;
                    owner.ActiveTransactions--;
                }

                return Task.CompletedTask;
            }

            public ValueTask DisposeAsync()
            {
                if (!_finished)
                {
                    _finished = true;
                    owner.ActiveTransactions--;
                }

                return ValueTask.CompletedTask;
            }
        }
    }

    private sealed class InMemoryTransactionRepository : ITransactionRepository
    {
        public int SaveCount { get; private set; }

        public Task<Transaction?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default) =>
            Task.FromResult<Transaction?>(null);

        public Task<Transaction?> GetByIdempotencyKeyAsync(Guid initiatedByClientId, string idempotencyKey, CancellationToken cancellationToken = default) =>
            Task.FromResult<Transaction?>(null);

        public Task<(IReadOnlyList<Transaction> Items, int TotalCount)> ListPageAsync(IReadOnlyCollection<Guid>? accountIds, int page, int pageSize, CancellationToken cancellationToken = default) =>
            Task.FromResult<(IReadOnlyList<Transaction>, int)>(([], 0));

        public Task<AccountAggregatesResult> GetAccountAggregatesAsync(Guid accountId, DateTimeOffset fromUtc, DateTimeOffset toUtc, CancellationToken cancellationToken = default) =>
            Task.FromResult(new AccountAggregatesResult(0m, 0m, 0m, 0, 0, []));

        public Task AddAsync(Transaction transaction, CancellationToken cancellationToken = default) => Task.CompletedTask;

        public Task SaveChangesAsync(CancellationToken cancellationToken = default)
        {
            SaveCount++;
            return Task.CompletedTask;
        }

        public Task<bool> TrySaveChangesAsync(CancellationToken cancellationToken = default) => Task.FromResult(true);
    }

    private sealed class StubAccountsApi : IAccountsApi
    {
        public Func<TransferExecutionRequest, CancellationToken, Task<Result<TransferExecutionResult>>>? OnExecuteTransfer { get; init; }
        public Func<Guid, CancellationToken, Task<TransferExecutionResult?>>? OnGetExecutedTransfer { get; init; }

        public Task<AccountSummaryDto?> GetByIdAsync(Guid accountId, CancellationToken cancellationToken = default) =>
            Task.FromResult<AccountSummaryDto?>(null);

        public Task<AccountSummaryDto?> GetByIbanAsync(string iban, CancellationToken cancellationToken = default) =>
            Task.FromResult<AccountSummaryDto?>(null);

        public Task<IReadOnlyList<Guid>> GetAccountIdsByClientAsync(Guid clientId, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<Guid>>([]);

        public Task<Result<TransferExecutionResult>> ExecuteTransferAsync(TransferExecutionRequest request, CancellationToken cancellationToken = default) =>
            OnExecuteTransfer is not null
                ? OnExecuteTransfer(request, cancellationToken)
                : throw new NotSupportedException();

        public Task<TransferExecutionResult?> GetExecutedTransferAsync(Guid transactionId, CancellationToken cancellationToken = default) =>
            OnGetExecutedTransfer is not null
                ? OnGetExecutedTransfer(transactionId, cancellationToken)
                : Task.FromResult<TransferExecutionResult?>(null);
    }
}
