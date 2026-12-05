using Amazon.S3;

using ConduitLLM.Core.Options;
using ConduitLLM.Media;

namespace ConduitLLM.IntegrationTests.Tests;

[Collection("S3Storage")]
[Trait("Component", "S3Storage")]
public sealed class BatchObjectStorageTests(S3StorageFixture fixture)
{
    [Fact]
    public async Task DedicatedBucketStreamsOriginalBytesAndScopesCleanupToPrivateObjects()
    {
        var options = new S3StorageOptions
        {
            ServiceUrl = fixture.Endpoint, AccessKey = "conduitci", SecretKey = "conduit-ci-storage-only",
            BucketName = $"batch-{Guid.NewGuid():N}", ForcePathStyle = true
        };
        using var admin = new AmazonS3Client(options.AccessKey, options.SecretKey,
            new AmazonS3Config { ServiceURL = fixture.Endpoint, ForcePathStyle = true });
        await admin.PutBucketAsync(options.BucketName);
        await admin.PutObjectAsync(new Amazon.S3.Model.PutObjectRequest
        {
            BucketName = options.BucketName, Key = "batch-files/", ContentBody = string.Empty
        });
        await admin.PutObjectAsync(new Amazon.S3.Model.PutObjectRequest
        {
            BucketName = options.BucketName, Key = "outside", ContentBody = "untouched"
        });

        using var objects = new S3BatchObjectStore(options, "media");
        var bytes = new byte[8 * 1024 * 1024 + 13];
        new Random(42).NextBytes(bytes);
        using var input = new MemoryStream(bytes, writable: false);
        await objects.PutAsync("opaque", input, default);
        Assert.True(input.CanRead);
        await using (var output = await objects.OpenAsync("opaque", default))
        {
            using var copy = new MemoryStream();
            await output.CopyToAsync(copy);
            Assert.True(bytes.AsSpan().SequenceEqual(copy.ToArray()));
        }

        Assert.Empty(await objects.ListOlderThanAsync(DateTime.UtcNow.AddHours(-1), default).ToListAsync());
        Assert.Equal(new[] { "opaque" }, await objects.ListOlderThanAsync(DateTime.UtcNow.AddHours(1), default).ToListAsync());
        await objects.DeleteAsync("opaque", default);
        await objects.DeleteAsync("opaque", default);
        await Assert.ThrowsAsync<FileNotFoundException>(() => objects.OpenAsync("opaque", default));
        Assert.Empty(await objects.ListOlderThanAsync(DateTime.UtcNow.AddHours(1), default).ToListAsync());
        using var outside = await admin.GetObjectAsync(options.BucketName, "outside");
        Assert.True(outside.ContentLength > 0);
    }

    [Fact]
    public async Task MissingBucketIsAStorageFailure()
    {
        using var objects = new S3BatchObjectStore(new S3StorageOptions
        {
            ServiceUrl = fixture.Endpoint, AccessKey = "conduitci", SecretKey = "conduit-ci-storage-only",
            BucketName = $"missing-{Guid.NewGuid():N}", ForcePathStyle = true
        }, "media");
        await Assert.ThrowsAsync<IOException>(() => objects.OpenAsync("opaque", default));
    }
}
