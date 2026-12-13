using System.Data.Common;
using System.Globalization;
using ConduitLLM.Admin.DTOs;
using ConduitLLM.Admin.Interfaces;
using ConduitLLM.Admin.Services;
using ConduitLLM.Functions.Utilities;
using ConduitLLM.Configuration;
using ConduitLLM.Configuration.Entities;
using ConduitLLM.Configuration.Messaging;
using ConduitLLM.Configuration.Repositories;
using ConduitLLM.Core.Events;
using ConduitLLM.Tests.Helpers;
using ConduitLLM.Tests.TestInfrastructure;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using Moq;

namespace ConduitLLM.Tests.Admin.Services;

[Collection("RepositoryTests")]
public sealed class AdminModelProviderMappingServicePersistenceTests : RepositoryTestBase
{
    [Fact]
    public async Task AddMappingAsync_PersistsForeignKeysWithoutReinsertingSeedRows()
    {
        ModelMappingSeed seed = null!;
        SeedData(context => seed = ModelMappingTestData.Seed(context));
        var service = CreateService(CreateDbContextFactory());
        var mapping = Mapping(
            "shared-alias",
            seed.OpenAiProviderId,
            ModelMappingSeed.OpenAiModelId,
            seed.OpenAiAssociationId,
            priority: 17,
            weight: 1.25m,
            enabled: true,
            providerOptions: """{"temperature":0.2}""");

        var result = await service.AddMappingAsync(mapping);

        Assert.Equal(ModelMappingWriteStatus.Success, result.Status);
        Assert.True(mapping.Id > 0);
        await using var verification = CreateContext();
        var persisted = await verification.ModelProviderMappings.AsNoTracking().SingleAsync();
        Assert.Equal(mapping.Id, persisted.Id);
        Assert.Equal(seed.OpenAiProviderId, persisted.ProviderId);
        Assert.Equal(seed.OpenAiAssociationId, persisted.ModelProviderTypeAssociationId);
        Assert.Equal(17, persisted.RoutingPriority);
        Assert.Equal(1.25m, persisted.RoutingWeight);
        Assert.Equal("""{"temperature":0.2}""", persisted.ProviderOptions);
        Assert.Equal(3, await verification.Providers.CountAsync());
        Assert.Equal(4, await verification.ModelProviderTypeAssociations.CountAsync());
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public async Task SaveReturnsSnapshotDespiteConcurrentDeleteOrEnableAsync(
        bool creating, bool delete)
    {
        ModelMappingSeed seed = null!;
        var mappingId = 0;
        SeedData(context =>
        {
            seed = ModelMappingTestData.Seed(context);
            if (creating) return;

            var original = Mapping("original", seed.OpenAiProviderId, ModelMappingSeed.OpenAiModelId, seed.OpenAiAssociationId);
            context.ModelProviderMappings.Add(original);
            context.SaveChanges();
            mappingId = original.Id;
        });

        // Publication happens after commit and before the service returns to the endpoint.
        var bus = new Mock<IEventBus>();
        bus.Setup(value => value.PublishAsync(It.IsAny<ModelMappingChanged>(), It.IsAny<CancellationToken>()))
            .Returns(async (ModelMappingChanged message, CancellationToken token) =>
            {
                await using var other = CreateContext();
                var row = await other.ModelProviderMappings.SingleAsync(m => m.Id == message.MappingId, token);
                if (delete)
                    other.ModelProviderMappings.Remove(row);
                else
                    row.IsEnabled = true;
                await other.SaveChangesAsync(token);
            });
        var service = CreateService(CreateDbContextFactory(), bus.Object);
        var result = creating
            ? await service.AddMappingAsync(Mapping("saved", seed.GroqProviderId, ModelMappingSeed.GroqModelId,
                seed.GroqAssociationId, enabled: false))
            : await service.UpdateMappingAsync(mappingId, Patch("saved", seed.GroqProviderId, ModelMappingSeed.GroqModelId,
                seed.GroqAssociationId, enabled: false));

        Assert.Equal(ModelMappingWriteStatus.Success, result.Status);
        var saved = Assert.IsType<ModelProviderMapping>(result.Mapping);
        Assert.False(saved.IsEnabled);
        Assert.Equal(seed.GroqProviderId, saved.Provider.Id);
        Assert.Equal(seed.GroqAssociationId, saved.ModelProviderTypeAssociation.Id);
        Assert.Equal(seed.ModelId, saved.ModelProviderTypeAssociation.Model.Id);
        Assert.NotNull(saved.ModelProviderTypeAssociation.Model.Series);
        bus.Verify(value => value.PublishAsync(It.Is<ModelMappingChanged>(message =>
            message.MappingId == saved.Id && !message.IsEnabled), It.IsAny<CancellationToken>()), Times.Once);
        await using var verification = CreateContext();
        var current = await verification.ModelProviderMappings.AsNoTracking().SingleOrDefaultAsync();
        if (delete)
            Assert.Null(current);
        else
            Assert.True(current!.IsEnabled);
    }

    [Fact]
    public async Task DeleteBeforeSaveReturnsMissingWithoutPublishingAsync()
    {
        await using var database = new SqliteTestDatabase(new BeforeMappingUpdateInterceptor(delete: true));
        var mappingId = 0;
        database.Seed(context =>
        {
            var seed = ModelMappingTestData.Seed(context);
            var original = Mapping("original", seed.OpenAiProviderId, ModelMappingSeed.OpenAiModelId, seed.OpenAiAssociationId);
            context.ModelProviderMappings.Add(original);
            context.SaveChanges();
            mappingId = original.Id;
        });
        var bus = new Mock<IEventBus>();
        var service = CreateService(database.CreateDbContextFactory(), bus.Object);

        var result = await service.UpdateMappingAsync(mappingId, new ModelProviderMappingPatch { IsEnabled = false });

        Assert.Equal(ModelMappingWriteStatus.Missing, result.Status);
        bus.VerifyNoOtherCalls();
        await using var verification = database.CreateContext();
        Assert.False(await verification.ModelProviderMappings.AnyAsync());
    }

    [Fact]
    public async Task UpdateMappingAsync_PersistsEveryDurableFieldAndPreservesRelatedRowsAndCreatedAt()
    {
        ModelMappingSeed seed = null!;
        var createdAt = new DateTime(2025, 1, 2, 3, 4, 5, DateTimeKind.Utc);
        var previousUpdatedAt = createdAt.AddHours(1);
        var mappingId = 0;
        SeedData(context =>
        {
            seed = ModelMappingTestData.Seed(context);
            var mapping = Mapping(
                "before",
                seed.OpenAiProviderId,
                ModelMappingSeed.OpenAiModelId,
                seed.OpenAiAssociationId,
                priority: 100,
                weight: 1m,
                enabled: true,
                providerOptions: """{"old":true}""");
            mapping.CreatedAt = createdAt;
            mapping.UpdatedAt = previousUpdatedAt;
            context.ModelProviderMappings.Add(mapping);
            context.SaveChanges();
            mappingId = mapping.Id;
        });
        var service = CreateService(CreateDbContextFactory());

        var result = await service.UpdateMappingAsync(mappingId, Patch(
            "after",
            seed.GroqProviderId,
            ModelMappingSeed.GroqModelId,
            seed.GroqAssociationId,
            priority: 7,
            weight: 1.75m,
            enabled: false,
            providerOptions: """{"old":null,"route":"fallback"}"""));

        Assert.Equal(ModelMappingWriteStatus.Success, result.Status);
        await using var verification = CreateContext();
        var persisted = await verification.ModelProviderMappings.AsNoTracking().SingleAsync();
        Assert.Equal("after", persisted.ModelAlias);
        Assert.Equal(seed.GroqProviderId, persisted.ProviderId);
        Assert.Equal(ModelMappingSeed.GroqModelId, persisted.ProviderModelId);
        Assert.Equal(seed.GroqAssociationId, persisted.ModelProviderTypeAssociationId);
        Assert.False(persisted.IsEnabled);
        Assert.Equal(7, persisted.RoutingPriority);
        Assert.Equal(1.75m, persisted.RoutingWeight);
        Assert.Equal("""{"route":"fallback"}""", persisted.ProviderOptions);
        Assert.Equal(createdAt, persisted.CreatedAt);
        Assert.True(persisted.UpdatedAt > previousUpdatedAt);
        Assert.Equal(3, await verification.Providers.CountAsync());
        Assert.Equal(4, await verification.ModelProviderTypeAssociations.CountAsync());
    }

    [Theory]
    [InlineData("Shared-Alias", "SHARED-ALIAS")]
    [InlineData("ÉCHO", "écho")]
    [InlineData("🎧ÉCHO", "🎧écho")]
    public async Task AddMappingAsync_RejectsCaseInsensitiveAliasProviderDuplicateWithoutMutation(
        string stored, string requested)
    {
        ModelMappingSeed seed = null!;
        SeedData(context =>
        {
            seed = ModelMappingTestData.Seed(context);
            context.ModelProviderMappings.Add(Mapping(
                stored,
                seed.OpenAiProviderId,
                ModelMappingSeed.OpenAiModelId,
                seed.OpenAiAssociationId));
            context.SaveChanges();
        });
        var service = CreateService(CreateDbContextFactory());

        var originalCulture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("tr-TR");
            var result = await service.AddMappingAsync(Mapping(
                requested,
                seed.OpenAiProviderId,
                ModelMappingSeed.OpenAiModelId,
                seed.OpenAiAssociationId));
            Assert.Equal(ModelMappingWriteStatus.Conflict, result.Status);
        }
        finally
        {
            CultureInfo.CurrentCulture = originalCulture;
        }
        await AssertSingleMappingUnchangedAsync(stored, seed.OpenAiProviderId);
    }

