using System.Net;
using System.Security.Cryptography;
using System.Text;
using ConduitLLM.Configuration.ModelCatalogs;

namespace ConduitLLM.Tests.Configuration.ModelCatalogs;

public sealed class ModelCatalogClientTests
{
    private const string Root = "https://oss.conduit.im/catalog/v1/";
    private const string Models = """
        {"schemaVersion":1,"provider":"groq","websiteUrl":"https://groq.com","modelCardUrl":"https://groq.com/models",
        "supportsAudio":false,"models":{"Example/Q":{"name":"Q","family":"Q","series":"Q1","owner":"Example",
        "maxInputTokens":2048,"maxOutputTokens":512,"tokenizerType":"Tiktoken","supportsChat":true,
        "supportsStreaming":true,"supportsVision":false,"supportsFunctionCalling":false,"supportsEmbeddings":false,
        "inputModalities":["text"],"outputModalities":["text"],"capabilitySource":"Curated"}}}
        """;
    private const string Rates = """{"inputPerMillionTokens":0.1234567891,"outputPerMillionTokens":2,"cachedInputPerMillionTokens":0}""";
    private const string Pricing = """
        {"schemaVersion":1,"provider":"groq","currency":"USD","models":{"Example/Q":{"status":"priced",
        "pricingModel":"standard","rates":{"inputPerMillionTokens":0.1234567891,"outputPerMillionTokens":2,"cachedInputPerMillionTokens":0}}}}
        """;

    [Theory]
    [InlineData("all", true, true)]
    [InlineData("models", true, false)]
    [InlineData("pricing", false, true)]
    public async Task FetchesOnlyRequestedDocuments(string mode, bool models, bool prices)
    {
        var server = new CatalogServer();
        using var http = server.CreateClient();
        var snapshot = await new ModelCatalogClient(http).LoadAsync(["groq"], mode, default);
        Assert.Equal("release-1", snapshot.Manifest.CatalogVersion);
        var catalog = Assert.Single(snapshot.Providers);
        Assert.Equal(2, catalog.Configuration.ProviderType);
        Assert.Equal(models, catalog.Models.ContainsKey("Example/Q"));
        Assert.Equal(prices, catalog.Prices.ContainsKey("Example/Q"));
        Assert.False(catalog.Prices.ContainsKey("example/q"));
        if (models) Assert.True(catalog.Models["Example/Q"].SupportsChat);
        if (prices) Assert.Equal(0.1234567891m, catalog.Prices["Example/Q"].Rates!.InputPerMillionTokens);
        Assert.Equal(models, server.Requests.Contains("providers/groq/models.json"));
        Assert.Equal(prices, server.Requests.Contains("providers/groq/pricing.json"));
        Assert.Equal("manifest.json", server.Requests.First());
    }

    [Fact]
    public async Task InvalidSelectionCannotFetchProviderFiles()
    {
        var server = new CatalogServer();
        using var http = server.CreateClient();
        var client = new ModelCatalogClient(http);
        await Assert.ThrowsAsync<ArgumentException>(() => client.LoadAsync(["groq"], "other", default));
        await Assert.ThrowsAsync<ArgumentException>(() => client.LoadAsync([], "all", default));
        await Assert.ThrowsAsync<ArgumentException>(() => client.LoadAsync(["groq", "groq"], "all", default));
        await Assert.ThrowsAsync<ArgumentException>(() => client.LoadAsync(["groq", "../other"], "all", default));
        Assert.All(server.Requests, path => Assert.Equal("manifest.json", path));
    }

    [Theory]
    [InlineData("\"schemaVersion\":1", "\"schemaVersion\":2")]
    [InlineData("\"schemaVersion\":1", "\"schemaVersion\":1,\"schemaVersion\":1")]
    [InlineData("\"providerType\":2", "\"providerType\":13")]
    [InlineData("\"providerType\":2", "\"providerType\":99")]
    [InlineData("\"modelCount\":1", "\"modelCount\":1000000")]
    [InlineData("providers/groq/pricing.json", "https://example.org/rates")]
    [InlineData("providers/groq/models.json", "../models.json")]
    [InlineData("\"sha256\":\"", "\"sha256\":\"_")]
    [InlineData("\"providers\":[", "\"providers\":[null,")]
    [InlineData("\"models\":{", "\"models\":null,\"other\":{")]
    [InlineData("\"groq\"", "null")]
    [InlineData("\"Groq\"", "null")]
    [InlineData("\"release-1\"", "null")]
    [InlineData("\"2026-01-01T01:00:00Z\"", "\"2026-01-01\"")]
    public async Task RejectsInvalidManifestBeforeAnyOtherRequests(string find, string replacement)
    {
        var server = new CatalogServer();
        server.Files["manifest.json"] = server.Files["manifest.json"].Replace(find, replacement);
        using var http = server.CreateClient();
        await Assert.ThrowsAsync<InvalidDataException>(() => new ModelCatalogClient(http).LoadAsync(["groq"], "all", default));
        Assert.Single(server.Requests);
    }

