using System.Net;
using System.Text;
using System.Text.Json;

using ConduitLLM.Configuration;
using ConduitLLM.Configuration.Entities;
using ConduitLLM.Configuration.Interfaces;
using ConduitLLM.Configuration.Security;
using ConduitLLM.Core.Exceptions;
using ConduitLLM.Core.Interfaces;
using ConduitLLM.Core.Models.Batches;
using ConduitLLM.Providers.Batches;
using ConduitLLM.Providers.Extensions;
using ConduitLLM.Providers.Http;

using Microsoft.Extensions.DependencyInjection;
using Moq;

namespace ConduitLLM.Tests.Providers.Batches;

[Trait("Category", "Unit")]
[Trait("Component", "Providers")]
public sealed class BatchProviderClientFactoryTests
{
    private const string Fingerprint = "a36efb3567de6027c7bd6a37d39226be5119cba3885a2210e00556247dcba6ff";
    private static readonly BatchProviderAccount Account = new(7, ProviderType.OpenAI, 22, 2, Fingerprint);

    private static BatchJob Job(string fingerprint = Fingerprint) => new()
    {
        Id = "local", InputFileId = "local-file", ProviderInputFileId = "input", ModelAlias = "caller-alias",
        ProviderId = 7, ProviderType = ProviderType.OpenAI, ProviderKeyCredentialId = 22, ProviderAccountGroup = 2,
        AccountFingerprint = fingerprint, ProviderModel = "upstream", Endpoint = "/v1/chat/completions",
        CompletionWindow = "24h", TotalCount = 2, PricingJson = "{}", BillingRequestId = "billing"
    };

    private static Provider ConfiguredProvider() => new()
    {
        Id = 7, ProviderType = ProviderType.OpenAI, ProviderName = "test", IsEnabled = true,
        BaseUrl = "https://default.example/v1",
        Settings = new() { ["project"] = "project-one" },
        ProviderKeyCredentials =
        [
            new() { Id = 11, ProviderId = 7, ProviderAccountGroup = 2, ApiKey = "primary", IsPrimary = true },
            new() { Id = 22, ProviderId = 7, ProviderAccountGroup = 2, ApiKey = "stored-one", BaseUrl = "https://selected.example/prefix/v1" }
        ]
    };

    [Fact]
    public async Task ScopedFactoryBindsOnlySelectedCredentialAndRefreshesOnNextResolution()
    {
        var provider = ConfiguredProvider();
        var repository = new Mock<IProviderRepository>(MockBehavior.Strict);
        repository.Setup(x => x.GetByIdAsync(7, It.IsAny<CancellationToken>())).ReturnsAsync(provider);
        var protector = new Mock<IProviderSecretProtector>(MockBehavior.Strict);
        protector.Setup(x => x.Reveal("stored-one")).Returns("key-one");
        protector.Setup(x => x.Reveal("stored-two")).Returns("key-two");

        var handler = new RecordingHandler();
        var services = new ServiceCollection().AddProviderServices();
        services.AddSingleton(repository.Object);
        services.AddSingleton(protector.Object);
        services.AddHttpClient(ProviderHttpClientNames.Batch).ConfigurePrimaryHttpMessageHandler(() => handler);
        using var root = services.BuildServiceProvider();
        using var scope = root.CreateScope();
        var factory = scope.ServiceProvider.GetRequiredService<IBatchProviderClientFactory>();
        var first = await factory.CreateAsync(Account);
        var selected = provider.ProviderKeyCredentials.Single(key => key.Id == 22);
        Assert.Equal("stored-one", selected.ApiKey);

        selected.ApiKey = "stored-two";
        provider.Settings!["project"] = " project-one ";
        var second = await factory.CreateAsync(Account);
        await first.GetAsync("job");
        await second.GetAsync("job");

        Assert.Equal("stored-two", selected.ApiKey);
        Assert.Collection(handler.Calls,
            call => Assert.Equal(("https://selected.example/prefix/v1/batches/job", "Bearer key-one", "project-one"), call),
            call => Assert.Equal(("https://selected.example/prefix/v1/batches/job", "Bearer key-two", "project-one"), call));
        repository.Verify(x => x.GetByIdAsync(7, It.IsAny<CancellationToken>()), Times.Exactly(2));
    }