    [Theory]
    [InlineData("disabled")]
    [InlineData("incompatible")]
    [InlineData("weight-low")]
    [InlineData("weight-high")]
    public async Task AddMappingAsync_RejectsInvalidMappingWithoutDurableMutation(string invalidChange)
    {
        ModelMappingSeed seed = null!;
        SeedData(context => seed = ModelMappingTestData.Seed(context));
        var attempted = Mapping(
            "not-created",
            seed.OpenAiProviderId,
            ModelMappingSeed.OpenAiModelId,
            seed.OpenAiAssociationId);
        switch (invalidChange)
        {
            case "disabled":
                attempted.ProviderModelId = ModelMappingSeed.DisabledModelId;
                attempted.ModelProviderTypeAssociationId = seed.DisabledAssociationId;
                break;
            case "incompatible":
                attempted.ProviderModelId = ModelMappingSeed.IncompatibleModelId;
                attempted.ModelProviderTypeAssociationId = seed.IncompatibleAssociationId;
                break;
            case "weight-low":
                attempted.RoutingWeight = 0.09m;
                break;
            case "weight-high":
                attempted.RoutingWeight = 2.01m;
                break;
        }

        var result = await CreateService(CreateDbContextFactory()).AddMappingAsync(attempted);

        Assert.Equal(ModelMappingWriteStatus.Invalid, result.Status);
        await using var verification = CreateContext();
        Assert.Empty(await verification.ModelProviderMappings.AsNoTracking().ToListAsync());
        Assert.Equal(3, await verification.Providers.CountAsync());
        Assert.Equal(4, await verification.ModelProviderTypeAssociations.CountAsync());
    }