    [Fact]
    public async Task RejectsOversizedManifest()
    {
        var server = new CatalogServer();
        server.Files["manifest.json"] += new string(' ', 1024 * 1024);
        using var http = server.CreateClient();
        await Assert.ThrowsAsync<InvalidDataException>(() => new ModelCatalogClient(http).GetManifestAsync(default));
    }

    [Theory]
    [InlineData("models")]
    [InlineData("pricing")]
    public async Task RejectsBytesThatDifferFromManifest(string kind)
    {
        var server = new CatalogServer();
        server.Files[$"providers/groq/{kind}.json"] += " ";
        using var http = server.CreateClient();
        await Assert.ThrowsAsync<InvalidDataException>(() => new ModelCatalogClient(http).LoadAsync(["groq"], kind, default));
    }

    [Theory]
    [InlineData("USD", "EUR")]
    [InlineData("Example/Q", "example/q")]
    [InlineData("groq", "openrouter")]
    [InlineData("standard", "other")]
    [InlineData("priced", "free")]
    [InlineData("priced", "dynamic")]
    [InlineData("0.1234567891", "1e-40")]
    [InlineData("0.1234567891", "0.12345678911")]
    [InlineData("0.1234567891", "100000000")]
    [InlineData("0.1234567891", "-1")]
    [InlineData("0.1234567891", "null")]
    [InlineData("\"cachedInputPerMillionTokens\":0", "\"audioPerMinute\":1")]
    [InlineData("\"cachedInputPerMillionTokens\":0", "\"cachedInputPerMillionTokens\":null")]
    [InlineData("\"cachedInputPerMillionTokens\":0", "\"unknownRate\":0")]
    [InlineData("\"outputPerMillionTokens\":2,", "")]
    [InlineData("\"outputPerMillionTokens\":2,", "\"outputPerMillionTokens\":2,\"outputPerMillionTokens\":3,")]
    public async Task RejectsInconsistentPricesEvenWithMatchingHash(string find, string replacement)
    {
        var server = new CatalogServer(pricing: Pricing.Replace(find, replacement));
        using var http = server.CreateClient();
        await Assert.ThrowsAsync<InvalidDataException>(() => new ModelCatalogClient(http).LoadAsync(["groq"], "all", default));
    }

    [Theory]
    [InlineData("{\"audioPerMinute\":0.00000001}")]
    [InlineData("{\"audioPerThousandCharacters\":0.01}")]
    [InlineData("{\"embeddingPerMillionTokens\":0.1234567891}")]
    public async Task AcceptsIndependentRateUnits(string rates)
    {
        var server = new CatalogServer(pricing: Pricing.Replace(Rates, rates));
        using var http = server.CreateClient();
        var snapshot = await new ModelCatalogClient(http).LoadAsync(["groq"], "pricing", default);
        Assert.NotNull(Assert.Single(snapshot.Providers).Prices["Example/Q"].Rates);
    }

    [Theory]
    [InlineData("{\"audioPerMinute\":0.000000001}")]
    [InlineData("{\"audioPerThousandCharacters\":10000000000}")]
    [InlineData("{\"embeddingPerMillionTokens\":0}")]
    [InlineData("{\"inputPerMillionTokens\":0,\"outputPerMillionTokens\":0}")]
    [InlineData("{\"audioPerMinute\":1,\"embeddingPerMillionTokens\":1}")]
    public async Task RejectsAmbiguousOrUnrepresentableRates(string rates)
    {
        var server = new CatalogServer(pricing: Pricing.Replace(Rates, rates));
        using var http = server.CreateClient();
        await Assert.ThrowsAsync<InvalidDataException>(() => new ModelCatalogClient(http).LoadAsync(["groq"], "pricing", default));
    }

    [Theory]
    [InlineData("free")]
    [InlineData("dynamic")]
    [InlineData("unavailable")]
    public async Task PreservesStatusWithoutSynthesizingZeroRates(string status)
    {
        var pricing = $$$$"""
            {"schemaVersion":1,"provider":"groq","currency":"USD","models":{"Example/Q":{"status":"{{{{status}}}}"}}}
            """;
        var server = new CatalogServer(pricing: pricing);
        using var http = server.CreateClient();
        var snapshot = await new ModelCatalogClient(http).LoadAsync(["groq"], "pricing", default);
        var price = Assert.Single(snapshot.Providers).Prices["Example/Q"];
        Assert.Equal(status, price.Status);
        Assert.Null(price.Rates);
    }

