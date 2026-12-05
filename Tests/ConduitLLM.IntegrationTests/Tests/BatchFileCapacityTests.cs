#if !CONDUIT_NATIVE_AOT
using System.Buffers;
using System.Buffers.Text;
using System.Diagnostics;
using System.Security.Cryptography;

using Amazon.S3;
using ConduitLLM.BatchTestFixtures;
using ConduitLLM.Configuration;
using ConduitLLM.Configuration.Entities;
using ConduitLLM.Core.Interfaces;
using ConduitLLM.Core.Options;
using ConduitLLM.Core.Services;
using ConduitLLM.Gateway.Endpoints;
using ConduitLLM.Gateway.Options;
using ConduitLLM.Gateway.Services.Batches;
using ConduitLLM.IntegrationTests.Infrastructure;
using ConduitLLM.Media;
using ConduitLLM.Persistence.Interfaces;
using ConduitLLM.Persistence.Npgsql;
using ConduitLLM.SchemaStartupFixtures;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using Npgsql;
using Xunit.Abstractions;

namespace ConduitLLM.IntegrationTests.Tests;

// Run this collection in isolation so peak RSS does not include concurrently running tests.
[CollectionDefinition("Batch file capacity", DisableParallelization = true)]
public sealed class BatchFileCapacityCollection :
    ICollectionFixture<PostgresLockTestContainerFixture>, ICollectionFixture<S3StorageFixture>;

[Collection("Batch file capacity")]
[Trait("Component", "BatchFileCapacity")]
public sealed class BatchFileCapacityTests(PostgresLockTestContainerFixture postgres, S3StorageFixture s3, ITestOutputHelper output)
{
    private const int Rows = 50_000, RowBytes = 4_000;

