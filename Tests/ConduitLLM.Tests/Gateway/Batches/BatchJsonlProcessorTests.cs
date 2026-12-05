using System.Globalization;
using System.Text;
using System.Text.Json;

using ConduitLLM.Configuration;
using ConduitLLM.Gateway.Options;
using ConduitLLM.Gateway.Services.Batches;

using Xunit.Abstractions;

namespace ConduitLLM.Tests.Gateway.Batches;

[Trait("Category", "Unit")]
[Trait("Component", "Gateway")]
public sealed class BatchJsonlProcessorTests(ITestOutputHelper output)
{
    private const string Messages = """[{"role":"user","content":"private prompt"}]""";
    private static readonly BatchRewriteTarget OpenAI = new(ProviderType.OpenAI, "alias", "gpt-4.1-mini", true);

    private static BatchJsonlProcessor Processor(long maxBytes = 200_000_000, int maxLine = 4 * 1024 * 1024) => new(
        Microsoft.Extensions.Options.Options.Create(new BillingAdmissionOptions()),
        Microsoft.Extensions.Options.Options.Create(new BatchFileOptions { MaxFileBytes = maxBytes, MaxLineBytes = maxLine }));

    private static MemoryStream Input(string text) => new(Encoding.UTF8.GetBytes(text), writable: false);

    private static string Row(string id = "A", string extra = "", string messages = Messages) =>
        "{\"custom_id\":\"" + id + "\",\"method\":\"POST\",\"url\":\"/v1/chat/completions\"," +
        "\"body\":{\"model\":\"alias\",\"messages\":" + messages + extra + "}}";

    [Fact]
    public async Task Inspect_bounds_decoded_custom_ids_by_utf8_bytes()
    {
        var id = new string('λ', 1024);
        using var input = Input(Row(id) + "\n" + Row(id + "a"));
        var error = await Assert.ThrowsAsync<BatchInputException>(() => Processor().InspectAsync(input, 4096, default));
        Assert.Equal(2, error.Line);
        Assert.Contains("2048 UTF-8 bytes", error.Message);
    }

    [Fact]
    public async Task Inspect_counts_original_bytes_and_accepts_distinct_case_sensitive_ids()
    {
        using var input = Input("\uFEFF" + Row() + "\r\n" + Row("a") + "\n" + Row("λ"));
        var info = await Processor().InspectAsync(input, 4096, default);
        Assert.Equal(new BatchFileSummary("alias", 3, input.Length), info);
        Assert.True(input.CanRead);
    }

    public static IEnumerable<object[]> BadRows()
    {
        foreach (string row in new[]
        {
            "", " ", "null", "[]", "{private prompt", "{}", Row(" "), Row(@"\u0041"), Row(@"B\u0000"),
            Row("B").Replace("POST", "GET"), Row("B").Replace("/chat/completions", "/embeddings"),
            Row("B").Replace("alias", "other"), Row("B").Replace("alias", " "),
            Row("B").Replace("\"body\":", "\"body\":null,\"body\":"),
            Row("B", messages: "[]"), Row("B", messages: "[null]"),
            Row("B", messages: """[{"role":"user"}]"""),
            Row("B", messages: """[{"role":"assistant","audio":{"id":"audio-private"}}]"""),
            Row("B", messages: """[{"role":"user","content":[{"type":"file","file":{"file_id":"file-private"}}]}]"""),
            Row("B", messages: """[{"role":"user","content":[{"type":"file","file":{"file_data":"YQ==","file_id":"file-private"}}]}]"""),
            Row("B", messages: """[{"role":"user","content":[{"type":"file","file":{"filename":"empty"}}]}]"""),
            Row("B", messages: """[{"role":"unknown","content":"private prompt"}]"""),
            Row("B", messages: """[{"role":"assistant","content":[{"type":"image_url"}]}]"""),
            Row("B", messages: """[{"role":"user","content":[{"type":"text","text":1}]}]""")
        })
            yield return [row];
        foreach (string option in new[]
        {
            "\"stream\":true", "\"stream_options\":{\"include_usage\":true}", "\"enable_agentic_mode\":true",
            "\"agentic_mode\":true", "\"max_agentic_iterations\":2", "\"function_configuration_ids\":[1]",
            "\"max_tokens\":0", "\"max_completion_tokens\":-1", "\"max_tokens\":1,\"max_completion_tokens\":2",
            "\"maxOutputTokens\":123", "\"n\":0", "\"temperature\":5", "\"tools\":[null]",
            "\"response_format\":{\"type\":\"json_schema\"}", "\"previous_response_id\":\"resp-private\"",
            "\"prompt\":{\"id\":\"prompt-private\"}"
        })
            yield return [Row("B", "," + option)];
    }

