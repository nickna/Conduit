using ConduitLLM.Persistence;
using ConduitLLM.Configuration.Enums;
using ConduitLLM.Configuration.Interfaces;
using ConduitLLM.Gateway.Middleware;
using ConduitLLM.Gateway.Services;
using AwesomeAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using StackExchange.Redis;

namespace ConduitLLM.FaultInjectionTests;

[Collection(BillingFaultCollection.Name)]
public sealed class SpendPersistenceFaultTests(BillingFaultFixture fixture)
{
    [Fact(Timeout = 90_000)]
    public async Task CommittedDebitBeforeRedisAcknowledgement_RecoveryDoesNotDoubleCharge()
    {
        const decimal cost = 0.0042m;
        var account = await fixture.SeedAccountAsync();
        var inner = fixture.CreateSpendStore();
        var committed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var acknowledge = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var pausedStore = BillingFaultFixture.InterceptDebits(inner);
        pausedStore.Setup(store => store.AdjustBalanceAsync(
                It.IsAny<VirtualKeyBalanceAdjustment>(), It.IsAny<CancellationToken>()))
            .Returns(async (VirtualKeyBalanceAdjustment adjustment, CancellationToken token) =>
            {
                var result = await inner.AdjustBalanceAsync(adjustment, token);
                committed.TrySetResult();
                await acknowledge.Task;
                return result;
            });

        await using var batch = fixture.CreateBatchService(pausedStore.Object);
        await batch.QueueSpendUpdateAsync(account.KeyId, cost, DateTime.UtcNow);
        var flush = batch.FlushPendingUpdatesAsync();
        try
        {
            await committed.Task.WaitAsync(TimeSpan.FromSeconds(30));
            await using var db = fixture.CreateDbContext();
            var debit = await db.VirtualKeyGroupTransactions.AsNoTracking().SingleAsync(
                transaction => transaction.VirtualKeyGroupId == account.GroupId);
            debit.Amount.Should().Be(cost);

            // Reproduce CI's transient double-accounting snapshot: the committed
            // debit and Redis claim represent the SAME charge until acknowledgement.
            await using var redis = await ConnectionMultiplexer.ConnectAsync(fixture.RedisConnectionString);
            var claim = redis.GetServer(redis.GetEndPoints()[0]).Keys(
                pattern: $"processing_spend_window_units:group:{account.GroupId}:window:*:claim:*").Single();
            var claimId = claim.ToString().Split(":claim:", StringSplitOptions.None)[1];
            debit.IdempotencyKey.Should().Be($"batch-spend:{claimId}");
            ((long)(await redis.GetDatabase().StringGetAsync(claim))).Should().Be(420_000);

            // Another process can recover the still-present claim without repeating
            // the debit, even while the original flusher has not acknowledged it.
            await using var recovery = fixture.CreateBatchService();
            (await recovery.FlushPendingUpdatesAsync()).Should().Be(1);
            await fixture.AssertAccountedForAsync(account.GroupId, cost);
            (await db.VirtualKeyGroupTransactions.CountAsync(
                transaction => transaction.VirtualKeyGroupId == account.GroupId)).Should().Be(1);
            (await db.VirtualKeyGroups.AsNoTracking().SingleAsync(group => group.Id == account.GroupId))
                .Balance.Should().Be(100m - cost);
        }
        finally { acknowledge.TrySetResult(); await flush; }
    }

    [Fact(Timeout = 90_000)]
    public async Task RedisUnavailable_DuringQueue_PersistsSpendDirectlyToPostgres()
    {
        const decimal cost = 1.2345m;
        const decimal warmupCost = 0.0001m;
        var account = await fixture.SeedAccountAsync();
        await using var batch = await fixture.StartBatchServiceAsync();

        // Establish the multiplexer before cutting Redis so this fails at the queue write,
        // not while constructing the test harness.
        await batch.QueueSpendUpdateAsync(account.KeyId, warmupCost, DateTime.UtcNow);
        await batch.FlushPendingUpdatesAsync();
        await fixture.StopRedisAsync();

        try
        {
            var directService = new DirectApiVirtualKeyService(
                fixture.CreateKeyRepository(),
                fixture.CreateGroupRepository(),
                Mock.Of<IVirtualKeySpendHistoryRepository>(),
                null,
                NullLogger<DirectApiVirtualKeyService>.Instance);

            await SpendUpdateHelper.UpdateSpendAsync(
                account.KeyId,
                cost,
                batch,
                directService,
                NullLogger.Instance);
        }
        finally
        {
            await fixture.StartRedisAsync();
        }

        await fixture.AssertAccountedForAsync(account.GroupId, cost + warmupCost);
    }

