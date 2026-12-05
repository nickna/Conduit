using System.Text;

using ConduitLLM.Configuration.Entities;
using ConduitLLM.Core.Interfaces;
using ConduitLLM.Core.Options;
using ConduitLLM.Gateway.Options;
using ConduitLLM.Gateway.Services.Batches;
using ConduitLLM.Media;
using ConduitLLM.Persistence.Interfaces;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;

namespace ConduitLLM.Tests.Gateway.Services;

public sealed class BatchFileServiceTests
{
    private const string Row = """{"custom_id":"a","method":"POST","url":"/v1/chat/completions","body":{"model":"alias","messages":[{"role":"user","content":"private prompt"}]}}""";
    private readonly Mock<IBatchRuntimeStore> _store = new(MockBehavior.Strict);
    private readonly Mock<IBatchObjectStore> _objects = new(MockBehavior.Strict);
    private readonly BatchFileOptions _options = new();

    public BatchFileServiceTests() => _objects.SetupGet(x => x.IsConfigured).Returns(true);

    private BatchFileService Service()
    {
        var files = Options.Create(_options);
        return new(_store.Object, _objects.Object, new(Options.Create(new BillingAdmissionOptions()), files),
            files, Options.Create(new BatchAdmissionLimits { MaxStoredBytesPerKey = 5000, MaxFilesPerKey = 3 }),
            NullLogger<BatchFileService>.Instance);
    }

    private static BatchFile File(string id) => new()
    {
        Id = id, ObjectKey = "object-" + id, VirtualKeyId = 5, FileName = "test.jsonl",
        CreatedAt = DateTime.UtcNow.AddDays(-2), ExpiresAt = DateTime.UtcNow.AddDays(-1)
    };

    [Fact]
    public void PrivateStorageNeverFallsBackToMedia()
    {
        using var disabled = new S3BatchObjectStore(new(), "media");
        Assert.False(disabled.IsConfigured);
        var options = new S3StorageOptions { BucketName = "MEDIA" };
        Assert.Contains("dedicated", Assert.Throws<InvalidOperationException>(() =>
            new S3BatchObjectStore(options, "media")).Message);
    }

    [Fact]
    public async Task OriginalBytesSurviveValidationAndOnlyLocalMetadataIsPublished()
    {
        byte[] bytes = Encoding.UTF8.GetBytes("  " + Row + "\r\n");
        using var input = new MemoryStream(bytes);
        string? key = null;
        _objects.Setup(x => x.PutAsync(It.IsAny<string>(), It.IsAny<Stream>(), default))
            .Returns(async (string name, Stream stream, CancellationToken ct) =>
            {
                key = name;
                using var copy = new MemoryStream();
                await stream.CopyToAsync(copy, ct);
                Assert.Equal(bytes, copy.ToArray());
            });
        _store.Setup(x => x.TryCreateFileAsync(It.IsAny<BatchFile>(), 5000, 3, default)).ReturnsAsync(true);
        var result = await Service().UploadAsync(5, "original.jsonl", input, default);
        Assert.Equal(5, result.VirtualKeyId);
        Assert.Equal("original.jsonl", result.FileName);
        Assert.Equal(bytes.Length, result.SizeBytes);
        Assert.Equal(key, result.ObjectKey);
        Assert.NotEqual(result.Id, key);
        Assert.StartsWith("file-", result.Id);
        Assert.Equal(result.CreatedAt.AddDays(30), result.ExpiresAt);
        Assert.True(input.CanRead);
    }

