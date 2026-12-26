using System.Text;
using System.Text.Json;

using ConduitLLM.Configuration;
using ConduitLLM.Configuration.Entities;
using ConduitLLM.Configuration.Interfaces;
using ConduitLLM.Configuration.Security;
using ConduitLLM.Core.Interfaces;
using ConduitLLM.Core.Models;
using ConduitLLM.Core.Models.Batches;
using ConduitLLM.Gateway.Billing;
using ConduitLLM.Gateway.Extensions;
using ConduitLLM.Gateway.Options;
using ConduitLLM.Gateway.Services.Batches;
using ConduitLLM.Persistence;
using ConduitLLM.Persistence.Interfaces;
using ConduitLLM.Providers;
using ConduitLLM.Providers.Batches;

using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using GatewayBatchBilling = ConduitLLM.Gateway.Services.Batches.BatchBilling;

namespace ConduitLLM.Tests.Gateway.Batches;

[Trait("Category", "Unit")]
public sealed class BatchRoutingTests
{
    private const string Alias = "shared-chat";
    private readonly VirtualKey _key = new() { Id = 51, VirtualKeyGroupId = 7, AllowedModels = "shared-*" };
    private readonly BatchFile _file = new()
    {
        Id = "file-local", VirtualKeyId = 51, ObjectKey = "private", FileName = "test.jsonl", Purpose = BatchFilePurpose.Input
    };
    private readonly Mock<IVirtualKeyRuntimeService> _keys = new(MockBehavior.Strict);
    private readonly Mock<IModelProviderMappingReader> _mappings = new(MockBehavior.Strict);
    private readonly Mock<IProviderRepository> _providers = new(MockBehavior.Strict);
    private readonly Mock<IBatchRuntimeStore> _store = new(MockBehavior.Strict);
    private readonly Mock<IBatchObjectStore> _objects = new(MockBehavior.Strict);
    private readonly Mock<ITokenCounter> _counter = new(MockBehavior.Strict);
    private readonly BatchRoutingOptions _options = new();
    private readonly BillingAdmissionOptions _billing = new() { MaximumOutputTokensCap = 1024, DefaultMaximumOutputTokens = 128 };
    private readonly List<ModelProviderMapping> _routes = [];
    private readonly BatchRoutePolicy _policy;
    private readonly IBatchProviderClientFactory _clients;
    private BatchJob? _saved;
    private BatchItem[] _items = [];
    private string _input = Row("first") + "\n" + Row("second", 64);
    private int _promptTokens = 100;

    private static string Row(string id, int? max = null) =>
        "{\"custom_id\":\"" + id + "\",\"method\":\"POST\",\"url\":\"/v1/chat/completions\",\"body\":{" +
        (max.HasValue ? $"\"max_tokens\":{max}," : "") +
        "\"model\":\"shared-chat\",\"messages\":[{\"role\":\"user\",\"content\":\"hello\"}]}}";

    public BatchRoutingTests()
    {
        _keys.Setup(x => x.GetVirtualKeyInfoForValidationAsync(51, default)).ReturnsAsync(_key);
        _mappings.Setup(x => x.GetMappingsByModelAliasAsync(Alias)).ReturnsAsync(_routes);
        _store.Setup(x => x.GetFileAsync(51, _file.Id, default)).ReturnsAsync(_file);
        _objects.Setup(x => x.OpenAsync(_file.ObjectKey, default))
            .ReturnsAsync(() => new MemoryStream(Encoding.UTF8.GetBytes(_input)));
        _store.Setup(x => x.TryCreateJobAsync(It.IsAny<BatchJob>(), It.IsAny<IReadOnlyList<BatchItem>>(), 20, default))
            .ReturnsAsync((BatchJob job, IReadOnlyList<BatchItem> items, int _, CancellationToken _) =>
            {
                _saved = job;
                _items = items.ToArray();
                return true;
            });
        _counter.Setup(x => x.EstimateTokenCountAsync(Alias, It.IsAny<List<Message>>(), It.IsAny<IReadOnlyList<Tool>?>()))
            .ReturnsAsync(() => new TokenCount(_promptTokens, TokenCountFidelity.Exact));
        var protector = new Mock<IProviderSecretProtector>();
        protector.Setup(x => x.Reveal(It.IsAny<string>())).Returns((string value) => value);
        _clients = new BatchProviderClientFactory(_providers.Object, protector.Object, new Mock<IHttpClientFactory>(MockBehavior.Strict).Object);
        _policy = new BatchRoutePolicy(_mappings.Object, NullLogger<BatchRoutePolicy>.Instance);
    }