    [Theory]
    [InlineData("missing-provider")]
    [InlineData("disabled-provider")]
    [InlineData("changed-type")]
    [InlineData("removed-key")]
    [InlineData("disabled-key")]
    [InlineData("changed-owner")]
    [InlineData("changed-group")]
    [InlineData("changed-root")]
    [InlineData("changed-organization")]
    [InlineData("changed-project")]
    [InlineData("removed-project")]
    public async Task MissingOrChangedBindingNeverFallsBackToPrimary(string change)
    {
        var provider = ConfiguredProvider();
        var selected = provider.ProviderKeyCredentials.Single(key => key.Id == 22);
        switch (change)
        {
            case "disabled-provider": provider.IsEnabled = false; break;
            case "changed-type": provider.ProviderType = ProviderType.Groq; break;
            case "removed-key": provider.ProviderKeyCredentials.Remove(selected); break;
            case "disabled-key": selected.IsEnabled = false; break;
            case "changed-owner": selected.ProviderId++; break;
            case "changed-group": selected.ProviderAccountGroup++; break;
            case "changed-root": selected.BaseUrl += "/other"; break;
            case "changed-organization": provider.Settings!["organization"] = "org-new"; break;
            case "changed-project": provider.Settings!["project"] = "project-two"; break;
            case "removed-project": provider.Settings!.Remove("project"); break;
        }

        var repository = new Mock<IProviderRepository>();
        repository.Setup(x => x.GetByIdAsync(7, It.IsAny<CancellationToken>()))
            .ReturnsAsync(change == "missing-provider" ? null : provider);
        var factory = new BatchProviderClientFactory(repository.Object,
            new Mock<IProviderSecretProtector>(MockBehavior.Strict).Object,
            new Mock<IHttpClientFactory>(MockBehavior.Strict).Object);
        await Assert.ThrowsAsync<ConfigurationException>(() => factory.CreateAsync(Account));
    }

    [Fact]
    public void FingerprintTracksEffectiveWireConfigurationAndSurvivesKeyRotation()
    {
        var provider = ConfiguredProvider();
        var key = provider.ProviderKeyCredentials.Single(k => k.Id == 22);
        Assert.Equal(Account, BatchProviderClientFactory.Bind(provider, key));
        key.ApiKey = "replacement";
        key.IsPrimary = true;
        key.BaseUrl = "HTTPS://SELECTED.EXAMPLE:443/prefix/./v1/";
        provider.BaseUrl = "https://ignored.example";
        provider.Settings = new() { ["unrelated"] = "changed", ["project"] = " project-one " };
        Assert.Equal(Account, BatchProviderClientFactory.Bind(provider, key));
        key.BaseUrl = null;
        Assert.NotEqual(Account, BatchProviderClientFactory.Bind(provider, key));
        provider.BaseUrl = "https://selected.example/prefix/v1";
        Assert.Equal(Account, BatchProviderClientFactory.Bind(provider, key));
        provider.Settings["project"] = "Project-one";
        Assert.NotEqual(Account, BatchProviderClientFactory.Bind(provider, key));
        Assert.DoesNotContain("replacement", Account.ToString());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData("zzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzzz")]
    public void LegacyOrMalformedFingerprintFailsClosed(string fingerprint) =>
        Assert.Throws<ConfigurationException>(() => BatchProviderAccount.FromJob(Job(fingerprint)));

    [Theory]
    [InlineData(null)]
    [InlineData(" ")]
    [InlineData("key\nheader")]
    [InlineData("decrypt-failure")]
    public async Task UnusableSecretsAreRejectedBeforeHttpWithoutLeakingDiagnostics(string secret)
    {
        using var handler = new RecordingHandler();
        var factory = Factory(ConfiguredProvider(), handler, _ => secret == "decrypt-failure"
            ? throw new InvalidOperationException("sensitive decryption diagnostic") : secret);
        var error = await Assert.ThrowsAsync<ConfigurationException>(() => factory.CreateAsync(Account));
        Assert.DoesNotContain("sensitive", error.ToString());
        Assert.Empty(handler.Calls);
    }

