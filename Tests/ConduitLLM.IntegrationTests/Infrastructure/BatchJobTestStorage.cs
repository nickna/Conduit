#nullable enable
using System.Collections.Concurrent;
using System.Text.Json;

using ConduitLLM.Configuration;
using ConduitLLM.Configuration.Entities;
using ConduitLLM.Configuration.Interfaces;
using ConduitLLM.Core.Interfaces;
using ConduitLLM.Gateway.Services.Batches;
using ConduitLLM.Persistence.Interfaces;
using ConduitLLM.Providers.Batches;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;

namespace ConduitLLM.BatchTestFixtures;

/// <summary>Use real routing, admission and replay. Simulate durable storage and worker transitions without inference.</summary>
internal sealed class BatchJobTestStorage
{
    public BatchFileTestStorage Storage { get; } = new();
    public ConcurrentDictionary<string, BatchJob> Jobs { get; } = new();

    public void Register(IServiceCollection services, bool enableBilling = true, Action<string>? observe = null)
    {
        Storage.Register(services, observe);
        Storage.HasActiveJob = id => Jobs.Values.Any(job => job.InputFileId == id && job.CompletedAt == null);
        var cancelling = new ConcurrentDictionary<string, bool>();
        var store = Storage.Store;
        store.Setup(x => x.GetByIdempotencyKeyAsync(It.IsAny<int>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((int owner, string hash, CancellationToken _) =>
                Jobs.Values.SingleOrDefault(job => job.VirtualKeyId == owner && job.IdempotencyKeyHash == hash));
        store.Setup(x => x.TryCreateJobAsync(It.IsAny<BatchJob>(), It.IsAny<IReadOnlyList<BatchItem>>(),
                It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((BatchJob job, IReadOnlyList<BatchItem> _, int _, CancellationToken _) =>
            {
                observe?.Invoke("batches.create");
                return Jobs.TryAdd(job.Id, job);
            });
        store.Setup(x => x.GetJobAsync(It.IsAny<int>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((int owner, string id, CancellationToken _) =>
            {
                observe?.Invoke("batches.retrieve");
                if (!Jobs.TryGetValue(id, out var job) || job.VirtualKeyId != owner) return null;
                if (job.State == BatchJobState.Ready && job.MetadataJson == """{"fixture":"complete"}""")
                    Complete(job);
                // Cancel returns the pending request. Simulate worker confirmation on the next poll.
                if (job.State == BatchJobState.Ready && job.CancellationRequestedAt.HasValue && !cancelling.TryAdd(id, true))
                {
                    job.State = BatchJobState.Cancelled;
                    job.CompletedAt = DateTime.UtcNow;
                }
                return job;
            });
        store.Setup(x => x.ListJobsAsync(It.IsAny<int>(), It.IsAny<BatchCursor?>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((int owner, BatchCursor? after, int limit, CancellationToken _) =>
            {
                observe?.Invoke("batches.list");
                IEnumerable<BatchJob> jobs = Jobs.Values.Where(j => j.VirtualKeyId == owner)
                    .OrderByDescending(j => j.CreatedAt).ThenByDescending(j => j.Id, StringComparer.Ordinal);
                if (after is { } cursor) jobs = jobs.SkipWhile(j => j.Id != cursor.Id).Skip(1);
                return (IReadOnlyList<BatchJob>)jobs.Take(limit).ToArray();
            });
        store.Setup(x => x.RequestCancellationAsync(It.IsAny<int>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((int owner, string id, CancellationToken _) =>
            {
                observe?.Invoke("batches.cancel");
                if (!Jobs.TryGetValue(id, out var job) || job.VirtualKeyId != owner) return false;
                job.CancellationRequestedAt = DateTime.UtcNow;
                return true;
            });

        var provider = new Provider
        {
            Id = 71, ProviderType = ProviderType.OpenAI, ProviderName = "test", IsEnabled = true,
            ProviderKeyCredentials = [new() { Id = 72, ProviderId = 71, ApiKey = "test-only", IsEnabled = true }]
        };
        var mapping = new ModelProviderMapping
        {
            Id = 73, Provider = provider, ProviderId = provider.Id, ModelAlias = "chat-model", ProviderModelId = "gpt-4o-mini",
            ModelProviderTypeAssociationId = 74, ModelProviderTypeAssociation = new()
            {
                Id = 74, Provider = ProviderType.OpenAI, Model = new() { SupportsChat = true }, ModelCostId = 75,
                ModelCost = new() { Id = 75, InputCostPerMillionTokens = 1, OutputCostPerMillionTokens = 2,
                    SupportsBatchProcessing = true, BatchProcessingMultiplier = 0.5m }
            }
        };
        var mappings = new Mock<IModelProviderMappingService>();
        mappings.Setup(x => x.GetMappingsByModelAliasAsync("chat-model")).ReturnsAsync([mapping]);
        var providers = new Mock<IProviderRepository>();
        providers.Setup(x => x.GetByIdAsync(provider.Id, It.IsAny<CancellationToken>())).ReturnsAsync(provider);
        var clients = new Mock<IBatchProviderClientFactory>();
        clients.Setup(x => x.CreateAsync(It.IsAny<ConduitLLM.Core.Models.Batches.BatchProviderAccount>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Mock.Of<IBatchProviderClient>(MockBehavior.Strict));
        var policy = new BatchRoutePolicy(mappings.Object, NullLogger<BatchRoutePolicy>.Instance);
        services.Configure<BatchRoutingOptions>(o => o.Providers[provider.Id] = new() { Enabled = true, Models = [mapping.ProviderModelId] });
        services.AddScoped(sp => new BatchRouteResolver(policy, providers.Object, clients.Object,
            sp.GetRequiredService<BatchJsonlProcessor>(), sp.GetRequiredService<IOptionsSnapshot<BatchRoutingOptions>>()));
        if (enableBilling)
        {
            var billing = new Mock<IBatchBilling>(MockBehavior.Strict);
            billing.Setup(b => b.CheckAvailableAsync(It.IsAny<int>(), It.IsAny<int>(), It.IsAny<decimal>(),
                It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
            services.AddSingleton(billing.Object);
        }
    }

    private void Complete(BatchJob job)
    {
        var input = Storage.Files[job.InputFileId];
        using var row = JsonDocument.Parse(Storage.Objects[input.ObjectKey]);
        var bytes = JsonSerializer.SerializeToUtf8Bytes(new
        {
            custom_id = row.RootElement.GetProperty("custom_id").GetString(),
            response = new { status_code = 200, body = new { model = job.ModelAlias } }
        });
        var file = new BatchFile
        {
            Id = $"file-{Guid.NewGuid():N}", ObjectKey = Guid.NewGuid().ToString("N"), VirtualKeyId = job.VirtualKeyId,
            Purpose = BatchFilePurpose.Output, FileName = "output.jsonl", SizeBytes = bytes.Length,
            CreatedAt = DateTime.UtcNow, ExpiresAt = input.ExpiresAt
        };
        Storage.Objects[file.ObjectKey] = bytes;
        Storage.Files[file.Id] = file;
        job.OutputFileId = file.Id;
        job.CompletedCount = 1;
        job.CompletedAt = DateTime.UtcNow;
        job.State = BatchJobState.Completed;
    }
}