    private BatchRoutingService Service()
    {
        var files = Options.Create(new BatchFileOptions());
        var jsonl = new BatchJsonlProcessor(Options.Create(_billing), files);
        var options = new Mock<IOptionsSnapshot<BatchRoutingOptions>>();
        options.SetupGet(x => x.Value).Returns(_options);
        var resolver = new BatchRouteResolver(_policy, _providers.Object, _clients, jsonl, options.Object);
        return new(_store.Object, _objects.Object, _keys.Object, resolver, jsonl, _counter.Object,
            files, Options.Create(new BatchAdmissionLimits()), NullLogger<BatchRoutingService>.Instance);
    }

    private ModelProviderMapping Add(int id, ProviderType type, decimal input, decimal output, decimal multiplier)
    {
        var model = type == ProviderType.Groq ? "openai/gpt-oss-20b" : $"upstream-{id}";
        var provider = new Provider
        {
            Id = id, ProviderName = "instance", ProviderType = type, IsEnabled = true,
            ProviderKeyCredentials =
            [
                new() { Id = id * 10, ProviderId = id, ApiKey = "secondary" },
                new() { Id = id * 10 + 1, ProviderId = id, ApiKey = "primary", IsPrimary = true, ProviderAccountGroup = 3 }
            ]
        };
        var mapping = new ModelProviderMapping
        {
            Id = id + 1000, ModelAlias = Alias, ProviderId = id, Provider = provider, ProviderModelId = model,
            ModelProviderTypeAssociationId = id,
            ModelProviderTypeAssociation = new()
            {
                Id = id, Provider = type, Model = new() { SupportsChat = true }, ModelCostId = id,
                ModelCost = new()
                {
                    Id = id, InputCostPerMillionTokens = input, OutputCostPerMillionTokens = output,
                    SupportsBatchProcessing = true, BatchProcessingMultiplier = multiplier
                }
            }
        };
        _routes.Add(mapping);
        _providers.Setup(x => x.GetByIdAsync(id, default)).ReturnsAsync(provider);
        _options.Providers[id] = new() { Enabled = true, Models = [model] };
        return mapping;
    }

    [Fact]
    public async Task AdmitAsync_UnicodeAliasFromRoutingReader_PinsMappingAndPreservesRequestedSpelling()
    {
        const string requested = "STRASSE";
        _key.AllowedModels = requested;
        _input = Row("first").Replace(Alias, requested, StringComparison.Ordinal);
        var mapping = Add(1, ProviderType.OpenAI, 1, 2, .5m);
        mapping.ModelAlias = "Straße";
        _mappings.Setup(x => x.GetMappingsByModelAliasAsync(requested)).ReturnsAsync(_routes);
        _counter.Setup(x => x.EstimateTokenCountAsync(requested, It.IsAny<List<Message>>(), It.IsAny<IReadOnlyList<Tool>?>()))
            .ReturnsAsync(new TokenCount(_promptTokens, TokenCountFidelity.Exact));

        var job = await Service().AdmitAsync(51, _file.Id);

        Assert.Equal(requested, job.ModelAlias);
        Assert.Equal(mapping.Id, job.MappingId);
        Assert.Equal(mapping.ProviderId, job.ProviderId);
        Assert.Equal(mapping.ProviderModelId, job.ProviderModel);
    }

    [Fact]
    public async Task LegacyTextPricesStillAdmitChatMappings()
    {
        var mapping = Add(1, ProviderType.OpenAI, 1, 2, .5m);
        mapping.ModelProviderTypeAssociation.ModelCost!.ModelType = "Text";
        Assert.Equal(1, (await Service().AdmitAsync(51, _file.Id)).ProviderId);
    }

