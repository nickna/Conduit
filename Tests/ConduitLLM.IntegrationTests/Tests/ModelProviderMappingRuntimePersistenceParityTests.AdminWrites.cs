using ConduitLLM.Admin.Interfaces;
using ConduitLLM.Admin.Services;
using ConduitLLM.Configuration;
using ConduitLLM.Configuration.DTOs;
using ConduitLLM.Configuration.Entities;
using ConduitLLM.Configuration.Repositories;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using Xunit;

namespace ConduitLLM.IntegrationTests.Tests;

public sealed partial class ModelProviderMappingRuntimePersistenceParityTests
{
    [Fact]
    public async Task SingleAndBulkValidationUseTheDatabaseKeyEvenWhenUppercaseExpands()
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
            Assert.Equal("Straße", Assert.Single(result.Existing).ModelAlias);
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
