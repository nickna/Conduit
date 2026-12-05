using ConduitLLM.Configuration.Entities;
using ConduitLLM.Configuration.Enums;
using ConduitLLM.Configuration.Interfaces;
using ConduitLLM.Configuration.Options;
using ConduitLLM.Configuration.Services;
using ConduitLLM.Persistence;
using ConduitLLM.Persistence.Interfaces;
using ConduitLLM.Persistence.Npgsql;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using Npgsql;
using StackExchange.Redis;
using Status = ConduitLLM.Configuration.Interfaces.SpendReservationSettlementStatus;

namespace ConduitLLM.FaultInjectionTests;

[Collection(BillingFaultCollection.Name)]
public sealed class BatchJobSpendTests(BillingFaultFixture fixture)
{
    private static readonly DateTime Window = new(2026, 4, 3, 2, 0, 0, DateTimeKind.Utc);

    private static BatchJob Job((int GroupId, int KeyId) account, string? id = null)
    {
        id ??= $"batch_{Guid.NewGuid():N}";
        return new BatchJob
        {
            Id = id, BillingRequestId = $"bill-{id}", VirtualKeyId = account.KeyId,
            VirtualKeyGroupId = account.GroupId, InputFileId = "input", ModelAlias = "alias",
            ProviderModel = "model", Endpoint = "/v1/chat/completions", CompletionWindow = "24h",
            PricingJson = "{}", ReservedAmount = 6m
        };
    }

    [Fact(Timeout = 90_000)]
    public async Task InspectionReportsPinnedFundsWithoutCreatingOrChangingReceipts()
    {
        var account = await fixture.SeedAccountAsync();
        var job = Job(account);
        await using var batch = fixture.CreateBatchService();
        var spend = batch.JobSpend;
        await using var redis = await ConnectionMultiplexer.ConnectAsync(fixture.RedisConnectionString);
        var db = redis.GetDatabase();
        var receipt = $"batch_job_spend:{job.BillingRequestId}";
        Assert.Equal(new BatchJobSpendReceipt("missing", null), await spend.InspectAsync(job, default));
        Assert.False(await db.KeyExistsAsync(receipt));

        Assert.True(await spend.ReserveAsync(job, 6m, default));
        Assert.Equal(new BatchJobSpendReceipt("queued", 6m), await spend.InspectAsync(job, default));
        Assert.True(await spend.MarkStartedAsync(job, default));
        Assert.Equal(new BatchJobSpendReceipt("started", 6m), await spend.InspectAsync(job, default));
        Assert.True(await spend.HoldAsync(job, 7.00000001m, default));
        var before = await db.HashGetAllAsync(receipt);
        var unrelated = Job((account.GroupId, account.KeyId + 1), job.Id);
        Assert.Equal(new BatchJobSpendReceipt("conflict", null), await spend.InspectAsync(unrelated, default));
        Assert.Equal(new BatchJobSpendReceipt("held", 7.00000001m), await spend.InspectAsync(job, default));
        Assert.Equal(before, await db.HashGetAllAsync(receipt));
        Assert.Equal(7.00000001m, await batch.GetPendingSpendForGroupAsync(account.GroupId));
        Assert.Equal(7.00000001m, await BatchSpendUpdateService.ReadJobHoldsAsync(
            db, new Dictionary<int, bool> { [account.GroupId] = true }, default));
    }

    [Fact(Timeout = 90_000)]
    public async Task OrdinaryAndBatchAdmissionShareTheSameBalanceUnderContention()
    {
        var account = await fixture.SeedAccountAsync(10);
        var job = Job(account);
        await using var batch = fixture.CreateBatchService();
        var spend = batch.JobSpend;
        Assert.True(await spend.CheckAvailableAsync(account.KeyId, account.GroupId, 10m, default));
        var admitted = await Task.WhenAll(spend.ReserveAsync(job, 6m, default),
            batch.TryReserveSpendAsync(account.KeyId, 6m, "ordinary"));
        Assert.Single(admitted, x => x);
        Assert.Equal(6m, await batch.GetPendingSpendForGroupAsync(account.GroupId));
        Assert.False(await spend.CheckAvailableAsync(account.KeyId, account.GroupId, 4.00000001m, default));
        Assert.False(await spend.ReserveAsync(Job(account), 4.00000001m, default));
        Assert.False(await batch.TryReserveSpendAsync(account.KeyId, 4.01m, "another"));
        Assert.True(await spend.ReleaseAsync(job, default));
        await batch.ReleaseSpendReservationAsync(account.KeyId, "ordinary");
        Assert.False(await spend.ReserveAsync(job, 6m, default));
        Assert.Equal(0m, await batch.GetPendingSpendForGroupAsync(account.GroupId));
    }

