using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Text.Json;

using ConduitLLM.Configuration;

namespace ConduitLLM.IntegrationTests.Infrastructure;

/// <summary>Only the upstream HTTP service is simulated. Each fixture accepts its own wire prefix and account.</summary>
internal sealed class BatchSdkProviderTransport(ProviderType type, string prefix, string model, string alias, string window)
    : HttpMessageHandler
{
    private readonly ConcurrentDictionary<string, string> _inputs = new();
    private readonly ConcurrentDictionary<string, byte> _deleted = new();
    private readonly ConcurrentQueue<string> _unexpected = new();
    private int _uploads, _cancelled, _draining;
    public bool Draining => Volatile.Read(ref _draining) != 0;

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
    {
        try
        {
            return await HandleAsync(request, ct);
        }
        catch (Exception ex)
        {
            _unexpected.Enqueue(ex.ToString());
            throw;
        }
    }

    private async Task<HttpResponseMessage> HandleAsync(HttpRequestMessage request, CancellationToken ct)
    {
        Assert.Equal("batch-fixture.invalid", request.RequestUri!.Host);
        Assert.StartsWith(prefix, request.RequestUri.AbsolutePath);
        Assert.Equal("Bearer fixture-key", request.Headers.Authorization?.ToString());
        var route = request.RequestUri.AbsolutePath[prefix.Length..].Split('/');
        if (request.Method == HttpMethod.Post && route is ["files"])
        {
            var parts = Assert.IsType<MultipartFormDataContent>(request.Content)
                .ToDictionary(x => x.Headers.ContentDisposition!.Name!.Trim('"'));
            Assert.Equal("batch", await parts["purpose"].ReadAsStringAsync(ct));
            var ids = new List<string>();
            foreach (var line in (await parts["file"].ReadAsStringAsync(ct)).Split('\n', StringSplitOptions.RemoveEmptyEntries))
            {
                using var row = JsonDocument.Parse(line);
                Assert.Equal("/v1/chat/completions", row.RootElement.GetProperty("url").GetString());
                Assert.Equal(model, row.RootElement.GetProperty("body").GetProperty("model").GetString());
                ids.Add(row.RootElement.GetProperty("custom_id").GetString()!);
            }
            Assert.Equal(new[] { "alpha", "bad", "omega" }, ids);
            return Json(new { id = $"upstream-input-{Interlocked.Increment(ref _uploads)}" });
        }
        if (request.Method == HttpMethod.Post && route is ["batches"])
        {
            using var body = JsonDocument.Parse(await request.Content!.ReadAsByteArrayAsync(ct));
            var fields = body.RootElement;
            var scenario = fields.GetProperty("metadata").GetProperty("scenario").GetString()!;
            Assert.Equal(alias, fields.GetProperty("metadata").GetProperty("alias").GetString());
            Assert.Equal(window, fields.GetProperty("completion_window").GetString());
            Assert.Equal("/v1/chat/completions", fields.GetProperty("endpoint").GetString());
            var input = fields.GetProperty("input_file_id").GetString()!;
            Assert.StartsWith("upstream-input-", input);
            Assert.True(_inputs.TryAdd(scenario, input), "Upstream submission was duplicated");
            if (scenario == "drain") Volatile.Write(ref _draining, 1);
            return Json(new { id = $"remote-{scenario}", status = "in_progress", input_file_id = input });
        }
        if (request.Method == HttpMethod.Post && route is ["batches", "remote-drain", "cancel"])
        {
            Interlocked.Increment(ref _cancelled);
            return Json(new { id = "remote-drain", status = "cancelling" });
        }
        if (request.Method == HttpMethod.Get && route is ["batches", var job])
        {
            Assert.StartsWith("remote-", job);
            var scenario = job["remote-".Length..];
            if (scenario == "drain" && Volatile.Read(ref _cancelled) == 0) return Json(new { id = job, status = "in_progress" });
            return Json(new { id = job, status = scenario == "mixed" ? "completed" : "cancelled",
                input_file_id = _inputs[scenario], output_file_id = $"out-{scenario}", error_file_id = $"err-{scenario}",
                request_counts = new { total = 3, completed = 2, failed = 1 } });
        }
        if (request.Method == HttpMethod.Get && route is ["files", var file, "content"])
        {
            var lines = file.StartsWith("out-", StringComparison.Ordinal)
                ? string.Join("\n", Success("omega", 9), Success("alpha", 5))
                : JsonSerializer.Serialize(new { custom_id = "bad", error = new
                    { code = "invalid_request_error", message = "private diagnostic" } });
            return new(HttpStatusCode.OK) { Content = new StringContent(lines + "\n", Encoding.UTF8, "application/jsonl") };
        }
        if (request.Method == HttpMethod.Delete && route is ["files", var id])
        {
            Assert.True(_deleted.TryAdd(id, 0), "Duplicate upstream deletion");
            return Json(new { id, deleted = true });
        }
        throw new InvalidDataException($"Unexpected upstream request {request.Method} {request.RequestUri}");
    }

    private string Success(string customId, int tokens)
    {
        var usage = new Dictionary<string, object> { ["prompt_tokens"] = tokens, ["completion_tokens"] = 2,
            ["total_tokens"] = tokens + 2 };
        var body = new Dictionary<string, object>
        {
            ["choices"] = new[] { new { message = new { role = "assistant", content = customId } } }, ["model"] = model
        };
        if (type == ProviderType.Groq) body["x_groq"] = new { usage };
        else body["usage"] = usage;
        if (type == ProviderType.DeepInfra)
        {
            body["is_batch"] = true;
            usage["estimated_cost"] = .0002m;
        }
        return JsonSerializer.Serialize(new { custom_id = customId, response = new { request_id = "upstream-private",
            status_code = 200, body } });
    }

    private static HttpResponseMessage Json(object body) => new(HttpStatusCode.OK)
        { Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json") };

    public void AssertDrained()
    {
        Assert.Empty(_unexpected);
        Assert.Equal(2, _uploads);
        Assert.Equal(1, _cancelled);
        Assert.Equal(2, _inputs.Count);
        Assert.Equal(new[] { "err-drain", "err-mixed", "out-drain", "out-mixed", "upstream-input-1", "upstream-input-2" },
            _deleted.Keys.Order(StringComparer.Ordinal));
    }
}