    [Theory]
    [MemberData(nameof(BadRows))]
    public async Task Invalid_input_fails_on_offending_line_without_exposing_content(string badRow)
    {
        using var input = Input(Row() + "\n" + badRow + "\n");
        var error = await Assert.ThrowsAsync<BatchInputException>(() => Processor().ValidateAsync(input, 4096, default));
        Assert.Equal(2, error.Line);
        Assert.Contains("Line 2.", error.Message);
        Assert.False(error.TooLarge);
        Assert.DoesNotContain("private", error.ToString());
    }

    [Fact]
    public async Task Inline_file_data_and_tool_parameter_names_are_not_provider_references()
    {
        var messages = """[{"role":"user","content":[{"type":"file","file":{"filename":"a.txt","file_data":"data:text/plain;base64,YQ=="}}]}]""";
        var tools = ""","tools":[{"type":"function","function":{"name":"lookup","parameters":{"type":"object","properties":{"file_id":{"type":"string"}}}}}]""";
        using var input = Input(Row(extra: tools, messages: messages));
        using var staged = new MemoryStream();
        await Processor().RewriteAsync(input, staged, 4096, OpenAI, default);
        using var doc = JsonDocument.Parse(staged.ToArray());
        var body = doc.RootElement.GetProperty("body");
        var file = body.GetProperty("messages")[0].GetProperty("content")[0].GetProperty("file");
        Assert.Equal("data:text/plain;base64,YQ==", file.GetProperty("file_data").GetString());
        Assert.True(body.GetProperty("tools")[0].GetProperty("function").GetProperty("parameters")
            .GetProperty("properties").TryGetProperty("file_id", out _));
    }

    [Fact]
    public async Task Empty_and_non_utf8_are_invalid()
    {
        foreach (var bytes in new[] { Array.Empty<byte>(), Encoding.UTF8.GetBytes(Row()).Select(b => b == 'p' ? (byte)255 : b).ToArray() })
        {
            using var stream = new MemoryStream(bytes);
            var error = await Assert.ThrowsAsync<BatchInputException>(() => Processor().ValidateAsync(stream, 4096, default));
            Assert.Equal(1, error.Line);
        }
    }

    [Theory]
    [InlineData(ProviderType.OpenAI, "gpt-4.1-mini", "max_completion_tokens")]
    [InlineData(ProviderType.Groq, "llama-3.1-8b-instant", "max_completion_tokens")]
    [InlineData(ProviderType.DeepInfra, "meta-llama/Llama-3.3-70B-Instruct", "max_tokens")]
    public async Task Rewrite_uses_provider_mapping_and_preserves_upload(ProviderType provider, string model, string tokenField)
    {
        var messages = """[{"role":"user","content":[{"type":"text","text":"first"},{"type":"image_url","image_url":{"url":"https://example.com/input"}}]}]""";
        var extra = ""","stream":false,"enable_agentic_mode":false,"temperature":0.4,"stop":"done","session_id":"internal","response_format":{"type":"text"},"tools":[{"type":"function","function":{"name":"weather","parameters":{"type":"object"}}}]""";
        var original = Row("λ", extra, messages);
        using var input = Input(original);
        using var staged = new MemoryStream();
        var target = new BatchRewriteTarget(provider, "alias", model, true, 900);
        var result = await Processor().RewriteAsync(input, staged, 4096, target, default);
        Assert.Equal(new BatchFileSummary("alias", 1, staged.Length), result);
        Assert.Equal(original, Encoding.UTF8.GetString(input.ToArray()));
        Assert.Equal((byte)'\n', staged.ToArray()[^1]);
        using var doc = JsonDocument.Parse(staged.ToArray());
        var row = doc.RootElement;
        Assert.Equal("λ", row.GetProperty("custom_id").GetString());
        Assert.Equal("POST", row.GetProperty("method").GetString());
        Assert.Equal("/v1/chat/completions", row.GetProperty("url").GetString());
        var body = row.GetProperty("body");
        Assert.Equal(model, body.GetProperty("model").GetString());
        Assert.Equal(900, body.GetProperty(tokenField).GetInt32());
        Assert.False(body.TryGetProperty(tokenField == "max_tokens" ? "max_completion_tokens" : "max_tokens", out _));
        Assert.False(body.TryGetProperty("response_format", out _));
        Assert.False(body.TryGetProperty("session_id", out _));
        Assert.False(body.TryGetProperty("enable_agentic_mode", out _));
        Assert.Equal(0.4, body.GetProperty("temperature").GetDouble(), 5);
        Assert.Equal("weather", body.GetProperty("tools")[0].GetProperty("function").GetProperty("name").GetString());
        Assert.Equal("image_url", body.GetProperty("messages")[0].GetProperty("content")[1].GetProperty("type").GetString());
    }

