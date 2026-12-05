using System.Text;
using System.Text.Json;

using ConduitLLM.Configuration;
using ConduitLLM.Configuration.Entities;
using ConduitLLM.Core.Exceptions;
using ConduitLLM.Core.Interfaces;
using ConduitLLM.Core.Models.Batches;
using ConduitLLM.Gateway.Services.Batches;
using ConduitLLM.Persistence;
using ConduitLLM.Persistence.Interfaces;

using Moq;

namespace ConduitLLM.Tests.Gateway.Batches;

[Trait("Category", "Unit")]
public sealed class BatchResultIngestorTests
{
    private static BatchProviderRow Success(string id, string text = "answer") =>
        new(id, "private-row", "private-request", 200, JsonElement.Parse($$$$"""
            {"model":"private-model","choices":[{"message":{"content":"{{{{text}}}}"}}],"x_groq":{"usage":{"prompt_tokens":8,"completion_tokens":2}}}
            """), new(8, 2, 1, 0, 0.03m), null, BatchItemOutcome.Succeeded);

    private static BatchProviderRow Failure(string id, string code = "invalid_request_error") =>
        new(id, null, null, 400, JsonElement.Parse("""{"error":{"message":"private diagnostic"}}"""),
            null, new("private diagnostic", code, "private type", "private param"), BatchItemOutcome.Failed);

    [Fact]
    public async Task UnorderedFilesAreMatchedOnceAndOnlyDescriptorsAreReturnedForPublication()
    {
        var run = new Fixture("a", "b", "A");
        run.Rows["out"] = [Success("A"), Failure("b"), Success("a")];
        run.Rows["err"] = [Success("a"), Failure("b")];
        var result = await run.Ingest(new() { TerminalStatus = "completed", CompletedCount = 2, FailedCount = 1 });
        Assert.False(result.NeedsReconciliation);
        Assert.Empty(result.Errors);
        Assert.Equal(3, run.Recorded.Count);
        var first = run.Recorded["a"];
        Assert.Equal(1, first.LineNumber);
        Assert.Equal(BatchItemOutcome.Succeeded, first.Outcome);
        Assert.Null(first.Cost);
        Assert.Null(first.RequestLogId);
        Assert.Matches("^[a-f0-9]{64}$", first.ResultDigest);
        Assert.Equal(new BatchItemUsage(8, 2, 1, 0, 0.03m),
            JsonSerializer.Deserialize(first.UsageJson, BatchAccountingJsonContext.Default.BatchItemUsage));

        var output = run.File(result.OutputFile, BatchFilePurpose.Output);
        Assert.Equal(new[] { "a", "A" }, output.Select(r => r.GetProperty("custom_id").GetString()));
        Assert.NotEqual(output[0].GetProperty("id").GetString(), output[1].GetProperty("id").GetString());
        var body = output[0].GetProperty("response").GetProperty("body");
        Assert.Equal("caller", body.GetProperty("model").GetString());
        Assert.Equal(8, body.GetProperty("usage").GetProperty("prompt_tokens").GetInt32());
        Assert.Equal("answer", body.GetProperty("choices")[0].GetProperty("message").GetProperty("content").GetString());
        var failure = Assert.Single(run.File(result.ErrorFile, BatchFilePurpose.Error));
        Assert.Equal("b", failure.GetProperty("custom_id").GetString());
        Assert.Equal("invalid_request_error", failure.GetProperty("error").GetProperty("code").GetString());
        Assert.Equal(JsonValueKind.Null, failure.GetProperty("response").ValueKind);
        Assert.Equal(2, run.Objects.Count);
    }

