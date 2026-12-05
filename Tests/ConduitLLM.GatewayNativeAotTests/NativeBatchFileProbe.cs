using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;

internal static class NativeBatchFileProbe
{
    // The disposable parity seed has a synchronous model and no eligible batch route.
    internal static async Task RunAsync(Uri primary, Uri secondary)
    {
        using var first = new HttpClient { BaseAddress = primary };
        using var second = new HttpClient { BaseAddress = secondary };
        const string row = """{"custom_id":"native","method":"POST","url":"/v1/chat/completions","body":{"model":"native-aot-model","messages":[{"role":"user","content":"ok"}]}}""";
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        var ct = timeout.Token;
        using var anonymous = await first.GetAsync("v1/batches", ct);
        Require(anonymous.StatusCode == HttpStatusCode.Unauthorized, "anonymous list");
        foreach (var client in new[] { first, second })
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", NativeParityFixture.VirtualKey);
        using var form = new MultipartFormDataContent
        {
            { new StringContent("batch"), "purpose" },
            { new ByteArrayContent(Encoding.UTF8.GetBytes(row)), "file", "native.jsonl" }
        };
        using var uploaded = await first.PostAsync("v1/files", form, ct);
        uploaded.EnsureSuccessStatusCode();
        using var uploadedJson = JsonDocument.Parse(await uploaded.Content.ReadAsStringAsync(ct));
        var id = uploadedJson.RootElement.GetProperty("id").GetString();
        Require(id?.StartsWith("file-", StringComparison.Ordinal) == true, "local file id");
        var path = "v1/files/" + Uri.EscapeDataString(id!);
        try
        {
            Require(await second.GetStringAsync(path + "/content", ct) == row, "cross-replica private content");
            using var list = JsonDocument.Parse(await second.GetStringAsync("v1/batches?limit=1", ct));
            Require(list.RootElement.GetProperty("object").GetString() == "list", "SDK list shape");
            using var body = new StringContent($$"""{"input_file_id":"{{id}}","endpoint":"/v1/chat/completions","completion_window":"24h"}""", Encoding.UTF8, "application/json");
            using var denied = await second.PostAsync("v1/batches", body, ct);
            Require(denied.StatusCode == HttpStatusCode.BadRequest, "disabled batch admission");
            using var error = JsonDocument.Parse(await denied.Content.ReadAsStringAsync(ct));
            Require(error.RootElement.GetProperty("error").GetProperty("message").GetString()
                ?.Contains("No eligible batch route", StringComparison.Ordinal) == true, "model route error");
        }
        finally
        {
            using var deleted = await first.DeleteAsync(path, ct);
            deleted.EnsureSuccessStatusCode();
        }
        using var missing = await second.GetAsync(path + "/content", ct);
        Require(missing.StatusCode == HttpStatusCode.NotFound, "deleted file visibility");
        // Either replica may win leader election. Check the published exporter as well as the HTTP contract.
        first.DefaultRequestHeaders.Authorization = null;
        second.DefaultRequestHeaders.Authorization = null;
        using var metricsTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(90));
        while (true)
        {
            var current = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            var scrapes = await Task.WhenAll(first.GetStringAsync("metrics", metricsTimeout.Token),
                second.GetStringAsync("metrics", metricsTimeout.Token));
            if (scrapes.Any(body => Fresh(body, "jobs", current) && Fresh(body, "funds", current)
                    && NativeMetricSamples.TryRead(body, "conduit_batch_held_dollars", out var held) && held >= 0))
                break;
            await Task.Delay(1000, metricsTimeout.Token);
        }
        Console.WriteLine("Native batch owner authentication, file lifecycle, disabled admission and fresh fleet metrics passed.");
    }

    private static bool Fresh(string body, string source, long current) =>
        NativeMetricSamples.TryRead(body, $"conduit_batch_snapshot_timestamp_seconds{{source=\"{source}\"}}", out var time)
        && time >= current - 180 && time <= current + 5;

    private static void Require(bool condition, string step)
    {
        if (!condition) throw new InvalidOperationException("Native batch probe failed at " + step);
    }
}