    [Theory]
    [InlineData("disabled")]
    [InlineData("incompatible")]
    [InlineData("weight-low")]
    [InlineData("weight-high")]
    public async Task UpdateMappingAsync_RejectsInvalidChangesWithoutDurableMutation(string invalidChange)
    {
        ModelMappingSeed seed = null!;
        var mappingId = 0;
        SeedData(context =>
        {
            seed = ModelMappingTestData.Seed(context);
            var mapping = Mapping(
                "unchanged",
                seed.OpenAiProviderId,
                ModelMappingSeed.OpenAiModelId,
                seed.OpenAiAssociationId);
            context.ModelProviderMappings.Add(mapping);
            context.SaveChanges();
            mappingId = mapping.Id;
        });
        var attempted = Patch(
            "changed",
            seed.OpenAiProviderId,
            ModelMappingSeed.OpenAiModelId,
            seed.OpenAiAssociationId);
        attempted = invalidChange switch
        {
            "disabled" => attempted with
            {
                ProviderModelId = ModelMappingSeed.DisabledModelId,
                ModelProviderTypeAssociationId = seed.DisabledAssociationId
            },
            "incompatible" => attempted with
            {
                ProviderModelId = ModelMappingSeed.IncompatibleModelId,
                ModelProviderTypeAssociationId = seed.IncompatibleAssociationId
            },
            "weight-low" => attempted with { Weight = 0.09m },
            "weight-high" => attempted with { Weight = 2.01m },
            _ => throw new ArgumentOutOfRangeException(nameof(invalidChange))
        };

        var result = await CreateService(CreateDbContextFactory()).UpdateMappingAsync(mappingId, attempted);

        Assert.Equal(ModelMappingWriteStatus.Invalid, result.Status);
        await AssertSingleMappingUnchangedAsync("unchanged", seed.OpenAiProviderId);
    }