    [Fact]
    public async Task InvalidOversizeAndInterruptedInputsNeverPublish()
    {
        using var malformed = new MemoryStream(Encoding.UTF8.GetBytes(Row + "\n" + Row));
        var invalid = await Assert.ThrowsAsync<BatchFileException>(() => Service().UploadAsync(5, "a", malformed, default));
        Assert.Equal(400, invalid.StatusCode);
        Assert.Contains("Line 2", invalid.Message);
        Assert.DoesNotContain("private prompt", invalid.Message);

        _options.MaxFileBytes = 10;
        using var large = new MemoryStream(new byte[11]);
        Assert.Equal(413, (await Assert.ThrowsAsync<BatchFileException>(() =>
            Service().UploadAsync(5, "a", large, default))).StatusCode);
        using var interrupted = new InterruptedStream();
        await Assert.ThrowsAsync<IOException>(() => Service().UploadAsync(5, "a", interrupted, default));
        _store.VerifyNoOtherCalls();
        _objects.Verify(x => x.PutAsync(It.IsAny<string>(), It.IsAny<Stream>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Theory]
    [InlineData("put")]
    [InlineData("quota")]
    [InlineData("commit")]
    public async Task PurgesKnownFailuresAndDefersUncertainCommits(string failure)
    {
        string? uploaded = null;
        _objects.Setup(x => x.PutAsync(It.IsAny<string>(), It.IsAny<Stream>(), default))
            .Returns((string key, Stream _, CancellationToken _) =>
            {
                uploaded = key;
                return failure == "put" ? Task.FromException(new IOException("private detail")) : Task.CompletedTask;
            });
        _objects.Setup(x => x.DeleteAsync(It.IsAny<string>(), It.IsAny<CancellationToken>())).Returns(Task.CompletedTask);
        _store.Setup(x => x.TryCreateFileAsync(It.IsAny<BatchFile>(), 5000, 3, default))
            .Returns(() => failure == "commit" ? Task.FromException<bool>(new TimeoutException()) : Task.FromResult(false));
        using var input = new MemoryStream(Encoding.UTF8.GetBytes(Row));
        var error = await Record.ExceptionAsync(() => Service().UploadAsync(5, "test", input, default));
        Assert.NotNull(uploaded);
        if (failure == "commit") Assert.IsType<TimeoutException>(error);
        else
        {
            var api = Assert.IsType<BatchFileException>(error);
            Assert.Equal(failure == "put" ? 503 : 429, api.StatusCode);
            Assert.DoesNotContain("private detail", api.Message);
        }
        _objects.Verify(x => x.DeleteAsync(uploaded!, It.IsAny<CancellationToken>()),
            failure == "commit" ? Times.Never() : Times.Once());
    }

    [Fact]
    public async Task ForeignIdsAndActiveReferencesCannotTouchStorage()
    {
        _store.Setup(x => x.GetFileAsync(6, "id", default)).ReturnsAsync((BatchFile?)null);
        _store.Setup(x => x.GetFileAsync(5, "id", default)).ReturnsAsync(File("id"));
        _store.Setup(x => x.TryDeleteFileAsync(5, "id", default)).ReturnsAsync(false);
        var service = Service();
        Assert.Null(await service.OpenAsync(6, "id", default));
        Assert.False(await service.DeleteAsync(6, "id", default));
        Assert.Equal(404, (await Assert.ThrowsAsync<BatchFileException>(() =>
            service.ListAsync(6, "id", 2, false, null, default))).StatusCode);
        Assert.Equal(409, (await Assert.ThrowsAsync<BatchFileException>(() => service.DeleteAsync(5, "id", default))).StatusCode);
        _objects.Verify(x => x.OpenAsync(It.IsAny<string>(), default), Times.Never);
        _objects.Verify(x => x.DeleteAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task CleanupRechecksActiveReferencesAndRetriesFailedPurgesOnlyAfterTombstone()
    {
        _store.Setup(x => x.ListExpiredFilesAsync(250, default)).ReturnsAsync(new[] { File("expired"), File("active") });
        _store.Setup(x => x.TryDeleteFileAsync(5, "expired", default)).ReturnsAsync(true);
        _store.Setup(x => x.TryDeleteFileAsync(5, "active", default)).ReturnsAsync(false);
        _objects.SetupSequence(x => x.DeleteAsync("object-expired", default))
            .ThrowsAsync(new IOException()).Returns(Task.CompletedTask);
        _objects.Setup(x => x.ListOlderThanAsync(It.IsAny<DateTime>(), default))
            .Returns(new[] { "object-expired", "object-active", "orphan" }.ToAsyncEnumerable());
        _store.Setup(x => x.TombstoneOrphansAsync(It.Is<IReadOnlyList<string>>(keys =>
                keys.SequenceEqual(new[] { "object-expired", "object-active", "orphan" })), default))
            .ReturnsAsync(new[] { "object-expired", "orphan" });
        _objects.Setup(x => x.DeleteAsync("orphan", default)).Returns(Task.CompletedTask);
        using var services = new ServiceCollection().AddSingleton(_store.Object).BuildServiceProvider();
        using var cleanup = new BatchFileCleanup(services.GetRequiredService<IServiceScopeFactory>(),
            _objects.Object, Options.Create(_options), NullLogger<BatchFileCleanup>.Instance);
        await cleanup.SweepAsync(default);
        _objects.Verify(x => x.DeleteAsync("object-expired", default), Times.Exactly(2));
        _objects.Verify(x => x.DeleteAsync("orphan", default), Times.Once);
        _objects.Verify(x => x.DeleteAsync("object-active", default), Times.Never);
    }

    private sealed class InterruptedStream() : MemoryStream(new byte[1])
    {
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            Position == 0 ? base.ReadAsync(buffer, cancellationToken) : ValueTask.FromException<int>(new IOException());
    }
}
