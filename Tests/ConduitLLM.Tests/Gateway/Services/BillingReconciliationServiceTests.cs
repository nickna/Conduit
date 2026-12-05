using ConduitLLM.Configuration;
using ConduitLLM.Configuration.Entities;
using ConduitLLM.Configuration.Enums;
using ConduitLLM.Configuration.Options;
using ConduitLLM.Gateway.Interfaces;
using ConduitLLM.Gateway.Services;
using ConduitLLM.Tests.TestInfrastructure;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Moq;

namespace ConduitLLM.Tests.Gateway.Services;

public sealed class BillingReconciliationServiceTests : IDisposable
{
    private readonly DbContextOptions<ConduitDbContext> _dbOptions;
    private readonly ConduitDbContext _context;
    private readonly Mock<IOperationalAlertPublisher> _alerts = new();
    private readonly BillingReconciliationService _service;
    private readonly DateTime _window = new(2026, 7, 19, 10, 0, 0, DateTimeKind.Utc);
    private readonly SqliteTestDatabase _database;

    public BillingReconciliationServiceTests()
    {
        _database = new SqliteTestDatabase();
        _dbOptions = _database.Options;
        _context = _database.CreateContext();
        var factory = new Mock<IDbContextFactory<ConduitDbContext>>();
        factory.Setup(x => x.CreateDbContextAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync(() => _database.CreateContext());
        _service = new BillingReconciliationService(
            factory.Object,
            _alerts.Object,
            Options.Create(new BillingReconciliationOptions()),
            Mock.Of<ILogger<BillingReconciliationService>>());
    }

    [Fact]
    public async Task MatchingRequestAndLedger_DoNotCreateAnomaly()
    {
        await SeedAsync(requestCost: 1.25m, ledgerCost: 1.25m);

        await _service.ReconcileWindowAsync(_context, _window, _window.AddHours(1), CancellationToken.None);

        Assert.Empty(await _context.BillingAuditEvents.ToListAsync());
        _alerts.Verify(x => x.Raise(
            It.IsAny<OperationalAlertSeverity>(),
            It.IsAny<string>(),
            It.IsAny<string>(),
            It.IsAny<string>(),
            It.IsAny<IReadOnlyDictionary<string, object>>()), Times.Never);
    }

    [Fact]
    public async Task MissingLedgerDebit_CreatesDurableAnomalyAndAlert()
    {
        await SeedAsync(requestCost: 1.25m, ledgerCost: null);

        await _service.ReconcileWindowAsync(_context, _window, _window.AddHours(1), CancellationToken.None);

        var anomaly = Assert.Single(await _context.BillingAuditEvents.ToListAsync());
        Assert.Equal(BillingAuditEventType.BillingReconciliationMismatch, anomaly.EventType);
        Assert.Equal(10, anomaly.VirtualKeyGroupId);
        Assert.Equal(1.25m, anomaly.CalculatedCost);
        Assert.Contains("ledgerDifference", anomaly.MetadataJson);
        _alerts.Verify(x => x.Raise(
            OperationalAlertSeverity.Critical,
            "BillingReconciliation",
            It.IsAny<string>(),
            It.IsAny<string>(),
            It.IsAny<IReadOnlyDictionary<string, object>>()), Times.Once);
    }

    [Fact]
    public async Task ProviderMarkupDrift_IsDetectedIndependentlyOfLedger()
    {
        await SeedAsync(
            requestCost: 1m,
            ledgerCost: 1m,
            providerCost: 1m,
            providerMarkup: 1.2m);

        await _service.ReconcileWindowAsync(_context, _window, _window.AddHours(1), CancellationToken.None);

        var anomaly = Assert.Single(await _context.BillingAuditEvents.ToListAsync());
        Assert.Contains("providerDifference", anomaly.MetadataJson);
        Assert.Equal(0.2m, anomaly.CalculatedCost);
    }

    [Fact]
    public async Task DifferenceMustExceedBothThresholds()
    {
        await SeedAsync(requestCost: 1m, ledgerCost: 0.995m);

        await _service.ReconcileWindowAsync(_context, _window, _window.AddHours(1), CancellationToken.None);

        Assert.Empty(await _context.BillingAuditEvents.ToListAsync());
    }

    [Fact]
    public async Task BatchChargesStayWithTheOriginalGroupAfterKeyReassignment()
    {
        await SeedAsync(requestCost: 1m, ledgerCost: 1m);
        var request = await _context.RequestLogs.SingleAsync();
        request.BillingVirtualKeyGroupId = 10;
        var key = await _context.VirtualKeys.SingleAsync();
        var destination = new VirtualKeyGroup { Id = 11, GroupName = "new-owner" };
        _context.VirtualKeyGroups.Add(destination);
        key.VirtualKeyGroup = destination;
        await _context.SaveChangesAsync();
        Assert.Equal(11, key.VirtualKeyGroupId);

        await _service.ReconcileWindowAsync(_context, _window, _window.AddHours(1), CancellationToken.None);

        Assert.Empty(await _context.BillingAuditEvents.ToListAsync());
    }

    [Theory]
    [InlineData("held", false)]
    [InlineData("receipt-before-checkpoint", false)]
    [InlineData("settled-without-debit", true)]
    [InlineData("orphan-log", true)]
    [InlineData("unrelated-sync-drift", true)]
    public async Task OnlyLinkedUnsettledBatchChargesWithoutAReceiptAreDeferred(string scenario, bool mismatch)
    {
        await SeedAsync(requestCost: 1m, ledgerCost: null);
        var log = await _context.RequestLogs.SingleAsync();
        log.BillingVirtualKeyGroupId = 10;
        log.RequestType = "batch";
        _context.BatchFiles.Add(new BatchFile
        {
            Id = "input", VirtualKeyId = 20, ObjectKey = "private", FileName = "input.jsonl",
            CreatedAt = _window, ExpiresAt = _window.AddDays(1)
        });
        _context.BatchJobs.Add(new BatchJob
        {
            Id = "job", VirtualKeyId = 20, VirtualKeyGroupId = 10, InputFileId = "input",
            ModelAlias = "model", ProviderModel = "provider-model", Endpoint = "/v1/chat/completions",
            CompletionWindow = "24h", PricingJson = "{}", BillingRequestId = "bill-job",
            State = BatchJobState.Expired, CompletedAt = _window, CreatedAt = _window, UpdatedAt = _window,
            Settlement = scenario == "settled-without-debit" ? BatchSettlementState.Settled : BatchSettlementState.NeedsReconciliation,
            TotalCount = 1, CompletedCount = 1
        });
        if (scenario != "settled-without-debit")
            _context.Add(new BatchBillingOwner { JobId = "job", VirtualKeyId = 20, VirtualKeyGroupId = 10 });
        _context.BatchItems.Add(new BatchItem
        {
            JobId = "job", CustomId = "row", LineNumber = 1, Outcome = BatchItemOutcome.Succeeded, Cost = 1,
            RequestLogId = scenario == "orphan-log" ? null : log.Id
        });
        if (scenario == "receipt-before-checkpoint")
            _context.VirtualKeyGroupTransactions.Add(new VirtualKeyGroupTransaction
            {
                VirtualKeyGroupId = 10, TransactionType = TransactionType.Debit, Amount = 1,
                ReferenceType = ReferenceType.System, ReferenceId = "bill-job", IdempotencyKey = "batch-job:bill-job",
                BillingWindowStartUtc = _window
            });
        if (scenario == "unrelated-sync-drift")
            _context.RequestLogs.Add(new RequestLog
            {
                VirtualKeyId = 20, ModelName = "sync", RequestType = "chat", Cost = 2,
                Timestamp = _window, BilledAtUtc = _window
            });
        await _context.SaveChangesAsync();

        await _service.ReconcileWindowAsync(_context, _window, _window.AddHours(1), CancellationToken.None);

        Assert.Equal(mismatch ? 1 : 0, await _context.BillingAuditEvents.CountAsync());
    }

    private async Task SeedAsync(
        decimal requestCost,
        decimal? ledgerCost,
        decimal? providerCost = null,
        decimal? providerMarkup = null)
    {
        var group = new VirtualKeyGroup { Id = 10, GroupName = "test", Balance = 100 };
        var key = new VirtualKey
        {
            Id = 20,
            KeyName = "key",
            KeyHash = "hash",
            VirtualKeyGroupId = group.Id,
            VirtualKeyGroup = group
        };
        _context.VirtualKeyGroups.Add(group);
        _context.VirtualKeys.Add(key);
        _context.RequestLogs.Add(new RequestLog
        {
            VirtualKeyId = key.Id,
            VirtualKey = key,
            ModelName = "model",
            RequestType = "chat",
            Cost = requestCost,
            Timestamp = _window.AddMinutes(2),
            BilledAtUtc = _window.AddMinutes(2),
            BillingMethod = providerCost.HasValue ? RequestBillingMethod.ProviderReportedCost : RequestBillingMethod.ModelCost,
            ProviderReportedCostUsd = providerCost,
            ProviderCostMarkupMultiplier = providerMarkup
        });

        if (ledgerCost.HasValue)
        {
            _context.VirtualKeyGroupTransactions.Add(new VirtualKeyGroupTransaction
            {
                VirtualKeyGroupId = group.Id,
                VirtualKeyGroup = group,
                TransactionType = TransactionType.Debit,
                ReferenceType = ReferenceType.VirtualKey,
                Amount = ledgerCost.Value,
                BalanceAfter = 100 - ledgerCost.Value,
                BillingWindowStartUtc = _window
            });
        }

        await _context.SaveChangesAsync();
    }

    public void Dispose()
    {
        _context.Dispose();
        _database.Dispose();
    }
}
