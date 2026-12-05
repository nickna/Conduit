using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

using ConduitLLM.Configuration;
using ConduitLLM.Configuration.Entities;
using ConduitLLM.Core.Exceptions;
using ConduitLLM.Core.Interfaces;
using ConduitLLM.Core.Models.Batches;
using ConduitLLM.Providers.Batches;
using ConduitLLM.Providers.Extensions;
using ConduitLLM.Providers.Http;

using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Http;

namespace ConduitLLM.Tests.Providers.Batches;

[Trait("Category", "Unit")]
[Trait("Component", "Providers")]
public sealed class BatchProviderClientTests
{
    public static TheoryData<ProviderType, string, string> Providers => new()
    {
        { ProviderType.OpenAI, "gpt-4o-mini", "https://api.openai.com/v1" },
        { ProviderType.Groq, "openai/gpt-oss-20b", "https://api.groq.com/openai/v1" },
        { ProviderType.DeepInfra, "meta-llama/Meta-Llama-3.1-8B-Instruct", "https://api.deepinfra.com/v1/openai" }
    };

    private const string Endpoint = "/v1/chat/completions";
    private const string Created = """{"id":"job-1","status":"validating"}""";
    private const string Partial = """
        {"id":"job-1","status":"cancelled","input_file_id":"in","output_file_id":"out","error_file_id":"err",
         "request_counts":{"total":2,"completed":1,"failed":1}}
        """;
    private const string Success = """
        {"custom_id":"row-π","response":{"status_code":200,"request_id":"req-7","body":{"choices":[],"usage":{"prompt_tokens":7,"completion_tokens":2}}}}
        """;
    private const string Failure = """
        {"custom_id":"row-2","response":null,"error":{"code":"batch_cancelled","message":"Cancelled before processing"}}
        """;

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task FullLifecycleUsesProviderPrefixAndPreservesPartialResults(
        ProviderType type, string model, string root)
    {
        var jsonl = Encoding.UTF8.GetBytes($$$"""
            {"custom_id":"row-π","method":"POST","url":"/v1/chat/completions","body":{"model":"{{{model}}}","messages":[{"role":"user","content":"one"}]}}
            {"custom_id":"row-2","method":"POST","url":"/v1/chat/completions","body":{"model":"{{{model}}}","messages":[{"role":"user","content":"two"}]}}
            """ + "\n");
        using var input = new ForwardOnlyStream(jsonl);
        using var output = new ForwardOnlyStream(Encoding.UTF8.GetBytes(Success + "\n"));
        using var errors = new ForwardOnlyStream(Encoding.UTF8.GetBytes(Failure + "\n"));
        using var fixture = new Fixture(type, async (request, ct) =>
        {
            switch (request.Method + " " + request.RequestUri!.AbsoluteUri[root.Length..])
            {
                case "POST /files":
                    Assert.Equal(0, input.BytesRead);
                    var parts = Assert.IsType<MultipartFormDataContent>(request.Content)
                        .ToDictionary(part => part.Headers.ContentDisposition!.Name!.Trim('"'));
                    Assert.Equal("batch", await parts["purpose"].ReadAsStringAsync(ct));
                    Assert.Equal("batch.jsonl", parts["file"].Headers.ContentDisposition!.FileName!.Trim('"'));
                    Assert.Equal(jsonl.LongLength, parts["file"].Headers.ContentLength);
                    Assert.Equal(jsonl, await parts["file"].ReadAsByteArrayAsync(ct));
                    return Json("""{"id":"in"}""");
                case "POST /batches":
                    using (var body = JsonDocument.Parse(await request.Content!.ReadAsByteArrayAsync(ct)))
                    {
                        var fields = body.RootElement;
                        Assert.Equal("in", fields.GetProperty("input_file_id").GetString());
                        Assert.Equal(Endpoint, fields.GetProperty("endpoint").GetString());
                        Assert.Equal("24h", fields.GetProperty("completion_window").GetString());
                        Assert.Equal("local-1", fields.GetProperty("metadata").GetProperty("correlation").GetString());
                        Assert.False(fields.TryGetProperty("model", out _));
                    }
                    return Json(Created);
                case "POST /batches/job-1/cancel":
                    return Json("""{"id":"job-1","status":"cancelling"}""");
                case "GET /batches/job-1":
                    return Json(Partial);
                case "GET /files/out/content":
                    return Content(output);
                case "GET /files/err/content":
                    return Content(errors);
                case "DELETE /files/in":
                    return Json("""{"id":"in","deleted":true}""");
                default:
                    throw new InvalidOperationException($"Unexpected request {request.Method} {request.RequestUri}");
            }
        });

        var client = fixture.Client;
        var file = await client.UploadAsync(input, jsonl.Length);
        Assert.Equal("in", file.Id);
        Assert.False(input.Disposed);
        var created = await client.CreateAsync(new BatchSubmission(file.Id, model, true, jsonl.Length, 2,
            Metadata: new Dictionary<string, string> { ["correlation"] = "local-1" }));
        Assert.Equal(BatchProviderStatus.Validating, created.Status);
        Assert.Equal(BatchProviderStatus.Cancelling, (await client.CancelAsync(created.Id)).Status);
        var job = await client.GetAsync(created.Id);
        Assert.Equal(BatchProviderStatus.Cancelled, job.Status);
        Assert.Equal(2, job.TotalCount);
        Assert.Equal(1, job.CompletedCount);
        Assert.Equal(1, job.FailedCount);

        await using (var rows = client.ReadResultsAsync(job.OutputFileId!).GetAsyncEnumerator())
        {
            Assert.True(await rows.MoveNextAsync());
            Assert.False(output.ReachedEnd);
            var row = rows.Current;
            Assert.Equal("row-π", row.CustomId);
            Assert.Equal("req-7", row.RequestId);
            Assert.Equal(7, row.Usage!.InputTokens);
        }
        Assert.True(output.Disposed);
        using var destination = new MemoryStream();
        await client.DownloadFileAsync(job.ErrorFileId!, destination);
        Assert.True(destination.CanWrite);
        Assert.Equal(Failure + "\n", Encoding.UTF8.GetString(destination.ToArray()));
        Assert.True(errors.Disposed);
        await client.DeleteFileAsync(file.Id);
        Assert.Equal(new[]
        {
            $"POST {root}/files", $"POST {root}/batches", $"POST {root}/batches/job-1/cancel",
            $"GET {root}/batches/job-1", $"GET {root}/files/out/content",
            $"GET {root}/files/err/content", $"DELETE {root}/files/in"
        }, fixture.Requests);
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task ConfiguredBaseIsPreservedAndBatchEndpointRemainsCanonical(
        ProviderType type, string model, string root)
    {
        var custom = "https://proxy.invalid/tenant/42" + new Uri(root).AbsolutePath;
        using var fixture = new Fixture(type, async (request, ct) =>
        {
            using var body = JsonDocument.Parse(await request.Content!.ReadAsByteArrayAsync(ct));
            Assert.Equal(Endpoint, body.RootElement.GetProperty("endpoint").GetString());
            return Json(Created);
        }, custom + "/");
        await fixture.Client.CreateAsync(Submission(model));
        Assert.Equal($"POST {custom}/batches", Assert.Single(fixture.Requests));
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task ThrottledReadsCanBeRescheduledAndRejectedCreatesPreserveDetails(
        ProviderType type, string model, string root)
    {
        using var fixture = new Fixture(type, (request, _) =>
        {
            var throttled = request.Method == HttpMethod.Get;
            var response = throttled
                ? Json("""{"error":{"message":"Try later"}}""", HttpStatusCode.TooManyRequests)
                : Json("""{"error":{"message":"Invalid input file","code":"invalid_file","param":"input_file_id"}}""",
                    HttpStatusCode.BadRequest);
            if (throttled) response.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromSeconds(17));
            response.Headers.Add("x-request-id", "request-123");
            return Task.FromResult(response);
        });
        var retry = await Assert.ThrowsAsync<BatchProviderException>(() => fixture.Client.GetAsync("job-1"));
        Assert.Equal(BatchFailureKind.Retryable, retry.Kind);
        Assert.Equal(HttpStatusCode.TooManyRequests, retry.StatusCode);
        Assert.Equal(TimeSpan.FromSeconds(17), retry.RetryAfter);
        var rejected = await Assert.ThrowsAsync<BatchProviderException>(() => fixture.Client.CreateAsync(Submission(model)));
        Assert.Equal(BatchFailureKind.Rejected, rejected.Kind);
        Assert.Equal(HttpStatusCode.BadRequest, rejected.StatusCode);
        Assert.Equal("request-123", rejected.RequestId);
        Assert.Equal("invalid_file", rejected.Error!.Code);
        Assert.Equal("input_file_id", rejected.Error.Param);
        Assert.Equal("Invalid input file", rejected.Error.Message);
        Assert.Equal(new[] { $"GET {root}/batches/job-1", $"POST {root}/batches" }, fixture.Requests);
    }

    [Theory]
    [MemberData(nameof(Providers))]
    public async Task LostCreateResponseIsAmbiguousAndNeverReplayed(
        ProviderType type, string model, string root)
    {
        using var fixture = new Fixture(type, async (request, ct) =>
        {
            // The upstream has consumed the entire create body and may already be billing.
            await request.Content!.CopyToAsync(Stream.Null, ct);
            await Assert.ThrowsAsync<InvalidOperationException>(() => request.Content.CopyToAsync(Stream.Null, ct));
            throw new HttpRequestException("Connection closed before response headers.");
        });
        var failure = await Assert.ThrowsAsync<BatchProviderException>(() => fixture.Client.CreateAsync(Submission(model)));
        Assert.Equal(BatchFailureKind.AmbiguousSubmission, failure.Kind);
        Assert.Equal($"POST {root}/batches", Assert.Single(fixture.Requests));
    }

    [Theory]
    [InlineData(HttpStatusCode.RequestTimeout, BatchFailureKind.AmbiguousSubmission)]
    [InlineData(HttpStatusCode.SeeOther, BatchFailureKind.AmbiguousSubmission)]
    [InlineData(HttpStatusCode.ServiceUnavailable, BatchFailureKind.AmbiguousSubmission)]
    [InlineData(HttpStatusCode.OK, BatchFailureKind.AmbiguousSubmission)]
    [InlineData(HttpStatusCode.TooManyRequests, BatchFailureKind.Rejected)]
    public async Task CreateNeverRetriesEvenOnTransientStatusOrMissingJobId(HttpStatusCode status, BatchFailureKind expected)
    {
        using var fixture = new Fixture(ProviderType.OpenAI, (_, _) => Task.FromResult(Json("{}", status)));
        var failure = await Assert.ThrowsAsync<BatchProviderException>(() => fixture.Client.CreateAsync(Submission()));
        Assert.Equal(expected, failure.Kind);
        Assert.Single(fixture.Requests);
    }

    [Fact]
    public async Task TimeoutAfterDispatchDoesNotResubmit()
    {
        using var fixture = new Fixture(ProviderType.Groq, async (request, ct) =>
        {
            await request.Content!.CopyToAsync(Stream.Null, ct);
            await Task.Delay(Timeout.InfiniteTimeSpan, ct);
            throw new InvalidOperationException("Expected the HttpClient deadline to cancel the transport.");
        }, timeout: TimeSpan.FromSeconds(1));
        var failure = await Assert.ThrowsAsync<BatchProviderException>(
            () => fixture.Client.CreateAsync(Submission("openai/gpt-oss-20b")).WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.Equal(BatchFailureKind.AmbiguousSubmission, failure.Kind);
        Assert.IsAssignableFrom<OperationCanceledException>(failure.InnerException);
        Assert.Single(fixture.Requests);
    }

    [Fact]
    public async Task TimeoutReadingCreateBodyAfterSuccessfulHeadersDoesNotResubmit()
    {
        using var body = new StalledContent();
        using var fixture = new Fixture(ProviderType.OpenAI, async (request, ct) =>
        {
            await request.Content!.CopyToAsync(Stream.Null, ct);
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = body };
        }, timeout: TimeSpan.FromSeconds(1));

        // The longer test deadline only prevents hanging if the client loses its timeout
        // when SendAsync returns the response headers.
        var failure = await Assert.ThrowsAsync<BatchProviderException>(
            () => fixture.Client.CreateAsync(Submission()).WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.True(body.ReadStarted);
        Assert.Equal(BatchFailureKind.AmbiguousSubmission, failure.Kind);
        Assert.Single(fixture.Requests);
    }

    [Fact]
    public async Task CreateForADifferentInputFileRequiresReconciliation()
    {
        using var fixture = new Fixture(ProviderType.OpenAI, (_, _) =>
            Task.FromResult(Json("""{"id":"job-1","status":"validating","input_file_id":"different"}""")));
        var failure = await Assert.ThrowsAsync<BatchProviderException>(() => fixture.Client.CreateAsync(Submission()));
        Assert.Equal(BatchFailureKind.AmbiguousSubmission, failure.Kind);
        Assert.Single(fixture.Requests);
    }

    [Fact]
    public async Task FailureOpeningResultStreamCanBeRescheduled()
    {
        using var fixture = new Fixture(ProviderType.DeepInfra, (_, _) => Task.FromResult(
            new HttpResponseMessage(HttpStatusCode.OK) { Content = new UnavailableStreamContent() }));
        await using var rows = fixture.Client.ReadResultsAsync("out").GetAsyncEnumerator();
        var failure = await Assert.ThrowsAsync<BatchProviderException>(() => rows.MoveNextAsync().AsTask());
        Assert.Equal(BatchFailureKind.Retryable, failure.Kind);
        Assert.Single(fixture.Requests);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CallerCancellationDuringDispatchDistinguishesCreateFromRead(bool create)
    {
        using var cancellation = new CancellationTokenSource();
        using var fixture = new Fixture(ProviderType.OpenAI, (_, token) =>
        {
            cancellation.Cancel();
            token.ThrowIfCancellationRequested();
            throw new InvalidOperationException("The transport did not receive the caller's cancellation.");
        });
        if (create)
        {
            var failure = await Assert.ThrowsAsync<BatchProviderException>(
                () => fixture.Client.CreateAsync(Submission(), cancellation.Token));
            Assert.Equal(BatchFailureKind.AmbiguousSubmission, failure.Kind);
        }
        else
        {
            await Assert.ThrowsAnyAsync<OperationCanceledException>(
                () => fixture.Client.GetAsync("job-1", cancellation.Token));
        }
        Assert.Single(fixture.Requests);
    }

    [Fact]
    public async Task InvalidInputAndPrecancelledSubmissionNeverReachTransport()
    {
        using var fixture = new Fixture(ProviderType.OpenAI, (_, _) => throw new InvalidOperationException());
        await Assert.ThrowsAnyAsync<ArgumentException>(() =>
            fixture.Client.CreateAsync(Submission() with { ModelSupportsBatch = false }));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            fixture.Client.CreateAsync(Submission() with { RequestCount = 50_001 }));
        await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() =>
            fixture.Client.UploadAsync(Stream.Null, fixture.Client.Capabilities.MaxFileBytes + 1));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            fixture.Client.CreateAsync(Submission(), new CancellationToken(canceled: true)));
        Assert.Empty(fixture.Requests);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(4)]
    public async Task MismatchedDeclaredLengthDoesNotCloseOrRetryInput(long declaredBytes)
    {
        using var input = new ForwardOnlyStream("abc"u8.ToArray());
        using var fixture = new Fixture(ProviderType.OpenAI, async (request, ct) =>
        {
            await request.Content!.CopyToAsync(Stream.Null, ct);
            return Json("""{"id":"in"}""");
        });
        await Assert.ThrowsAsync<InvalidDataException>(() => fixture.Client.UploadAsync(input, declaredBytes));
        Assert.False(input.Disposed);
        Assert.Single(fixture.Requests);
    }

