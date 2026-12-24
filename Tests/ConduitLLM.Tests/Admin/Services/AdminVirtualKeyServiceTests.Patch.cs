using System.Text.Json;

using ConduitLLM.Admin.Endpoints;
using ConduitLLM.Admin.Serialization;
using ConduitLLM.Configuration.DTOs.VirtualKey;
using ConduitLLM.Configuration.Entities;
using ConduitLLM.Configuration.Utilities;
using ConduitLLM.Core.Events;

using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

using Moq;

namespace ConduitLLM.Tests.Admin.Services;

public partial class AdminVirtualKeyServiceTests
{
    [Fact]
    public async Task PatchVirtualKey_ExplicitModelSelectionAndRepair_EnforcesSavedAliases()
    {
        var condition = await ArrangePatchTargetAsync(conditional: true);

        async Task<VirtualKey> PatchAndReadAsync(string json)
        {
            var result = await _service.PatchVirtualKeyAsync(1, ParsePatch(json), condition, CancellationToken.None);
            Assert.NotNull(result);
            await using var db = _database.CreateContext();
            return Assert.IsType<VirtualKey>(await db.VirtualKeys.FindAsync(1));
        }

        var legacy = await PatchAndReadAsync("""{"allowedModels":["*"]}""");
        Assert.False(VirtualKeyUtilities.IsModelAllowed("reports", legacy.AllowedModels!));

        var selected = await PatchAndReadAsync("""{"allowedModels":["reports"]}""");
        Assert.True(VirtualKeyUtilities.IsModelAllowed("reports", selected.AllowedModels!));
        Assert.False(VirtualKeyUtilities.IsModelAllowed("unlisted", selected.AllowedModels!));

        var unrestricted = await PatchAndReadAsync("""{"allowedModels":null}""");
        Assert.Null(unrestricted.AllowedModels);
        Assert.Equal("3,7", unrestricted.AllowedFunctionConfigurationIds);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task UpdateKey_MetadataOnly_AuditsFieldWithoutKeysOrValues(bool conditional)
    {
        var condition = await ArrangePatchTargetAsync(conditional);
        var logger = new Mock<ILogger<VirtualKeysEndpoints>>();
        var context = new DefaultHttpContext();
        var accessor = Mock.Of<IHttpContextAccessor>(a => a.HttpContext == context);
        var endpoint = new VirtualKeysEndpoints(_service, accessor, logger.Object);
        var patch = ParsePatch("""{"metadata":{"privateField":"after-secret"}}""");

        var result = await endpoint.UpdateKey(1, patch, condition);

        var current = Assert.IsType<VirtualKeyDto>(Assert.IsAssignableFrom<IValueHttpResult>(result).Value);
        Assert.Equal("after-secret", current.Metadata!["privateField"].GetString());
        var audit = Assert.Single(logger.Invocations, call => call.Method.Name == nameof(ILogger.Log))
            .Arguments[2]!.ToString()!;
        Assert.Contains("Updated VirtualKey 1", audit);
        Assert.Contains(nameof(VirtualKey.Metadata), audit);
        Assert.Contains("[REDACTED]", audit);
        Assert.DoesNotContain("No changes detected", audit);
        Assert.DoesNotContain("privateField", audit);
        Assert.DoesNotContain("before-secret", audit);
        Assert.DoesNotContain("after-secret", audit);
        VerifyPatchNotification([nameof(VirtualKey.Metadata)]);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PatchVirtualKey_CanonicalNoOp_LeavesVersionAndCachesUntouched(bool conditional)
    {
        var condition = await ArrangePatchTargetAsync(conditional);
        var patch = ParsePatch("""{"keyName":"reports","functionConfigurationIds":[7,3,7],"metadata":{"privateField":"before-secret"}}""");

        var result = await _service.PatchVirtualKeyAsync(1, patch, condition, CancellationToken.None);

        Assert.NotNull(result);
        Assert.Empty(result.ChangedProperties);
        Assert.Equal(result.Before.ResourceETag, result.Current.ResourceETag);
        _mockVirtualKeyRepository.Verify(repo => repo.UpdateAsync(
            It.IsAny<VirtualKey>(), It.IsAny<CancellationToken>()), Times.Never);
        VerifyNoPatchNotification();
    }

    [Fact]
    public async Task PatchVirtualKey_RepositoryRejectedWrite_DoesNotReportOrPublishChanges()
    {
        await ArrangePatchTargetAsync(conditional: false);
        _mockVirtualKeyRepository.Setup(repo => repo.UpdateAsync(
            It.IsAny<VirtualKey>(), It.IsAny<CancellationToken>())).ReturnsAsync(false);

        var result = await _service.PatchVirtualKeyAsync(1, ParsePatch("""{"rateLimitRpm":20}"""),
            null, CancellationToken.None);

        Assert.Null(result);
        VerifyNoPatchNotification();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PatchVirtualKey_ReportsOnlyPersistedChangesAndPublishesTheSameFields(bool conditional)
    {
        var condition = await ArrangePatchTargetAsync(conditional);
        var patch = ParsePatch("""{"keyName":"reports","functionConfigurationIds":[9,5,9],"rateLimitRpm":20}""");

        var result = await _service.PatchVirtualKeyAsync(1, patch, condition, CancellationToken.None);

        Assert.NotNull(result);
        Assert.Equal(new[] { 3, 7 }, result.Before.FunctionConfigurationIds);
        Assert.Equal(new[] { 5, 9 }, result.Current.FunctionConfigurationIds);
        Assert.Null(result.Before.RateLimitRpm);
        Assert.Equal(20, result.Current.RateLimitRpm);
        Assert.Equal(new[] { nameof(VirtualKey.AllowedFunctionConfigurationIds), nameof(VirtualKey.RateLimitRpm) },
            result.ChangedProperties.Order());
        VerifyPatchNotification(result.ChangedProperties);
        _mockVirtualKeyRepository.Verify(repo => repo.UpdateAsync(
            It.IsAny<VirtualKey>(), It.IsAny<CancellationToken>()), conditional ? Times.Never() : Times.Once());
    }

    private static MergePatch<UpdateVirtualKeyRequestDto> ParsePatch(string json)
    {
        using var document = JsonDocument.Parse(json);
        return MergePatch<UpdateVirtualKeyRequestDto>.Parse(document.RootElement, AdminJsonOptions.Create());
    }

    private async Task<ResourcePrecondition?> ArrangePatchTargetAsync(bool conditional)
    {
        var key = new VirtualKey
        {
            Id = 1, VirtualKeyGroupId = 2, KeyName = "reports", KeyHash = "reports-hash",
            AllowedFunctionConfigurationIds = "3,7", Metadata = """{"privateField": "before-secret"}"""
        };
        if (conditional)
        {
            await using var db = _database.CreateContext();
            db.VirtualKeyGroups.Add(new VirtualKeyGroup { Id = 2, GroupName = "finance" });
            db.VirtualKeys.Add(key);
            await db.SaveChangesAsync();
            return new ResourcePrecondition(["*"]);
        }

        _mockVirtualKeyRepository.Setup(repo => repo.GetByIdAsync(1, It.IsAny<CancellationToken>()))
            .ReturnsAsync(key);
        _mockVirtualKeyRepository.Setup(repo => repo.UpdateAsync(key, It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);
        return null;
    }

    private void VerifyPatchNotification(IReadOnlyList<string> fields)
    {
        _mockPublishEndpoint.Verify(bus => bus.PublishAsync(
            It.Is<VirtualKeyUpdated>(message => message.KeyId == 1 && message.KeyHash == "reports-hash" &&
                message.ChangedProperties.SequenceEqual(fields)), It.IsAny<CancellationToken>()), Times.Once);
        _mockCache.Verify(cache => cache.InvalidateVirtualKeyAsync("reports-hash"), Times.Once);
    }

    private void VerifyNoPatchNotification()
    {
        _mockPublishEndpoint.Verify(bus => bus.PublishAsync(
            It.IsAny<VirtualKeyUpdated>(), It.IsAny<CancellationToken>()), Times.Never);
        _mockCache.Verify(cache => cache.InvalidateVirtualKeyAsync(It.IsAny<string>()), Times.Never);
    }
}
