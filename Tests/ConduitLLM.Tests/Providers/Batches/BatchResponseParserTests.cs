using System.Text;
using System.Text.Json;

using ConduitLLM.Configuration.Entities;
using ConduitLLM.Core.Models.Batches;
using ConduitLLM.Persistence;
using ConduitLLM.Providers.Batches;

namespace ConduitLLM.Tests.Providers.Batches;

[Trait("Category", "Unit")]
[Trait("Component", "Providers")]
public sealed class BatchResponseParserTests
{
    [Theory]
    [InlineData("validating", BatchProviderStatus.Validating, false)]
    [InlineData("in_progress", BatchProviderStatus.InProgress, false)]
    [InlineData("finalizing", BatchProviderStatus.Finalizing, false)]
    [InlineData("cancelling", BatchProviderStatus.Cancelling, false)]
    [InlineData("cancelled", BatchProviderStatus.Cancelled, true)]
    [InlineData("completed", BatchProviderStatus.Completed, true)]
    [InlineData("expired", BatchProviderStatus.Expired, true)]
    [InlineData("failed", BatchProviderStatus.Failed, true)]
    [InlineData("future_state", BatchProviderStatus.Unknown, false)]
    public void Job_preserves_unknown_states_and_absent_counts(string raw, BatchProviderStatus status, bool terminal)
    {
        var job = BatchResponseParser.ParseJob(JsonElement.Parse($$"""{"id":"batch","status":"{{raw}}"}"""));
        Assert.Equal(raw, job.RawStatus);
        Assert.Equal(status, job.Status);
        Assert.Equal(terminal, job.IsTerminal);
        Assert.Null(job.CompletedCount);
        Assert.Empty(job.Errors);
    }

    [Fact]
    public void Partial_job_keeps_both_file_references_counts_and_validation_details()
    {
        var job = BatchResponseParser.ParseJob(JsonElement.Parse("""
            {"id":"batch","status":"expired","input_file_id":"in","output_file_id":"out","error_file_id":"err",
             "request_counts":{"total":5,"completed":3,"failed":0},"errors":{"object":"list","data":[
               {"code":"invalid_model","line":4,"message":"Unknown model","param":"body.model"},
               {"code":"invalid_url","line":5}]}}
            """));
        Assert.Equal(("in", "out", "err"), (job.InputFileId, job.OutputFileId, job.ErrorFileId));
        Assert.Equal(5, job.TotalCount);
        Assert.Equal(3, job.CompletedCount);
        Assert.Equal(0, job.FailedCount);
        Assert.Equal(new BatchProviderError("Unknown model", "invalid_model", Param: "body.model", Line: 4), job.Errors[0]);
        Assert.Equal("invalid_url", job.Errors[1].Code);
    }

    [Fact]
    public void File_metadata_preserves_unknown_fields_as_absent_and_reads_unix_seconds()
    {
        var file = BatchResponseParser.ParseFile(JsonElement.Parse("""
            {"id":"file-1","filename":"batch.jsonl","bytes":123,"created_at":1700000000,"expires_at":null}
            """));
        Assert.Equal("batch.jsonl", file.FileName);
        Assert.Equal(123L, file.Bytes);
        Assert.Equal(1700000000L, file.CreatedAt.Value.ToUnixTimeSeconds());
        Assert.Null(file.ExpiresAt);
        Assert.Null(file.Status);
        Assert.Throws<InvalidDataException>(() => BatchResponseParser.ParseFile(JsonElement.Parse("{}")));
        Assert.Throws<InvalidDataException>(() => BatchResponseParser.ParseJob(JsonElement.Parse("""{"id":" "}""")));
    }

    [Fact]
    public void Http_errors_accept_wrapped_strings_and_structured_validation_details()
    {
        var simple = BatchResponseParser.ParseError(JsonElement.Parse("""{"error":"Limit reached","code":429}"""));
        Assert.Equal(new BatchProviderError("Limit reached", "429"), simple);
        var validation = BatchResponseParser.ParseError(JsonElement.Parse("""
            {"detail":[{"loc":["body",0,"model"],"msg":"Required","type":"missing"}]}
            """));
        Assert.Equal(new BatchProviderError("Required", Type: "missing", Param: "body.0.model"), validation);
    }

