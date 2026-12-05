#nullable enable
using System.Collections.Concurrent;

using ConduitLLM.Configuration.Entities;
using ConduitLLM.Core.Interfaces;
using ConduitLLM.Persistence.Interfaces;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Moq;

namespace ConduitLLM.BatchTestFixtures;

/// <summary>Only the durable stores are replaced. HTTP tests still parse, validate and stage the uploaded bytes.</summary>
internal sealed class BatchFileTestStorage
{
    public ConcurrentDictionary<string, BatchFile> Files { get; } = new();
    public ConcurrentDictionary<string, byte[]> Objects { get; } = new();
    public string? InUse { get; set; }
    public Func<string, bool>? HasActiveJob { get; set; }
    public Mock<IBatchRuntimeStore> Store { get; } = new(MockBehavior.Strict);

    public void Register(IServiceCollection services, Action<string>? observe = null)
    {
        var store = Store;
        store.Setup(s => s.ListExpiredFilesAsync(It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Array.Empty<BatchFile>());
        store.Setup(s => s.TryCreateFileAsync(It.IsAny<BatchFile>(), It.IsAny<long>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((BatchFile file, long _, int _, CancellationToken _) =>
            {
                observe?.Invoke("files.create");
                return Files.TryAdd(file.Id, file);
            });
        store.Setup(s => s.GetFileAsync(It.IsAny<int>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((int owner, string id, CancellationToken _) =>
                Files.TryGetValue(id, out var file) && file.VirtualKeyId == owner ? file : null);
        store.Setup(s => s.ListFilesAsync(It.IsAny<int>(), It.IsAny<BatchCursor?>(), It.IsAny<int>(),
                It.IsAny<bool>(), It.IsAny<bool?>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((int owner, BatchCursor? after, int limit, bool asc, bool? inputs, CancellationToken _) =>
            {
                observe?.Invoke("files.list");
                IEnumerable<BatchFile> files = Files.Values
                    .Where(f => f.VirtualKeyId == owner)
                    .OrderBy(f => f.CreatedAt).ThenBy(f => f.Id, StringComparer.Ordinal);
                if (!asc) files = files.Reverse();
                if (after is { } cursor) files = files.SkipWhile(f => f.Id != cursor.Id).Skip(1);
                if (inputs is bool input) files = files.Where(f => input == (f.Purpose == BatchFilePurpose.Input));
                return (IReadOnlyList<BatchFile>)files.Take(limit).ToArray();
            });
        store.Setup(s => s.TryDeleteFileAsync(It.IsAny<int>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((int owner, string id, CancellationToken token) =>
            {
                observe?.Invoke("files.delete");
                return id != InUse && HasActiveJob?.Invoke(id) != true &&
                    Files.TryGetValue(id, out var file) && file.VirtualKeyId == owner &&
                    Files.TryRemove(id, out _);
            });

        services.RemoveAll<IBatchRuntimeStore>();
        services.AddSingleton(store.Object);
        RegisterObjects(services, observe);
    }

    public void RegisterObjects(IServiceCollection services, Action<string>? observe = null)
    {
        var objects = new Mock<IBatchObjectStore>(MockBehavior.Strict);
        objects.SetupGet(s => s.IsConfigured).Returns(true);
        objects.Setup(s => s.ListOlderThanAsync(It.IsAny<DateTime>(), It.IsAny<CancellationToken>()))
            .Returns(AsyncEnumerable.Empty<string>());
        objects.Setup(s => s.PutAsync(It.IsAny<string>(), It.IsAny<Stream>(), It.IsAny<CancellationToken>()))
            .Returns(async (string key, Stream input, CancellationToken ct) =>
            {
                using var target = new MemoryStream();
                await input.CopyToAsync(target, ct);
                Objects[key] = target.ToArray();
            });
        objects.Setup(s => s.OpenAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync((string key, CancellationToken _) =>
            {
                observe?.Invoke("files.content");
                return (Stream)new MemoryStream(Objects[key], writable: false);
            });
        objects.Setup(s => s.DeleteAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .Returns((string key, CancellationToken token) =>
            {
                Objects.TryRemove(key, out _);
                return Task.CompletedTask;
            });
        services.RemoveAll<IBatchObjectStore>();
        services.AddSingleton(objects.Object);
    }
}