    [Fact]
    public async Task Observer_sees_the_limits_sent_upstream_including_choice_count()
    {
        using var input = Input(Row(extra: ""","max_tokens":23,"n":3""") + "\n" + Row("B"));
        using var staged = new MemoryStream();
        var items = new List<BatchRewriteItem>();
        await Processor().RewriteAsync(input, staged, 4096, OpenAI, default, (item, _) =>
        {
            items.Add(item);
            return ValueTask.CompletedTask;
        });
        Assert.Collection(items, first =>
        {
            Assert.Equal("A", first.CustomId);
            Assert.Equal(1, first.LineNumber);
            Assert.Equal(69, first.MaximumOutputTokens);
            Assert.Equal(23, first.Request.MaxCompletionTokens);
            Assert.Null(first.Request.MaxTokens);
        }, second =>
        {
            Assert.Equal(2, second.LineNumber);
            Assert.Equal(4096, second.MaximumOutputTokens);
        });
        var rows = Encoding.UTF8.GetString(staged.ToArray()).Split('\n', StringSplitOptions.RemoveEmptyEntries);
        using var first = JsonDocument.Parse(rows[0]);
        using var second = JsonDocument.Parse(rows[1]);
        Assert.Equal(23, first.RootElement.GetProperty("body").GetProperty("max_completion_tokens").GetInt32());
        Assert.Equal(4096, second.RootElement.GetProperty("body").GetProperty("max_completion_tokens").GetInt32());
    }

    [Fact]
    public async Task Rejects_ineligible_routes_and_unsafe_output_bounds_before_writing()
    {
        var groq = new BatchRewriteTarget(ProviderType.Groq, "alias", "llama-3.1-8b-instant", true);
        foreach (var (target, extra) in new[]
        {
            (OpenAI with { ModelAlias = "other" }, ""),
            (OpenAI with { ModelSupportsBatch = false }, ""),
            (OpenAI with { CompletionWindow = "2d" }, ""),
            (groq with { ProviderModel = "not-eligible" }, ""),
            (groq, ""","n":2"""),
            (OpenAI with { ModelMaxOutputTokens = 128 }, ""","max_tokens":129"""),
            (OpenAI, ""","max_completion_tokens":32769"""),
            (OpenAI, ""","n":2147483647""")
        })
        {
            using var input = Input(Row(extra: extra));
            using var staged = new MemoryStream();
            await Assert.ThrowsAsync<BatchInputException>(() => Processor().RewriteAsync(input, staged, 4096, target, default));
            Assert.Equal(0, staged.Length);
        }
    }

    [Fact]
    public async Task Checks_both_original_and_rewritten_byte_limits_including_final_newline()
    {
        string row = Row("λ");
        int bytes = Encoding.UTF8.GetByteCount(row);
        await Processor(bytes).ValidateAsync(Input(row), bytes, default);
        var tooLong = await Assert.ThrowsAsync<BatchInputException>(() =>
            Processor().ValidateAsync(Input(row), bytes - 1, default));
        var tooBig = await Assert.ThrowsAsync<BatchInputException>(() =>
            Processor(bytes).ValidateAsync(Input(row + "\n"), bytes, default));
        Assert.True(tooLong.TooLarge);
        Assert.True(tooBig.TooLarge);

        var info = await Processor().RewriteAsync(Input(row), Stream.Null, 4096, OpenAI, default);
        int lineBytes = checked((int)info.Bytes - 1);
        Assert.True(lineBytes > bytes);
        await Processor(info.Bytes).RewriteAsync(Input(row), Stream.Null, lineBytes, OpenAI, default);
        tooLong = await Assert.ThrowsAsync<BatchInputException>(() =>
            Processor().RewriteAsync(Input(row), Stream.Null, lineBytes - 1, OpenAI, default));
        tooBig = await Assert.ThrowsAsync<BatchInputException>(() =>
            Processor(info.Bytes - 1).RewriteAsync(Input(row), Stream.Null, lineBytes, OpenAI, default));
        Assert.True(tooLong.TooLarge);
        Assert.True(tooBig.TooLarge);

        var configuredInput = await Assert.ThrowsAsync<BatchInputException>(() =>
            Processor(maxLine: bytes - 1).ValidateAsync(Input(row), int.MaxValue, default));
        var configuredOutput = await Assert.ThrowsAsync<BatchInputException>(() =>
            Processor(maxLine: lineBytes - 1).RewriteAsync(Input(row), Stream.Null, int.MaxValue, OpenAI, default));
        Assert.True(configuredInput.TooLarge);
        Assert.True(configuredOutput.TooLarge);
    }