    [Fact]
    public async Task MalformedReadIsDistinctFromUncertainSubmission()
    {
        using var fixture = new Fixture(ProviderType.OpenAI, (_, _) => Task.FromResult(Json("{")));
        var failure = await Assert.ThrowsAsync<BatchProviderException>(() => fixture.Client.GetAsync("job-1"));
        Assert.Equal(BatchFailureKind.InvalidResponse, failure.Kind);
    }

    [Fact]
    public async Task ReadAndDeleteRequireConfirmationForTheRequestedResource()
    {
        using var fixture = new Fixture(ProviderType.OpenAI, (request, _) => Task.FromResult(
            request.Method == HttpMethod.Delete ? Json("""{"id":"other","deleted":true}""") : Json(Created)));
        var read = await Assert.ThrowsAsync<BatchProviderException>(() => fixture.Client.GetAsync("job-2"));
        Assert.Equal(BatchFailureKind.InvalidResponse, read.Kind);
        var delete = await Assert.ThrowsAsync<BatchProviderException>(() => fixture.Client.DeleteFileAsync("in"));
        Assert.Equal(BatchFailureKind.InvalidResponse, delete.Kind);
    }

    private static BatchSubmission Submission(string model = "gpt-4o-mini") => new("in", model, true, 12, 1);

