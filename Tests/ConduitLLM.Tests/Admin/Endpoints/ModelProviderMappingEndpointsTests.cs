using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;

using ConduitLLM.Admin.DTOs;
using ConduitLLM.Admin.Endpoints;
using ConduitLLM.Admin.Serialization;
using ConduitLLM.Configuration;
using ConduitLLM.Configuration.DTOs;
using ConduitLLM.Configuration.Entities;
using ConduitLLM.Configuration.Interfaces;
using ConduitLLM.Configuration.Messaging;
using ConduitLLM.Core.Events;
using ConduitLLM.Configuration.Repositories;
using ConduitLLM.Tests.Helpers;
using ConduitLLM.Tests.TestInfrastructure;

using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

using Moq;

namespace ConduitLLM.Tests.Admin.Endpoints;

public sealed class ModelProviderMappingEndpointsTests
{
    [Theory]
    [InlineData("/v1/admin/model-provider-mappings")]
    [InlineData("/v1/admin/models/1/provider-mappings")]
    public async Task MappingRoutes_RejectAnonymousAccess(string path)
    {
        var (host, _, _) = CreateHost();
        using (host)
        {
            host.Client.DefaultRequestHeaders.Add("X-Test-Anonymous", "true");
            using var response = await host.Client.GetAsync(path);
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        }
    }

    [Fact]
    public async Task AuthenticatedPostPutGet_RoundTripsThroughRealRepositories()
    {
        var (host, database, seed) = CreateHost();
        using (host)
        {
            var create = CreateRequest(
                "shared-alias",
                seed.OpenAiProviderId,
                ModelMappingSeed.OpenAiModelId,
                seed.OpenAiAssociationId,
                priority: 21,
                weight: 1.1m,
                providerOptions: """{"temperature":0.2}""");

            var post = await host.Client.PostAsJsonAsync("/v1/admin/model-provider-mappings", create);

            Assert.Equal(HttpStatusCode.Created, post.StatusCode);
            var created = Assert.IsType<ModelProviderMappingDto>(
                await post.Content.ReadFromJsonAsync<ModelProviderMappingDto>());
            Assert.Equal($"/v1/admin/model-provider-mappings/{created.Id}", post.Headers.Location?.OriginalString);
            Assert.Equal(create.ModelAlias, created.ModelAlias);
            Assert.Equal(create.ProviderId, created.ProviderId);
            Assert.Equal(create.ModelProviderTypeAssociationId, created.ModelProviderTypeAssociationId);
            Assert.Equal(create.Weight, created.Weight);
            Assert.Equal(create.ProviderOptions!.Keys, created.ProviderOptions!.Keys);
            Assert.Equal(0.2, created.ProviderOptions["temperature"].GetDouble());

            var update = new UpdateModelProviderMappingDto
            {
                ModelAlias = "shared-alias-updated",
                ProviderId = seed.GroqProviderId,
                ProviderModelId = ModelMappingSeed.GroqModelId,
                ModelProviderTypeAssociationId = seed.GroqAssociationId,
                Priority = 3,
                Weight = 1.8m,
                IsEnabled = false,
                ProviderOptions = null
            };
            var patch = await PatchAsMergePatchAsync(
                host.Client,
                $"/v1/admin/model-provider-mappings/{created.Id}", update);

            Assert.Equal(HttpStatusCode.OK, patch.StatusCode);

            var get = await host.Client.GetAsync($"/v1/admin/model-provider-mappings/{created.Id}");
            Assert.Equal(HttpStatusCode.OK, get.StatusCode);
            var response = Assert.IsType<ModelProviderMappingDto>(
                await get.Content.ReadFromJsonAsync<ModelProviderMappingDto>());
            Assert.Equal(update.ModelAlias, response.ModelAlias);
            Assert.Equal(update.ProviderId, response.ProviderId);
            Assert.Equal(update.ProviderModelId, response.ProviderModelId);
            Assert.Equal(update.ModelProviderTypeAssociationId, response.ModelProviderTypeAssociationId);
            Assert.Equal(update.Priority, response.Priority);
            Assert.Equal(update.Weight, response.Weight);
            Assert.Equal(update.IsEnabled, response.IsEnabled);
            Assert.Null(response.ProviderOptions);

            await using var verification = database.CreateContext();
            var persisted = await verification.ModelProviderMappings.AsNoTracking().SingleAsync();
            Assert.Equal(update.ModelAlias, persisted.ModelAlias);
            Assert.Equal(update.ProviderId, persisted.ProviderId);
            Assert.Equal(update.ModelProviderTypeAssociationId, persisted.ModelProviderTypeAssociationId);
            Assert.Equal(update.Weight, persisted.RoutingWeight);
            Assert.Null(persisted.ProviderOptions);
            Assert.Equal(3, await verification.Providers.CountAsync());
            Assert.Equal(4, await verification.ModelProviderTypeAssociations.CountAsync());
        }
    }