    [Fact]
    public async Task Cancellation_stops_even_between_buffered_rows()
    {
        using var input = Input(Row() + "\n" + Row("B"));
        using var cts = new CancellationTokenSource();
        int observed = 0;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            Processor().RewriteAsync(input, Stream.Null, 4096, OpenAI, cts.Token, (_, _) =>
            {
                observed++;
                cts.Cancel();
                return ValueTask.CompletedTask;
            }));
        Assert.Equal(1, observed);
    }

    [Fact]
    public async Task Rejects_request_50001()
    {
        using var input = new GeneratedRows(50_001, 200);
        var error = await Assert.ThrowsAsync<BatchInputException>(() =>
            Processor().ValidateAsync(input, 4096, default));
        Assert.Equal(50_001, error.Line);
        Assert.True(error.TooLarge);
    }

    [Fact]
    public async Task Groq_rejects_the_row_that_crosses_its_lower_wire_byte_limit()
    {
        using var input = new GeneratedRows(30_000, 4000);
        var target = new BatchRewriteTarget(ProviderType.Groq, "alias", "llama-3.1-8b-instant", true);
        long written = 0;
        var error = await Assert.ThrowsAsync<BatchInputException>(() => Processor().RewriteAsync(
            input, Stream.Null, 4096, target, default, (_, _) =>
            {
                written++;
                return ValueTask.CompletedTask;
            }));
        Assert.True(error.TooLarge);
        Assert.InRange(error.Line, 25_000, 26_000);
        Assert.Equal(error.Line - 1, written);
    }

    [Fact]
    public async Task Full_size_forward_only_rewrite_releases_prior_prompts()
    {
        // Exactly 200 MB, generated one line per read. Retain a weak reference to the
        // first request to verify it can be reclaimed while the last one is processed.
        using var input = new GeneratedRows(50_000, 4000);
        WeakReference first = null;
        output.WriteLine($"Managed memory available to the test host: {GC.GetGCMemoryInfo().TotalAvailableMemoryBytes:N0} bytes.");
        long baseline = GC.GetTotalMemory(true);
        var summary = await Processor().RewriteAsync(input, Stream.Null, 4096, OpenAI, default, (item, _) =>
        {
            Assert.Equal(item.LineNumber, input.RowsRead);
            if (item.LineNumber == 1)
                first = new WeakReference(item.Request);
            if (item.LineNumber == 50_000)
            {
                // Report for isolated runs. Concurrent test allocations make a process-wide
                // memory threshold unreliable, so assert row lifetime and streaming instead.
                output.WriteLine($"Live managed heap change at row 50,000: {GC.GetTotalMemory(true) - baseline:N0} bytes.");
                Assert.False(first.IsAlive);
            }
            return ValueTask.CompletedTask;
        });
        Assert.Equal(50_000, summary.RequestCount);
        Assert.InRange(summary.Bytes, 190_000_000L, 200_000_000L);
        output.WriteLine($"Rewrote 200,000,000 bytes into {summary.Bytes:N0} bytes.");
    }

    private sealed class GeneratedRows : Stream
    {
        private readonly int _count;
        private readonly byte[] _row;
        private readonly int _idOffset;

        public GeneratedRows(int count, int width)
        {
            _count = count;
            string row = Row("00000");
            _idOffset = row.IndexOf("00000", StringComparison.Ordinal);
            row = row.Replace("private prompt", new string('x', width - 200));
            _row = Encoding.ASCII.GetBytes(row.PadRight(width - 1) + "\n");
            Assert.Equal(width, _row.Length);
        }

        public int RowsRead { get; private set; }
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (RowsRead == _count)
                return ValueTask.FromResult(0);
            RowsRead++;
            Encoding.ASCII.GetBytes(RowsRead.ToString("D5", CultureInfo.InvariantCulture), _row.AsSpan(_idOffset, 5));
            _row.CopyTo(buffer);
            return ValueTask.FromResult(_row.Length);
        }

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override void Flush() => throw new NotSupportedException();
    }
}