    [Fact]
    public async Task MaximumFileIsAdmittedAndRewrittenAndOnlyEligibleObjectsAreSwept()
    {
        using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(8));
        var ct = deadline.Token;
        var db = await SchemaStartupDatabase.CreateAsync(postgres.ConnectionString, false, ct);
        try
        {
            await using var source = NpgsqlDataSource.Create(db.ConnectionString);
            await using var dbContext = new ConduitDbContext(new DbContextOptionsBuilder<ConduitDbContext>().UseNpgsql(source).Options);
            await dbContext.Database.MigrateAsync(ct);
            var owner = new VirtualKey { KeyName = "qualification", KeyHash = Guid.NewGuid().ToString("N"),
                VirtualKeyGroup = new VirtualKeyGroup { GroupName = "qualification" } };
            dbContext.Add(owner);
            await dbContext.SaveChangesAsync(ct);
            var s3Options = new S3StorageOptions { ServiceUrl = s3.Endpoint, BucketName = $"capacity-{Guid.NewGuid():N}",
                AccessKey = "conduitci", SecretKey = "conduit-ci-storage-only", ForcePathStyle = true };
            using var s3Client = new AmazonS3Client(s3Options.AccessKey, s3Options.SecretKey,
                new AmazonS3Config { ServiceURL = s3.Endpoint, ForcePathStyle = true });
            await s3Client.PutBucketAsync(s3Options.BucketName, ct);
            using var objects = new S3BatchObjectStore(s3Options, "media");
            var store = new NpgsqlBatchRuntimeStore(source);
            var files = Options.Create(new BatchFileOptions());
            var limits = Options.Create(new BatchAdmissionLimits());
            var jsonl = new BatchJsonlProcessor(Options.Create(new BillingAdmissionOptions()), files);
            var uploads = new BatchFileService(store, objects, jsonl, files, limits, NullLogger<BatchFileService>.Instance);
            // Borrow only the fixture's configured model/credential. The data paths below use S3 and PostgreSQL.
            var services = new ServiceCollection();
            new BatchJobTestStorage().Register(services, enableBilling: false);
            services.AddSingleton(jsonl);
            services.AddSingleton<IBatchRuntimeStore>(store);
            await using var provider = services.BuildServiceProvider();
            await using var scope = provider.CreateAsyncScope();
            var keys = new Mock<IVirtualKeyRuntimeService>(MockBehavior.Strict);
            keys.Setup(k => k.GetVirtualKeyInfoForValidationAsync(owner.Id, ct)).ReturnsAsync(owner);
            var routing = new BatchRoutingService(store, objects, keys.Object, scope.ServiceProvider.GetRequiredService<BatchRouteResolver>(),
                jsonl, new TiktokenCounter(NullLogger<TiktokenCounter>.Instance), files, limits, NullLogger<BatchRoutingService>.Instance);

            await using var original = BatchTemporaryFile.Open();
            var expectedHash = await WriteFixtureAsync(original, Rows, RowBytes, ct);
            Assert.Equal(200_000_000, original.Length);
            using var multipart = new MultipartFormDataContent();
            multipart.Add(new StreamContent(original), "file", "fixture.jsonl");
            multipart.Add(new StringContent("batch"), "purpose");
            var http = new DefaultHttpContext();
            http.Request.ContentType = multipart.Headers.ContentType!.ToString();
            http.Request.ContentLength = multipart.Headers.ContentLength;
            // Each part is seekable, so HttpClient can concatenate their streams without copying the file.
            http.Request.Body = await multipart.ReadAsStreamAsync(ct);
            using var process = Process.GetCurrentProcess();
            var baseline = process.WorkingSet64;
            var peakBefore = process.PeakWorkingSet64;
            var sw = Stopwatch.StartNew();
            var file = await BatchMultipartUpload.ReadAsync(http, files.Value, uploads, owner.Id, ct);
            var uploadMs = sw.ElapsedMilliseconds;
            Assert.Equal(original.Length, file.SizeBytes);
            Assert.NotEqual(file.Id, file.ObjectKey);
            Assert.Null(await uploads.OpenAsync(owner.Id + 1, file.Id, ct));

            sw.Restart();
            var job = await routing.AdmitAsync(owner.Id, file.Id, ct: ct);
            var admissionMs = sw.ElapsedMilliseconds;
            Assert.Equal(Rows, job.TotalCount);
            Assert.Equal(Rows, await dbContext.Set<BatchItem>().CountAsync(i => i.JobId == job.Id, ct));

            sw.Restart();
            await using (var stored = (await uploads.OpenAsync(owner.Id, file.Id, ct))!)
            await using (var rewritten = BatchTemporaryFile.Open())
            {
                var summary = await jsonl.RewriteAsync(stored, rewritten, files.Value.MaxLineBytes,
                    new(job.ProviderType, job.ModelAlias, job.ProviderModel, true), ct);
                var rewriteMs = sw.ElapsedMilliseconds;
                Assert.Equal(Rows, summary.RequestCount);
                Assert.Equal(summary.Bytes, rewritten.Length);
                Assert.InRange(summary.Bytes, 190_000_000, file.SizeBytes);
                process.Refresh();
                output.WriteLine($"batch-capacity rows={Rows} input_bytes={file.SizeBytes} rewritten_bytes={summary.Bytes} " +
                    $"upload_ms={uploadMs} admission_ms={admissionMs} rewrite_ms={rewriteMs} " +
                    $"testhost_start_rss_bytes={baseline} testhost_prior_peak_rss_bytes={peakBefore} " +
                    $"testhost_peak_rss_bytes={process.PeakWorkingSet64}");
            }
            await using (var stored = (await uploads.OpenAsync(owner.Id, file.Id, ct))!)
                Assert.Equal(expectedHash, await SHA256.HashDataAsync(stored, ct));

            // A file admitted for the wider Gateway ceiling may exceed Groq's 100 MB limit after projection.
            await using (var stored = (await uploads.OpenAsync(owner.Id, file.Id, ct))!)
            {
                var overGroq = await Assert.ThrowsAsync<BatchInputException>(() => jsonl.RewriteAsync(stored, Stream.Null,
                    files.Value.MaxLineBytes, new(ProviderType.Groq, job.ModelAlias, "openai/gpt-oss-20b", true), ct));
                Assert.True(overGroq.TooLarge);
                Assert.Contains("provider's batch limits", overGroq.Message);
            }

            original.Position = original.Length;
            original.WriteByte((byte)' ');
            original.Position = 0;
            Assert.Equal(413, (await Assert.ThrowsAsync<BatchFileException>(
                () => uploads.UploadAsync(owner.Id, "too-big.jsonl", original, ct))).StatusCode);
            await using var compact = BatchTemporaryFile.Open();
            await WriteFixtureAsync(compact, Rows + 1, 256, ct);
            var tooMany = await Assert.ThrowsAsync<BatchFileException>(() => uploads.UploadAsync(owner.Id, "too-many.jsonl", compact, ct));
            Assert.Equal(413, tooMany.StatusCode);
            Assert.Contains("Line 50001", tooMany.Message);
            Assert.Single(await uploads.ListAsync(owner.Id, null, 10, false, true, ct));
            Assert.Equal([file.ObjectKey], await objects.ListOlderThanAsync(DateTime.UtcNow.AddDays(1), ct).ToListAsync(ct));

            // Expire both an unreferenced file and an active job's input. Also simulate a PUT that lost metadata.
            compact.SetLength(0);
            await WriteFixtureAsync(compact, 1, 256, ct);
            var expired = await uploads.UploadAsync(owner.Id, "expired.jsonl", compact, ct);
            var orphan = Guid.NewGuid().ToString("N");
            compact.Position = 0;
            await objects.PutAsync(orphan, compact, ct);
            await dbContext.Database.ExecuteSqlAsync($"""
                UPDATE "BatchFiles" SET "CreatedAt" = now() - interval '31 days', "ExpiresAt" = now() - interval '1 day'
                WHERE "Id" IN ({file.Id}, {expired.Id})
                """, ct);
            var clock = new SweepClock();
            using var cleanup = new BatchFileCleanup(provider.GetRequiredService<IServiceScopeFactory>(),
                objects, files, NullLogger<BatchFileCleanup>.Instance, clock);
            await cleanup.SweepAsync(ct);
            Assert.True(await store.IsObjectDeletedAsync(expired.ObjectKey, ct));
            Assert.False(await store.IsObjectDeletedAsync(orphan, ct));
            var remaining = await objects.ListOlderThanAsync(clock.GetUtcNow().UtcDateTime.AddDays(1), ct).ToListAsync(ct);
            Assert.Equal(2, remaining.Count);
            Assert.Contains(orphan, remaining);
            Assert.Contains(file.ObjectKey, remaining);
            clock.UtcNow = clock.UtcNow.AddMinutes(files.Value.OrphanGraceMinutes + 1);
            await cleanup.SweepAsync(ct);
            await cleanup.SweepAsync(ct);
            Assert.True(await store.IsObjectDeletedAsync(orphan, ct));
            Assert.False(await store.IsObjectDeletedAsync(file.ObjectKey, ct));
            Assert.Equal([file.ObjectKey], await objects.ListOlderThanAsync(clock.GetUtcNow().UtcDateTime, ct).ToListAsync(ct));
        }
        finally { await SchemaStartupDatabase.DropAsync(postgres.ConnectionString, db.Name); }
    }

    private sealed class SweepClock : TimeProvider
    {
        internal DateTimeOffset UtcNow { get; set; } = DateTimeOffset.UtcNow;
        public override DateTimeOffset GetUtcNow() => UtcNow;
    }

    // Fixed-width ASCII rows with unique IDs. Keep only one row in memory; leave room on the wire for
    // provider-specific fields by padding each original row with insignificant trailing JSON whitespace.
    private static async Task<byte[]> WriteFixtureAsync(Stream output, int count, int bytesPerRow, CancellationToken ct)
    {
        var prefix = """
            {"custom_id":"00000","method":"POST","url":"/v1/chat/completions","body":{"model":"chat-model","messages":[{"role":"user","content":"
            """u8.ToArray();
        var suffix = "\"}]}}"u8.ToArray();
        var row = new byte[bytesPerRow];
        row.AsSpan().Fill((byte)' ');
        prefix.CopyTo(row, 0);
        var suffixAt = row.Length - (row.Length >= 400 ? 160 : 8) - suffix.Length;
        var phrase = "capacity fixture "u8.ToArray();
        for (int i = prefix.Length; i < suffixAt; i++) row[i] = phrase[(i - prefix.Length) % phrase.Length];
        suffix.CopyTo(row, suffixAt);
        row[^1] = (byte)'\n';
        var offset = prefix.AsSpan().IndexOf("00000"u8);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        for (var i = 1; i <= count; i++)
        {
            if (!Utf8Formatter.TryFormat(i, row.AsSpan(offset, 5), out _, new StandardFormat('D', 5)))
                throw new InvalidOperationException("Fixture ID exceeds five digits.");
            hash.AppendData(row);
            await output.WriteAsync(row, ct);
        }
        output.Position = 0;
        return hash.GetHashAndReset();
    }
}
#endif
