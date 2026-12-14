using ConduitLLM.Admin.Endpoints;
using ConduitLLM.Core.Extensions;
using ConduitLLM.Core.Interfaces;
using ConduitLLM.Core.Options;
using ConduitLLM.Core.Services;
using ConduitLLM.Gateway.Services;
using ConduitLLM.Tests.Admin.Endpoints;
using ConduitLLM.Persistence.Interfaces;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Logging.Abstractions;

using Moq;

namespace ConduitLLM.Tests.Core.Services;

public sealed class AsyncTaskRetentionTests
{
    [Fact]
    public void AddAsyncTaskServices_ResolvesHybridServiceFromHostContainer()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddDistributedMemoryCache();
        services.AddSingleton(Mock.Of<IAsyncTaskRuntimeStore>());
        services.AddAsyncTaskServices();
        using var provider = services.BuildServiceProvider(validateScopes: true);
        using var scope = provider.CreateScope();

        var service = scope.ServiceProvider.GetRequiredService<IAsyncTaskService>();

        Assert.IsType<HybridAsyncTaskService>(service);
    }

    [Theory]
    [InlineData(0, 24)]
    [InlineData(-1, 1)]
    [InlineData(12, 12)]
    public async Task ManualCleanup_OverridesOnlyTheScheduledCompletionAge(int requestedHours, int expectedHours)
    {
        var policies = new List<AsyncTaskRetentionPolicy>();
        var taskService = new Mock<IAsyncTaskService>(MockBehavior.Strict);
        taskService.Setup(service => service.CleanupOldTasksAsync(
                It.IsAny<AsyncTaskRetentionPolicy>(), It.IsAny<CancellationToken>()))
            .Callback<AsyncTaskRetentionPolicy, CancellationToken>((policy, _) => policies.Add(policy))
            .ReturnsAsync(new AsyncTaskCleanupResult(1, 2));

        void Configure(IServiceCollection services)
        {
            services.AddSingleton<IConfiguration>(new ConfigurationBuilder().AddInMemoryCollection(
                new Dictionary<string, string>
                {
                    ["AsyncTaskRetention:ArchiveCompletedAfter"] = "2.00:00:00",
                    ["AsyncTaskRetention:DeleteArchivedAfter"] = "90.00:00:00",
                    ["AsyncTaskRetention:ArchiveStaleAfter"] = "10.00:00:00",
                    ["AsyncTaskRetention:BatchSize"] = "37"
                }).Build());
            services.AddAsyncTaskServices();
            services.AddSingleton(taskService.Object);
        }

        var gateway = new ServiceCollection();
        Configure(gateway);
        using var provider = gateway.BuildServiceProvider();
        var options = provider.GetRequiredService<IOptionsMonitor<AsyncTaskRetentionOptions>>();
        using var worker = new AsyncTaskRetentionService(provider.GetRequiredService<IServiceScopeFactory>(),
            options, NullLogger<AsyncTaskRetentionService>.Instance);
        await worker.RunRetentionAsync(options.CurrentValue, CancellationToken.None);

        using var admin = AdminEndpointTestHost.Create(Configure, endpoints => endpoints.MapAdminTasksEndpoints());
        using var response = await admin.Client.PostAsync(
            $"/v1/admin/tasks/cleanup?olderThanHours={requestedHours}", null);
        response.EnsureSuccessStatusCode();

        var scheduled = new AsyncTaskRetentionPolicy(
            TimeSpan.FromDays(2), TimeSpan.FromDays(90), TimeSpan.FromDays(10), 37);
        Assert.Equal([scheduled, scheduled with { ArchiveCompletedAfter = TimeSpan.FromHours(expectedHours) }], policies);
    }

    [Fact]
    public async Task CleanupOldTasks_DrainsEveryDeleteBatchAndReportsBothCounts()
    {
        var store = new Mock<IAsyncTaskRuntimeStore>();
        store
            .Setup(candidate => candidate.ArchiveOldTasksAsync(
                TimeSpan.FromDays(1),
                TimeSpan.FromDays(7),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(3);
        store
            .SetupSequence(candidate => candidate.GetTaskIdsForCleanupAsync(
                TimeSpan.FromDays(30),
                2,
                It.IsAny<CancellationToken>()))
            .ReturnsAsync(["one", "two"])
            .ReturnsAsync(["three"])
            .ReturnsAsync([]);
        store
            .Setup(candidate => candidate.BulkDeleteAsync(
                It.IsAny<IReadOnlyCollection<string>>(),
                It.IsAny<CancellationToken>()))
            .ReturnsAsync((IReadOnlyCollection<string> ids, CancellationToken _) => ids.Count);

        var services = new ServiceCollection();
        services.AddDistributedMemoryCache();
        using var provider = services.BuildServiceProvider();
        var service = new HybridAsyncTaskService(
            store.Object,
            provider.GetRequiredService<Microsoft.Extensions.Caching.Distributed.IDistributedCache>(),
            NullLogger<HybridAsyncTaskService>.Instance);

        var result = await service.CleanupOldTasksAsync(new AsyncTaskRetentionPolicy(
            TimeSpan.FromDays(1),
            TimeSpan.FromDays(30),
            TimeSpan.FromDays(7),
            BatchSize: 2));

        Assert.Equal(new AsyncTaskCleanupResult(3, 3), result);
        store.Verify(
            candidate => candidate.GetTaskIdsForCleanupAsync(
                TimeSpan.FromDays(30),
                2,
                It.IsAny<CancellationToken>()),
            Times.Exactly(3));
    }

}