    [Theory]
    [InlineData(null, null, true, true)]
    [InlineData(null, null, false, false)]
    [InlineData("disabled", "upstream-1", true, false)]
    [InlineData("enabled", "upstream-1", false, true)]
    [InlineData("enabled", "other", true, false)]
    [InlineData("enabled", "*", true, false)]
    public async Task DatabaseAdmissionIsScopedToTheInstanceAndExactModel(string? mode, string? models,
        bool hasDeploymentEntry, bool admitted)
    {
        var route = Add(1, ProviderType.DeepInfra, 1, 2, .5m);
        if (!hasDeploymentEntry) _options.Providers.Clear();
        route.Provider.Settings = new();
        if (mode != null) route.Provider.Settings[BatchProviderRollout.ModeKey] = mode;
        if (models != null) route.Provider.Settings[BatchProviderRollout.ModelsKey] = models;
        if (admitted) Assert.Equal(1, (await Service().AdmitAsync(51, _file.Id)).ProviderId);
        else await Assert.ThrowsAsync<BatchRoutingException>(() => Service().AdmitAsync(51, _file.Id));
    }

    [Theory]
    [InlineData(false, "upstream-1")]
    [InlineData(true, "different")]
    public async Task DeploymentCeilingCannotBeExpandedFromTheEditor(bool enabled, string allowed)
    {
        var route = Add(1, ProviderType.OpenAI, 1, 2, .5m);
        route.Provider.Settings = new() { [BatchProviderRollout.ModeKey] = "enabled", [BatchProviderRollout.ModelsKey] = "upstream-1" };
        _options.Providers[1] = new() { Enabled = enabled, Models = [allowed] };
        await Assert.ThrowsAsync<BatchRoutingException>(() => Service().AdmitAsync(51, _file.Id));
    }

    [Fact]
    public void DiscountedRowThatFitsAdmissionAlsoFitsSettlement()
    {
        var row = new BatchRewriteItem("large", 1, new ChatCompletionRequest
        {
            Model = Alias, Messages = [new Message { Role = "user", Content = "hello" }]
        }, 100_000) { WireBodyBytes = 400_000 };
        var plan = new BatchPricingSnapshot(48_000m, 48_000m, .5m, SubscriptionDiscountPctV1: 25);
        var item = new BatchItem
        {
            JobId = "batch-large", CustomId = "large", LineNumber = 1, Outcome = BatchItemOutcome.Succeeded,
            UsageJson = JsonSerializer.Serialize(new BatchItemUsage(400_000, 100_000),
                BatchAccountingJsonContext.Default.BatchItemUsage)
        };
        Assert.Equal(9_000m, ChatSpendEstimator.EstimateBatchMaximum(row, plan));
        Assert.Equal(9_000m, GatewayBatchBilling.Price(item, plan, false));
        var overLimit = new int?[] { null, 0, 10 }
            .Select(discount => plan with { SubscriptionDiscountPctV1 = discount });
        foreach (var over in overLimit)
        {
            Assert.Throws<BatchInputException>(() => ChatSpendEstimator.EstimateBatchMaximum(row, over));
            Assert.Null(GatewayBatchBilling.Price(item, over, false));
        }

        var trusted = plan with { TrustProviderCost = true };
        item.UsageJson = JsonSerializer.Serialize(new BatchItemUsage(1, 1, ProviderReportedCost: 12_000m),
            BatchAccountingJsonContext.Default.BatchItemUsage);
        Assert.Equal(9_000m, GatewayBatchBilling.Price(item, trusted, false));
        // Even when the final charge fits, the original reported amount must fit its own column.
        item.UsageJson = JsonSerializer.Serialize(new BatchItemUsage(1, 1, ProviderReportedCost: 10_000_000_000m),
            BatchAccountingJsonContext.Default.BatchItemUsage);
        Assert.Null(GatewayBatchBilling.Price(item, trusted with { ProviderCostMarkup = .000001m }, false));
    }

    [Fact]
    public void EveryRowRoundsUpAndMustFitTheRequestLogBeforeDispatch()
    {
        var item = new BatchRewriteItem("a", 7, new ChatCompletionRequest
        {
            Model = Alias, Messages = [new Message { Role = "user", Content = "hello" }]
        }, 1_000_000) { WireBodyBytes = 1_000_000 };
        var limit = new BatchPricingSnapshot(BatchAmountLimits.MaxItem, BatchAmountLimits.MaxItem, .5m);
        Assert.Equal(BatchAmountLimits.MaxItem, ChatSpendEstimator.EstimateBatchMaximum(item, limit));
        var error = Assert.Throws<BatchInputException>(() => ChatSpendEstimator.EstimateBatchMaximum(item,
            limit with { InputPerMillion = limit.InputPerMillion + .0000000002m }));
        Assert.Equal(7, error.Line);
        Assert.Equal(.00000001m, ChatSpendEstimator.EstimateBatchMaximum(item, new(.0000000001m, .0000000001m, .5m)));
    }

