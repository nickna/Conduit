using System.Text.Json;

using ConduitLLM.Configuration;
using ConduitLLM.Configuration.DTOs.VirtualKey;
using ConduitLLM.Configuration.Entities;
using ConduitLLM.Configuration.Utilities;
using ConduitLLM.Tests.Helpers;

using Microsoft.EntityFrameworkCore;

namespace ConduitLLM.Tests.Admin.Services;

public sealed partial class AdminConditionalMutationTests
{
    [Fact]
    [Trait("Component", "ModelRateLimits")]
    public async Task GenerateVirtualKey_MixedCaseExactAndPrefix_StoresDistinctRulesWithOriginalSpelling()
    {
        await using var fixture = await Fixture.CreateAsync("key-patch");
        await SeedAliasAsync(fixture);
        var created = await fixture.KeyService.GenerateVirtualKeyAsync(new CreateVirtualKeyRequestDto
        {
            KeyName = "limited",
            VirtualKeyGroupId = 1,
            ModelRateLimits = new()
            {
                ["KnOwn"] = new() { Rpm = 5 },
                ["KNOWN*"] = new() { Tpm = 900 }
            }
        });

        var limits = created.KeyInfo.ModelRateLimits!;
        Assert.Equal(2, limits.Count);
        Assert.Equal(5, limits["KnOwn"].Rpm);
        Assert.Equal(900, limits["KNOWN*"].Tpm);
    }

    [Theory]
    [Trait("Component", "ModelRateLimits")]
    [InlineData(false)]
    [InlineData(true)]
    public async Task KeyPatch_MixedCaseNames_MergesAndDeletesOriginalRules(bool guarded)
    {
        await using var fixture = await Fixture.CreateAsync("key-patch");
        await SeedAliasAsync(fixture);
        var condition = guarded ? new ResourcePrecondition(["*"]) : null;
        async Task<VirtualKeyDto> PatchAsync(string json) =>
            (await fixture.KeyService.PatchVirtualKeyAsync(1, Parse<UpdateVirtualKeyRequestDto>(json), condition, default))!.Current;

        await PatchAsync("""{"modelRateLimits":{"KnOwN":{"rpm":2,"tpm":900},"KN*":{"rpm":10}}}""");
        var changed = await PatchAsync("""{"modelRateLimits":{"known":{"rpm":7},"kn*":{"tpm":80}}}""");
        Assert.Equal(2, changed.ModelRateLimits!.Count);
        Assert.Equal(7, changed.ModelRateLimits["KnOwN"].Rpm);
        Assert.Equal(900, changed.ModelRateLimits["KnOwN"].Tpm);
        Assert.Equal(10, changed.ModelRateLimits["KN*"].Rpm);
        Assert.Equal(80, changed.ModelRateLimits["KN*"].Tpm);

        var removed = await PatchAsync("""{"modelRateLimits":{"KNOWN":{"rpm":null},"Kn*":null}}""");
        var retained = Assert.Single(removed.ModelRateLimits!);
        Assert.Equal("KnOwN", retained.Key);
        Assert.Null(retained.Value.Rpm);
        Assert.Equal(900, retained.Value.Tpm);
        Assert.Null((await PatchAsync("""{"modelRateLimits":{"kNown":null}}""")).ModelRateLimits);
    }

    [Theory]
    [Trait("Component", "ModelRateLimits")]
    [InlineData("""{"known":{"rpm":1},"KNOWN":{"tpm":7}}""")]
    [InlineData("""{"kN*":{"rpm":1},"KN*":{"rpm":2}}""")]
    [InlineData("""{" known":{"rpm":1}}""")]
    [InlineData("""{"known\u0000":{"rpm":1}}""")]
    [InlineData("""{"unknown*":{"rpm":1}}""")]
    public async Task KeyWrites_InvalidOrDuplicatePatterns_RejectBeforeSaving(string rules)
    {
        await using var fixture = await Fixture.CreateAsync("key-patch");
        await SeedAliasAsync(fixture);
        var version = await fixture.ReadTagAsync();
        fixture.KeyPatch = $$"""{"modelRateLimits":{{rules}}}""";
        var request = Parse<UpdateVirtualKeyRequestDto>(fixture.KeyPatch).Value;

        await Assert.ThrowsAsync<ArgumentException>(() => fixture.KeyService.GenerateVirtualKeyAsync(
            new CreateVirtualKeyRequestDto { KeyName = "invalid", VirtualKeyGroupId = 1, ModelRateLimits = request.ModelRateLimits }));
        await Assert.ThrowsAsync<ArgumentException>(() => fixture.KeyService.UpdateVirtualKeyAsync(1, request));
        await Assert.ThrowsAsync<ArgumentException>(() => fixture.InvokeAsync("*"));
        Assert.Equal(version, await fixture.ReadTagAsync());
        await using var db = fixture.Database.CreateContext();
        Assert.Null((await db.VirtualKeys.SingleAsync()).ModelRateLimits);
    }

    [Fact]
    [Trait("Component", "ModelRateLimits")]
    public async Task KeyPatch_LegacyCollision_RequiresExactSpellingForRepair()
    {
        await using var fixture = await Fixture.CreateAsync("key-patch");
        await SeedAliasAsync(fixture, """{"Known":{"rpm":3},"known":{"rpm":9}}""");
        using var host = fixture.CreateHost();
        using var get = await host.Client.GetAsync("/v1/admin/virtual-keys/1");
        using var document = JsonDocument.Parse(await get.Content.ReadAsStringAsync());
        var limits = document.RootElement.GetProperty("modelRateLimits");
        Assert.Equal(3, limits.GetProperty("Known").GetProperty("rpm").GetInt32());
        Assert.Equal(9, limits.GetProperty("known").GetProperty("rpm").GetInt32());

        fixture.KeyPatch = """{"modelRateLimits":{"KNOWN":null}}""";
        await Assert.ThrowsAsync<ArgumentException>(() => fixture.InvokeAsync("*"));
        fixture.KeyPatch = """{"modelRateLimits":{"Known":{"rpm":5}}}""";
        await Assert.ThrowsAsync<ArgumentException>(() => fixture.InvokeAsync("*"));

        fixture.KeyPatch = """{"modelRateLimits":{"Known":{"tpm":700},"known":null}}""";
        using var request = fixture.CreateHttpRequest(get.Headers.ETag!.Tag);
        using var response = await host.Client.SendAsync(request);
        response.EnsureSuccessStatusCode();
        var repaired = await fixture.KeyService.GetVirtualKeyInfoAsync(1);
        var remaining = Assert.Single(repaired!.ModelRateLimits!);
        Assert.Equal("Known", remaining.Key);
        Assert.Equal(3, remaining.Value.Rpm);
        Assert.Equal(700, remaining.Value.Tpm);
    }

    private static Task SeedAliasAsync(Fixture fixture, string? limits = null) =>
        fixture.Database.SeedAsync(async db =>
        {
            var provider = new Provider { ProviderName = "test", ProviderType = ProviderType.OpenAI };
            var model = ModelTestHelper.CreateCompleteTestModel("known");
            db.ModelProviderMappings.Add(new ModelProviderMapping
            {
                ModelAlias = "known", ProviderModelId = "known", Provider = provider,
                ModelProviderTypeAssociation = new ModelProviderTypeAssociation
                { Model = model, Identifier = "known", Provider = ProviderType.OpenAI }
            });
            if (limits is not null)
                (await db.VirtualKeys.SingleAsync()).ModelRateLimits = limits;
            await db.SaveChangesAsync();
        });
}
