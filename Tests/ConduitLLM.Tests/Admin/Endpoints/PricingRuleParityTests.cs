using System.Net.Http.Json;
using System.Text.Json;

using ConduitLLM.Admin.Endpoints;
using ConduitLLM.Admin.Serialization;
using ConduitLLM.Configuration;
using ConduitLLM.Configuration.Entities;
using ConduitLLM.Configuration.Interfaces;
using ConduitLLM.Core.Interfaces;
using ConduitLLM.Core.Models;
using ConduitLLM.Core.Models.Pricing;
using ConduitLLM.Core.Serialization;
using ConduitLLM.Core.Services;

using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace ConduitLLM.Tests.Admin.Endpoints;

public sealed class PricingRuleParityTests
{
    private const string Root = "/v1/admin/pricing-tools";

    private static AdminEndpointTestHost Start() => AdminEndpointTestHost.Create(services =>
    {
        services.ConfigureHttpJsonOptions(options => AdminJsonOptions.Configure(options.SerializerOptions));
        services.AddHttpContextAccessor();
        services.AddSingleton(Mock.Of<IPricingAuditService>());
        services.AddScoped<IPricingRulesEvaluator, PricingRulesEvaluator>();
        services.AddScoped<IPricingRulesValidator, PricingRulesValidator>();
        services.AddScoped<PricingEndpoints>();
    }, routes => PricingEndpoints.MapPricingEndpoints(routes));

    [Fact]
    public async Task AdvertisedTypesHaveMatchingTemplatesAndOnlyEqualityIsAdvertisedAsync()
    {
        using var host = Start();
        var types = await AdminPaginationAssertions.ReadPageAsync(host.Client, Root + "/types?pageSize=10", 1, 10, 3, 1);
        var names = types.EnumerateArray().Select(type => type.GetProperty("type").GetString()).ToArray();
        Assert.Equal(new[] { "per_unit", "per_second", "per_step" }, names);
        foreach (var name in names)
        {
            var template = await host.Client.GetFromJsonAsync($"{Root}/template?pricingType={name}",
                CorePricingJsonContext.Default.PricingRulesConfig);
            Assert.Equal(name, template.PricingType);
            Assert.True(new PricingRulesValidator(NullLogger<PricingRulesValidator>.Instance).Validate(template).IsValid);
        }

        var operators = await AdminPaginationAssertions.ReadPageAsync(host.Client, Root + "/operators?pageSize=10", 1, 10, 1, 1);
        Assert.Equal("eq", Assert.Single(operators.EnumerateArray()).GetProperty("operator").GetString());
    }

    public static TheoryData<string, string, decimal, decimal, string> TemplateCases => new()
    {
        { "per_unit", """{"imageCount":2,"imageQuality":"hd"}""", 2m, 0.08m, "HD quality" },
        { "per_unit", """{"imageCount":1,"imageQuality":"hd","parameters":{"quality":"standard"}}""", 1m, 0.05m, "Standard quality" },
        { "per_unit", """{"imageCount":1,"imageQuality":"unknown"}""", 1m, 0.05m, null },
        { "per_second", """{"videoDurationSeconds":4,"videoResolution":"1920x1080","parameters":{"with_audio":true}}""", 4m, 0.15m, "1080p video with audio" },
        { "per_second", """{"videoDurationSeconds":2,"videoResolution":"1920x1080"}""", 2m, 0.06m, "1080p video without audio" },
        { "per_second", """{"videoDurationSeconds":3,"videoResolution":"1280x720"}""", 3m, 0.025m, "720p video" },
        { "per_second", """{"videoDurationSeconds":8,"videoResolution":"480p"}""", 8m, 0.015m, "480p video" },
        { "per_step", """{"parameters":{"inference_steps":50}}""", 50m, 0.00015m, "50 inference steps" },
        { "per_step", """{"parameters":{"inference_steps":51}}""", 51m, 0.00013m, "Standard quality" }
    };

