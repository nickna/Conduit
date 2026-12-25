using ConduitLLM.Configuration;
using ConduitLLM.Configuration.Entities;
using ConduitLLM.Configuration.Enums;
using ConduitLLM.Tests.Configuration.Data;

using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

using Npgsql;

namespace ConduitLLM.Tests.Configuration.Migrations;

[Collection("MigrationEnvironment")]
[Trait("Component", "ReleaseMigration")]
public sealed class FundingExportMigrationTests
{
    private const string Previous = "20261221013457_EnforceMappingAliasUniqueness";
    private const string Migration = "20261224000000_AddFundingAndPostingExport";

    [SkippableFact]
    public async Task Enrollment_RejectsIdentitiesThatFundingRequestsCannotUse()
    {
        await using var database = await ReleaseMigrationCommandTests.TemporaryDatabase.CreateAsync();
        using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        var token = deadline.Token;
        var options = new DbContextOptionsBuilder<ConduitDbContext>().UseNpgsql(database.ConnectionString).Options;
        await using var context = new ConduitDbContext(options);
        await context.Database.MigrateAsync(token);

        var group = new VirtualKeyGroup { GroupName = "Legacy", ExternalGroupId = "owner " };
        context.VirtualKeyGroups.Add(group);
        await context.SaveChangesAsync(token);

        Task<int> BindAsync(string bindingId) => context.Database.ExecuteSqlAsync($"""
            INSERT INTO "FundingBindings"
                ("VirtualKeyGroupId", "ExternalGroupId", "BindingId", "BindingVersion", "WalletId", "Environment", "ServiceId")
            VALUES ({group.Id}, {group.ExternalGroupId}, {bindingId}, 1, 'wallet', 'test', 'service')
            """, token);

        var paddedOwner = await Assert.ThrowsAsync<PostgresException>(() => BindAsync("binding"));
        Assert.Equal(PostgresErrorCodes.CheckViolation, paddedOwner.SqlState);

        // A failed enrollment must leave the legacy group editable.
        group.ExternalGroupId = "owner";
        await context.SaveChangesAsync(token);
        var paddedBinding = await Assert.ThrowsAsync<PostgresException>(() => BindAsync("\tbinding"));
        Assert.Equal(PostgresErrorCodes.CheckViolation, paddedBinding.SqlState);
        Assert.Equal(1, await BindAsync("binding"));

        var duplicate = new VirtualKeyGroup { GroupName = "New", ExternalGroupId = "owner" };
        context.VirtualKeyGroups.Add(duplicate);
        var conflict = await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync(token));
        var violation = Assert.IsType<PostgresException>(conflict.InnerException);
        Assert.Equal(PostgresErrorCodes.CheckViolation, violation.SqlState);
        Assert.Equal("protect_funding_owner", violation.ConstraintName);
    }

    [SkippableFact]
    public async Task Upgrade_ExistingLedger_StartsAtVerifiedCheckpointAndProtectsBinding()
    {
        await using var database = await ReleaseMigrationCommandTests.TemporaryDatabase.CreateAsync();
        using var deadline = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        var token = deadline.Token;
        var options = new DbContextOptionsBuilder<ConduitDbContext>().UseNpgsql(database.ConnectionString).Options;
        await using var context = new ConduitDbContext(options);
        var migrator = context.GetService<IMigrator>();
        await migrator.MigrateAsync(Previous, token);

        var group = new VirtualKeyGroup
        {
            GroupName = "First", ExternalGroupId = "owner", Balance = 5m, LifetimeCreditsAdded = 5m,
            Transactions =
            [
                new VirtualKeyGroupTransaction
                {
                    TransactionType = TransactionType.Credit, Amount = 5m, BalanceAfter = 5m,
                    ReferenceType = ReferenceType.Initial
                }
            ]
        };
        var duplicate = new VirtualKeyGroup { GroupName = "Other", ExternalGroupId = "owner" };
        context.VirtualKeyGroups.AddRange(group, duplicate);
        await context.SaveChangesAsync(token);
        await migrator.MigrateAsync(Migration, token);
        await migrator.MigrateAsync(Previous, token);
        await migrator.MigrateAsync(Migration, token);
        Assert.Equal(1, await context.VirtualKeyGroupTransactions.CountAsync(t => t.VirtualKeyGroupId == group.Id, token));
        Assert.Equal(0, await context.Database.SqlQuery<int>(
            $"""SELECT count(*)::int AS "Value" FROM "GroupPostings" WHERE "VirtualKeyGroupId" = {group.Id}""")
            .SingleAsync(token));

        Task<int> BindAsync() => context.Database.ExecuteSqlAsync($"""
            INSERT INTO "FundingBindings"
                ("VirtualKeyGroupId", "ExternalGroupId", "BindingId", "BindingVersion", "WalletId", "Environment", "ServiceId")
            VALUES ({group.Id}, 'owner', 'binding', 1, 'wallet', 'test', 'service')
            """, token);

        static async Task RejectAsync(Func<Task> action)
        {
            var error = await Assert.ThrowsAsync<PostgresException>(action);
            Assert.Equal(PostgresErrorCodes.CheckViolation, error.SqlState);
        }

        await RejectAsync(BindAsync);
        await context.Database.ExecuteSqlAsync($"""
            UPDATE "VirtualKeyGroups" SET "ExternalGroupId" = 'other' WHERE "Id" = {duplicate.Id}
            """, token);

        // An ordinary writer can still change the group between upgrade and enrollment.
        await context.Database.ExecuteSqlAsync($"""
            UPDATE "VirtualKeyGroups" SET "Balance" = 4.996 WHERE "Id" = {group.Id};
            INSERT INTO "VirtualKeyGroupTransactions"
                ("VirtualKeyGroupId", "TransactionType", "Amount", "BalanceAfter", "ReferenceType", "InitiatedBy", "CreatedAt", "IsDeleted")
            VALUES ({group.Id}, 2, 0.004, 4.996, 2, 'Gateway', now(), false)
            """, token);
        Assert.Equal(1, await BindAsync());
        Assert.True(await context.Database.SqlQuery<bool>($"""
            SELECT "OpeningBalance" = 4.996 AND "OpeningSequence" = 1 AND "WalletSequence" = 0
                AND "AdmissionUntil" IS NULL AS "Value" FROM "FundingBindings" WHERE "VirtualKeyGroupId" = {group.Id}
            """).SingleAsync(token));

        await RejectAsync(() => context.Database.ExecuteSqlAsync($"""
            UPDATE "VirtualKeyGroups" SET "ExternalGroupId" = 'changed' WHERE "Id" = {group.Id}
            """, token));
        await RejectAsync(() => context.Database.ExecuteSqlAsync($"""
            UPDATE "VirtualKeyGroups" SET "ExternalGroupId" = 'owner' WHERE "Id" = {duplicate.Id}
            """, token));
        await RejectAsync(() => context.Database.ExecuteSqlAsync($"""
            UPDATE "VirtualKeyGroups" SET "Balance" = 10 WHERE "Id" = {group.Id}
            """, token));
        await RejectAsync(() => context.Database.ExecuteSqlAsync($"""
            UPDATE "FundingBindings" SET "WalletSequence" = 1 WHERE "VirtualKeyGroupId" = {group.Id}
            """, token));
        await RejectAsync(() => context.Database.ExecuteSqlAsync($"""
            DELETE FROM "GroupPostings" WHERE "VirtualKeyGroupId" = {group.Id}
            """, token));
        await RejectAsync(() => migrator.MigrateAsync(Previous, token));
        Assert.Equal(Migration, (await context.Database.GetAppliedMigrationsAsync(token)).Last());
        Assert.Equal(4.996m, await context.VirtualKeyGroups.AsNoTracking()
            .Where(g => g.Id == group.Id).Select(g => g.Balance).SingleAsync(token));
    }
}