    [Fact]
    public async Task Post_DuplicateAliasProviderConflicts_ButSameAliasDifferentProviderSucceeds()
    {
        var (host, database, seed) = CreateHost();
        using (host)
        {
            var first = await host.Client.PostAsJsonAsync(
                "/v1/admin/model-provider-mappings",
                CreateRequest(
                    "Shared-Alias",
                    seed.OpenAiProviderId,
                    ModelMappingSeed.OpenAiModelId,
                    seed.OpenAiAssociationId));
            Assert.Equal(HttpStatusCode.Created, first.StatusCode);

            var duplicate = await host.Client.PostAsJsonAsync(
                "/v1/admin/model-provider-mappings",
                CreateRequest(
                    "shared-alias",
                    seed.OpenAiProviderId,
                    ModelMappingSeed.OpenAiModelId,
                    seed.OpenAiAssociationId));
            Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);

            var secondProvider = await host.Client.PostAsJsonAsync(
                "/v1/admin/model-provider-mappings",
                CreateRequest(
                    "shared-alias",
                    seed.GroqProviderId,
                    ModelMappingSeed.GroqModelId,
                    seed.GroqAssociationId));
            Assert.Equal(HttpStatusCode.Created, secondProvider.StatusCode);

            await using var verification = database.CreateContext();
            var mappings = await verification.ModelProviderMappings.AsNoTracking().ToListAsync();
            Assert.Equal(2, mappings.Count);
            Assert.Equal(
                [seed.OpenAiProviderId, seed.GroqProviderId],
                mappings.OrderBy(mapping => mapping.Id).Select(mapping => mapping.ProviderId));
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Patch_DuplicateAliasProviderConflict_DoesNotMutateEitherMapping(bool scoped)
    {
        var (host, database, seed) = CreateHost();
        using (host)
        {
            var firstResponse = await host.Client.PostAsJsonAsync(
                "/v1/admin/model-provider-mappings",
                CreateRequest(
                    "first",
                    seed.OpenAiProviderId,
                    ModelMappingSeed.OpenAiModelId,
                    seed.OpenAiAssociationId));
            var first = Assert.IsType<ModelProviderMappingDto>(
                await firstResponse.Content.ReadFromJsonAsync<ModelProviderMappingDto>());
            var secondResponse = await host.Client.PostAsJsonAsync(
                "/v1/admin/model-provider-mappings",
                CreateRequest(
                    "target",
                    seed.GroqProviderId,
                    ModelMappingSeed.GroqModelId,
                    seed.GroqAssociationId));
            Assert.Equal(HttpStatusCode.Created, secondResponse.StatusCode);

            var response = await PatchAsMergePatchAsync(
                host.Client,
                scoped ? $"/v1/admin/models/{seed.ModelId}/provider-mappings/{first.Id}"
                    : $"/v1/admin/model-provider-mappings/{first.Id}",
                new UpdateModelProviderMappingDto
                {
                    ModelAlias = "TARGET",
                    ProviderId = seed.GroqProviderId,
                    ProviderModelId = ModelMappingSeed.GroqModelId,
                    ModelProviderTypeAssociationId = seed.GroqAssociationId,
                    Priority = 1,
                    Weight = 1.5m,
                    IsEnabled = false
                });

            Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
            await using var verification = database.CreateContext();
            var mappings = await verification.ModelProviderMappings.AsNoTracking()
                .OrderBy(mapping => mapping.Id).ToListAsync();
            Assert.Equal(["first", "target"], mappings.Select(mapping => mapping.ModelAlias));
            Assert.All(mappings, mapping => Assert.True(mapping.IsEnabled));
        }
    }

    [Theory]
    [InlineData("{ invalid", null)]
    [InlineData("[]", null)]
    [InlineData("""{"MODEL":"override"}""", "reserved key")]
    public async Task Post_InvalidProviderOptions_ReturnsBadRequestWithoutMutation(
        string providerOptions,
        string expectedError)
    {
        var (host, database, seed) = CreateHost();
        using (host)
        {
            var body = $$"""
                {
                  "modelAlias": "invalid-options",
                  "providerId": {{seed.OpenAiProviderId}},
                  "providerModelId": "{{ModelMappingSeed.OpenAiModelId}}",
                  "modelProviderTypeAssociationId": {{seed.OpenAiAssociationId}},
                  "priority": 100,
                  "weight": 1,
                  "isEnabled": true,
                  "providerOptions": {{providerOptions}}
                }
                """;
            var response = await host.Client.PostAsync(
                "/v1/admin/model-provider-mappings",
                new StringContent(body, Encoding.UTF8, "application/json"));

            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            if (expectedError is not null)
            {
                Assert.Contains(expectedError, await response.Content.ReadAsStringAsync(),
                    StringComparison.OrdinalIgnoreCase);
            }
            await using var verification = database.CreateContext();
            Assert.Empty(await verification.ModelProviderMappings.AsNoTracking().ToListAsync());
        }
    }

    [Fact]
    public async Task Post_DataAnnotationValidationFailure_ReturnsBadRequestWithoutMutation()
    {
        var (host, database, seed) = CreateHost();
        using (host)
        {
            var invalid = CreateRequest(
                "invalid-weight",
                seed.OpenAiProviderId,
                ModelMappingSeed.OpenAiModelId,
                seed.OpenAiAssociationId,
                weight: 0.09m);

            var response = await host.Client.PostAsJsonAsync("/v1/admin/model-provider-mappings", invalid);

            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            await using var verification = database.CreateContext();
            Assert.Empty(await verification.ModelProviderMappings.AsNoTracking().ToListAsync());
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Writes_ValidateEffectiveOptionsAndPublishExactlyOncePerSuccessfulMutation(bool scoped)
    {
        var changes = new List<ModelMappingChanged>();
        var (host, database, seed) = CreateHost(changes);
        using (host)
        {
            var path = scoped ? $"/v1/admin/models/{seed.ModelId}/provider-mappings" : "/v1/admin/model-provider-mappings";
            var invalid = CreateRequest("options", seed.OpenAiProviderId, ModelMappingSeed.OpenAiModelId,
                seed.OpenAiAssociationId, providerOptions: """{"MeSSages":[]}""");
            var rejected = await host.Client.PostAsJsonAsync(path, invalid);
            Assert.Equal(HttpStatusCode.BadRequest, rejected.StatusCode);
            Assert.Contains("reserved key", await rejected.Content.ReadAsStringAsync());
            Assert.Empty(changes);

            var create = CreateRequest("options", seed.OpenAiProviderId, ModelMappingSeed.OpenAiModelId,
                seed.OpenAiAssociationId, providerOptions: """{"keep":true,"remove":"old"}""");
            var response = await host.Client.PostAsJsonAsync(path, create);
            Assert.Equal(HttpStatusCode.Created, response.StatusCode);
            var created = Assert.IsType<ModelProviderMappingDto>(
                await response.Content.ReadFromJsonAsync<ModelProviderMappingDto>());
            var resource = $"{path}/{created.Id}";
            Assert.Equal(scoped ? path : resource, response.Headers.Location?.OriginalString);

            var reserved = await PatchAsMergePatchAsync(host.Client, resource,
                new { providerOptions = new { STREAM_OPTIONS = new { } } });
            Assert.Equal(HttpStatusCode.BadRequest, reserved.StatusCode);
            Assert.Contains("reserved key", await reserved.Content.ReadAsStringAsync());

            var patch = await PatchAsMergePatchAsync(host.Client, resource,
                new { providerOptions = new { remove = default(string?), added = 5 } });
            Assert.Equal(HttpStatusCode.OK, patch.StatusCode);
            var updated = Assert.IsType<ModelProviderMappingDto>(
                await patch.Content.ReadFromJsonAsync<ModelProviderMappingDto>());
            Assert.Equal("options", updated.ModelAlias);
            Assert.True(updated.ProviderOptions!["keep"].GetBoolean());
            Assert.Equal(5, updated.ProviderOptions["added"].GetInt32());
            Assert.False(updated.ProviderOptions.ContainsKey("remove"));

            Assert.Equal(HttpStatusCode.NoContent, (await host.Client.DeleteAsync(resource)).StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await host.Client.DeleteAsync(resource)).StatusCode);
            Assert.Equal(["Created", "Updated", "Deleted"], changes.Select(change => change.ChangeType));
            Assert.All(changes, change => Assert.Equal(created.Id, change.MappingId));
            await using var verification = database.CreateContext();
            Assert.Empty(await verification.ModelProviderMappings.AsNoTracking().ToListAsync());
        }
    }

    [Fact]
    public void TypedPatch_PreservesPresenceAfterCopyAndDocumentDisposal()
    {
        static ModelProviderMappingPatch Parse(string body)
        {
            using var document = JsonDocument.Parse(body);
            return MergePatch<UpdateModelProviderMappingDto>.Parse(document.RootElement, AdminJsonOptions.Create()).ToMappingPatch();
        }

        var copied = Parse("""{"ISENABLED":false,"priority":0,"providerOptions":null}""") with { };
        Assert.False(copied.ModelAlias.IsDefined);
        Assert.True(copied.IsEnabled.IsDefined);
        Assert.False(copied.IsEnabled.Value);
        Assert.True(copied.Priority.IsDefined);
        Assert.Equal(0, copied.Priority.Value);
        Assert.True(copied.ProviderOptions.IsDefined);
        Assert.Null(copied.ProviderOptions.Value);

        var nested = Parse("""{"providerOptions":{"provider":{"only":null}}}""") with { };
        Assert.Equal(JsonValueKind.Null, nested.ProviderOptions.Value!["provider"].GetProperty("only").ValueKind);
        Assert.Throws<JsonException>(() => Parse("""{"id":2}"""));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Patch_DistinguishesOmittedFieldsNullFalseZeroAndNestedDeletion(bool scoped)
    {
        var changes = new List<ModelMappingChanged>();
        var (host, database, seed) = CreateHost(changes);
        using (host)
        {
            var path = scoped ? $"/v1/admin/models/{seed.ModelId}/provider-mappings" : "/v1/admin/model-provider-mappings";
            var create = CreateRequest("nested", seed.OpenAiProviderId, ModelMappingSeed.OpenAiModelId,
                seed.OpenAiAssociationId, priority: 9, weight: 1.5m,
                providerOptions: """{"provider":{"keep":7,"remove":true},"plugins":["first","second"]}""");
            using var post = await host.Client.PostAsJsonAsync(path, create);
            var created = Assert.IsType<ModelProviderMappingDto>(await post.Content.ReadFromJsonAsync<ModelProviderMappingDto>());
            var resource = $"{path}/{created.Id}";

            using var invalid = await PatchAsMergePatchAsync(host.Client, resource, new { priority = default(int?) });
            Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
            using var disable = await PatchAsMergePatchAsync(host.Client, resource, new { isEnabled = false, priority = 0 });
            Assert.Equal(HttpStatusCode.OK, disable.StatusCode);
            var disabled = Assert.IsType<ModelProviderMappingDto>(await disable.Content.ReadFromJsonAsync<ModelProviderMappingDto>());
            Assert.True(disabled.ProviderOptions!["provider"].GetProperty("remove").GetBoolean());

            using var edit = await PatchAsMergePatchAsync(host.Client, resource, new
            {
                providerOptions = new { provider = new { remove = default(bool?) }, plugins = new[] { "replacement" } }
            });
            Assert.Equal(HttpStatusCode.OK, edit.StatusCode);
            var edited = Assert.IsType<ModelProviderMappingDto>(await edit.Content.ReadFromJsonAsync<ModelProviderMappingDto>());
            var provider = edited.ProviderOptions!["provider"];
            Assert.Equal(7, provider.GetProperty("keep").GetInt32());
            Assert.False(provider.TryGetProperty("remove", out _));
            Assert.Equal("replacement", Assert.Single(edited.ProviderOptions["plugins"].EnumerateArray()).GetString());

            using var clear = await PatchAsMergePatchAsync(host.Client, resource, new { providerOptions = default(object?) });
            Assert.Equal(HttpStatusCode.OK, clear.StatusCode);
            await using var verification = database.CreateContext();
            var saved = await verification.ModelProviderMappings.AsNoTracking().SingleAsync();
            Assert.Null(saved.ProviderOptions);
            Assert.False(saved.IsEnabled);
            Assert.Equal(0, saved.RoutingPriority);
            Assert.Equal(1.5m, saved.RoutingWeight);
            Assert.Equal(["Created", "Updated", "Updated", "Updated"], changes.Select(change => change.ChangeType));
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Patch_UsesGetVisibleProviderOptionNamesAndPreservesSubmittedKeys(bool scoped)
    {
        var (host, database, seed) = CreateHost(useAdminJson: true);
        using (host)
        {
            var original = new ModelProviderMapping
            {
                ModelAlias = "casing",
                ProviderId = seed.OpenAiProviderId,
                ProviderModelId = ModelMappingSeed.OpenAiModelId,
                ModelProviderTypeAssociationId = seed.OpenAiAssociationId,
                ProviderOptions = """{"CustomFlag":true,"KeepFlag":{"NestedKey":7}}"""
            };
            database.Seed(context =>
            {
                context.ModelProviderMappings.Add(original);
                context.SaveChanges();
            });

            var resource = $"/v1/admin/model-provider-mappings/{original.Id}";
            var json = AdminJsonOptions.Create();
            var read = await host.Client.GetFromJsonAsync<ModelProviderMappingDto>(resource, json);
            Assert.True(read!.ProviderOptions!["customFlag"].GetBoolean());
            Assert.Equal(7, read.ProviderOptions["keepFlag"].GetProperty("NestedKey").GetInt32());

            var path = scoped ? $"/v1/admin/models/{seed.ModelId}/provider-mappings/{original.Id}" : resource;
            using var body = new StringContent(
                """{"providerOptions":{"customFlag":null,"NewFlag":true}}""",
                Encoding.UTF8, "application/merge-patch+json");
            using var response = await host.Client.PatchAsync(path, body);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var updated = await response.Content.ReadFromJsonAsync<ModelProviderMappingDto>(json);
            Assert.False(updated!.ProviderOptions!.ContainsKey("customFlag"));

            await using var verification = database.CreateContext();
            var saved = await verification.ModelProviderMappings.AsNoTracking().SingleAsync();
            using var options = JsonDocument.Parse(saved.ProviderOptions!);
            Assert.False(options.RootElement.TryGetProperty("CustomFlag", out _));
            Assert.Equal(7, options.RootElement.GetProperty("KeepFlag").GetProperty("NestedKey").GetInt32());
            Assert.True(options.RootElement.GetProperty("NewFlag").GetBoolean());

            using var nestedBody = new StringContent(
                """{"providerOptions":{"NewFlag":false,"Extra":{"ABC":1,"abc":2}}}""",
                Encoding.UTF8, "application/merge-patch+json");
            using var nestedResponse = await host.Client.PatchAsync(path, nestedBody);
            Assert.Equal(HttpStatusCode.OK, nestedResponse.StatusCode);
            var latest = await verification.ModelProviderMappings.AsNoTracking().SingleAsync();
            using var nested = JsonDocument.Parse(latest.ProviderOptions!);
            Assert.False(nested.RootElement.GetProperty("NewFlag").GetBoolean());
            Assert.False(nested.RootElement.TryGetProperty("newFlag", out _));
            var supplied = nested.RootElement.GetProperty("Extra");
            Assert.Equal(1, supplied.GetProperty("ABC").GetInt32());
            Assert.Equal(2, supplied.GetProperty("abc").GetInt32());

            using var deleteKey = new StringContent(
                """{"providerOptions":{"NewFlag":null,"extra":{"ABC":null}}}""",
                Encoding.UTF8, "application/merge-patch+json");
            using var deleteResponse = await host.Client.PatchAsync(path, deleteKey);
            Assert.Equal(HttpStatusCode.OK, deleteResponse.StatusCode);
            var afterDelete = await deleteResponse.Content.ReadFromJsonAsync<ModelProviderMappingDto>(json);
            Assert.False(afterDelete!.ProviderOptions!.ContainsKey("newFlag"));
            var extra = afterDelete.ProviderOptions["extra"];
            Assert.False(extra.TryGetProperty("ABC", out _));
            Assert.Equal(2, extra.GetProperty("abc").GetInt32());
            var final = await verification.ModelProviderMappings.AsNoTracking().SingleAsync();
            using var stored = JsonDocument.Parse(final.ProviderOptions!);
            Assert.Equal(2, stored.RootElement.GetProperty("Extra").GetProperty("abc").GetInt32());
        }
    }

    [Fact]
    public async Task Patch_AmbiguousProviderOptionRequiresTheExactStoredName()
    {
        var changes = new List<ModelMappingChanged>();
        var (host, database, seed) = CreateHost(changes, useAdminJson: true);
        using (host)
        {
            await using var context = database.CreateContext();
            var mapping = new ModelProviderMapping
            {
                ModelAlias = "ambiguous",
                ProviderId = seed.OpenAiProviderId,
                ProviderModelId = ModelMappingSeed.OpenAiModelId,
                ModelProviderTypeAssociationId = seed.OpenAiAssociationId,
                ProviderOptions = """{"URL":1,"Url":2}"""
            };
            context.ModelProviderMappings.Add(mapping);
            await context.SaveChangesAsync();
            var path = $"/v1/admin/model-provider-mappings/{mapping.Id}";

            using var ambiguous = new StringContent("""{"providerOptions":{"url":null}}""",
                Encoding.UTF8, "application/merge-patch+json");
            using var rejected = await host.Client.PatchAsync(path, ambiguous);
            Assert.Equal(HttpStatusCode.BadRequest, rejected.StatusCode);
            Assert.Empty(changes);

            using var exact = new StringContent("""{"providerOptions":{"URL":null}}""",
                Encoding.UTF8, "application/merge-patch+json");
            using var response = await host.Client.PatchAsync(path, exact);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            var saved = await context.ModelProviderMappings.AsNoTracking().SingleAsync();
            using var options = JsonDocument.Parse(saved.ProviderOptions!);
            Assert.Equal("Url", Assert.Single(options.RootElement.EnumerateObject()).Name);
            Assert.Equal(2, options.RootElement.GetProperty("Url").GetInt32());
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Patch_ConcurrentOptionsEditReturnsConflictWithoutOverwritingOrPublishing(bool scoped)
    {
        var changes = new List<ModelMappingChanged>();
        var (host, database, seed) = CreateHost(changes, editAfterRead: true);
        using (host)
        {
            var path = scoped ? $"/v1/admin/models/{seed.ModelId}/provider-mappings" : "/v1/admin/model-provider-mappings";
            var create = CreateRequest("race", seed.OpenAiProviderId, ModelMappingSeed.OpenAiModelId,
                seed.OpenAiAssociationId, providerOptions: """{"provider":{"order":"original"}}""");
            using var post = await host.Client.PostAsJsonAsync(path, create);
            var created = Assert.IsType<ModelProviderMappingDto>(await post.Content.ReadFromJsonAsync<ModelProviderMappingDto>());
            using var response = await PatchAsMergePatchAsync(host.Client, $"{path}/{created.Id}",
                new { isEnabled = false, providerOptions = new { provider = new { order = default(string?) } } });

            Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
            Assert.Equal("Created", Assert.Single(changes).ChangeType);
            await using var verification = database.CreateContext();
            var saved = await verification.ModelProviderMappings.AsNoTracking().SingleAsync();
            Assert.Equal(EditAfterReadRepository.WinningOptions, saved.ProviderOptions);
            Assert.True(saved.IsEnabled);
        }
    }

    [Theory]
    [InlineData("bulk")]
    [InlineData("top-level")]
    [InlineData("scoped")]
    public async Task LegacyReservedOptions_AllowOnlyAnUnmodifiedDisableAsync(string route)
    {
        var changes = new List<ModelMappingChanged>();
        var (host, database, seed) = CreateHost(changes);
        using (host)
        {
            const string options = """{"MeSSages":[]}""";
            await using var context = database.CreateContext();
            var legacy = new ModelProviderMapping
            {
                ModelAlias = "legacy",
                ProviderId = seed.OpenAiProviderId,
                ProviderModelId = ModelMappingSeed.OpenAiModelId,
                ModelProviderTypeAssociationId = seed.OpenAiAssociationId,
                ProviderOptions = options,
                IsEnabled = true
            };
            context.ModelProviderMappings.Add(legacy);
            await context.SaveChangesAsync();

            const string path = "/v1/admin/model-provider-mappings";
            if (route == "bulk")
            {
                var disable = await host.Client.PostAsJsonAsync($"{path}/bulk/disable", new[] { legacy.Id });
                Assert.Equal(HttpStatusCode.OK, disable.StatusCode);
                var result = Assert.IsType<BulkUpdateResult>(await disable.Content.ReadFromJsonAsync<BulkUpdateResult>());
                Assert.Equal(0, result.FailureCount);
                Assert.False(Assert.Single(result.Updated).IsEnabled);

                var enable = await host.Client.PostAsJsonAsync($"{path}/bulk/enable", new[] { legacy.Id });
                Assert.Equal(HttpStatusCode.OK, enable.StatusCode);
                var rejected = Assert.IsType<BulkUpdateResult>(await enable.Content.ReadFromJsonAsync<BulkUpdateResult>());
                Assert.Empty(rejected.Updated);
                Assert.Contains("reserved key", Assert.Single(rejected.Errors));
            }
            else
            {
                var resource = route == "scoped"
                    ? $"/v1/admin/models/{seed.ModelId}/provider-mappings/{legacy.Id}"
                    : $"{path}/{legacy.Id}";
                var disable = await PatchAsMergePatchAsync(host.Client, resource, new { isEnabled = false });
                Assert.Equal(HttpStatusCode.OK, disable.StatusCode);

                foreach (var edit in new object[]
                {
                    new { isEnabled = true },
                    new { isEnabled = false, priority = 7 },
                    new { isEnabled = false, providerOptions = new { temperature = 0.2 } }
                })
                {
                    var rejected = await PatchAsMergePatchAsync(host.Client, resource, edit);
                    Assert.Equal(HttpStatusCode.BadRequest, rejected.StatusCode);
                    Assert.Contains("reserved key", await rejected.Content.ReadAsStringAsync());
                }
            }

            var saved = await context.ModelProviderMappings.AsNoTracking().SingleAsync();
            Assert.False(saved.IsEnabled);
            Assert.Equal(options, saved.ProviderOptions);
            Assert.Equal(legacy.RoutingPriority, saved.RoutingPriority);
            Assert.Equal("Updated", Assert.Single(changes).ChangeType);
        }
    }

    [Fact]
    public async Task ScopedWrites_RequireBothOriginalAndTargetAssociationToBelongToRouteModel()
    {
        var changes = new List<ModelMappingChanged>();
        var (host, database, seed) = CreateHost(changes);
        using (host)
        {
            await using var context = database.CreateContext();
            var otherModelId = await context.ModelProviderTypeAssociations
                .Where(a => a.Id == seed.IncompatibleAssociationId).Select(a => a.ModelId).SingleAsync();
            var provider = new Provider { ProviderName = "Meta", ProviderType = ProviderType.Meta, IsEnabled = true };
            context.Providers.Add(provider);
            await context.SaveChangesAsync();

            var path = $"/v1/admin/models/{seed.ModelId}/provider-mappings";
            var otherPath = $"/v1/admin/models/{otherModelId}/provider-mappings";
            var create = CreateRequest("scoped", seed.OpenAiProviderId, ModelMappingSeed.OpenAiModelId,
                seed.OpenAiAssociationId);
            Assert.Equal(HttpStatusCode.NotFound,
                (await host.Client.PostAsJsonAsync("/v1/admin/models/999999/provider-mappings", create)).StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest, (await host.Client.PostAsJsonAsync(otherPath, create)).StatusCode);
            Assert.Empty(await context.ModelProviderMappings.AsNoTracking().ToListAsync());

            var post = await host.Client.PostAsJsonAsync(path, create);
            Assert.Equal(HttpStatusCode.Created, post.StatusCode);
            var original = Assert.IsType<ModelProviderMappingDto>(
                await post.Content.ReadFromJsonAsync<ModelProviderMappingDto>());

            var reassign = await PatchAsMergePatchAsync(host.Client, $"{path}/{original.Id}", new
            {
                providerId = provider.Id,
                providerModelId = ModelMappingSeed.IncompatibleModelId,
                modelProviderTypeAssociationId = seed.IncompatibleAssociationId
            });
            Assert.Equal(HttpStatusCode.BadRequest, reassign.StatusCode);
            var wrongScope = $"{otherPath}/{original.Id}";
            Assert.Equal(HttpStatusCode.BadRequest,
                (await PatchAsMergePatchAsync(host.Client, wrongScope, new { isEnabled = false })).StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest,
                (await PatchAsMergePatchAsync(host.Client, wrongScope, new { priority = 1 })).StatusCode);
            Assert.Equal(HttpStatusCode.BadRequest, (await host.Client.DeleteAsync(wrongScope)).StatusCode);
            var persisted = await context.ModelProviderMappings.AsNoTracking().SingleAsync();
            Assert.Equal(seed.OpenAiAssociationId, persisted.ModelProviderTypeAssociationId);
            Assert.Equal(original.Priority, persisted.RoutingPriority);
            Assert.Equal("Created", Assert.Single(changes).ChangeType);
        }
    }

    [Fact]
    public async Task ScopedCreate_ModelProviderConflictIsSeparateFromAliasUniqueness()
    {
        var (host, database, seed) = CreateHost();
        using (host)
        {
            var path = $"/v1/admin/models/{seed.ModelId}/provider-mappings";
            var first = CreateRequest("first", seed.OpenAiProviderId, ModelMappingSeed.OpenAiModelId,
                seed.OpenAiAssociationId);
            var second = CreateRequest("second", seed.OpenAiProviderId, ModelMappingSeed.OpenAiModelId,
                seed.OpenAiAssociationId);
            Assert.Equal(HttpStatusCode.Created, (await host.Client.PostAsJsonAsync(path, first)).StatusCode);
            Assert.Equal(HttpStatusCode.Conflict, (await host.Client.PostAsJsonAsync(path, second)).StatusCode);
            Assert.Equal(HttpStatusCode.Created,
                (await host.Client.PostAsJsonAsync("/v1/admin/model-provider-mappings", second)).StatusCode);
            await using var context = database.CreateContext();
            Assert.Equal(2, await context.ModelProviderMappings.CountAsync());
        }
    }

    [Theory]
    [InlineData("/v1/admin/models/provider/models/groq")]
    [InlineData("/v1/admin/models/provider/groq")]
    public async Task GetByProvider_DisabledPrimary_ReturnsEnabledIdentifierForBulkPreview(string path)
    {
        var (host, database, seed) = CreateHost(useAdminJson: true);
        using (host)
        {
            var alternate = new ModelProviderTypeAssociation
            {
                ModelId = seed.ModelId, Provider = ProviderType.Groq, Identifier = "groq/alternate",
                IsEnabled = true, IsPrimary = false
            };
            database.Seed(context =>
            {
                context.ModelProviderTypeAssociations.Single(a => a.Id == seed.GroqAssociationId).IsEnabled = false;
                context.ModelProviderTypeAssociations.Add(alternate);
                context.SaveChanges();
            });

            var data = await AdminPaginationAssertions.ReadPageAsync(host.Client, path, 1, 50, 1, 1);
            var identifier = Assert.Single(data.EnumerateArray()).GetProperty("providerModelId").GetString();
            Assert.Equal(alternate.Identifier, identifier);

            var preview = await PreviewMappingAsync(host.Client, seed.GroqProviderId, identifier);
            Assert.Equal(0, preview.ConflictCount);
            var item = Assert.Single(preview.Items);
            Assert.False(item.HasConflict);
            Assert.Equal(alternate.Id, item.ModelProviderTypeAssociationId);
        }
    }

    [Theory]
    [InlineData("/v1/admin/models/provider/models/openai")]
    [InlineData("/v1/admin/models/provider/openai")]
    public async Task GetByProvider_OnlyDisabledMatches_OmitsModelFromPageAndTotals(string path)
    {
        var (host, database, seed) = CreateHost(useAdminJson: true);
        using (host)
        {
            database.Seed(context =>
            {
                context.ModelProviderTypeAssociations.Single(a => a.Id == seed.OpenAiAssociationId).IsEnabled = false;
                context.SaveChanges();
            });

            var data = await AdminPaginationAssertions.ReadPageAsync(host.Client, path, 1, 50, 0, 0);
            Assert.Empty(data.EnumerateArray());
        }
    }

    [Fact]
    public async Task PreviewBulkMappings_ExplicitDisabledIdentifier_ReportsConflict()
    {
        var (host, _, seed) = CreateHost(useAdminJson: true);
        using (host)
        {
            var preview = await PreviewMappingAsync(host.Client, seed.OpenAiProviderId, ModelMappingSeed.DisabledModelId);

            Assert.Equal(1, preview.ConflictCount);
            var item = Assert.Single(preview.Items);
            Assert.True(item.HasConflict);
            Assert.Equal(BulkModelMappingErrorType.AssociationDisabled, item.ErrorType);
        }
    }

    [Theory]
    [InlineData(2, 0, "success")]
    [InlineData(1, 1, "partial")]
    [InlineData(0, 2, "failed")]
    public void BulkMetricStatus_ReportsItemOutcomes(int succeeded, int failed, string expected)
    {
        Assert.Equal(expected, ModelProviderMappingEndpoints.BulkMetricStatus(succeeded, failed));
    }

    [Fact]
    public async Task BulkStatusAndDelete_ContinueAfterMissingIdAndOnlyPublishForPersistedChanges()
    {
        var changes = new List<ModelMappingChanged>();
        var (host, database, seed) = CreateHost(changes);
        using (host)
        {
            const string path = "/v1/admin/model-provider-mappings";
            var post = await host.Client.PostAsJsonAsync(path, CreateRequest("bulk-status",
                seed.OpenAiProviderId, ModelMappingSeed.OpenAiModelId, seed.OpenAiAssociationId));
            var created = Assert.IsType<ModelProviderMappingDto>(
                await post.Content.ReadFromJsonAsync<ModelProviderMappingDto>());
            int[] ids = [999999, created.Id];
            foreach (var action in new[] { "disable", "enable" })
            {
                var response = await host.Client.PostAsJsonAsync($"{path}/bulk/{action}", ids);
                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
                var result = Assert.IsType<BulkUpdateResult>(await response.Content.ReadFromJsonAsync<BulkUpdateResult>());
                Assert.Equal(1, result.SuccessCount);
                Assert.Equal(1, result.FailureCount);
                Assert.Equal(action == "enable", Assert.Single(result.Updated).IsEnabled);
            }
            var delete = await host.Client.PostAsJsonAsync($"{path}/bulk/delete", ids);
            var deleted = Assert.IsType<BulkDeleteResult>(await delete.Content.ReadFromJsonAsync<BulkDeleteResult>());
            Assert.Equal(created.Id, Assert.Single(deleted.DeletedIds));
            Assert.Equal(1, deleted.FailureCount);
            Assert.Equal(["Created", "Updated", "Updated", "Deleted"], changes.Select(change => change.ChangeType));
            await using var context = database.CreateContext();
            Assert.Empty(await context.ModelProviderMappings.AsNoTracking().ToListAsync());
        }
    }

    private sealed class EditAfterReadRepository(
        IDbContextFactory<ConduitDbContext> factory, ILogger<ModelProviderMappingRepository> logger)
        : ModelProviderMappingRepository(factory, logger)
    {
        public const string WinningOptions = """{"provider":{"order":"concurrent"}}""";

        public override async Task<ModelProviderMapping?> GetByIdAsync(int id, CancellationToken cancellationToken = default)
        {
            var snapshot = await base.GetByIdAsync(id, cancellationToken);
            await using var other = await DbContextFactory.CreateDbContextAsync(cancellationToken);
            var row = await other.ModelProviderMappings.SingleAsync(m => m.Id == id, cancellationToken);
            row.ProviderOptions = WinningOptions;
            await other.SaveChangesAsync(cancellationToken);
            return snapshot;
        }
    }

    private static (AdminEndpointTestHost Host, SqliteTestDatabase Database, ModelMappingSeed Seed)
        CreateHost(List<ModelMappingChanged>? changes = null, bool editAfterRead = false, bool useAdminJson = false)
    {
        var database = new SqliteTestDatabase();
        ModelMappingSeed seed = null!;
        database.Seed(context => seed = ModelMappingTestData.Seed(context));
        var factory = database.CreateDbContextFactory();
        var eventBus = new Mock<IEventBus>();
        eventBus.Setup(bus => bus.PublishAsync(It.IsAny<ModelMappingChanged>(), It.IsAny<CancellationToken>()))
            .Callback<ModelMappingChanged, CancellationToken>((change, _) => changes?.Add(change))
            .Returns(Task.CompletedTask);
        var host = AdminEndpointTestHost.Create(services =>
        {
            services.AddHttpContextAccessor();
            if (useAdminJson)
                services.ConfigureHttpJsonOptions(options => AdminJsonOptions.Configure(options.SerializerOptions));
            services.AddSingleton(factory);
            services.AddSingleton(eventBus.Object);
            services.AddScoped<IModelRepository, ModelRepository>();
            services.AddScoped<IModelSeriesRepository, ModelSeriesRepository>();
            services.AddScoped<IProviderRepository, ProviderRepository>();
            if (editAfterRead)
                services.AddScoped<IModelProviderMappingRepository, EditAfterReadRepository>();
            else
                services.AddScoped<IModelProviderMappingRepository, ModelProviderMappingRepository>();
            services.AddModelMappingEndpoints();
            services.AddModelMappingServices();
            services.AddScoped<ModelEndpoints>();
        }, endpoints =>
        {
            ModelEndpoints.MapModelEndpoints(endpoints);
            endpoints.MapModelMappings();
        }, database, validateServiceProvider: true);
        return (host, database, seed);
    }

    private static async Task<BulkModelMappingPreviewResponse> PreviewMappingAsync(
        HttpClient client, int providerId, string identifier)
    {
        var request = new BulkModelMappingPreviewRequest
        {
            Mappings = [new() { ModelAlias = identifier, ProviderId = providerId, ProviderModelId = identifier }]
        };
        using var response = await client.PostAsJsonAsync("/v1/admin/model-provider-mappings/bulk/preview", request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var preview = await response.Content.ReadFromJsonAsync<BulkModelMappingPreviewResponse>(AdminJsonOptions.Create());
        Assert.NotNull(preview);
        return preview;
    }

    private static CreateModelProviderMappingDto CreateRequest(
        string alias,
        int providerId,
        string providerModelId,
        int associationId,
        int priority = 100,
        decimal weight = 1m,
        string? providerOptions = null) =>
        new()
        {
            ModelAlias = alias,
            ProviderId = providerId,
            ProviderModelId = providerModelId,
            ModelProviderTypeAssociationId = associationId,
            Priority = priority,
            Weight = weight,
            IsEnabled = true,
            ProviderOptions = providerOptions is null
                ? null
                : JsonSerializer.Deserialize<Dictionary<string, JsonElement>>(providerOptions)
        };

    private static async Task<HttpResponseMessage> PatchAsMergePatchAsync<T>(
        HttpClient client,
        string path,
        T value)
    {
        using var content = JsonContent.Create(value);
        content.Headers.ContentType = new MediaTypeHeaderValue("application/merge-patch+json");
        return await client.PatchAsync(path, content);
    }
}