    private static HttpResponseMessage Json(string body, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };

    private static HttpResponseMessage Content(Stream stream) => new(HttpStatusCode.OK) { Content = new StreamContent(stream) };

    // Replace only the network transport. Named-client registration, policy handlers,
    // request serialization and cancellation stay on the production path.
    private sealed class Fixture : IDisposable
    {
        private readonly ServiceProvider _services;
        public List<string> Requests { get; } = [];
        public IBatchProviderClient Client { get; }

        public Fixture(ProviderType type, Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send,
            string? baseUrl = null, TimeSpan? timeout = null)
        {
            var services = new ServiceCollection();
            services.AddSingleton<IConfiguration>(new ConfigurationBuilder().Build());
            services.AddLogging();
            services.AddLLMProviderHttpClients();
            if (timeout is { } deadline)
                services.AddHttpClient(ProviderHttpClientNames.Batch, client => client.Timeout = deadline);
            services.PostConfigureAll<HttpClientFactoryOptions>(options =>
                options.HttpMessageHandlerBuilderActions.Add(builder =>
                {
                    Assert.Equal(ProviderHttpClientNames.Batch, builder.Name);
                    using var primary = Assert.IsType<SocketsHttpHandler>(builder.PrimaryHandler);
                    Assert.False(primary.AllowAutoRedirect);
                    Assert.False(primary.UseCookies);
                    builder.PrimaryHandler = new Handler((request, ct) =>
                    {
                        Requests.Add($"{request.Method} {request.RequestUri!.AbsoluteUri}");
                        Assert.Equal("Bearer selected-key", request.Headers.Authorization?.ToString());
                        if (type == ProviderType.OpenAI)
                        {
                            Assert.Equal("org-test", Assert.Single(request.Headers.GetValues("OpenAI-Organization")));
                            Assert.Equal("proj-test", Assert.Single(request.Headers.GetValues("OpenAI-Project")));
                        }
                        else
                        {
                            Assert.False(request.Headers.Contains("OpenAI-Organization"));
                            Assert.False(request.Headers.Contains("OpenAI-Project"));
                        }
                        return send(request, ct);
                    });
                }));
            _services = services.BuildServiceProvider();
            var provider = new Provider
            {
                Id = 7, ProviderName = "fixture", ProviderType = type, IsEnabled = true, BaseUrl = baseUrl,
                Settings = new() { ["organization"] = "org-test", ["project"] = "proj-test" }
            };
            var credential = new ProviderKeyCredential
            {
                Id = 11, ProviderId = provider.Id, ApiKey = "selected-key", IsEnabled = true
            };
            Client = new OpenAICompatibleBatchClient(provider, credential, _services.GetRequiredService<IHttpClientFactory>(), credential.ApiKey);
        }