    [Theory]
    [InlineData("expired", "batch_expired", BatchItemOutcome.Expired)]
    [InlineData("cancelled", "batch_canceled", BatchItemOutcome.Cancelled)]
    public async Task InterruptedJobsRetainBillableRowsAndUseOneBasedInlineEvidence(
        string terminal, string code, BatchItemOutcome outcome)
    {
        var run = new Fixture("done", "stopped");
        run.Rows["out"] = [Success("done")];
        var result = await run.Ingest(new()
        {
            TerminalStatus = terminal, CompletedCount = 1, FailedCount = 0,
            Errors = [new("private diagnostic", code, Line: 2)]
        });
        Assert.False(result.NeedsReconciliation);
        Assert.NotNull(run.Recorded["done"].UsageJson);
        Assert.Equal(outcome, run.Recorded["stopped"].Outcome);
        Assert.Equal(new BatchItemUsage(0, 0), JsonSerializer.Deserialize(run.Recorded["stopped"].UsageJson,
            BatchAccountingJsonContext.Default.BatchItemUsage));
        Assert.Equal(2, Assert.Single(result.Errors).Line);
        Assert.Equal("done", Assert.Single(run.File(result.OutputFile, BatchFilePurpose.Output)).GetProperty("custom_id").GetString());
        Assert.Equal("stopped", Assert.Single(run.File(result.ErrorFile, BatchFilePurpose.Error)).GetProperty("custom_id").GetString());
    }

    [Theory]
    [InlineData("failed")]
    [InlineData("expired")]
    [InlineData("cancelled")]
    [InlineData("completed")]
    public async Task MissingRowsAreNeverInventedFromTerminalStatusOrJobWideDiagnostics(string terminal)
    {
        var run = new Fixture("missing");
        run.Job.ProviderOutputFileId = run.Job.ProviderErrorFileId = null;
        var result = await run.Ingest(new()
        {
            TerminalStatus = terminal, Errors = [new("private diagnostic", "private_token", "private type", "private param")]
        });
        Assert.True(result.NeedsReconciliation);
        Assert.Contains(result.Errors, e => e.Code == "batch_result_missing");
        Assert.DoesNotContain("private", string.Join(" ", result.Errors));
        Assert.Null(result.OutputFile);
        Assert.Null(result.ErrorFile);
        Assert.Empty(run.Recorded);
        Assert.Empty(run.Objects);
    }

    [Fact]
    public async Task ForeignConflictingAndContradictoryRowsNeverEnterPublishedFiles()
    {
        var run = new Fixture("good", "conflict", "inline-conflict");
        run.Rows["out"] = [Success("good"), Success("conflict", "sensitive"), Success("foreign", "sensitive")];
        run.Rows["err"] = [Success("conflict", "other"), Success("inline-conflict", "sensitive")];
        var result = await run.Ingest(new()
        {
            Errors = [new("invalid", "invalid_model", Line: 3), new("invalid", "invalid_model", Line: 99)]
        });
        Assert.True(result.NeedsReconciliation);
        Assert.Contains(result.Errors, e => e.Code == "batch_result_unknown");
        Assert.Contains(result.Errors, e => e.Code == "batch_result_conflict");
        Assert.Equal("good", Assert.Single(run.Recorded).Key);
        Assert.Single(run.File(result.OutputFile, BatchFilePurpose.Output));
        Assert.Null(result.ErrorFile);
        Assert.DoesNotContain("sensitive", Assert.Single(run.Objects).Value);
    }

    [Fact]
    public async Task MissingUsageAndInconsistentCountsKeepPartialResultsAvailable()
    {
        var run = new Fixture("a", "b");
        run.Rows["out"] = [Success("a") with { Usage = null }];
        run.Rows["err"] = [Failure("b") with { Usage = new(2, 1) }];
        var result = await run.Ingest(new() { CompletedCount = 2, FailedCount = 0 });
        Assert.True(result.NeedsReconciliation);
        Assert.Contains(result.Errors, e => e.Code == "batch_usage_missing");
        Assert.Contains(result.Errors, e => e.Code == "batch_count_mismatch");
        Assert.Null(run.Recorded["a"].UsageJson);
        Assert.NotNull(run.Recorded["b"].UsageJson);
        Assert.NotNull(result.OutputFile);
        Assert.NotNull(result.ErrorFile);
    }