    [Fact]
    public async Task ReusedJobClientRefreshesSecretAndStopsOnHeaderDriftOrCredentialRemoval()
    {
        var provider = ConfiguredProvider();
        var key = provider.ProviderKeyCredentials.Single(k => k.Id == 22);
        using var handler = new RecordingHandler();
        var client = await Factory(provider, handler).CreateForJobAsync(Job(Fingerprint.ToUpperInvariant()));
        await client.GetAsync("job");
        key.ApiKey = "rotated";
        await client.CancelAsync("job");
        provider.Settings!["project"] = "other";
        await Assert.ThrowsAsync<ConfigurationException>(() => client.GetAsync("job"));
        await Assert.ThrowsAsync<ConfigurationException>(() => client.DownloadFileAsync("out", Stream.Null));
        provider.Settings["project"] = "project-one";
        key.IsEnabled = false;
        await Assert.ThrowsAsync<ConfigurationException>(() => client.DeleteFileAsync("out"));
        key.IsEnabled = true;
        var pending = client.ReadResultsAsync("out");
        provider.ProviderKeyCredentials.Remove(key);
        await Assert.ThrowsAsync<ConfigurationException>(async () => await pending.ToListAsync());
        await Assert.ThrowsAsync<ConfigurationException>(() => client.CancelAsync("job"));
        Assert.Collection(handler.Calls,
            first => Assert.Equal(("https://selected.example/prefix/v1/batches/job", "Bearer stored-one", "project-one"), first),
            second => Assert.Equal(("https://selected.example/prefix/v1/batches/job/cancel", "Bearer rotated", "project-one"), second));
    }

    [Fact]
    public async Task JobSubmissionMustMatchThePersistedFileAndRoute()
    {
        using var handler = new RecordingHandler();
        var client = await Factory(ConfiguredProvider(), handler).CreateForJobAsync(Job());
        var submission = new BatchSubmission("input", "upstream", true, 100, 2);
        foreach (var mismatch in new[]
        {
            submission with { Model = "different" }, submission with { Endpoint = "/v1/embeddings" },
            submission with { CompletionWindow = "48h" }, submission with { RequestCount = 3 },
            submission with { InputFileId = "another-file" }
        })
            await Assert.ThrowsAsync<ConfigurationException>(() => client.CreateAsync(mismatch));
        Assert.Empty(handler.Calls);
        Assert.Equal("job", (await client.CreateAsync(submission)).Id);
        Assert.Single(handler.Calls);
    }

    [Fact]
    public async Task BothJobDownloadPathsRestoreAliasAndRetainUsageErrorsAndUnknownFields()
    {
        const string rows = """
            {"custom_id":"a","vendor":7,"response":{"status_code":200,"request_id":"req","body":{"model":"upstream-version","choices":[{"message":{"content":"answer","model":"user-data"}}],"usage":{"prompt_tokens":8,"completion_tokens":2,"cost":0.001}}}}
            {"custom_id":"b","response":{"status_code":200,"body":{"choices":[]}}}
            {"custom_id":"c","response":{"status_code":400,"body":{"model":"upstream","error":{"message":"bad request","code":"bad"}}}}
            {"custom_id":"d","response":null,"error":{"code":"batch_cancelled","message":"cancelled","extra":true}}
            """;
        using var handler = new RecordingHandler(() => new StringContent(rows));
        var factory = Factory(ConfiguredProvider(), handler);
        var client = await factory.CreateForJobAsync(Job());
        var parsed = await client.ReadResultsAsync("out").ToListAsync();
        Assert.Equal(4, parsed.Count);
        Assert.Equal("req", parsed[0].RequestId);
        Assert.Equal(8, parsed[0].Usage!.InputTokens);
        Assert.Equal(2, parsed[0].Usage.OutputTokens);
        foreach (var row in parsed.Take(3))
            Assert.Equal("caller-alias", row.Body!.Value.GetProperty("model").GetString());
        Assert.Equal("bad", parsed[2].Error!.Code);
        Assert.Equal(BatchItemOutcome.Cancelled, parsed[3].Outcome);
        Assert.Null(parsed[3].Body);

        // The existing FromJob entry point must provide the same protections.
        client = await factory.CreateAsync(BatchProviderAccount.FromJob(Job()));
        using var destination = new MemoryStream();
        await client.DownloadFileAsync("out", destination);
        Assert.True(destination.CanWrite);
        string text = Encoding.UTF8.GetString(destination.ToArray());
        Assert.DoesNotContain("upstream", text);
        var raw = text.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(s => JsonElement.Parse(s)).ToList();
        Assert.Equal(4, raw.Count);
        Assert.Equal(7, raw[0].GetProperty("vendor").GetInt32());
        for (int i = 0; i < 3; i++)
            Assert.True(JsonElement.DeepEquals(parsed[i].Body!.Value, raw[i].GetProperty("response").GetProperty("body")));
        var body = raw[0].GetProperty("response").GetProperty("body");
        Assert.Equal("user-data", body.GetProperty("choices")[0].GetProperty("message").GetProperty("model").GetString());
        Assert.Equal(0.001m, body.GetProperty("usage").GetProperty("cost").GetDecimal());
        Assert.True(raw[3].GetProperty("error").GetProperty("extra").GetBoolean());
    }