    [Fact(Timeout = 90_000)]
    public async Task OrdinaryAdmissionCannotSpendStaleBalanceAfterBatchDebitRetiresHold()
    {
        var account = await fixture.SeedAccountAsync(10);
        var job = Job(account);
        await using var batch = fixture.CreateBatchService();
        Assert.True(await batch.JobSpend.ReserveAsync(job, 6m, default));
        Assert.True(await batch.JobSpend.MarkStartedAsync(job, default));

        await using var source = NpgsqlDataSource.Create(fixture.PostgreSqlConnectionString);
        var native = new NpgsqlVirtualKeyRuntimeStore(source);
        var store = new Mock<IVirtualKeyRuntimeStore>();
        int reads = 0;
        store.As<IVirtualKeySpendSnapshotStore>()
            .Setup(s => s.GetSpendSnapshotAsync(account.KeyId, It.IsAny<CancellationToken>()))
            .Returns(async () =>
            {
                var snapshot = await native.GetSpendSnapshotAsync(account.KeyId);
                if (++reads == 1)
                    Assert.Equal(Status.Settled, (await batch.JobSpend.SettleAsync(job, 6m, Window, default)).Status);
                return snapshot;
            });
        using var factory = new RedisConnectionFactory(
            Options.Create(new CacheOptions { RedisConnectionString = fixture.RedisConnectionString }),
            NullLogger<RedisConnectionFactory>.Instance);
        await using var ordinary = new BatchSpendUpdateService(Mock.Of<IServiceScopeFactory>(), factory,
            Options.Create(new BatchSpendingOptions()), NullLogger<BatchSpendUpdateService>.Instance,
            Mock.Of<IBillingAlertingService>(), runtimeStore: store.Object);

        Assert.False(await ordinary.TryReserveSpendAsync(account.KeyId, 5m, "stale"));
        Assert.Equal(2, reads);
        Assert.True(await ordinary.TryReserveSpendAsync(account.KeyId, 4m, "exact"));
        await ordinary.ReleaseSpendReservationAsync(account.KeyId, "exact");
    }

    [Fact(Timeout = 90_000)]
    public async Task ExpiredOrdinaryReservationDoesNotBlockAnAttachedBatch()
    {
        var account = await fixture.SeedAccountAsync(10);
        var job = Job(account);
        await using var batch = fixture.CreateBatchService();
        var spend = batch.JobSpend;
        Assert.True(await batch.TryReserveSpendAsync(account.KeyId, 8m, "expired"));
        Assert.False(await spend.CheckAvailableAsync(account.KeyId, account.GroupId, 6m, default));
        await using var redis = await ConnectionMultiplexer.ConnectAsync(fixture.RedisConnectionString);
        await redis.GetDatabase().SortedSetAddAsync($"spend_reservation_expiry:group:{account.GroupId}", "expired", 1);
        Assert.True(await spend.CheckAvailableAsync(account.KeyId, account.GroupId, 6m, default));
        Assert.True(await spend.ReserveAsync(job, 6m, default));
        Assert.True(await spend.MarkStartedAsync(job, default));
        Assert.True(await spend.HoldAsync(job, 0m, default));
        Assert.Equal(Status.Conflict, (await spend.SettleAsync(job, 1m, Window, default)).Status);
        job.ProviderJobId = "verified";
        job.CompletedAt = Window;
        job.Settlement = BatchSettlementState.Reserved;
        Assert.Equal(Status.Settled, (await spend.SettleAsync(job, 1m, Window, default)).Status);
        Assert.Equal(0m, await batch.GetPendingSpendForGroupAsync(account.GroupId));
    }