    [Fact]
    public async Task OnlyConfirmedUnbilledErrorsGetExplicitZeroEvidence()
    {
        var run = new Fixture("validation", "unknown", "partial", "estimated");
        run.Rows["err"] =
        [
            Failure("validation", "invalid_model"),
            Failure("unknown", "server_error") with { StatusCode = 500 },
            Failure("partial", "batch_expired") with { Outcome = BatchItemOutcome.Expired, HasIncompleteUsage = true },
            Failure("estimated") with { EstimatedCost = .01m }
        ];
        var result = await run.Ingest();
        Assert.True(result.NeedsReconciliation);
        Assert.Equal(new BatchItemUsage(0, 0), JsonSerializer.Deserialize(run.Recorded["validation"].UsageJson,
            BatchAccountingJsonContext.Default.BatchItemUsage));
        Assert.Null(run.Recorded["unknown"].UsageJson);
        Assert.Null(run.Recorded["partial"].UsageJson);
        Assert.Null(run.Recorded["estimated"].UsageJson);
    }

    [Fact]
    public async Task ProviderCostEvidenceIsPrivateWhileGeneratedContentIsPreserved()
    {
        var run = new Fixture("a");
        run.Rows["out"] = [Success("a") with
        {
            Body = JsonElement.Parse("""
                {"choices":[{"message":{"content":"cost"}}],"x_groq":{"usage":{"prompt_tokens":8,
                "completion_tokens":2,"cost":0.03,"estimated_cost":0.02,"is_batch":false}}}
                """)
        }];
        var result = await run.Ingest();
        var body = Assert.Single(run.File(result.OutputFile, BatchFilePurpose.Output)).GetProperty("response").GetProperty("body");
        Assert.Equal("cost", body.GetProperty("choices")[0].GetProperty("message").GetProperty("content").GetString());
        foreach (var usage in new[] { body.GetProperty("usage"), body.GetProperty("x_groq").GetProperty("usage") })
        {
            Assert.False(usage.TryGetProperty("cost", out _));
            Assert.False(usage.TryGetProperty("estimated_cost", out _));
            Assert.False(usage.TryGetProperty("is_batch", out _));
        }
        Assert.Equal(.03m, JsonSerializer.Deserialize(run.Recorded["a"].UsageJson,
            BatchAccountingJsonContext.Default.BatchItemUsage)!.ProviderReportedCost);
    }

    [Fact]
    public async Task PartialUsageOnAnErrorIsNotEvidenceOfZeroSpend()
    {
        var run = new Fixture("a");
        run.Rows["err"] = [Failure("a") with
        {
            Body = JsonElement.Parse("""{"x_groq":{"usage":{"prompt_tokens":8}}}""")
        }];
        var result = await run.Ingest();
        Assert.True(result.NeedsReconciliation);
        Assert.Contains(result.Errors, e => e.Code == "batch_usage_missing");
        Assert.Null(run.Recorded["a"].UsageJson);
        Assert.NotNull(result.ErrorFile);
    }

    [Fact]
    public async Task AReportedDamagedLineRequiresReconciliationEvenWhenAllExpectedRowsArrive()
    {
        var run = new Fixture("a", "b");
        run.Rows["out"] = [Success("a"), Success("b")];
        run.ReportDamagedLine();
        var result = await run.Ingest();
        Assert.True(result.NeedsReconciliation);
        Assert.Equal("batch_result_invalid", Assert.Single(result.Errors).Code);
        Assert.Equal(2, run.File(result.OutputFile, BatchFilePurpose.Output).Length);
    }

    [Fact]
    public async Task BadProviderFileDoesNotPreventIngestingTheOtherFile()
    {
        var run = new Fixture("a", "b");
        run.Rows["out"] = [Success("a")];
        run.Rows["err"] = [Failure("b")];
        run.DownloadFailure = new BatchProviderException(BatchFailureKind.InvalidResponse, "private diagnostic");
        var result = await run.Ingest();
        Assert.True(result.NeedsReconciliation);
        Assert.Contains(result.Errors, e => e.Code == "batch_file_unavailable");
        Assert.NotNull(result.OutputFile);
        Assert.NotNull(result.ErrorFile);
    }