    [Fact]
    public async Task Rows_survive_fragmented_utf8_and_document_disposal_and_keep_distinct_ids()
    {
        const string first = """
            {"custom_id":" 雪 ","id":"row","response":{"request_id":"req","status_code":200,"body":{
            "id":"completion","usage":{"prompt_tokens":11,"completion_tokens":4,"prompt_tokens_details":{
            "cached_tokens":3,"cache_write_tokens":2},"completion_tokens_details":{"reasoning_tokens":1},
            "estimated_cost":0.0001}}},"error":null}
            """;
        const string last = """
            {"custom_id":"other","response":{"body":{"usage":{"prompt_tokens":2,"total_tokens":3}}}}
            """;
        var content = "\uFEFF" + first.ReplaceLineEndings("") + "\r\n\n" + last;
        await using var stream = new FragmentedStream(Encoding.UTF8.GetBytes(content));
        var rows = await BatchResponseParser.ParseRowsAsync(stream).ToListAsync();
        Assert.Equal(2, rows.Count);
        var row = rows[0];
        Assert.Equal((" 雪 ", "row", "req"), (row.CustomId, row.Id, row.RequestId));
        Assert.Equal("completion", row.Body.Value.GetProperty("id").GetString());
        Assert.Equal(BatchItemOutcome.Succeeded, row.Outcome);
        Assert.Equal(new BatchItemUsage(11, 4, 3, 2, ReasoningTokens: 1), row.Usage);
        Assert.Equal(0.0001m, row.EstimatedCost);
        Assert.Null(rows[1].Usage);
        Assert.Null(rows[1].RequestId);
        Assert.True(stream.CanRead);
    }

    [Fact]
    public async Task Groq_metadata_and_responses_style_usage_preserve_explicit_zero_and_cost()
    {
        var row = Assert.Single(await Rows("""
            {"custom_id":"a","response":{"body":{"x_groq":{"id":"req","usage":{"input_tokens":2,"output_tokens":0,"input_tokens_details":{"cached_tokens":1},"cost":0.002}}}}}
            """));
        Assert.Equal("req", row.RequestId);
        Assert.Equal(new BatchItemUsage(2, 0, 1, ProviderReportedCost: 0.002m), row.Usage);
    }

    [Fact]
    public async Task Recovery_retains_completion_with_unpriceable_usage()
    {
        using var input = new MemoryStream("""
            {"custom_id":"a","response":{"body":{"choices":[],"usage":{"prompt_tokens":1,"completion_tokens":-1}}}}
            """u8.ToArray());
        var row = Assert.Single(await BatchResponseParser.ParseRowsAsync(input, invalidLine: _ =>
            throw new InvalidOperationException("The completion should be retained.")).ToListAsync());
        Assert.Equal(BatchItemOutcome.Succeeded, row.Outcome);
        Assert.Null(row.Usage);
        Assert.True(row.HasIncompleteUsage);
        Assert.True(row.Body!.Value.TryGetProperty("choices", out _));
    }

    [Fact]
    public async Task Distinguishes_unpriceable_evidence_from_an_unbilled_failure()
    {
        var rows = await Rows("""
            {"custom_id":"a","error":{"code":"batch_cancelled","usage":{"cost":0.5}}}
            {"custom_id":"b","response":{"body":{"usage":{"input_tokens":9,"output_tokens":2,"output_tokens_details":{"reasoning_tokens":0},"estimated_cost":0.003}}}}
            {"custom_id":"c","response":{"body":{"usage":{"input_tokens":9,"output_tokens":2,"input_tokens_details":{"cache_write_tokens":7,"cache_write_tokens_details":{"ttl_30m_tokens":4,"ttl_12h_tokens":3}}}}}}
            """);
        Assert.Null(rows[0].Usage);
        Assert.True(rows[0].HasIncompleteUsage);
        Assert.Equal(0, rows[1].Usage!.ReasoningTokens);
        Assert.Null(rows[1].Usage.ProviderReportedCost);
        Assert.Equal(.003m, rows[1].EstimatedCost);
        Assert.Null(rows[2].Usage);
        Assert.True(rows[2].HasIncompleteUsage);
    }

