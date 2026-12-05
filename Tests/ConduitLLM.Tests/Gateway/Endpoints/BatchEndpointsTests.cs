using System.Net;
using System.Text;
using System.Text.Json;

using ConduitLLM.BatchTestFixtures;
using ConduitLLM.Configuration.Entities;
using ConduitLLM.Core.Interfaces;
using ConduitLLM.Core.Models;
using ConduitLLM.Gateway.Services.Batches;

using Microsoft.Extensions.DependencyInjection;
using Moq;

namespace ConduitLLM.Tests.Gateway.Endpoints;

public sealed class BatchEndpointsTests
{
    private const string Path = "/v1/batches";
    private const string Body = """{"input_file_id":"file-local","endpoint":"/v1/chat/completions","completion_window":"24h","metadata":{"RunID":"A","tag":"first"}}""";
    private readonly BatchJobTestStorage _fixture = new();
    private readonly VirtualKey _key = new() { Id = 1, VirtualKeyGroupId = 1, IsEnabled = true };
    private bool _depleted;

    private Task<GatewayEndpointTestHost> StartAsync(bool billing = true)
    {
        var keys = new Mock<IVirtualKeyRuntimeService>(MockBehavior.Strict);
        keys.Setup(x => x.ValidateVirtualKeyAsync("test-key", null)).ReturnsAsync(() => _depleted
            ? VirtualKeyValidationOutcome.Failure("insufficient_balance", 402, "Insufficient balance.")
            : VirtualKeyValidationOutcome.Success(_key));
        keys.Setup(x => x.GetVirtualKeyInfoForValidationAsync(1, It.IsAny<CancellationToken>())).ReturnsAsync(_key);
        _fixture.Storage.Files["file-local"] = new BatchFile
        {
            Id = "file-local", ObjectKey = "private", FileName = "input.jsonl", VirtualKeyId = 1,
            Purpose = BatchFilePurpose.Input, ExpiresAt = DateTime.UtcNow.AddDays(1)
        };
        _fixture.Storage.Objects["private"] = Encoding.UTF8.GetBytes(
            """{"custom_id":"a","method":"POST","url":"/v1/chat/completions","body":{"model":"chat-model","messages":[{"role":"user","content":"hello"}],"max_completion_tokens":16}}""");
        return GatewayEndpointTestHost.StartAsync(services =>
        {
            _fixture.Register(services, billing);
            services.AddSingleton(keys.Object);
            services.AddSingleton(Mock.Of<ITokenCounter>());
            services.AddSingleton<BatchJsonlProcessor>();
            services.AddScoped<BatchRoutingService>();
            services.AddScoped<IBatchJobService, BatchJobService>();
        });
    }