    [Fact]
    public async Task InterruptedDownloadRetriesWithoutPublishingPartialFiles()
    {
        var run = new Fixture("a", "b");
        run.Rows["out"] = [Success("a")];
        run.Rows["err"] = [Failure("b")];
        run.DownloadFailure = new BatchProviderException(BatchFailureKind.Retryable, "connection lost");
        await Assert.ThrowsAsync<BatchProviderException>(() => run.Ingest());
        Assert.Empty(run.Objects);
        run.DownloadFailure = null;
        var result = await run.Ingest();
        Assert.False(result.NeedsReconciliation);
        Assert.Equal(2, run.Recorded.Count);
    }

    [Fact]
    public async Task LeaseLossStopsPublicationAndNextWorkerReplaysOnlyMatchingEvidence()
    {
        var run = new Fixture("a", "b", "c") { LoseLeaseAt = 3 };
        run.Rows["out"] = [Success("a"), Success("b"), Success("c")];
        await Assert.ThrowsAsync<BatchLeaseLostException>(() => run.Ingest());
        Assert.Empty(run.Objects);
        Assert.Equal(2, run.Recorded.Count);
        var originalDigest = run.Recorded["a"].ResultDigest;
        run.LoseLeaseAt = null;
        run.Lease = new(run.Job.Id, Guid.NewGuid());
        run.Rows["out"] = [Success("c"), Success("a", "changed"), Success("b")];
        var result = await run.Ingest();
        Assert.True(result.NeedsReconciliation);
        Assert.Equal(originalDigest, run.Recorded["a"].ResultDigest);
        Assert.Equal(new[] { "b", "c" }, run.File(result.OutputFile, BatchFilePurpose.Output)
            .Select(r => r.GetProperty("custom_id").GetString()));
        Assert.Equal(1, run.Replays);
    }

    [Fact]
    public async Task InterruptedObjectPublicationLeavesOnlyUnregisteredObjectsAndCanRebuild()
    {
        var run = new Fixture("a", "b") { FailPutAt = 2 };
        run.Rows["out"] = [Success("a")];
        run.Rows["err"] = [Failure("b")];
        await Assert.ThrowsAsync<IOException>(() => run.Ingest());
        string orphan = Assert.Single(run.Objects).Key;
        run.FailPutAt = null;
        var result = await run.Ingest();
        Assert.False(result.NeedsReconciliation);
        Assert.Equal(2, run.Replays);
        Assert.NotEqual(orphan, result.OutputFile.ObjectKey);
        Assert.Equal(run.Objects[orphan], run.Objects[result.OutputFile.ObjectKey]);
        Assert.NotNull(result.ErrorFile);
    }

    private sealed class Fixture
    {
        public BatchJob Job { get; }
        public BatchLease Lease { get; set; }
        public Dictionary<string, BatchItem> Recorded { get; } = new();
        public Dictionary<string, string> Objects { get; } = new();
        public Dictionary<string, BatchProviderRow[]> Rows { get; } = new() { ["out"] = [], ["err"] = [] };
        public Exception DownloadFailure { get; set; }
        public int? LoseLeaseAt { get; set; }
        public int? FailPutAt { get; set; }
        public int Replays { get; private set; }
        private readonly BatchResultIngestor _ingestor;
        private readonly Mock<IBatchProviderClient> _client = new(MockBehavior.Strict);