    [Theory]
    [InlineData("target", "TARGET")]
    [InlineData("ÉCHO", "écho")]
    public async Task UpdateMappingAsync_RejectsDuplicateAliasProviderWithoutDurableMutation(
        string stored, string requested)
    {
        ModelMappingSeed seed = null!;
        var mappingId = 0;
        SeedData(context =>
        {
            seed = ModelMappingTestData.Seed(context);
            var first = Mapping(
                "first",
                seed.OpenAiProviderId,
                ModelMappingSeed.OpenAiModelId,
                seed.OpenAiAssociationId);
            var second = Mapping(
                stored,
                seed.SecondOpenAiProviderId,
                ModelMappingSeed.OpenAiModelId,
                seed.OpenAiAssociationId);
            context.ModelProviderMappings.AddRange(first, second);
            context.SaveChanges();
            mappingId = first.Id;
        });

        var result = await CreateService(CreateDbContextFactory()).UpdateMappingAsync(mappingId, Patch(
            requested,
            seed.SecondOpenAiProviderId,
            ModelMappingSeed.OpenAiModelId,
            seed.OpenAiAssociationId));

        Assert.Equal(ModelMappingWriteStatus.Conflict, result.Status);
        await using var verification = CreateContext();
        var mappings = await verification.ModelProviderMappings.AsNoTracking()
            .OrderBy(mapping => mapping.Id).ToListAsync();
        Assert.Equal(["first", stored], mappings.Select(mapping => mapping.ModelAlias));
    }

    [Fact]
    public async Task AddMappingAsync_WhenSaveFails_LeavesDurableStateUnchanged()
    {
        var interceptor = new FailNextSaveChangesInterceptor();
        await using var database = new SqliteTestDatabase(interceptor);
        ModelMappingSeed seed = null!;
        database.Seed(context => seed = ModelMappingTestData.Seed(context));
        interceptor.FailNextSave();
        var mapping = Mapping(
            "not-created",
            seed.OpenAiProviderId,
            ModelMappingSeed.OpenAiModelId,
            seed.OpenAiAssociationId);

        var result = await CreateService(database.CreateDbContextFactory()).AddMappingAsync(mapping);

        Assert.Equal(ModelMappingWriteStatus.Failed, result.Status);
        await using var verification = database.CreateContext();
        Assert.Empty(await verification.ModelProviderMappings.AsNoTracking().ToListAsync());
        Assert.Equal(3, await verification.Providers.CountAsync());
        Assert.Equal(4, await verification.ModelProviderTypeAssociations.CountAsync());
    }