    [Fact(Timeout = 120_000)]
    public async Task PostgresFailure_MidFlush_LeavesClaimsAndRetriesExactlyOnce()
    {
        const decimal firstCost = 2.25m;
        const decimal secondCost = 3.75m;
        var first = await fixture.SeedAccountAsync();
        var second = await fixture.SeedAccountAsync();
        var inner = fixture.CreateSpendStore();
        var faultingStore = BillingFaultFixture.InterceptDebits(inner);
        var calls = 0;
        var stopped = false;

        faultingStore.Setup(store => store.AdjustBalanceAsync(
                It.IsAny<VirtualKeyBalanceAdjustment>(), It.IsAny<CancellationToken>()))
            .Returns(async (VirtualKeyBalanceAdjustment adjustment, CancellationToken token) =>
            {
                calls++;
                if (calls == 2)
                {
                    await fixture.StopPostgresAsync();
                    stopped = true;
                }

                return await inner.AdjustBalanceAsync(adjustment, token);
            });

        await using var batch = fixture.CreateBatchService(faultingStore.Object);
        var billedAt = new DateTime(2026, 7, 19, 12, 0, 0, DateTimeKind.Utc);
        await batch.QueueSpendUpdateAsync(first.KeyId, firstCost, billedAt);
        await batch.QueueSpendUpdateAsync(second.KeyId, secondCost, billedAt);

        try
        {
            await Assert.ThrowsAnyAsync<Exception>(() => batch.FlushPendingUpdatesAsync());
            Assert.True(stopped);
            Assert.Equal(2, calls);
        }
        finally
        {
            if (stopped) await fixture.StartPostgresAsync();
        }

        // Redis scan order is unspecified. Exactly one group committed and the other still owns a claim.
        await using var db = fixture.CreateDbContext();
        var committedGroup = await db.VirtualKeyGroupTransactions.AsNoTracking()
            .Where(t => (t.VirtualKeyGroupId == first.GroupId || t.VirtualKeyGroupId == second.GroupId)
                && t.TransactionType == TransactionType.Debit)
            .Select(t => t.VirtualKeyGroupId)
            .SingleAsync();
        await using var redis = await ConnectionMultiplexer.ConnectAsync(fixture.RedisConnectionString);
        var server = redis.GetServer(redis.GetEndPoints()[0]);
        var pendingGroup = committedGroup == first.GroupId ? second.GroupId : first.GroupId;
        Assert.Empty(server.Keys(pattern: $"processing_spend_window_units:group:{committedGroup}:window:*:claim:*"));
        Assert.Single(server.Keys(pattern: $"processing_spend_window_units:group:{pendingGroup}:window:*:claim:*"));
        await fixture.AssertAccountedForAsync(first.GroupId, firstCost);
        await fixture.AssertAccountedForAsync(second.GroupId, secondCost);

        await using var recoveryBatch = fixture.CreateBatchService();
        (await recoveryBatch.FlushPendingUpdatesAsync()).Should().Be(1);
        await fixture.AssertAccountedForAsync(first.GroupId, firstCost);
        await fixture.AssertAccountedForAsync(second.GroupId, secondCost);

        // A second recovery pass must be a no-op and must not duplicate either debit.
        (await recoveryBatch.FlushPendingUpdatesAsync()).Should().Be(0);
        await fixture.AssertAccountedForAsync(first.GroupId, firstCost);
        await fixture.AssertAccountedForAsync(second.GroupId, secondCost);
    }
}