    [Fact]
    public async Task ExcessiveReservationEliminatesOnlyTheIneligibleCandidate()
    {
        Add(1, ProviderType.OpenAI, 1, 1, .5m).ModelProviderTypeAssociation.ModelCost!
            .CachedInputWriteCostPerMillionTokens = 99_999_999m;
        Add(2, ProviderType.OpenAI, 4, 4, .5m);
        _input = Row("large").Replace("hello", new string('x', 4096));
        Assert.Equal(2, (await Service().AdmitAsync(51, _file.Id)).ProviderId);
    }

    [Fact]
    public async Task AdmissionAndRestartUseIdenticalRoundedRowBoundsAfterPolicyChanges()
    {
        var mapping = Add(1, ProviderType.OpenAI, 2.000001m, 5, .5m);
        var price = mapping.ModelProviderTypeAssociation.ModelCost!;
        price.CachedInputCostPerMillionTokens = .2m;
        price.CachedInputWriteCostPerMillionTokens = 3.000001m;
        price.ReasoningCostPerMillionTokens = 8m;
        decimal preflight = 0;
        var job = await Service().AdmitAsync(51, _file.Id, checkBudget: (group, amount, _) =>
        {
            Assert.Equal(7, group);
            preflight = amount;
            return Task.CompletedTask;
        });
        price.CachedInputWriteCostPerMillionTokens = 500;
        price.ReasoningCostPerMillionTokens = 700;
        _routes.Clear();
        var lease = new BatchLease(job.Id, Guid.NewGuid());
        _store.Setup(x => x.GetLeasedFileAsync(lease, _file.Id, default)).ReturnsAsync(_file);
        var sizes = new List<int>();
        decimal hold = 0;
        using var rewritten = new MemoryStream();
        await Service().RewriteForWorkerAsync(job, lease, rewritten, (item, prices, _) =>
        {
            sizes.Add(item.WireBodyBytes);
            var expected = (3.000001m * item.WireBodyBytes + 8m * item.MaximumOutputTokens) * .5m / 1_000_000m;
            var actual = ChatSpendEstimator.EstimateBatchMaximum(item, prices);
            Assert.Equal(decimal.Round(expected, 8, MidpointRounding.ToPositiveInfinity), actual);
            hold += actual;
            return ValueTask.CompletedTask;
        });
        Assert.Equal(preflight, hold);
        Assert.True(hold > 0);
        var actualSizes = Encoding.UTF8.GetString(rewritten.ToArray()).Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(s => Encoding.UTF8.GetByteCount(JsonElement.Parse(s).GetProperty("body").GetRawText()));
        Assert.Equal(sizes, actualSizes);
    }

    [Theory]
    [InlineData(ProviderType.OpenAI, 50)]
    [InlineData(ProviderType.Groq, 50)]
    [InlineData(ProviderType.DeepInfra, 80)]
    public async Task EnabledRoutesUseProviderDefaultsOnlyForAbsentOverrides(ProviderType type, int percent)
    {
        var price = Add(1, type, 2, 4, .6m).ModelProviderTypeAssociation.ModelCost!;
        var explicitJob = await Service().AdmitAsync(51, _file.Id);
        Assert.Equal(.6m, BatchExecutionRoute.FromJob(explicitJob).Pricing.Multiplier);
        price.BatchProcessingMultiplier = null;
        var fallback = await Service().AdmitAsync(51, _file.Id);
        Assert.Equal(percent / 100m, BatchExecutionRoute.FromJob(fallback).Pricing.Multiplier);
        price.SupportsBatchProcessing = false;
        await Assert.ThrowsAsync<BatchRoutingException>(() => Service().AdmitAsync(51, _file.Id));
    }