    [Theory]
    [MemberData(nameof(TemplateCases))]
    public async Task AdminSimulationAndBillingAgreeOnRuleAndChargeAsync(
        string type, string inputs, decimal quantity, decimal rate, string rule)
    {
        using var host = Start();
        var template = await host.Client.GetStringAsync($"{Root}/template?pricingType={type}");
        var options = AdminJsonOptions.Create();
        var request = JsonSerializer.Deserialize<PricingSimulationRequest>(inputs, options);
        request.PricingConfiguration = JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(template, options);
        using var response = await host.Client.PostAsJsonAsync(Root + "/simulate", request, options);
        response.EnsureSuccessStatusCode();
        var preview = await response.Content.ReadFromJsonAsync<PricingSimulationResponse>(options);
        Assert.Equal(rule, preview.MatchedRule?.Description);
        Assert.Equal(rule is null, preview.UsedDefaultRate);
        Assert.Equal(rate, preview.AppliedRate);
        Assert.Equal(quantity, preview.Quantity);
        Assert.Equal(rate * quantity, preview.CalculatedCost);

        // Per-step previews use the same JSON field as a provider's image usage.
        var usage = type == "per_step"
            ? PricingRuleInputs.ForImage(new ImageGenerationRequest { Prompt = "test" }, 1,
                JsonSerializer.SerializeToElement(request.Parameters, options).Deserialize(CoreHttpJsonContext.Default.Usage))
            : new Usage
            {
                ImageCount = request.ImageCount, ImageQuality = request.ImageQuality,
                VideoDurationSeconds = request.VideoDurationSeconds, VideoResolution = request.VideoResolution,
                PricingParameters = request.Parameters
            };
        var models = new Mock<IModelCostService>();
        models.Setup(m => m.GetCostByIdAsync(9, It.IsAny<CancellationToken>())).ReturnsAsync(new ModelCost
        {
            Id = 9, PricingModel = PricingModel.RulesBased, PricingConfiguration = template
        });
        var evaluator = new PricingRulesEvaluator(NullLogger<PricingRulesEvaluator>.Instance);
        var calculator = new CostCalculationService(models.Object, NullLogger<CostCalculationService>.Instance, evaluator);
        Assert.Equal(preview.CalculatedCost, await calculator.CalculateCostByIdAsync(9, usage.CopyForBilling()));
        Assert.Equal(rule, evaluator.Evaluate(PricingRuleTemplates.Create(type), usage.CopyForBilling()).MatchedRule?.Description);
    }

    [Fact]
    public void VideoWorkerUsesDeliveredDimensionsAndDurationWithTheOriginalOptions()
    {
        using var options = JsonDocument.Parse("""{"with_audio":true,"guidance_scale":5,"unrelated":"ignored"}""");
        var request = new VideoGenerationRequest
        {
            Prompt = "test", Model = "video", Size = "1280x720", Duration = 5,
            ExtensionData = options.RootElement.EnumerateObject().ToDictionary(p => p.Name, p => p.Value)
        };
        var estimate = PricingRuleInputs.ForVideo(request, request.Duration, request.Size);
        var actual = PricingRuleInputs.ForVideo(request, 6, "1920x1080");
        var evaluator = new PricingRulesEvaluator(NullLogger<PricingRulesEvaluator>.Instance);
        var template = PricingRuleTemplates.Create("per_second");

        Assert.Equal(0.125m, evaluator.Evaluate(template, estimate).Cost);
        Assert.Equal(0.90m, evaluator.Evaluate(template, actual).Cost);
        Assert.DoesNotContain("unrelated", actual.PricingParameters.Keys);
        Assert.DoesNotContain("guidance_scale", actual.PricingParameters.Keys);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void NonPositiveProviderStepsAreAbsentFromImageBilling(int steps)
    {
        var reported = new Usage { InferenceSteps = steps };
        var usage = PricingRuleInputs.ForImage(new ImageGenerationRequest { Prompt = "test" }, 1, reported);

        Assert.Null(usage.InferenceSteps);
        Assert.DoesNotContain("inference_steps", usage.PricingParameters.Keys);
        Assert.Equal(steps, reported.InferenceSteps);
    }

    [Fact]
    public void ImageEstimateAndDeliveredUsageUseTheSameAliasesWithDistinctQuantities()
    {
        var request = new ImageGenerationRequest { Prompt = "test", Quality = "HD", Size = "1024x1024", N = 3, Style = "vivid" };
        var reported = new Usage { PricingParameters = new() { ["style"] = "natural" } };
        var estimate = PricingRuleInputs.ForImage(request, request.N);
        var actual = PricingRuleInputs.ForImage(request, 2, reported);
        Assert.Equal(3, estimate.PricingParameters["count"]);
        Assert.Equal(2, actual.PricingParameters["count"]);
        Assert.Equal("vivid", estimate.PricingParameters["style"]);
        Assert.Equal("natural", actual.PricingParameters["style"]);
        Assert.Single(reported.PricingParameters);
        foreach (var usage in new[] { estimate, actual })
        {
            Assert.Equal("HD", usage.PricingParameters["quality"]);
            Assert.Equal("HD", usage.PricingParameters["image_quality"]);
            Assert.Equal("1024x1024", usage.PricingParameters["resolution"]);
            Assert.Equal("1024x1024", usage.PricingParameters["image_resolution"]);
        }
    }
}