    private static async Task<JsonElement> ReadAsync(HttpResponseMessage response, HttpStatusCode expected = HttpStatusCode.OK)
    {
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == expected, $"Expected {expected}, received {response.StatusCode}: {text}");
        Assert.True(response.Headers.CacheControl?.NoStore);
        return JsonSerializer.Deserialize<JsonElement>(text);
    }

    private static async Task<JsonElement> CreateAsync(HttpClient client, string body = Body,
        HttpStatusCode status = HttpStatusCode.OK, string? key = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, Path)
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json")
        };
        if (key != null) request.Headers.Add("Idempotency-Key", key);
        return await ReadAsync(await client.SendAsync(request), status);
    }

    [Fact]
    public async Task ReplaySurvivesDepletionButNewWorkStillRequiresBalance()
    {
        await using var host = await StartAsync();
        var created = await CreateAsync(host.Client, key: "one");
        var id = created.GetProperty("id").GetString();
        Assert.Equal("batch", created.GetProperty("object").GetString());
        Assert.Equal("validating", created.GetProperty("status").GetString());
        Assert.Equal("chat-model", created.GetProperty("model").GetString());
        Assert.Equal("A", created.GetProperty("metadata").GetProperty("RunID").GetString());
        Assert.Equal(JsonValueKind.Null, created.GetProperty("output_file_id").ValueKind);
        Assert.Equal(1, created.GetProperty("request_counts").GetProperty("total").GetInt32());
        _depleted = true;
        var reordered = Body.Replace(@"""RunID"":""A"",""tag"":""first""", @"""tag"":""first"",""RunID"":""A""");
        var replay = await CreateAsync(host.Client, reordered, key: "one");
        Assert.Equal(id, replay.GetProperty("id").GetString());
        await CreateAsync(host.Client, Body.Replace("first", "second"), HttpStatusCode.Conflict, "one");
        await CreateAsync(host.Client, status: HttpStatusCode.PaymentRequired, key: "two");
        await CreateAsync(host.Client, status: HttpStatusCode.PaymentRequired);
        Assert.Single(_fixture.Jobs);

        await ReadAsync(await host.Client.GetAsync(Path));
        await ReadAsync(await host.Client.GetAsync($"{Path}/{id}"));
        var cancelled = await ReadAsync(await host.Client.PostAsync($"{Path}/{id}/cancel", null));
        Assert.Equal("cancelling", cancelled.GetProperty("status").GetString());
        Assert.True(cancelled.GetProperty("cancelling_at").GetInt64() > 0);
    }

    [Fact]
    public async Task CrossKeyOperationsAndReplayNeverRevealAnExistingBatch()
    {
        await using var host = await StartAsync();
        var id = (await CreateAsync(host.Client, key: "same")).GetProperty("id").GetString();
        host.Client.DefaultRequestHeaders.Add("X-Test-Key-Id", "2");
        var list = await ReadAsync(await host.Client.GetAsync(Path));
        Assert.Empty(list.GetProperty("data").EnumerateArray());
        Assert.Equal(JsonValueKind.Null, list.GetProperty("first_id").ValueKind);
        foreach (var response in new[]
        {
            await host.Client.GetAsync($"{Path}/{id}"), await host.Client.GetAsync($"{Path}?after={id}"),
            await host.Client.PostAsync($"{Path}/{id}/cancel", null)
        })
        {
            var missing = await ReadAsync(response, HttpStatusCode.NotFound);
            Assert.Equal("batch_not_found", missing.GetProperty("error").GetProperty("code").GetString());
        }
        await CreateAsync(host.Client, status: HttpStatusCode.NotFound, key: "same");
        Assert.Null(Assert.Single(_fixture.Jobs).Value.CancellationRequestedAt);
        host.Client.DefaultRequestHeaders.Add("X-Test-Anonymous", "1");
        Assert.Equal(HttpStatusCode.Unauthorized, (await host.Client.GetAsync(Path)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await host.Client.PostAsync($"{Path}/{id}/cancel", null)).StatusCode);
    }

    [Fact]
    public async Task CursorPaginationUsesOneExtraRowAndValidatesBounds()
    {
        await using var host = await StartAsync();
        await CreateAsync(host.Client);
        await CreateAsync(host.Client);
        var first = await ReadAsync(await host.Client.GetAsync($"{Path}?limit=1"));
        var cursor = first.GetProperty("last_id").GetString();
        Assert.True(first.GetProperty("has_more").GetBoolean());
        Assert.Equal(cursor, Assert.Single(first.GetProperty("data").EnumerateArray()).GetProperty("id").GetString());
        var last = await ReadAsync(await host.Client.GetAsync($"{Path}?limit=1&after={cursor}"));
        Assert.False(last.GetProperty("has_more").GetBoolean());
        Assert.NotEqual(cursor, last.GetProperty("first_id").GetString());
        foreach (var query in new[] { "limit=101", "limit=0", "limit=1&limit=2", "after=" })
            await ReadAsync(await host.Client.GetAsync($"{Path}?{query}"), HttpStatusCode.BadRequest);
    }

    [Theory]
    [InlineData(BatchJobState.Submitting, "validating", null)]
    [InlineData(BatchJobState.Polling, "in_progress", null)]
    [InlineData(BatchJobState.Finalizing, "finalizing", null)]
    [InlineData(BatchJobState.Completed, "completed", "completed_at")]
    [InlineData(BatchJobState.Failed, "failed", "failed_at")]
    [InlineData(BatchJobState.Cancelled, "cancelled", "cancelled_at")]
    [InlineData(BatchJobState.Expired, "expired", "expired_at")]
    public async Task PublicProgressExcludesUpstreamIdentityAndUsesFinalCounts(BatchJobState state, string status, string? timestamp)
    {
        await using var host = await StartAsync();
        await CreateAsync(host.Client);
        var job = Assert.Single(_fixture.Jobs).Value;
        job.State = state;
        job.ProviderJobId = "private-job";
        job.ProviderOutputFileId = "private-file";
        job.TotalCount = 4;
        job.CompletedCount = 2;
        job.FailedCount = 1;
        job.ProgressJson = new BatchProgress
        {
            Status = "in_progress", CompletedCount = 1, FailedCount = 0, InProgressAt = job.CreatedAt,
            Errors = [new("Invalid row.", "invalid_row", Line: 3)]
        }.Serialize();
        if (timestamp != null)
        {
            job.CompletedAt = job.CreatedAt.AddMinutes(2);
            job.OutputFileId = "file-output";
            job.ErrorFileId = "file-errors";
            job.CancellationRequestedAt = job.CreatedAt;
        }
        var result = await ReadAsync(await host.Client.GetAsync($"{Path}/{job.Id}"));
        Assert.Equal(status, result.GetProperty("status").GetString());
        Assert.DoesNotContain("private-", result.GetRawText());
        Assert.DoesNotContain(job.ProviderModel, result.GetRawText());
        Assert.False(result.TryGetProperty("pricing_json", out _));
        Assert.Equal(3, result.GetProperty("errors").GetProperty("data")[0].GetProperty("line").GetInt32());
        Assert.Equal(timestamp == null ? 1 : 2, result.GetProperty("request_counts").GetProperty("completed").GetInt32());
        if (timestamp == null) return;
        Assert.Equal("file-output", result.GetProperty("output_file_id").GetString());
        Assert.Equal("file-errors", result.GetProperty("error_file_id").GetString());
        Assert.Equal(new DateTimeOffset(job.CompletedAt.Value).ToUnixTimeSeconds(), result.GetProperty(timestamp).GetInt64());
    }

    [Fact]
    public async Task UncertainCreationNeverLooksTerminalOrEncouragesResubmission()
    {
        await using var host = await StartAsync();
        await CreateAsync(host.Client);
        var job = Assert.Single(_fixture.Jobs).Value;
        job.State = BatchJobState.NeedsReconciliation;
        job.ProgressJson = new BatchProgress().Error("reconciliation_required", "Check outcome.").Serialize();
        var result = await ReadAsync(await host.Client.GetAsync($"{Path}/{job.Id}"));
        Assert.Equal("in_progress", result.GetProperty("status").GetString());
        var error = Assert.Single(result.GetProperty("errors").GetProperty("data").EnumerateArray());
        Assert.Equal("reconciliation_required", error.GetProperty("code").GetString());
        Assert.Contains("Do not resubmit", error.GetProperty("message").GetString());
        var pending = await ReadAsync(await host.Client.PostAsync($"{Path}/{job.Id}/cancel", null));
        Assert.Equal("cancelling", pending.GetProperty("status").GetString());
    }

    [Fact]
    public async Task InvalidRequestsCannotPublishOrEchoPayloads()
    {
        await using var host = await StartAsync();
        foreach (var body in new[]
        {
            "private-payload", "{}", Body.Replace("24h", ""), Body.Replace("first", new string('a', 513)),
            Body.Replace("file-local", "\\u0000"), Body.Replace("RunID", "\\u0000"), Body.Replace("first", "\\u0000"),
            Body.Replace("\"A\"", "42"), Body.Replace("\"A\"", "null"),
            Body.Replace("\"tag\"", "\"RunID\""), Body.Replace("\"metadata\"", "\"private-payload\"")
        })
        {
            var error = await CreateAsync(host.Client, body, HttpStatusCode.BadRequest);
            Assert.DoesNotContain("private-payload", error.GetRawText());
        }
        await CreateAsync(host.Client, status: HttpStatusCode.BadRequest, key: new string('x', 256));
        await CreateAsync(host.Client, new string('x', 128 * 1024 + 1), HttpStatusCode.RequestEntityTooLarge);
        _fixture.Storage.Objects["private"] = "private-payload"u8.ToArray();
        var invalid = await CreateAsync(host.Client, status: HttpStatusCode.BadRequest);
        Assert.DoesNotContain("private-payload", invalid.GetRawText());
        Assert.Empty(_fixture.Jobs);
    }

    [Fact]
    public async Task MissingBillingBlocksNewWork()
    {
        await using var host = await StartAsync(billing: false);
        await CreateAsync(host.Client, status: HttpStatusCode.ServiceUnavailable);
        Assert.Empty(_fixture.Jobs);
    }
}