    [Theory]
    [InlineData("\"web_search_options\":{}")]
    [InlineData("\"service_tier\":\"priority\"")]
    [InlineData("\"modalities\":[\"audio\"]")]
    [InlineData("\"prompt_cache_retention\":\"12h\"")]
    [InlineData("\"reasoning\":{\"max_tokens\":50}")]
    [InlineData("\"plugins\":[{\"id\":\"private\"}]")]
    [InlineData("\"is_batch\":true")]
    public async Task UnboundedOptionsFailAtAdmissionOnTheOffendingLine(string option)
    {
        Add(1, ProviderType.OpenAI, 1, 2, .5m);
        _input = Row("a") + "\n" + Row("b").Replace("\"messages\":", option + ",\"messages\":");
        var error = await Assert.ThrowsAsync<BatchInputException>(() => Service().AdmitAsync(51, _file.Id));
        Assert.Equal(2, error.Line);
        Assert.DoesNotContain("private", error.Message);
        Assert.Null(_saved);
    }

    [Fact]
    public async Task ImageReservationRequiresAndUsesTheFullFrozenInputWindow()
    {
        var association = Add(1, ProviderType.OpenAI, 2, 4, .5m).ModelProviderTypeAssociation;
        association.InputModalitiesJson = """["text","image"]""";
        _input = Row("photo", 64).Replace("\"hello\"",
            """[{"type":"image_url","image_url":{"url":"https://example.org/photo.jpg"}}]""");
        await Assert.ThrowsAsync<BatchInputException>(() => Service().AdmitAsync(51, _file.Id));
        association.MaxInputTokens = 8192;
        var job = await Service().AdmitAsync(51, _file.Id, checkBudget: (_, amount, _) =>
        {
            Assert.Equal((8192 * 2 + 64 * 4) * .5m / 1_000_000m, amount);
            return Task.CompletedTask;
        });
        Assert.Equal(8192, BatchExecutionRoute.FromJob(job).Pricing.MaximumInputTokens);
    }

    [Fact]
    public async Task GatewayOptInIsPerInstanceEvenForTheSameProviderType()
    {
        Add(1, ProviderType.OpenAI, 1, 1, .5m);
        Add(2, ProviderType.OpenAI, 4, 4, .5m);
        var builder = WebApplication.CreateBuilder();
        builder.Configuration["BatchRouting:Providers:1:Models:0"] = "upstream-1";
        builder.Configuration["BatchRouting:Providers:2:Enabled"] = "true";
        builder.Configuration["BatchRouting:Providers:2:Models:0"] = "upstream-2";
        builder.Services.AddGatewayBatches(builder.Configuration);
        using var services = builder.Services.BuildServiceProvider();
        using var scope = services.CreateScope();
        _options.Providers = scope.ServiceProvider.GetRequiredService<IOptionsSnapshot<BatchRoutingOptions>>().Value.Providers;
        Assert.Equal(2, (await Service().AdmitAsync(51, _file.Id)).ProviderId);
    }

    [Fact]
    public async Task APhotoOnTheLastLineRequiresOneImageCapableRouteForTheWholeFile()
    {
        Add(1, ProviderType.OpenAI, 1, 1, .5m).ModelProviderTypeAssociation.InputModalitiesJson = """["text"]""";
        var vision = Add(2, ProviderType.OpenAI, 4, 4, .5m).ModelProviderTypeAssociation;
        vision.InputModalitiesJson = """["text","image"]""";
        vision.MaxInputTokens = 8192;
        _input += "\n" + Row("photo").Replace("\"hello\"",
            """[{"type":"image_url","image_url":{"url":"https://example.org/photo.jpg"}}]""");
        var job = await Service().AdmitAsync(51, _file.Id);
        Assert.Equal(2, job.ProviderId);
        Assert.Equal(3, job.TotalCount);
    }