    [Fact]
    public async Task RecoveryReaderReportsDamagedLinesAndRetainsLaterAliasedRows()
    {
        const string good = """{"custom_id":"a","response":{"body":{"model":"upstream","choices":[]}}}""";
        string data = good + "\n{invalid\n{}\n" + new string('x', BatchResponseParser.MaxRowBytes + 1) +
            "\n" + good.Replace("\"a\"", "\"b\"");
        using var handler = new RecordingHandler(() => new StringContent(data));
        var client = await Factory(ConfiguredProvider(), handler).CreateForJobAsync(Job());
        var invalid = new List<int>();
        var recovery = Assert.IsAssignableFrom<IRecoverableBatchResults>(client);
        var rows = await recovery.ReadAvailableResultsAsync("out", invalid.Add).ToListAsync();
        Assert.Equal(new[] { 2, 3, 4 }, invalid);
        Assert.Equal(new[] { "a", "b" }, rows.Select(r => r.CustomId));
        Assert.All(rows, row => Assert.Equal("caller-alias", row.Body!.Value.GetProperty("model").GetString()));
        var error = await Assert.ThrowsAsync<BatchProviderException>(async () =>
            await client.ReadResultsAsync("out").ToListAsync());
        Assert.Equal(BatchFailureKind.InvalidResponse, error.Kind);
    }

    [Fact]
    public async Task AliasedDownloadWritesEachRowBeforeReadingTheNextAndHonorsCancellation()
    {
        using var output = new MemoryStream();
        using var cts = new CancellationTokenSource();
        using var stream = new CancelAfterFirstRow(output, cts);
        using var handler = new RecordingHandler(() => new StreamContent(stream));
        var client = await Factory(ConfiguredProvider(), handler).CreateForJobAsync(Job());
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => client.DownloadFileAsync("out", output, cts.Token));
        Assert.False(stream.CanRead);
        Assert.True(output.CanWrite);
        Assert.Equal("caller-alias", JsonElement.Parse(output.ToArray()).GetProperty("response")
            .GetProperty("body").GetProperty("model").GetString());
    }

    private sealed class CancelAfterFirstRow(MemoryStream output, CancellationTokenSource cts)
        : MemoryStream(Encoding.UTF8.GetBytes("{\"custom_id\":\"a\",\"response\":{\"body\":{\"model\":\"upstream\"}}}\n"))
    {
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            if (Position == Length)
            {
                Assert.True(output.Length > 0);
                cts.Cancel();
                cancellationToken.ThrowIfCancellationRequested();
            }
            return base.ReadAsync(buffer, cancellationToken);
        }
    }

    [Fact]
    public async Task JobDownloadRejectsMalformedRowsInsteadOfCopyingUnfilteredBytes()
    {
        using var handler = new RecordingHandler(() => new StringContent(
            """{"custom_id":"x","response":{"body":{"model":"upstream","model":"duplicate"}}}"""));
        var client = await Factory(ConfiguredProvider(), handler).CreateForJobAsync(Job());
        using var output = new MemoryStream();
        var error = await Assert.ThrowsAsync<BatchProviderException>(() => client.DownloadFileAsync("out", output));
        Assert.Equal(BatchFailureKind.InvalidResponse, error.Kind);
        Assert.Empty(output.ToArray());
    }

    private static BatchProviderClientFactory Factory(Provider provider, HttpMessageHandler handler, Func<string, string> reveal = null)
    {
        var repository = new Mock<IProviderRepository>(MockBehavior.Strict);
        repository.Setup(x => x.GetByIdAsync(7, It.IsAny<CancellationToken>())).ReturnsAsync(provider);
        var protector = new Mock<IProviderSecretProtector>(MockBehavior.Strict);
        protector.Setup(x => x.Reveal(It.IsAny<string>())).Returns(reveal ?? (value => value));
        var clients = new Mock<IHttpClientFactory>(MockBehavior.Strict);
        clients.Setup(x => x.CreateClient(ProviderHttpClientNames.Batch)).Returns(() => new HttpClient(handler, false));
        return new(repository.Object, protector.Object, clients.Object);
    }

    private sealed class RecordingHandler(Func<HttpContent> content = null) : HttpMessageHandler
    {
        public List<(string, string, string)> Calls { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Calls.Add((request.RequestUri!.AbsoluteUri, request.Headers.Authorization!.ToString(),
                request.Headers.GetValues("OpenAI-Project").Single()));
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = content?.Invoke() ?? new StringContent("""{"id":"job"}""")
            });
        }
    }
}
