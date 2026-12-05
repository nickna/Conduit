using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;

using ConduitLLM.BatchTestFixtures;
using ConduitLLM.Configuration.Entities;
using ConduitLLM.Gateway.Services.Batches;

using Microsoft.Extensions.DependencyInjection;

namespace ConduitLLM.Tests.Gateway.Endpoints;

public sealed class BatchFileEndpointsTests
{
    private const string Path = "/v1/files";
    private static readonly byte[] Input = Encoding.UTF8.GetBytes(
        """{"custom_id":"a","method":"POST","url":"/v1/chat/completions","body":{"model":"alias","messages":[{"role":"user","content":"private café"}]}}""" + "\r\n");
    private readonly BatchFileTestStorage _storage = new();

    private Task<GatewayEndpointTestHost> StartAsync(long maxFileBytes = 1024) =>
        GatewayEndpointTestHost.StartAsync(services =>
        {
            _storage.Register(services);
            services.AddScoped<IBatchFileService, BatchFileService>();
            services.AddSingleton<BatchJsonlProcessor>();
            services.Configure<BatchFileOptions>(o => o.MaxFileBytes = maxFileBytes);
        });

    private static MultipartFormDataContent Form(params string[] fields)
    {
        var form = new MultipartFormDataContent("test-boundary");
        foreach (var field in fields)
        {
            switch (field)
            {
                case "file": form.Add(new ByteArrayContent(Input), "file", "input.jsonl"); break;
                case "bad-json": form.Add(new StringContent("private invalid JSON"), "file", "input.jsonl"); break;
                case "purpose": form.Add(new StringContent("batch"), "purpose"); break;
                default: form.Add(new StringContent(field), "purpose"); break;
            }
        }
        return form;
    }