    [Fact(Timeout = 90_000)]
    public async Task StartRevalidatesMembershipEnabledExpiryBalanceAndQueuedDeadline()
    {
        var account = await fixture.SeedAccountAsync(10);
        var other = await fixture.SeedAccountAsync(10);
        var job = Job(account);
        await using var batch = fixture.CreateBatchService();
        var spend = batch.JobSpend;
        Assert.True(await spend.ReserveAsync(job, 6m, default));
        Assert.True(await spend.ReserveAsync(job, 6m, default));
        Assert.False(await spend.ReserveAsync(job, 5m, default));
        Assert.False(await spend.ReleaseAsync(Job(other, job.Id), default));
        Assert.False(await spend.ReleaseAsync(Job((account.GroupId, other.KeyId), job.Id), default));
        await using var db = fixture.CreateDbContext();
        var key = await db.VirtualKeys.SingleAsync(k => k.Id == account.KeyId);
        key.VirtualKeyGroupId = other.GroupId;
        await db.SaveChangesAsync();
        Assert.False(await spend.MarkStartedAsync(job, default));
        key.VirtualKeyGroupId = account.GroupId;
        key.IsEnabled = false;
        await db.SaveChangesAsync();
        Assert.False(await spend.MarkStartedAsync(job, default));
        key.IsEnabled = true;
        key.ExpiresAt = DateTime.UtcNow.AddMinutes(-1);
        await db.SaveChangesAsync();
        Assert.False(await spend.MarkStartedAsync(job, default));
        key.ExpiresAt = null;
        var group = await db.VirtualKeyGroups.SingleAsync(g => g.Id == account.GroupId);
        group.Balance = 5m;
        await db.SaveChangesAsync();
        Assert.False(await spend.MarkStartedAsync(job, default));
        group.Balance = 10m;
        await db.SaveChangesAsync();
        await using var redis = await ConnectionMultiplexer.ConnectAsync(fixture.RedisConnectionString);
        await redis.GetDatabase().HashSetAsync($"batch_job_spend:{job.BillingRequestId}", "deadline", 1);
        Assert.False(await spend.ReserveAsync(job, 6m, default));
        Assert.False(await spend.MarkStartedAsync(job, default));
        Assert.Equal(6m, await batch.GetPendingSpendForGroupAsync(account.GroupId));
        // Simulate a crash before checkpointing ReservedAmount.
        job.ReservedAmount = 0m;
        Assert.True(await spend.ReleaseAsync(job, default));
        Assert.True(await spend.ReleaseAsync(job, default));
        Assert.Equal(0m, await batch.GetPendingSpendForGroupAsync(account.GroupId));
    }

    [Fact(Timeout = 90_000)]
    public async Task StartedHoldSurvivesCleanupAndRestartUntilAuditedSettlementOnOriginalGroup()
    {
        var account = await fixture.SeedAccountAsync(10);
        var job = Job(account);
        await using var batch = fixture.CreateBatchService();
        var spend = batch.JobSpend;
        Assert.True(await spend.ReserveAsync(job, 6m, default));
        Assert.True(await spend.MarkStartedAsync(job, default));
        Assert.True(await spend.MarkStartedAsync(job, default));
        await using var redis = await ConnectionMultiplexer.ConnectAsync(fixture.RedisConnectionString);
        var receipt = $"batch_job_spend:{job.BillingRequestId}";
        await redis.GetDatabase().HashSetAsync(receipt, "deadline", 1);
        Assert.Null(await redis.GetDatabase().KeyTimeToLiveAsync(receipt));
        Assert.Null(await redis.GetDatabase().KeyTimeToLiveAsync($"batch_job_reserved_units:group:{account.GroupId}"));
        await batch.QueueSpendUpdateAsync(account.KeyId, 1m, Window);
        await batch.FlushPendingUpdatesAsync();
        Assert.False(await batch.TryReserveSpendAsync(account.KeyId, 4m, "normal-sweep"));
        Assert.True(await spend.HoldAsync(job, 2m, default));
        Assert.Equal(6m, await batch.GetPendingSpendForGroupAsync(account.GroupId));
        Assert.Equal(Status.Conflict, (await spend.SettleAsync(job, 2m, Window, default)).Status);

        await using var db = fixture.CreateDbContext();
        await db.VirtualKeys.Where(k => k.Id == account.KeyId).ExecuteDeleteAsync();
        await using var recovery = fixture.CreateBatchService();
        Assert.Equal(Status.Settled, (await recovery.JobSpend.SettleAsync(job, 3m, Window, default, reconciled: true)).Status);
        Assert.Equal(0m, await recovery.GetPendingSpendForGroupAsync(account.GroupId));
        Assert.Equal(6m, (await db.VirtualKeyGroups.SingleAsync(g => g.Id == account.GroupId)).Balance);
    }

    [Fact(Timeout = 90_000)]
    public async Task OverageIncreasesHoldUntilApprovedAndReplayCannotAlterDebit()
    {
        var account = await fixture.SeedAccountAsync(7);
        var job = Job(account);
        await using var batch = fixture.CreateBatchService();
        var spend = batch.JobSpend;
        Assert.True(await spend.ReserveAsync(job, 6m, default));
        Assert.True(await spend.MarkStartedAsync(job, default));
        const decimal actual = 7.00000001m;
        Assert.Equal(Status.Conflict, (await spend.SettleAsync(job, actual, Window, default)).Status);
        Assert.Equal(actual, await batch.GetPendingSpendForGroupAsync(account.GroupId));
        await using var db = fixture.CreateDbContext();
        Assert.False(await db.VirtualKeyGroupTransactions.AnyAsync(t => t.VirtualKeyGroupId == account.GroupId));
        Assert.Equal(Status.Settled, (await spend.SettleAsync(job, actual, Window, default, reconciled: true)).Status);
        Assert.Equal(Status.AlreadySettled, (await spend.SettleAsync(job, actual, Window, default)).Status);
        Assert.Equal(Status.Conflict, (await spend.SettleAsync(job, 6m, Window, default, reconciled: true)).Status);
        Assert.False(await spend.ReleaseAsync(job, default));
        Assert.Equal(-0.00000001m, (await db.VirtualKeyGroups.SingleAsync(g => g.Id == account.GroupId)).Balance);
    }