    [Fact]
    public async Task BatchRankingCanReverseChatRankingAndPersistsOneCompleteRoute()
    {
        var ordinary = Add(1, ProviderType.DeepInfra, 3, 3, .8m);
        var discounted = Add(2, ProviderType.OpenAI, 4, 4, .5m);
        Assert.Same(ordinary, BalancedRouteScorer.Score(_routes, new ModelRoutePolicy())[0].Mapping);
        var job = await Service().AdmitAsync(51, _file.Id);
        Assert.Same(job, _saved);
        Assert.Equal(discounted.Id, job.MappingId);
        Assert.Equal((51, 7, 2, 21), (job.VirtualKeyId, job.VirtualKeyGroupId, job.ProviderId, job.ProviderKeyCredentialId));
        Assert.Equal(3, job.ProviderAccountGroup);
        Assert.Equal(64, job.AccountFingerprint!.Length);
        Assert.Equal((Alias, "upstream-2", "/v1/chat/completions", "24h"),
            (job.ModelAlias, job.ProviderModel, job.Endpoint, job.CompletionWindow));
        Assert.Equal(BatchJobState.Ready, job.State);
        Assert.NotNull(job.NextActionAt);
        Assert.NotEmpty(job.BillingRequestId);
        Assert.Equal(2, job.TotalCount);
        Assert.Equal(new[] { ("first", 1), ("second", 2) }, _items.Select(i => (i.CustomId, i.LineNumber)));
        Assert.All(_items, i => Assert.Equal(job.Id, i.JobId));
        Assert.Equal(new BatchPricingSnapshot(4, 4, .5m, ModelCostId: 2), BatchExecutionRoute.FromJob(job).Pricing);
        _mappings.Verify(x => x.GetMappingsByModelAliasAsync(Alias), Times.Once);
        _counter.Verify(x => x.EstimateTokenCountAsync(Alias, It.IsAny<List<Message>>(), It.IsAny<IReadOnlyList<Tool>?>()), Times.Exactly(2));
        Assert.Same(ordinary, BalancedRouteScorer.Score(_routes, new ModelRoutePolicy())[0].Mapping);
    }

    [Theory]
    [InlineData(1, 2)]
    [InlineData(10000, 1)]
    public async Task ActualFileMixDrivesCostScore(int prompt, int expectedProvider)
    {
        Add(1, ProviderType.OpenAI, 1, 10, .5m);
        Add(2, ProviderType.OpenAI, 10, 1, .5m);
        _promptTokens = prompt;
        Assert.Equal(expectedProvider, (await Service().AdmitAsync(51, _file.Id)).ProviderId);
    }

    [Fact]
    public async Task LaterRowEliminatesRouteForWholeFileWithoutChangingOtherCandidatesTokenFields()
    {
        Add(1, ProviderType.OpenAI, 1, 1, .5m).ModelProviderTypeAssociation.MaxOutputTokens = 32;
        Add(2, ProviderType.DeepInfra, 10, 10, .8m);
        var job = await Service().AdmitAsync(51, _file.Id);
        Assert.Equal(2, job.ProviderId);
        Assert.Equal(2, job.TotalCount);
        Assert.Equal(128, job.DefaultOutputTokens);
    }

    [Fact]
    public async Task LongerWindowAndCacheRuleSelectOnlyGroq()
    {
        Add(1, ProviderType.OpenAI, 1, 1, .5m);
        var groq = Add(2, ProviderType.Groq, 4, 8, .5m);
        groq.ModelProviderTypeAssociation.ModelCost!.CachedInputCostPerMillionTokens = .1m;
        var job = await Service().AdmitAsync(51, _file.Id, completionWindow: "3d");
        Assert.Equal(2, job.ProviderId);
        Assert.Equal("3d", job.CompletionWindow);
        Assert.Equal(4m, BatchExecutionRoute.FromJob(job).Pricing.CachedInputPerMillion);
    }

    [Fact]
    public async Task AuthorizationUsesFileAliasBeforeRouteDiscoveryAndChecksGroupAgainAtCommit()
    {
        _key.AllowedModels = "upstream-*";
        var denied = await Assert.ThrowsAsync<BatchRoutingException>(() => Service().AdmitAsync(51, _file.Id));
        Assert.Equal(403, denied.StatusCode);
        _mappings.VerifyNoOtherCalls();
        _key.AllowedModels = "SHARED-*";
        Add(1, ProviderType.OpenAI, 1, 1, .5m);
        _keys.SetupSequence(x => x.GetVirtualKeyInfoForValidationAsync(51, default))
            .ReturnsAsync(_key).ReturnsAsync(new VirtualKey { Id = 51, VirtualKeyGroupId = 99 });
        var changed = await Assert.ThrowsAsync<BatchRoutingException>(() => Service().AdmitAsync(51, _file.Id));
        Assert.Equal(409, changed.StatusCode);
        Assert.Null(_saved);
    }