        public Fixture(params string[] ids)
        {
            Job = new()
            {
                Id = "job", VirtualKeyId = 42, ProviderType = ProviderType.OpenAI,
                InputFileId = "in", ModelAlias = "caller", ProviderModel = "private-model",
                Endpoint = "/v1/chat/completions", CompletionWindow = "24h", BillingRequestId = "billing", PricingJson = "{}",
                ProviderOutputFileId = "out", ProviderErrorFileId = "err", TotalCount = ids.Length
            };
            Lease = new(Job.Id, Guid.NewGuid());
            var manifest = ids.Select((id, i) => new BatchItem { JobId = Job.Id, LineNumber = i + 1, CustomId = id }).ToList();
            var store = new Mock<IBatchRuntimeStore>(MockBehavior.Strict);
            store.Setup(s => s.ListItemsAsync(42, "job", It.IsAny<int>(), It.IsAny<int>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync((int _, string _, int after, int limit, CancellationToken _) =>
                    (IReadOnlyList<BatchItem>)manifest.Where(item => item.LineNumber > after).Take(Math.Min(1, limit)).ToList());
            store.Setup(s => s.RecordItemAsync(It.IsAny<BatchLease>(), It.IsAny<BatchItem>(), It.IsAny<CancellationToken>()))
                .ReturnsAsync((BatchLease lease, BatchItem item, CancellationToken _) =>
                {
                    if (lease != Lease || LoseLeaseAt == item.LineNumber) return BatchWriteResult.LeaseLost;
                    if (Recorded.TryAdd(item.CustomId, item)) return BatchWriteResult.Applied;
                    var old = Recorded[item.CustomId];
                    if (old.ResultDigest != item.ResultDigest || old.UsageJson != item.UsageJson || old.Outcome != item.Outcome)
                        return BatchWriteResult.Conflict;
                    Replays++;
                    return BatchWriteResult.AlreadyApplied;
                });
            var objects = new Mock<IBatchObjectStore>(MockBehavior.Strict);
            objects.Setup(s => s.PutAsync(It.IsAny<string>(), It.IsAny<Stream>(), It.IsAny<CancellationToken>()))
                .Returns(async (string key, Stream input, CancellationToken ct) =>
                {
                    if (FailPutAt == Objects.Count + 1) throw new IOException("interrupted upload");
                    using var reader = new StreamReader(input, leaveOpen: true);
                    Objects.Add(key, await reader.ReadToEndAsync(ct));
                });
            _client.Setup(c => c.ReadResultsAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
                .Returns((string id, CancellationToken _) => Download(id));
            _ingestor = new(store.Object, objects.Object,
                Microsoft.Extensions.Options.Options.Create(new BatchFileOptions { RetentionDays = 3 }));
        }

        public Task<BatchIngestion> Ingest(BatchProgress progress = null) =>
            _ingestor.IngestAsync(Job, Lease, _client.Object, progress ?? new(), default);

        public void ReportDamagedLine() => _client.As<IRecoverableBatchResults>()
            .Setup(c => c.ReadAvailableResultsAsync(It.IsAny<string>(), It.IsAny<Action<int>>(), It.IsAny<CancellationToken>()))
            .Returns((string id, Action<int> report, CancellationToken _) =>
            {
                if (id == "out") report(2);
                return Download(id);
            });

        private async IAsyncEnumerable<BatchProviderRow> Download(string id)
        {
            await Task.Yield();
            foreach (var row in Rows[id]) yield return row;
            if (id == "out" && DownloadFailure != null) throw DownloadFailure;
        }

        public JsonElement[] File(BatchFile file, BatchFilePurpose purpose)
        {
            Assert.Equal(42, file.VirtualKeyId);
            Assert.Equal(purpose, file.Purpose);
            Assert.StartsWith("file-", file.Id);
            Assert.NotEqual(file.Id, file.ObjectKey);
            Assert.Equal(file.CreatedAt.AddDays(3), file.ExpiresAt);
            var text = Objects[file.ObjectKey];
            Assert.Equal(Encoding.UTF8.GetByteCount(text), file.SizeBytes);
            Assert.DoesNotContain("private", text);
            return text.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(s => JsonElement.Parse(s)).ToArray();
        }
    }
}
