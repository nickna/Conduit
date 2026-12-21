using ConduitLLM.Configuration;
using ConduitLLM.Configuration.Entities;
using ConduitLLM.Tests.Configuration.Data;
using ConduitLLM.Tests.Helpers;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

using Npgsql;

namespace ConduitLLM.Tests.Configuration.Migrations;

[Collection("MigrationEnvironment")]
[Trait("Component", "ReleaseMigration")]
public sealed class ModelMappingAliasMigrationTests
{
    private const string PreviousMigration = "20261214025428_AddModelCostCatalogSources";
    private const string Migration = "20261221013457_EnforceMappingAliasUniqueness";

    [SkippableFact]
    public async Task Upgrade_UnicodeKeySpansCanonicalModels_RequiresRepairAcrossProviders()
    {
        await using var database = await ReleaseMigrationCommandTests.TemporaryDatabase.CreateAsync();
        using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        var token = deadline.Token;
        var options = new DbContextOptionsBuilder<ConduitDbContext>().UseNpgsql(database.ConnectionString).Options;
        await using var context = new ConduitDbContext(options);
        var migrator = context.GetService<IMigrator>();
        await migrator.MigrateAsync(PreviousMigration, token);
        var seed = ModelMappingTestData.Seed(context);
        var meta = new Provider
        {
            ProviderName = "Meta", ProviderType = ProviderType.Meta, IsEnabled = true
        };
        context.Providers.Add(meta);
        await context.SaveChangesAsync(token);
        await context.Database.ExecuteSqlAsync($"""
            INSERT INTO "ModelProviderMappings"
                ("ModelAlias", "ProviderId", "ProviderModelId", "ModelProviderTypeAssociationId",
                 "IsEnabled", "RoutingPriority", "RoutingWeight", "CreatedAt", "UpdatedAt")
            VALUES ('Straße', {seed.OpenAiProviderId}, {ModelMappingSeed.OpenAiModelId}, {seed.OpenAiAssociationId},
                    true, 100, 1, now(), now()),
                   ('STRASSE', {meta.Id}, {ModelMappingSeed.IncompatibleModelId}, {seed.IncompatibleAssociationId},
                    true, 10, 1, now(), now())
            """, token);
        var rows = context.ModelProviderMappings.AsNoTracking().OrderBy(m => m.Id)
            .Select(m => new { m.Id, m.ModelAlias, m.ProviderId, m.ModelProviderTypeAssociationId });
        var before = await rows.ToArrayAsync(token);

        var rejected = await Assert.ThrowsAsync<PostgresException>(() => migrator.MigrateAsync(Migration, token));
        Assert.Equal(PostgresErrorCodes.CheckViolation, rejected.SqlState);
        Assert.Contains("canonical model", rejected.MessageText);
        Assert.Equal(PreviousMigration, (await context.Database.GetAppliedMigrationsAsync(token)).Last());
        Assert.Equal(before, await rows.ToArrayAsync(token));

        // Different providers may share a key when they serve the same canonical model.
        await context.Database.ExecuteSqlAsync($"""
            UPDATE "ModelProviderMappings" SET "ProviderId" = {seed.GroqProviderId},
                "ProviderModelId" = {ModelMappingSeed.GroqModelId}, "ModelProviderTypeAssociationId" = {seed.GroqAssociationId}
            WHERE "ProviderId" = {meta.Id}
            """, token);
        var repaired = await rows.ToArrayAsync(token);
        await migrator.MigrateAsync(Migration, token);
        Assert.Equal(repaired, await rows.ToArrayAsync(token));
    }

    [SkippableFact]
    public async Task AliasCollisionRequiresExplicitRepairAndDowngradeRestoresExactUniqueness()
    {
        await using var database = await ReleaseMigrationCommandTests.TemporaryDatabase.CreateAsync();
        using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        var token = deadline.Token;
        var options = new DbContextOptionsBuilder<ConduitDbContext>().UseNpgsql(database.ConnectionString).Options;
        await using var context = new ConduitDbContext(options);
        var migrator = context.GetService<IMigrator>();
        await migrator.MigrateAsync(PreviousMigration, token);
        var seed = ModelMappingTestData.Seed(context);

        // These writes bypass Admin and use only columns present before the migration.
        Task<int> InsertAsync(string alias, bool enabled) => context.Database.ExecuteSqlAsync($"""
            INSERT INTO "ModelProviderMappings"
                ("ModelAlias", "ProviderId", "ProviderModelId", "ModelProviderTypeAssociationId",
                 "IsEnabled", "RoutingPriority", "RoutingWeight", "CreatedAt", "UpdatedAt")
            VALUES ({alias}, {seed.OpenAiProviderId}, {ModelMappingSeed.OpenAiModelId}, {seed.OpenAiAssociationId},
                    {enabled}, 100, 1, now(), now())
            """, token);

        var rows = context.ModelProviderMappings.AsNoTracking().OrderBy(m => m.Id)
            .Select(m => new { m.Id, m.ModelAlias, m.ProviderId, m.IsEnabled });
        await InsertAsync("Écho", enabled: false);
        await InsertAsync("écho", enabled: true);
        var before = await rows.ToArrayAsync(token);

        var rejected = await Assert.ThrowsAsync<PostgresException>(() => migrator.MigrateAsync(Migration, token));
        Assert.Equal(PostgresErrorCodes.CheckViolation, rejected.SqlState);
        Assert.Contains("ModelProviderMappings", rejected.MessageText);
        Assert.Equal(PreviousMigration, (await context.Database.GetAppliedMigrationsAsync(token)).Last());
        Assert.Equal(before, await rows.ToArrayAsync(token));

        // Both spellings may coexist on separate providers. Preserve both original rows.
        Assert.Equal(1, await context.Database.ExecuteSqlAsync($"""
            UPDATE "ModelProviderMappings" SET "ProviderId" = {seed.SecondOpenAiProviderId} WHERE "Id" = {before[1].Id}
            """, token));
        var repaired = await rows.ToArrayAsync(token);
        await migrator.MigrateAsync(Migration, token);
        Assert.Equal(repaired, await rows.ToArrayAsync(token));
        var duplicate = await Assert.ThrowsAsync<PostgresException>(() => InsertAsync("écho", enabled: true));
        Assert.Equal(PostgresErrorCodes.UniqueViolation, duplicate.SqlState);
        Assert.Equal("IX_ModelProviderMappings_ModelAlias_ProviderId", duplicate.ConstraintName);

        await migrator.MigrateAsync(PreviousMigration, token);
        Assert.Equal(repaired, await rows.ToArrayAsync(token));
        Assert.Equal(1, await InsertAsync("écho", enabled: true));
        var exact = await Assert.ThrowsAsync<PostgresException>(() => InsertAsync("écho", enabled: true));
        Assert.Equal(PostgresErrorCodes.UniqueViolation, exact.SqlState);
    }
}