        public void Dispose() => _services.Dispose();
    }

    private sealed class Handler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send)
        : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            send(request, cancellationToken);
    }

    private sealed class UnavailableStreamContent() : ByteArrayContent(Array.Empty<byte>())
    {
        protected override Task<Stream> CreateContentReadStreamAsync(CancellationToken cancellationToken) =>
            Task.FromException<Stream>(new IOException("Connection lost while opening the response stream."));
    }

    private sealed class StalledContent : HttpContent
    {
        public bool ReadStarted { get; private set; }

        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context) =>
            SerializeToStreamAsync(stream, context, CancellationToken.None);

        protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context, CancellationToken cancellationToken)
        {
            ReadStarted = true;
            return Task.Delay(TimeSpan.FromSeconds(20), cancellationToken);
        }

        protected override bool TryComputeLength(out long length)
        {
            length = 0;
            return false;
        }
    }

    // Like a network stream, this has no Length, Position or rewind support.
    private sealed class ForwardOnlyStream(byte[] bytes) : Stream
    {
        public int BytesRead { get; private set; }
        public bool Disposed { get; private set; }
        public bool ReachedEnd { get; private set; }
        public override bool CanRead => !Disposed;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

        public override int Read(Span<byte> buffer)
        {
            ObjectDisposedException.ThrowIf(Disposed, this);
            var count = Math.Min(buffer.Length, bytes.Length - BytesRead);
            bytes.AsSpan(BytesRead, count).CopyTo(buffer);
            BytesRead += count;
            ReachedEnd |= count == 0 && !buffer.IsEmpty;
            return count;
        }

        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return ValueTask.FromResult(Read(buffer.Span));
        }

        protected override void Dispose(bool disposing)
        {
            Disposed = true;
            base.Dispose(disposing);
        }

        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
