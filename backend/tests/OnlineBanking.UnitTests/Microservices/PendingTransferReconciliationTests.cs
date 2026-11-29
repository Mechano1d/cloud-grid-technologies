extern alias TransactionService;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using OnlineBanking.Module.Transactions.Application.Abstractions;
using OnlineBanking.Module.Transactions.Domain;
using OnlineBanking.ServiceChassis.Http;
using OnlineBanking.Shared.Contracts;
using OnlineBanking.Shared.Events;
using OnlineBanking.Shared.Results;
using OnlineBanking.Shared.Time;
using ReconciliationOptions = TransactionService::OnlineBanking.TransactionService.Orchestration.PendingTransferReconciliationOptions;
using ReconciliationProcessor = TransactionService::OnlineBanking.TransactionService.Orchestration.PendingTransferReconciliationProcessor;
using TransactionsServiceDbContext = TransactionService::OnlineBanking.TransactionService.Data.TransactionsDbContext;

namespace OnlineBanking.UnitTests.Microservices;

public sealed class PendingTransferReconciliationTests
{
    private static readonly DateTimeOffset BaseNow = new(2026, 11, 28, 15, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task ReconcileCandidatesAsync_ConfirmedExecuted_CompletesTransactionAndEnqueuesEvent()
    {
        var pending = CreatePendingTransaction(BaseNow.AddSeconds(-30));
        var repo = new InMemoryTransactionRepository(pending);
        var outbox = new RecordingOutbox();
        var unitOfWork = new TrackingUnitOfWork();
        var toClientId = Guid.NewGuid();

        var accountsApi = new StubAccountsApi((_, _) => Task.FromResult<TransferExecutionResult?>(
            new TransferExecutionResult(
                pending.FromAccountId,
                pending.ToAccountId,
                pending.InitiatedByClientId,
                toClientId,
                pending.Currency,
                pending.Amount,
                pending.FeeAmount)));

        var processor = CreateProcessor(repo, accountsApi, outbox, unitOfWork, BaseNow);
        var resolved = await processor.ReconcileCandidatesAsync([pending]);

        Assert.Equal(1, resolved);
        Assert.Equal(TransactionStatus.Completed, pending.Status);
        Assert.Equal(1, unitOfWork.CommittedTransactions);
        var completed = Assert.IsType<PaymentCompletedEvent>(Assert.Single(outbox.Events));
        Assert.Equal(pending.Id, completed.TransactionId);
        Assert.Equal(toClientId, completed.ToClientId);
    }

    [Fact]
    public async Task ReconcileCandidatesAsync_NotFoundBeforeMaxAge_KeepsPending()
    {
        var pending = CreatePendingTransaction(BaseNow.AddSeconds(-40));
        var repo = new InMemoryTransactionRepository(pending);
        var outbox = new RecordingOutbox();
        var unitOfWork = new TrackingUnitOfWork();
        var accountsApi = new StubAccountsApi((_, _) => Task.FromResult<TransferExecutionResult?>(null));

        var processor = CreateProcessor(repo, accountsApi, outbox, unitOfWork, BaseNow, maxPendingAgeSeconds: 300);
        var resolved = await processor.ReconcileCandidatesAsync([pending]);

        Assert.Equal(0, resolved);
        Assert.Equal(TransactionStatus.Pending, pending.Status);
        Assert.Equal(0, unitOfWork.CommittedTransactions);
        Assert.Empty(outbox.Events);
    }

    [Fact]
    public async Task ReconcileCandidatesAsync_NotFoundPastMaxAge_MarksFailedTimedOutAndEnqueuesEvent()
    {
        var pending = CreatePendingTransaction(BaseNow.AddSeconds(-350));
        var repo = new InMemoryTransactionRepository(pending);
        var outbox = new RecordingOutbox();
        var unitOfWork = new TrackingUnitOfWork();
        var accountsApi = new StubAccountsApi((_, _) => Task.FromResult<TransferExecutionResult?>(null));

        var processor = CreateProcessor(repo, accountsApi, outbox, unitOfWork, BaseNow, maxPendingAgeSeconds: 300);
        var resolved = await processor.ReconcileCandidatesAsync([pending]);

        Assert.Equal(1, resolved);
        Assert.Equal(TransactionStatus.Failed, pending.Status);
        Assert.Equal("Transactions.ReconciliationTimedOut", pending.FailureCode);
        Assert.Equal(1, unitOfWork.CommittedTransactions);
        var failed = Assert.IsType<PaymentFailedEvent>(Assert.Single(outbox.Events));
        Assert.Equal("Transactions.ReconciliationTimedOut", failed.FailureCode);
    }

    [Fact]
    public async Task ReconcileCandidatesAsync_DownstreamUnavailable_DefersWithoutFailingTransaction()
    {
        var pending = CreatePendingTransaction(BaseNow.AddSeconds(-400));
        var repo = new InMemoryTransactionRepository(pending);
        var outbox = new RecordingOutbox();
        var unitOfWork = new TrackingUnitOfWork();
        var accountsApi = new StubAccountsApi((_, _) =>
            Task.FromException<TransferExecutionResult?>(new DownstreamServiceException("AccountService", "Unavailable")));

        var processor = CreateProcessor(repo, accountsApi, outbox, unitOfWork, BaseNow, maxPendingAgeSeconds: 300);
        var resolved = await processor.ReconcileCandidatesAsync([pending]);

        Assert.Equal(0, resolved);
        Assert.Equal(TransactionStatus.Pending, pending.Status);
        Assert.Equal(0, unitOfWork.CommittedTransactions);
        Assert.Empty(outbox.Events);
    }

    [Fact]
    public async Task ReconcileCandidatesAsync_AlreadyCompletedByConcurrentReplica_SkipsWithoutDuplicateEvent()
    {
        var candidate = CreatePendingTransaction(BaseNow.AddSeconds(-30));
        var alreadyCompleted = CreatePendingTransaction(BaseNow.AddSeconds(-30), candidate.Id);
        alreadyCompleted.MarkCompleted(BaseNow.AddSeconds(-5));

        var repo = new InMemoryTransactionRepository(alreadyCompleted);
        var outbox = new RecordingOutbox();
        var unitOfWork = new TrackingUnitOfWork();
        var accountsApi = new StubAccountsApi((_, _) => Task.FromResult<TransferExecutionResult?>(
            new TransferExecutionResult(
                alreadyCompleted.FromAccountId,
                alreadyCompleted.ToAccountId,
                alreadyCompleted.InitiatedByClientId,
                Guid.NewGuid(),
                alreadyCompleted.Currency,
                alreadyCompleted.Amount,
                alreadyCompleted.FeeAmount)));

        var processor = CreateProcessor(repo, accountsApi, outbox, unitOfWork, BaseNow);
        var resolved = await processor.ReconcileCandidatesAsync([candidate]);

        Assert.Equal(0, resolved);
        Assert.Equal(0, unitOfWork.CommittedTransactions);
        Assert.Empty(outbox.Events);
    }

    private static Transaction CreatePendingTransaction(DateTimeOffset createdAtUtc, Guid? id = null) =>
        Transaction.CreatePending(
            Guid.NewGuid(),
            Guid.NewGuid(),
            Guid.NewGuid(),
            "UA213223130000026007233566002",
            175.00m,
            "UAH",
            "Pending transfer",
            $"idem-{Guid.NewGuid():N}",
            createdAtUtc,
            id: id).Value;

    private static ReconciliationProcessor CreateProcessor(
        ITransactionRepository repo,
        IAccountsApi accountsApi,
        IIntegrationEventOutbox outbox,
        IUnitOfWork unitOfWork,
        DateTimeOffset nowUtc,
        int maxPendingAgeSeconds = 300)
    {
        var dbOptions = new DbContextOptionsBuilder<TransactionsServiceDbContext>()
            .UseNpgsql("Host=localhost;Database=unused")
            .Options;
        var dbContext = new TransactionsServiceDbContext(dbOptions);

        return new ReconciliationProcessor(
            dbContext,
            repo,
            accountsApi,
            outbox,
            unitOfWork,
            new StubDateTimeProvider(nowUtc),
            Options.Create(new ReconciliationOptions
            {
                Enabled = true,
                GracePeriodSeconds = 15,
                MaxPendingAgeSeconds = maxPendingAgeSeconds
            }),
            NullLogger<ReconciliationProcessor>.Instance);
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
        public int CommittedTransactions { get; private set; }

        public Task<ITransactionScope> BeginTransactionAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<ITransactionScope>(new Scope(this));

        private sealed class Scope(TrackingUnitOfWork owner) : ITransactionScope
        {
            private bool _finished;

            public Task CommitAsync(CancellationToken cancellationToken = default)
            {
                if (!_finished)
                {
                    _finished = true;
                    owner.CommittedTransactions++;
                }

                return Task.CompletedTask;
            }

            public Task RollbackAsync(CancellationToken cancellationToken = default)
            {
                _finished = true;
                return Task.CompletedTask;
            }

            public ValueTask DisposeAsync()
            {
                _finished = true;
                return ValueTask.CompletedTask;
            }
        }
    }

    private sealed class InMemoryTransactionRepository(params Transaction[] transactions) : ITransactionRepository
    {
        private readonly Dictionary<Guid, Transaction> _items = transactions.ToDictionary(t => t.Id);

        public Task<Transaction?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default) =>
            Task.FromResult(_items.GetValueOrDefault(id));

        public Task<Transaction?> GetByIdempotencyKeyAsync(Guid initiatedByClientId, string idempotencyKey, CancellationToken cancellationToken = default) =>
            Task.FromResult<Transaction?>(null);

        public Task<(IReadOnlyList<Transaction> Items, int TotalCount)> ListPageAsync(IReadOnlyCollection<Guid>? accountIds, int page, int pageSize, CancellationToken cancellationToken = default) =>
            Task.FromResult<(IReadOnlyList<Transaction>, int)>(([], 0));

        public Task<AccountAggregatesResult> GetAccountAggregatesAsync(Guid accountId, DateTimeOffset fromUtc, DateTimeOffset toUtc, CancellationToken cancellationToken = default) =>
            Task.FromResult(new AccountAggregatesResult(0m, 0m, 0m, 0, 0, []));

        public Task AddAsync(Transaction transaction, CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task SaveChangesAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;
        public Task<bool> TrySaveChangesAsync(CancellationToken cancellationToken = default) => Task.FromResult(true);
    }

    private sealed class StubAccountsApi(
        Func<Guid, CancellationToken, Task<TransferExecutionResult?>> onGetExecutedTransfer) : IAccountsApi
    {
        public Task<AccountSummaryDto?> GetByIdAsync(Guid accountId, CancellationToken cancellationToken = default) =>
            Task.FromResult<AccountSummaryDto?>(null);

        public Task<AccountSummaryDto?> GetByIbanAsync(string iban, CancellationToken cancellationToken = default) =>
            Task.FromResult<AccountSummaryDto?>(null);

        public Task<IReadOnlyList<Guid>> GetAccountIdsByClientAsync(Guid clientId, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<Guid>>([]);

        public Task<Result<TransferExecutionResult>> ExecuteTransferAsync(TransferExecutionRequest request, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<TransferExecutionResult?> GetExecutedTransferAsync(Guid transactionId, CancellationToken cancellationToken = default) =>
            onGetExecutedTransfer(transactionId, cancellationToken);
    }
}
