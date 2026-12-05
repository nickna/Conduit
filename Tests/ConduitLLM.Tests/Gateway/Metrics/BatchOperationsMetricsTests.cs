using ConduitLLM.Configuration;
using ConduitLLM.Configuration.Entities;
using ConduitLLM.Configuration.Services;
using ConduitLLM.Core.Exceptions;
using ConduitLLM.Gateway.Services.Batches;
using ConduitLLM.Persistence.Interfaces;
using Moq;
using StackExchange.Redis;

namespace ConduitLLM.Tests.Gateway.Metrics;

public sealed class BatchOperationsMetricsTests
{
    [Fact]
    public void ReplayedOrConflictingRowsDoNotIncrementOutcomesAndLabelsStayBounded()
    {
        BatchWorkerMetrics.Initialize();
        var counter = BatchWorkerMetrics.Outcomes.WithLabels("other", "expired");
        var failures = BatchWorkerMetrics.Failures.WithLabels("other", "other");
        var before = counter.Value;
        var errors = failures.Value;
        foreach (var result in Enum.GetValues<BatchWriteResult>())
            BatchWorkerMetrics.Item((ProviderType)9999, BatchItemOutcome.Expired, result);
        BatchWorkerMetrics.FailedOperation((ProviderType)9999, (BatchFailureKind)9999);
        Assert.Equal(before + 1, counter.Value);
        Assert.Equal(errors + 1, failures.Value);
    }

    [Fact]
    public async Task ReadsActualBatchUnitsAndAllowsMissingTotalOnlyBeforeReservation()
    {
        var redis = new Mock<IDatabase>(MockBehavior.Strict);
        redis.Setup(x => x.StringGetAsync((RedisKey)"batch_job_reserved_units:group:11", CommandFlags.None))
            .ReturnsAsync((RedisValue)"700000001");
        redis.Setup(x => x.StringGetAsync((RedisKey)"batch_job_reserved_units:group:12", CommandFlags.None))
            .ReturnsAsync(RedisValue.Null);
        Dictionary<int, bool> groups = new() { [11] = true, [12] = false };
        Assert.Equal(7.00000001m, await BatchSpendUpdateService.ReadJobHoldsAsync(redis.Object, groups, default));
        groups[12] = true;
        await Assert.ThrowsAsync<InvalidDataException>(() => BatchSpendUpdateService.ReadJobHoldsAsync(redis.Object, groups, default));
        redis.Setup(x => x.StringGetAsync((RedisKey)"batch_job_reserved_units:group:12", CommandFlags.None))
            .ThrowsAsync(new TimeoutException());
        await Assert.ThrowsAsync<TimeoutException>(() => BatchSpendUpdateService.ReadJobHoldsAsync(redis.Object, groups, default));
    }
}