    private static async Task<JsonElement> JsonAsync(HttpResponseMessage response, HttpStatusCode status = HttpStatusCode.OK)
    {
        Assert.Equal(status, response.StatusCode);
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task BothPartOrdersPreserveOriginalBytesAndExposeOnlyPublicMetadata(bool fileFirst)
    {
        await using var host = await StartAsync(Input.Length);
        using var form = fileFirst ? Form("file", "purpose") : Form("purpose", "file");
        using var response = await host.Client.PostAsync(Path, form);
        var file = await JsonAsync(response);
        var id = file.GetProperty("id").GetString();
        Assert.StartsWith("file-", id);
        Assert.True(response.Headers.CacheControl?.NoStore);
        Assert.True(response.Headers.CacheControl?.Private);
        Assert.Equal("file", file.GetProperty("object").GetString());
        Assert.Equal("processed", file.GetProperty("status").GetString());
        Assert.Equal("batch", file.GetProperty("purpose").GetString());
        Assert.Equal("input.jsonl", file.GetProperty("filename").GetString());
        Assert.Equal(Input.Length, file.GetProperty("bytes").GetInt32());
        Assert.True(file.GetProperty("expires_at").GetInt64() > file.GetProperty("created_at").GetInt64());
        Assert.DoesNotContain(Assert.Single(_storage.Objects).Key, file.GetRawText());
        Assert.False(file.TryGetProperty("virtual_key_id", out _));
        Assert.Equal(file.GetRawText(), (await JsonAsync(await host.Client.GetAsync($"{Path}/{id}"))).GetRawText());

        using var content = await host.Client.GetAsync($"{Path}/{id}/content");
        Assert.Equal("application/octet-stream", content.Content.Headers.ContentType?.MediaType);
        Assert.True(content.Headers.CacheControl?.NoStore);
        Assert.Equal(Input, await content.Content.ReadAsByteArrayAsync());

        var deleted = await JsonAsync(await host.Client.DeleteAsync($"{Path}/{id}"));
        Assert.Equal(id, deleted.GetProperty("id").GetString());
        Assert.True(deleted.GetProperty("deleted").GetBoolean());
        Assert.Empty(_storage.Objects);
        await JsonAsync(await host.Client.GetAsync($"{Path}/{id}"), HttpStatusCode.NotFound);
    }

    [Fact]
    public async Task OtherKeysCannotDiscoverReadOrDeleteFilesAndActiveReferencesPreventDeletion()
    {
        await using var host = await StartAsync();
        var client = host.Client;
        using var form = Form("file", "purpose");
        var id = (await JsonAsync(await client.PostAsync(Path, form))).GetProperty("id").GetString();
        client.DefaultRequestHeaders.Add("X-Test-Key-Id", "2");
        var empty = await JsonAsync(await client.GetAsync(Path));
        Assert.Empty(empty.GetProperty("data").EnumerateArray());
        Assert.Equal(JsonValueKind.Null, empty.GetProperty("first_id").ValueKind);
        Assert.Equal(JsonValueKind.Null, empty.GetProperty("last_id").ValueKind);
        var missing = await JsonAsync(await client.GetAsync($"{Path}/missing"), HttpStatusCode.NotFound);
        foreach (var response in new[]
        {
            await client.GetAsync($"{Path}/{id}"), await client.GetAsync($"{Path}/{id}/content"),
            await client.GetAsync($"{Path}?after={id}"), await client.DeleteAsync($"{Path}/{id}")
        })
        {
            var denied = await JsonAsync(response, HttpStatusCode.NotFound);
            Assert.Equal(missing.GetProperty("error").GetRawText(), denied.GetProperty("error").GetRawText());
        }
        client.DefaultRequestHeaders.Remove("X-Test-Key-Id");
        _storage.InUse = id;
        var busy = await JsonAsync(await client.DeleteAsync($"{Path}/{id}"), HttpStatusCode.Conflict);
        Assert.Equal("file_in_use", busy.GetProperty("error").GetProperty("code").GetString());
        Assert.Equal(Input, await client.GetByteArrayAsync($"{Path}/{id}/content"));
        client.DefaultRequestHeaders.Add("X-Test-Anonymous", "1");
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync(Path)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.DeleteAsync($"{Path}/{id}")).StatusCode);
    }

    [Fact]
    public async Task PagesUseLocalIdsAndGroupResultsAndErrorsAsBatchOutput()
    {
        await using var host = await StartAsync();
        var now = DateTime.UtcNow;
        foreach (var (id, purpose) in new[] { ("a", BatchFilePurpose.Input), ("b", BatchFilePurpose.Output), ("c", BatchFilePurpose.Error) })
            _storage.Files[id] = new BatchFile
            {
                Id = id, ObjectKey = $"private-{id}", FileName = "test.jsonl", VirtualKeyId = 1,
                Purpose = purpose, CreatedAt = now, ExpiresAt = now.AddDays(1)
            };

        var first = await JsonAsync(await host.Client.GetAsync($"{Path}?limit=1&purpose=batch_output"));
        Assert.True(first.GetProperty("has_more").GetBoolean());
        Assert.Equal("c", first.GetProperty("first_id").GetString());
        Assert.Equal("c", first.GetProperty("last_id").GetString());
        Assert.Equal("batch_output", Assert.Single(first.GetProperty("data").EnumerateArray()).GetProperty("purpose").GetString());
        var last = await JsonAsync(await host.Client.GetAsync($"{Path}?limit=1&purpose=batch_output&after=c"));
        Assert.False(last.GetProperty("has_more").GetBoolean());
        Assert.Equal("b", last.GetProperty("last_id").GetString());
        var all = await JsonAsync(await host.Client.GetAsync($"{Path}?order=asc"));
        Assert.Equal("a", all.GetProperty("first_id").GetString());
        Assert.Equal("c", all.GetProperty("last_id").GetString());
    }

    [Theory]
    [InlineData("limit=0")]
    [InlineData("limit=10001")]
    [InlineData("limit=abc")]
    [InlineData("order=up")]
    [InlineData("purpose=fine-tune")]
    [InlineData("purpose=batch&purpose=batch_output")]
    [InlineData("after=")]
    public async Task InvalidListArgumentsUseTheOpenAiErrorEnvelope(string query)
    {
        await using var host = await StartAsync();
        var response = await JsonAsync(await host.Client.GetAsync($"{Path}?{query}"), HttpStatusCode.BadRequest);
        Assert.Equal(query.Split('=')[0], response.GetProperty("error").GetProperty("param").GetString());
    }

    [Fact]
    public async Task RejectsMalformedOrIncompleteUploadsBeforePublishingAnyBytes()
    {
        await using var host = await StartAsync();
        foreach (var form in new[]
        {
            Form("file"), Form("purpose"), Form("file", "fine-tune"), Form("purpose", "file", "purpose"),
            Form("file", "purpose", "file"), Form("purpose", "bad-json")
        })
        {
            var error = await JsonAsync(await host.Client.PostAsync(Path, form), HttpStatusCode.BadRequest);
            Assert.DoesNotContain("private invalid JSON", error.GetRawText());
        }
        using var valid = Form("purpose", "file");
        using var truncated = new ByteArrayContent((await valid.ReadAsByteArrayAsync())[..^12]);
        truncated.Headers.ContentType = valid.Headers.ContentType;
        await JsonAsync(await host.Client.PostAsync(Path, truncated), HttpStatusCode.BadRequest);
        await JsonAsync(await host.Client.PostAsync(Path, new StringContent("batch")), HttpStatusCode.UnsupportedMediaType);
        Assert.Empty(_storage.Files);
        Assert.Empty(_storage.Objects);
    }

    [Fact]
    public async Task RejectsOversizedStreamAndOversizedRequest()
    {
        await using var host = await StartAsync(Input.Length - 1);
        using var chunked = new HttpRequestMessage(HttpMethod.Post, Path) { Content = Form("file", "purpose") };
        chunked.Headers.TransferEncodingChunked = true;
        await JsonAsync(await host.Client.SendAsync(chunked), HttpStatusCode.RequestEntityTooLarge);
        using var oversized = new MultipartFormDataContent { { new ByteArrayContent(new byte[2_000_000]), "file", "large.jsonl" } };
        await JsonAsync(await host.Client.PostAsync(Path, oversized), HttpStatusCode.RequestEntityTooLarge);
        Assert.Empty(_storage.Files);
        Assert.Empty(_storage.Objects);
    }
}
