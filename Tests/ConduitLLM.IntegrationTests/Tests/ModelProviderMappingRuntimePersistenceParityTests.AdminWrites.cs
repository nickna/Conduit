using ConduitLLM.Admin.Interfaces;
using ConduitLLM.Admin.Services;
using ConduitLLM.Configuration;
using ConduitLLM.Configuration.DTOs;
using ConduitLLM.Configuration.Entities;
using ConduitLLM.Configuration.Interfaces;
using ConduitLLM.Configuration.Repositories;
using ConduitLLM.Core.Models;
using ConduitLLM.Providers;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using Npgsql;
using Xunit;

namespace ConduitLLM.IntegrationTests.Tests;

public sealed partial class ModelProviderMappingRuntimePersistenceParityTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task BulkMappings_NulInAliasOrIdentifier_RejectsOnlyTheInvalidItem(bool inAlias)
    {
        var schema = $"mapping_bulk_nul_{Guid.NewGuid():N}";
        try
        {
            var ids = await CreateAndSeedSchemaAsync(schema);
            await using var source = NpgsqlDataSource.Create(WithSearchPath(schema));
            var factory = new TestDbContextFactory(source);
            await using var db = factory.CreateDbContext();
            var primary = await db.ModelProviderMappings.SingleAsync(m => m.Id == ids.PrimaryMappingId);
            var writer = AdminWriter(factory);
            var request = new BulkModelMappingCreateRequest
            {
                Mappings =
                [
                    new()
                    {
                        ModelAlias = inAlias ? "bad\0alias" : "other",
                        ProviderId = primary.ProviderId,
                        ProviderModelId = inAlias ? primary.ProviderModelId : "bad\0id"
                    },
                    new() { ModelAlias = "valid", ProviderId = primary.ProviderId, ProviderModelId = primary.ProviderModelId }
                ]
            };

            var preview = await writer.PreviewBulkMappingsAsync(request);
            Assert.Equal(BulkModelMappingErrorType.Validation, preview.Items[0].ErrorType);
            Assert.Null(preview.Items[1].ErrorType);

            var result = await writer.CreateBulkMappingsAsync(request);
            Assert.True(result.IsPartialSuccess);
            Assert.Equal(BulkModelMappingErrorType.Validation, Assert.Single(result.Failed).ErrorType);
            Assert.Equal("valid", Assert.Single(result.Created).ModelAlias);
            Assert.True(await db.ModelProviderMappings.AnyAsync(m => m.ModelAlias == "valid"));
        }
        finally { await DropSchemaAsync(schema); }
    }

    [Fact]
    public async Task SingleWrites_NulInAlias_RejectsCreateAndPatchWithoutChangingMapping()
    {
        var schema = $"mapping_single_nul_{Guid.NewGuid():N}";
        try
        {
            var ids = await CreateAndSeedSchemaAsync(schema);
            await using var source = NpgsqlDataSource.Create(WithSearchPath(schema));
            var factory = new TestDbContextFactory(source);
            await using var db = factory.CreateDbContext();
            var primary = await db.ModelProviderMappings.SingleAsync(m => m.Id == ids.PrimaryMappingId);
            var writer = AdminWriter(factory);
            const string invalid = "bad\0alias";
            var create = await writer.AddMappingAsync(new()
            {
                ModelAlias = invalid,
                ProviderId = primary.ProviderId,
                ProviderModelId = primary.ProviderModelId,
                ModelProviderTypeAssociationId = primary.ModelProviderTypeAssociationId
            });
            Assert.Equal(ModelMappingWriteStatus.Invalid, create.Status);
            var patch = await writer.UpdateMappingAsync(primary.Id, new() { ModelAlias = invalid });
            Assert.Equal(ModelMappingWriteStatus.Invalid, patch.Status);
            Assert.Equal(primary.ModelAlias, await db.ModelProviderMappings.Where(m => m.Id == primary.Id)
                .Select(m => m.ModelAlias).SingleAsync());
        }
        finally { await DropSchemaAsync(schema); }
    }

    [Theory]
    [InlineData("repository")]
    [InlineData("ef")]
    [InlineData("npgsql")]
    public async Task BulkExistingAliasRoutesThroughGatewayWhenUnicodeUppercaseExpands(string reader)
    {
        var schema = $"mapping_keys_{Guid.NewGuid():N}";
        try
        {
            var ids = await CreateAndSeedSchemaAsync(schema);
            await using var source = NpgsqlDataSource.Create(WithSearchPath(schema));
            var factory = new TestDbContextFactory(source);
            await using var db = factory.CreateDbContext();
            var primary = await db.ModelProviderMappings.SingleAsync(m => m.Id == ids.PrimaryMappingId);
            primary.ModelAlias = "Straße";
            await db.SaveChangesAsync();

            var repository = new ModelProviderMappingRepository(factory, NullLogger<ModelProviderMappingRepository>.Instance);
            var assignment = Assert.Single(await repository.GetAliasAssignmentsForWriteAsync("STRASSE"));
            Assert.Equal(primary.Id, assignment.Id);
            BulkModelMappingItemDto Item(string alias) => new()
            {
                ModelAlias = alias, ProviderId = primary.ProviderId, ProviderModelId = primary.ProviderModelId
            };
            var writer = AdminWriter(factory);
            var preview = await writer.PreviewBulkMappingsAsync(new()
            {
                Mappings = [Item("STRASSE"), Item("new-Straße"), Item("NEW-STRASSE")]
            });
            Assert.Equal(BulkModelMappingErrorType.ExistingMapping, preview.Items[0].ErrorType);
            Assert.Null(preview.Items[1].ErrorType);
            Assert.Equal(BulkModelMappingErrorType.DuplicateRequest, preview.Items[2].ErrorType);
            var result = await writer.CreateBulkMappingsAsync(new() { Mappings = [Item("STRASSE")] });
            var existing = Assert.Single(result.Existing);
            Assert.Equal("Straße", existing.ModelAlias);
            Assert.Equal(primary.Id, existing.Id);

            // Route with a fresh reader and the requested spelling, without an alias cache.
            IModelProviderMappingReadRepository routes = reader switch
            {
                "repository" => repository,
                "ef" => new StoreBackedModelProviderMappingRepository(CreateMatrixStore(source, typedNpgsql: false)),
                "npgsql" => new StoreBackedModelProviderMappingRepository(CreateMatrixStore(source, typedNpgsql: true)),
                _ => throw new ArgumentOutOfRangeException(nameof(reader))
            };
            var credentials = new Mock<IProviderService>();
            credentials.Setup(s => s.GetProviderByIdAsync(primary.ProviderId))
                .ReturnsAsync(await db.Providers.SingleAsync(p => p.Id == primary.ProviderId));
            credentials.Setup(s => s.GetKeyCredentialsByProviderIdAsync(primary.ProviderId))
                .ReturnsAsync([new ProviderKeyCredential { ProviderId = primary.ProviderId, ApiKey = "test", IsEnabled = true }]);
            using var http = new HttpClient();
            var clients = new DatabaseAwareLLMClientFactory(
                credentials.Object, new ModelProviderMappingReader(routes), NullLoggerFactory.Instance,
                Mock.Of<IHttpClientFactory>(f => f.CreateClient(It.IsAny<string>()) == http),
                NullLogger<DatabaseAwareLLMClientFactory>.Instance, Mock.Of<IServiceProvider>());
            Assert.NotNull(await clients.GetClientAsync("STRASSE"));
            var chat = new ChatCompletionRequest { Model = "STRASSE", Messages = [] };
            await clients.GetClientForChatAsync(chat);
            Assert.Equal(existing.Id, chat.SelectedMappingId);
        }
        finally { await DropSchemaAsync(schema); }
    }

    [Fact]
    public async Task ConcurrentAdminCreatesForOneAliasAndProviderReturnSuccessAndConflict()
    {
        var schema = $"mapping_create_{Guid.NewGuid():N}";
        try
        {
            var ids = await CreateAndSeedSchemaAsync(schema);
            await using var source = NpgsqlDataSource.Create(WithSearchPath(schema));
            await using var db = new TestDbContextFactory(source).CreateDbContext();
            var primary = await db.ModelProviderMappings.SingleAsync(m => m.Id == ids.PrimaryMappingId);
            var factory = new TestDbContextFactory(source, new MappingInsertBarrier());

            Task<ModelMappingWriteResult> Create(string alias) => AdminWriter(factory).AddMappingAsync(new()
            {
                ModelAlias = alias,
                ProviderId = primary.ProviderId,
                ProviderModelId = primary.ProviderModelId,
                ModelProviderTypeAssociationId = primary.ModelProviderTypeAssociationId
            });

            var results = await Task.WhenAll(Create("Shared-Alias"), Create("SHARED-ALIAS"));

            var created = Assert.Single(results, r => r.Status == ModelMappingWriteStatus.Success).Mapping!;
            Assert.Single(results, r => r.Status == ModelMappingWriteStatus.Conflict);
            var saved = await db.ModelProviderMappings.SingleAsync(m => m.ProviderId == primary.ProviderId && m.Id != primary.Id);
            Assert.Equal((created.Id, created.ModelAlias), (saved.Id, saved.ModelAlias));
        }
        finally { await DropSchemaAsync(schema); }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ConcurrentAdminBulkCreatesReturnExistingOrMismatchForTheWinningMapping(bool equivalent)
    {
        var schema = $"mapping_bulk_{Guid.NewGuid():N}";
        try
        {
            var ids = await CreateAndSeedSchemaAsync(schema);
            await using var source = NpgsqlDataSource.Create(WithSearchPath(schema));
            await using var db = new TestDbContextFactory(source).CreateDbContext();
            var primary = await db.ModelProviderMappings.SingleAsync(m => m.Id == ids.PrimaryMappingId);
            const string alternate = "provider/alternate";
            if (!equivalent)
            {
                db.ModelProviderTypeAssociations.Add(new()
                {
                    ModelId = ids.ModelId, Provider = ProviderType.OpenAI, Identifier = alternate
                });
                await db.SaveChangesAsync();
            }
            var factory = new TestDbContextFactory(source, new MappingInsertBarrier());
            Task<BulkModelMappingCreateResponse> Create(string alias, string identifier) =>
                AdminWriter(factory).CreateBulkMappingsAsync(new()
                {
                    Mappings = [new() { ModelAlias = alias, ProviderId = primary.ProviderId, ProviderModelId = identifier }]
                });

            var results = await Task.WhenAll(
                Create("🎧Écho", primary.ProviderModelId),
                Create("🎧éCHO", equivalent ? primary.ProviderModelId : alternate));

            var created = Assert.Single(results.SelectMany(r => r.Created));
            var saved = await db.ModelProviderMappings.SingleAsync(m => m.ProviderId == primary.ProviderId && m.Id != primary.Id);
            Assert.Equal((created.Id, created.ModelAlias), (saved.Id, saved.ModelAlias));
            var other = Assert.Single(results, r => r.CreatedCount == 0);
            if (equivalent)
            {
                Assert.True(other.IsSuccess);
                Assert.Equal(saved.Id, Assert.Single(other.Existing).Id);
            }
            else
            {
                var failure = Assert.Single(other.Failed);
                Assert.Equal(BulkModelMappingErrorType.ExistingMappingMismatch, failure.ErrorType);
                Assert.Equal(saved.Id, failure.ExistingMapping?.Id);
            }
        }
        finally { await DropSchemaAsync(schema); }
    }

    private static AdminModelProviderMappingService AdminWriter(TestDbContextFactory factory) =>
        new(new ModelProviderMappingRepository(factory, NullLogger<ModelProviderMappingRepository>.Instance),
            new ProviderRepository(factory, NullLogger<ProviderRepository>.Instance),
            new ModelRepository(factory, NullLogger<ModelRepository>.Instance),
            NullLogger<AdminModelProviderMappingService>.Instance);

    // Let both Admin requests complete validation before either INSERT can reach PostgreSQL.
    private sealed class MappingInsertBarrier : SaveChangesInterceptor
    {
        private readonly TaskCompletionSource _ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _writes;

        public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
        {
            if (Interlocked.Increment(ref _writes) == 2)
                _ready.SetResult();
            await _ready.Task.WaitAsync(TimeSpan.FromSeconds(15), cancellationToken);
            return result;
        }
    }
}