    [Theory]
    [InlineData("Curated", "Manual")]
    [InlineData("\"Curated\"", "2")]
    [InlineData("https:", "http:")]
    [InlineData("https://groq.com/models", "https://user@groq.com/models")]
    [InlineData("\"text\"", "\"invalid\"")]
    [InlineData("\"supportsChat\":true,", "")]
    [InlineData("\"Example/Q\":", "\"Example/Q\":null,\"Example/Q\":")]
    public async Task RejectsMalformedModelMetadata(string find, string replacement)
    {
        var server = new CatalogServer(models: Models.Replace(find, replacement));
        using var http = server.CreateClient();
        await Assert.ThrowsAsync<InvalidDataException>(() => new ModelCatalogClient(http).LoadAsync(["groq"], "models", default));
    }

    [Theory]
    [InlineData("all")]
    [InlineData("models")]
    [InlineData("pricing")]
    public async Task RejectsIdentifierOverStorageLimitInEveryMode(string mode)
    {
        var id = new string('x', 201);
        var server = new CatalogServer(Models.Replace("Example/Q", id), Pricing.Replace("Example/Q", id));
        using var http = server.CreateClient();
        await Assert.ThrowsAsync<InvalidDataException>(() => new ModelCatalogClient(http).LoadAsync(["groq"], mode, default));
    }

    [Theory]
    [InlineData("Example", 101)]
    [InlineData("https://groq.com", 501)]
    public async Task RejectsOversizedAuthorFields(string original, int length)
    {
        var oversized = (original + "/").PadRight(length, 'a');
        var models = Models.Replace($"\"{original}\"", $"\"{oversized}\"");
        using var http = new CatalogServer(models).CreateClient();
        await Assert.ThrowsAsync<InvalidDataException>(() => new ModelCatalogClient(http).LoadAsync(["groq"], "models", default));
    }

    [Fact]
    public async Task AcceptsStorageLimitsAndPreservesLongModelCardUrl()
    {
        var id = new string('x', 200);
        var owner = new string('a', 100);
        var website = "https://groq.com/".PadRight(500, 'a');
        var card = "https://groq.com/models/".PadRight(600, 'b');
        var models = Models.Replace("Example/Q", id).Replace("\"Example\"", $"\"{owner}\"")
            .Replace("\"https://groq.com\"", $"\"{website}\"").Replace("https://groq.com/models", card);
        using var http = new CatalogServer(models, Pricing.Replace("Example/Q", id)).CreateClient();
        var snapshot = await new ModelCatalogClient(http).LoadAsync(["groq"], "all", default);
        var provider = Assert.Single(snapshot.Providers);
        Assert.Equal(owner, provider.Models[id].Owner);
        Assert.Contains(id, provider.Prices.Keys);
        Assert.Equal(website, provider.Configuration.WebsiteUrl);
        Assert.Equal(card, provider.Configuration.ModelCardUrl);
    }

    [Fact]
    public async Task AllDocumentsMatchManifest()
    {
        var root = Environment.GetEnvironmentVariable("CONDUIT_TEST_CATALOG_ROOT");
        var server = new CatalogServer { LocalRoot = root };
        using var http = server.CreateClient();
        var client = new ModelCatalogClient(http);
        var manifest = await client.GetManifestAsync(default);
        var snapshot = await client.LoadAsync(manifest.Providers.Select(p => p.Id).ToArray(), "all", default);
        Assert.Equal(manifest.Providers.Sum(p => p.ModelCount), snapshot.Providers.Sum(p => p.Models.Count));
        Assert.All(snapshot.Providers, p => Assert.Equal(p.Models.Count, p.Prices.Count));
    }

    internal sealed class CatalogServer(string models = Models, string pricing = Pricing) : HttpMessageHandler
    {
        public string? LocalRoot { get; init; }
        public List<string> Requests { get; } = [];
        public Dictionary<string, string> Files { get; } = new()
        {
            ["manifest.json"] = $$$"""
                {"schemaVersion":1,"catalogVersion":"release-1","publishedAt":"2026-01-01T01:00:00Z","providers":[
                {"id":"groq","name":"Groq","providerType":2,"modelCount":1,
                "models":{"path":"providers/groq/models.json","sha256":"{{{Hash(models)}}}"},
                "pricing":{"path":"providers/groq/pricing.json","sha256":"{{{Hash(pricing)}}}"}}]}
                """,
            ["providers/groq/models.json"] = models,
            ["providers/groq/pricing.json"] = pricing
        };

        public HttpClient CreateClient() => new(this) { BaseAddress = new Uri(Root) };

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Assert.Equal(HttpMethod.Get, request.Method);
            var uri = request.RequestUri!.AbsoluteUri;
            Assert.StartsWith(Root, uri);
            var path = uri[Root.Length..];
            Requests.Add(path);
            if (Path.IsPathRooted(path) || path.Split('/', '\\').Contains(".."))
                throw new InvalidDataException("Expected a relative catalog path.");
            var content = LocalRoot is null
                ? Encoding.UTF8.GetBytes(Files[path])
                : await File.ReadAllBytesAsync(Path.Join(LocalRoot, path), cancellationToken);
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(content) };
        }

        private static string Hash(string json) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(json)));
    }
}