    [Fact]
    public async Task UpdateMappingAsync_WhenSaveFails_LeavesDurableStateUnchanged()
    {
        await using var database = new SqliteTestDatabase(new BeforeMappingUpdateInterceptor(delete: false));
        ModelMappingSeed seed = null!;
        var mappingId = 0;
        database.Seed(context =>
        {
            seed = ModelMappingTestData.Seed(context);
            var mapping = Mapping(
                "unchanged",
                seed.OpenAiProviderId,
                ModelMappingSeed.OpenAiModelId,
                seed.OpenAiAssociationId);
            context.ModelProviderMappings.Add(mapping);
            context.SaveChanges();
            mappingId = mapping.Id;
        });
        var result = await CreateService(database.CreateDbContextFactory()).UpdateMappingAsync(mappingId, Patch(
            "not-persisted",
            seed.GroqProviderId,
            ModelMappingSeed.GroqModelId,
            seed.GroqAssociationId,
            weight: 1.5m));

        Assert.Equal(ModelMappingWriteStatus.Failed, result.Status);
        await using var verification = database.CreateContext();
        var persisted = await verification.ModelProviderMappings.AsNoTracking().SingleAsync();
        Assert.Equal("unchanged", persisted.ModelAlias);
        Assert.Equal(seed.OpenAiProviderId, persisted.ProviderId);
        Assert.Equal(seed.OpenAiAssociationId, persisted.ModelProviderTypeAssociationId);
        Assert.Equal(3, await verification.Providers.CountAsync());
        Assert.Equal(4, await verification.ModelProviderTypeAssociations.CountAsync());
    }

    private async Task AssertSingleMappingUnchangedAsync(string alias, int providerId)
    {
        await using var verification = CreateContext();
        var mapping = await verification.ModelProviderMappings.AsNoTracking().SingleAsync();
        Assert.Equal(alias, mapping.ModelAlias);
        Assert.Equal(providerId, mapping.ProviderId);
        Assert.Equal(3, await verification.Providers.CountAsync());
        Assert.Equal(4, await verification.ModelProviderTypeAssociations.CountAsync());
    }

    internal static AdminModelProviderMappingService CreateService(
        IDbContextFactory<ConduitDbContext> factory, IEventBus? bus = null) =>
        new(
            new ModelProviderMappingRepository(
                factory,
                NullLogger<ModelProviderMappingRepository>.Instance),
            new ProviderRepository(factory, NullLogger<ProviderRepository>.Instance),
            new ModelRepository(factory, NullLogger<ModelRepository>.Instance),
            NullLogger<AdminModelProviderMappingService>.Instance, bus);

    private static ModelProviderMappingPatch Patch(
        string alias,
        int providerId,
        string providerModelId,
        int associationId,
        int priority = 100,
        decimal weight = 1m,
        bool enabled = true,
        string? providerOptions = null) =>
        new()
        {
            ModelAlias = alias,
            ProviderId = providerId,
            ProviderModelId = providerModelId,
            ModelProviderTypeAssociationId = associationId,
            Priority = priority,
            Weight = weight,
            IsEnabled = enabled,
            ProviderOptions = providerOptions is null ? default : new(StructuredJson.ParseObject(providerOptions))
        };

    internal static ModelProviderMapping Mapping(
        string alias,
        int providerId,
        string providerModelId,
        int associationId,
        int id = 0,
        int priority = 100,
        decimal weight = 1m,
        bool enabled = true,
        string? providerOptions = null) =>
        new()
        {
            Id = id,
            ModelAlias = alias,
            ProviderId = providerId,
            ProviderModelId = providerModelId,
            ModelProviderTypeAssociationId = associationId,
            RoutingPriority = priority,
            RoutingWeight = weight,
            IsEnabled = enabled,
            ProviderOptions = providerOptions
        };

    private sealed class BeforeMappingUpdateInterceptor(bool delete) : DbCommandInterceptor
    {
        public override async ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
        {
            if (!command.CommandText.TrimStart().StartsWith("UPDATE \"ModelProviderMappings\"", StringComparison.Ordinal))
                return result;
            if (!delete)
                throw new DbUpdateException("Injected conditional update failure.");

            await eventData.Context!.Set<ModelProviderMapping>().Where(mapping => mapping.ModelAlias == "original")
                .ExecuteDeleteAsync(cancellationToken);
            return result;
        }
    }

    private sealed class FailNextSaveChangesInterceptor : SaveChangesInterceptor
    {
        private int _failuresRemaining;

        public void FailNextSave() => _failuresRemaining = 1;

        public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
            DbContextEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default)
        {
            if (Interlocked.Exchange(ref _failuresRemaining, 0) == 1)
            {
                throw new DbUpdateException("Injected save failure.");
            }

            return base.SavingChangesAsync(eventData, result, cancellationToken);
        }
    }
}