    [Fact(Timeout = 90_000)]
    public async Task LostLedgerAcknowledgementKeepsHoldAndReplaysExactlyOnce()
    {
        var account = await fixture.SeedAccountAsync();
        var job = Job(account);
        var repository = fixture.CreateGroupRepository();
        var fault = new Mock<IVirtualKeyGroupRepository>();
        fault.Setup(r => r.AdjustBalanceIdempotentAsync(It.IsAny<int>(), It.IsAny<decimal>(),
                It.IsAny<string>(), It.IsAny<string?>(), It.IsAny<string?>(), It.IsAny<ReferenceType>(),
                It.IsAny<string?>(), It.IsAny<DateTime>()))
            .Returns(async (int group, decimal amount, string id, string? description, string? initiator,
                ReferenceType type, string? reference, DateTime window) =>
            {
                await repository.AdjustBalanceIdempotentAsync(group, amount, id, description, initiator, type, reference, window);
                throw new IOException("Lost acknowledgement");
            });
        await using var batch = fixture.CreateBatchService(fault.Object);
        var spend = batch.JobSpend;
        Assert.True(await spend.ReserveAsync(job, 6m, default));
        Assert.True(await spend.MarkStartedAsync(job, default));
        await Assert.ThrowsAsync<IOException>(() => spend.SettleAsync(job, 1.23456789m, Window, default));
        Assert.Equal(new BatchJobSpendReceipt("settling", 6m), await spend.InspectAsync(job, default));
        Assert.Equal(6m, await batch.GetPendingSpendForGroupAsync(account.GroupId));
        Assert.False(await spend.ReleaseAsync(job, default));
        await using var recovery = fixture.CreateBatchService();
        Assert.Equal(Status.Conflict, (await recovery.JobSpend.SettleAsync(job, 1m, Window, default)).Status);
        Assert.Equal(Status.Conflict, (await recovery.JobSpend.SettleAsync(job, 1.23456789m, Window.AddHours(1), default)).Status);
        Assert.Equal(Status.AlreadySettled, (await recovery.JobSpend.SettleAsync(job, 1.23456789m, Window, default)).Status);
        Assert.Equal(0m, await recovery.GetPendingSpendForGroupAsync(account.GroupId));
        await using var db = fixture.CreateDbContext();
        var debit = await db.VirtualKeyGroupTransactions.SingleAsync(t => t.VirtualKeyGroupId == account.GroupId);
        Assert.Equal(job.BillingRequestId, debit.ReferenceId);
        Assert.Equal($"batch-job:{job.BillingRequestId}", debit.IdempotencyKey);
        Assert.Equal(Window, debit.BillingWindowStartUtc);
        Assert.Equal(1.23456789m, debit.Amount);
    }

    [Fact(Timeout = 90_000)]
    public async Task ConfirmedZeroHasOneLedgerReceiptWhileProvenNonInvocationHasNone()
    {
        var account = await fixture.SeedAccountAsync();
        await using var batch = fixture.CreateBatchService();
        var spend = batch.JobSpend;
        var absent = Job(account);
        Assert.True(await spend.ReleaseAsync(absent, default));
        Assert.False(await spend.ReserveAsync(absent, 6m, default));
        var rejected = Job(account);
        Assert.True(await spend.ReserveAsync(rejected, 6m, default));
        Assert.True(await spend.MarkStartedAsync(rejected, default));
        Assert.True(await spend.ReleaseAsync(rejected, default));
        Assert.Equal(new BatchJobSpendReceipt("released", 0m), await spend.InspectAsync(rejected, default));
        Assert.False(await spend.MarkStartedAsync(rejected, default));
        var job = Job(account);
        Assert.True(await spend.ReserveAsync(job, 6m, default));
        Assert.True(await spend.MarkStartedAsync(job, default));
        Assert.Equal(Status.Settled, (await spend.SettleAsync(job, 0m, Window, default)).Status);
        Assert.Equal(Status.AlreadySettled, (await spend.SettleAsync(job, 0m, Window, default)).Status);
        Assert.Equal(new BatchJobSpendReceipt("settled", 0m), await spend.InspectAsync(job, default));
        Assert.Equal(0m, await batch.GetPendingSpendForGroupAsync(account.GroupId));
        await using var db = fixture.CreateDbContext();
        var debit = await db.VirtualKeyGroupTransactions.SingleAsync(t => t.VirtualKeyGroupId == account.GroupId);
        Assert.Equal(job.BillingRequestId, debit.ReferenceId);
        Assert.Equal(TransactionType.Debit, debit.TransactionType);
        Assert.Equal(0m, debit.Amount);
    }
}