    [Theory]
    [InlineData("no-opt-in")]
    [InlineData("wrong-model")]
    [InlineData("disabled-instance")]
    [InlineData("disabled-provider")]
    [InlineData("disabled-mapping")]
    [InlineData("disabled-association")]
    [InlineData("not-chat")]
    [InlineData("no-key")]
    [InlineData("no-price")]
    [InlineData("expired-price")]
    [InlineData("zero-price")]
    [InlineData("zero-multiplier")]
    [InlineData("full-multiplier")]
    [InlineData("negative-multiplier")]
    [InlineData("discount-disabled")]
    [InlineData("tiered")]
    [InlineData("window")]
    public async Task IneligibleRouteNeverAdmitsOrFallsBackToChat(string reason)
    {
        var mapping = Add(1, ProviderType.OpenAI, 1, 1, .5m);
        var association = mapping.ModelProviderTypeAssociation;
        var price = association.ModelCost!;
        switch (reason)
        {
            case "no-opt-in": _options.Providers.Clear(); break;
            case "wrong-model": _options.Providers[1].Models = ["different"]; break;
            case "disabled-instance": _options.Providers[1].Enabled = false; break;
            case "disabled-provider": mapping.Provider.IsEnabled = false; break;
            case "disabled-mapping": mapping.IsEnabled = false; break;
            case "disabled-association": association.IsEnabled = false; break;
            case "not-chat": association.Model.SupportsChat = false; break;
            case "no-key": mapping.Provider.ProviderKeyCredentials.Clear(); break;
            case "no-price": association.ModelCost = null; break;
            case "expired-price": price.ExpiryDate = DateTime.UtcNow.AddDays(-1); break;
            case "zero-price": price.OutputCostPerMillionTokens = 0; break;
            case "zero-multiplier": price.BatchProcessingMultiplier = 0; break;
            case "full-multiplier": price.BatchProcessingMultiplier = 1; break;
            case "negative-multiplier": price.BatchProcessingMultiplier = -.5m; break;
            case "discount-disabled": price.SupportsBatchProcessing = false; break;
            case "tiered": price.PricingModel = PricingModel.TieredTokens; break;
        }
        var error = await Assert.ThrowsAsync<BatchRoutingException>(() =>
            Service().AdmitAsync(51, _file.Id, completionWindow: reason == "window" ? "8d" : "24h"));
        Assert.Contains("No eligible batch route", error.Message);
        Assert.Null(_saved);
    }

    [Fact]
    public async Task RestartUsesFrozenPricesAliasAndTokenLimitsAfterConfigurationChanges()
    {
        var mapping = Add(7, ProviderType.OpenAI, 3, 9, .5m);
        var price = mapping.ModelProviderTypeAssociation.ModelCost!;
        price.CachedInputCostPerMillionTokens = .25m;
        mapping.Provider.TrustProviderReportedCosts = true;
        mapping.Provider.ProviderCostMarkupMultiplier = 1.2m;
        var job = await Service().AdmitAsync(51, _file.Id);
        _routes.Clear();
        _options.Providers.Clear();
        mapping.ProviderModelId = "replacement";
        price.InputCostPerMillionTokens = 999;
        price.BatchProcessingMultiplier = .9m;
        mapping.Provider.ProviderCostMarkupMultiplier = 2;
        _billing.MaximumOutputTokensCap = 1;
        _billing.DefaultMaximumOutputTokens = 1;

        var lease = new BatchLease(job.Id, Guid.NewGuid());
        _store.Setup(x => x.GetLeasedFileAsync(lease, _file.Id, default)).ReturnsAsync(_file);
        var seen = new List<int>();
        using var rewritten = new MemoryStream();
        var prepared = await Service().RewriteForWorkerAsync(job, lease, rewritten, (row, prices, _) =>
        {
            Assert.Equal(new BatchPricingSnapshot(3, 9, .5m, .25m, null, true, 1.2m, 7), prices);
            seen.Add(row.MaximumOutputTokens);
            return ValueTask.CompletedTask;
        });
        Assert.Equal(new[] { 128, 64 }, seen);
        var submission = prepared.Submission("upstream-file");
        Assert.Equal("upstream-7", submission.Model);
        Assert.Equal(rewritten.Length, submission.Bytes);
        Assert.Equal(2, submission.RequestCount);
        foreach (var line in Encoding.UTF8.GetString(rewritten.ToArray()).Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            using var doc = JsonDocument.Parse(line);
            Assert.Equal("upstream-7", doc.RootElement.GetProperty("body").GetProperty("model").GetString());
        }
        _mappings.Verify(x => x.GetMappingsByModelAliasAsync(Alias), Times.Once);
    }
}