    [Fact]
    public async Task Rows_distinguish_http_failures_expiry_and_cancellation()
    {
        var rows = await Rows("""
            {"custom_id":"a","response":{"status_code":400,"request_id":"req","body":{"error":{"message":"Bad model","type":"invalid_request_error","code":"model_not_found","param":"model"}}}}
            {"custom_id":"b","response":null,"error":{"code":"batch_expired","message":"Window ended","request_id":"req-error"}}
            {"custom_id":"c","error":{"code":"batch_cancelled"}}
            """);
        Assert.Equal(BatchItemOutcome.Failed, rows[0].Outcome);
        Assert.Equal("req", rows[0].RequestId);
        Assert.Equal(400, rows[0].StatusCode);
        Assert.Equal(new BatchProviderError("Bad model", "model_not_found", "invalid_request_error", "model"), rows[0].Error);
        Assert.Equal(BatchItemOutcome.Expired, rows[1].Outcome);
        Assert.Equal("req-error", rows[1].RequestId);
        Assert.Equal(BatchItemOutcome.Cancelled, rows[2].Outcome);
        Assert.All(rows, row => Assert.Null(row.Usage));
    }

    [Theory]
    [InlineData("{")]
    [InlineData("""{"response":{}}""")]
    [InlineData("""{"custom_id":"x","response":null,"error":null}""")]
    [InlineData("""{"custom_id":"x","custom_id":"y","error":"ambiguous"}""")]
    [InlineData("""{"custom_id":"\uD800","error":"invalid Unicode"}""")]
    [InlineData("""{"custom_id":"x","response":{"body":{"usage":{"prompt_tokens":-1,"completion_tokens":0}}}}""")]
    public async Task Malformed_rows_report_the_physical_line(string invalid)
    {
        var error = await Assert.ThrowsAsync<InvalidDataException>(() => Rows("\n" + invalid));
        Assert.Contains("line 2", error.Message);
    }

    [Fact]
    public async Task Rejects_an_oversize_unterminated_line()
    {
        await using var stream = new MemoryStream(new byte[BatchResponseParser.MaxRowBytes + 1]);
        var error = await Assert.ThrowsAsync<InvalidDataException>(async () =>
            await BatchResponseParser.ParseRowsAsync(stream).ToListAsync());
        Assert.Contains("exceeds", error.Message);
    }

    [Fact]
    public async Task Yields_before_reading_more_and_preserves_transport_failures()
    {
        await using var stream = new InterruptedStream("{\"custom_id\":\"first\",\"error\":\"failed\"}\n"u8.ToArray());
        await using var reader = BatchResponseParser.ParseRowsAsync(stream).GetAsyncEnumerator();
        Assert.True(await reader.MoveNextAsync());
        Assert.Equal("first", reader.Current.CustomId);
        await Assert.ThrowsAsync<IOException>(async () => await reader.MoveNextAsync());
    }

    [Fact]
    public async Task Cancellation_applies_even_to_already_buffered_rows()
    {
        using var cancellation = new CancellationTokenSource();
        await using var stream = new MemoryStream("{\"custom_id\":\"a\",\"error\":\"failed\"}\n{\"custom_id\":\"b\",\"error\":\"failed\"}\n"u8.ToArray());
        await using var reader = BatchResponseParser.ParseRowsAsync(stream).GetAsyncEnumerator(cancellation.Token);
        Assert.True(await reader.MoveNextAsync());
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await reader.MoveNextAsync());
    }

    private static async Task<List<BatchProviderRow>> Rows(string content)
    {
        await using var stream = new MemoryStream(Encoding.UTF8.GetBytes(content));
        return await BatchResponseParser.ParseRowsAsync(stream).ToListAsync();
    }

    private sealed class FragmentedStream(byte[] content) : MemoryStream(content)
    {
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            base.ReadAsync(buffer[..1], cancellationToken);
    }

    private sealed class InterruptedStream(byte[] content) : MemoryStream(content)
    {
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) =>
            Position == Length ? throw new IOException("Interrupted") : base.ReadAsync(buffer, cancellationToken);
    }
}
