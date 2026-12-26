using ConduitLLM.Configuration;
using ConduitLLM.Configuration.Entities;
using ConduitLLM.Configuration.Enums;
using ConduitLLM.Configuration.Repositories;
using ConduitLLM.Persistence;
using ConduitLLM.Persistence.Funding;
using ConduitLLM.Persistence.Interfaces;
using ConduitLLM.Persistence.Npgsql;
using ConduitLLM.Tests.Configuration.Data;
using ConduitLLM.Tests.TestInfrastructure;

using Microsoft.EntityFrameworkCore;

using Npgsql;

namespace ConduitLLM.Tests.Configuration.Migrations;

[Collection("MigrationEnvironment")]
[Trait("Component", "ReleaseMigration")]
public sealed class FundingLedgerTests
{
    [SkippableFact]
    public async Task Funding_ConcurrentDeliveryAndMixedWriters_PreserveReceiptsAndCommitOrder()
    {
        await using var database = await ReleaseMigrationCommandTests.TemporaryDatabase.CreateAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        var ct = timeout.Token;
        var options = new DbContextOptionsBuilder<ConduitDbContext>().UseNpgsql(database.ConnectionString).Options;
        await using var db = new ConduitDbContext(options);
        await db.Database.MigrateAsync(ct);
        await using var source = NpgsqlDataSource.Create(database.ConnectionString);
        var funding = new NpgsqlFundingStore(source);
        var admission = new NpgsqlFundingAdmissionReader(source);
        var group = new VirtualKeyGroup { GroupName = "Test", ExternalGroupId = "customer" };
        var other = new VirtualKeyGroup { GroupName = "Other", ExternalGroupId = "other-customer" };
        var key = new VirtualKey { KeyName = "Test", VirtualKeyGroup = group, KeyHash = "fixture" };
        db.VirtualKeys.Add(key);
        db.VirtualKeyGroups.Add(other);
        await db.SaveChangesAsync(ct);
        Assert.Null(await admission.ReadForKeyAsync(key.Id, ct));

        var scope = new FundingScope(group.Id, "wallet", "test");
        var binding = new FundingBinding("binding", 1, "customer");
        var purchase = new FundingOperation(binding, "im:test:1", 1, 10m, "purchase", "payment", "checkout");
        Assert.Null(await funding.PostAsync(scope, purchase, ct));
        await db.Database.ExecuteSqlAsync($"""
            INSERT INTO "FundingBindings" ("VirtualKeyGroupId","BindingId","BindingVersion","WalletId","ExternalGroupId","Environment","ServiceId")
            VALUES ({group.Id},'binding',1,'wallet-1','customer','test','wallet'),
                   ({other.Id},'other',1,'wallet-2','other-customer','test','wallet')
            """, ct);
        var initialAdmission = Assert.IsType<FundingAdmission>(await admission.ReadForKeyAsync(key.Id, ct));
        Assert.False(initialAdmission.IsCurrent);
        Assert.Equal(scope.Environment, initialAdmission.Environment);
        Assert.Equal(binding, initialAdmission.Binding);
        Assert.Null(await funding.PostAsync(scope with { Environment = "elsewhere" }, purchase, ct));
        Assert.Null(await funding.ReadStateAsync(scope with { ServiceId = "another" }, ct));
        await Assert.ThrowsAsync<FundingConflictException>(() =>
            funding.PostAsync(scope, purchase with { Binding = binding with { Version = 2 } }, ct));
        await Assert.ThrowsAsync<FundingConflictException>(() =>
            funding.PostAsync(scope, purchase with { WalletSequence = 2 }, ct));

        var replies = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => funding.PostAsync(scope, purchase, ct)));
        var first = Assert.IsType<FundingReceipt>(replies[0]);
        Assert.All(replies, receipt => Assert.Equal(first, receipt));
        Assert.Equal(1, first.PostingSequence);
        Assert.Equal(10m, first.BalanceAfter);
        await Assert.ThrowsAsync<FundingConflictException>(() =>
            funding.PostAsync(scope, purchase with { CorrelationId = "changed" }, ct));
        await Assert.ThrowsAsync<FundingConflictException>(() =>
            funding.PostAsync(scope, purchase with { Amount = 12m }, ct));

        // Reusing an operation across bindings fails after the increment. Everything must roll back.
        var otherScope = scope with { GroupId = other.Id };
        var otherBinding = new FundingBinding("other", 1, "other-customer");
        await Assert.ThrowsAsync<FundingConflictException>(() =>
            funding.PostAsync(otherScope, purchase with { Binding = otherBinding }, ct));
        Assert.Null(await funding.ReadReceiptAsync(otherScope, purchase.OperationId, ct));
        var unchanged = await funding.ReadStateAsync(otherScope, ct);
        Assert.Equal(0, unchanged!.WalletSequence);
        Assert.Equal(0, unchanged.PostingSequence);
        Assert.Equal(0m, unchanged.Balance);

        await funding.SetHealthAsync(scope, binding, 1, 1, DateTime.UtcNow.AddSeconds(40), ct);
        Assert.True((await admission.ReadForKeyAsync(key.Id, ct))!.IsCurrent);
        await Assert.ThrowsAsync<FundingConflictException>(() =>
            funding.SetHealthAsync(scope, binding, 1, 1, DateTime.UtcNow.AddSeconds(40), ct));
        await Assert.ThrowsAsync<FundingConflictException>(() =>
            funding.SetHealthAsync(scope, binding, 1, 2, DateTime.UtcNow.AddMinutes(10), ct));

        IVirtualKeyRuntimeStore managed = new EfVirtualKeyRuntimeStore(new TestDbContextFactory(() => new ConduitDbContext(options)));
        IVirtualKeyRuntimeStore native = new NpgsqlVirtualKeyRuntimeStore(source);
        var hour = new DateTime(2026, 7, 5, 10, 0, 0, DateTimeKind.Utc);
        var usage = new VirtualKeyBalanceAdjustment(group.Id, -0.004m, "usage", "Gateway",
            VirtualKeyBalanceReferenceType.VirtualKey, "1", "spend:1", hour);
        Assert.True((await managed.AdjustBalanceAsync(usage, ct)).Applied);
        Assert.False((await native.AdjustBalanceAsync(usage, ct)).Applied);
        var initial = await funding.ReadPostingsAsync(scope, null, null, 1, ct);
        Assert.Equal(2, initial!.Through);
        Assert.Equal(1, initial.NextAfter);
        Assert.Equal(purchase.OperationId, Assert.Single(initial.Items).OperationId);
        var snapshot = await funding.ReadStateAsync(scope, ct);
        Assert.Equal(9.996m, snapshot!.Balance);
        Assert.Equal(1, snapshot.WalletSequence);

        var reversal = new FundingOperation(binding, "im:test:2", 2, -10m, "reversal", "dispute", "case");
        var removed = await funding.PostAsync(scope, reversal, ct);
        Assert.Equal(-0.004m, removed!.BalanceAfter);
        Assert.False((await admission.ReadForKeyAsync(key.Id, ct))!.IsCurrent);
        await Assert.ThrowsAsync<FundingConflictException>(() =>
            funding.SetHealthAsync(scope, binding, 1, 2, DateTime.UtcNow.AddSeconds(30), ct));

        // The first page fixed the high-water mark before the reversal arrived.
        var next = await funding.ReadPostingsAsync(scope, initial.NextAfter, initial.Through, 10, ct);
        var debit = Assert.Single(next!.Items);
        Assert.Equal(2, next.NextAfter);
        Assert.Equal(-0.004m, debit.Amount);
        Assert.Equal(9.996m, debit.BalanceAfter);
        Assert.Equal(hour, debit.BillingWindowStartUtc);
        Assert.Equal("spend:1", debit.UsageReference);
        Assert.Empty((await funding.ReadPostingsAsync(scope, next.NextAfter, initial.Through, 10, ct))!.Items);
        await Assert.ThrowsAsync<FundingConflictException>(() => funding.ReadPostingsAsync(scope, 0, 99, 1, ct));

        var restored = reversal with { OperationId = "im:test:3", WalletSequence = 3, Amount = 10m, Reason = "restoration" };
        await funding.PostAsync(scope, restored, ct);
        await Task.WhenAll(Enumerable.Range(0, 12).Select(index =>
            (index % 2 == 0 ? native : managed).AdjustBalanceAsync(usage with
            {
                Amount = -0.00000001m, IdempotencyKey = $"claim:{index}",
                ReferenceType = VirtualKeyBalanceReferenceType.System
            }, ct)));
        Assert.Equal(first, await funding.ReadReceiptAsync(scope, purchase.OperationId, ct));
        Assert.Equal(first, await funding.PostAsync(scope, purchase, ct));
        var all = await funding.ReadPostingsAsync(scope, 0, null, 100, ct);
        Assert.Equal(16, all!.Through);
        Assert.Equal(16, all.Items.Count);
        Assert.Equal(16, all.Items.Select(row => row.TransactionId).Distinct().Count());
        decimal balance = 0;
        long sequence = 0;
        foreach (var row in all.Items)
        {
            Assert.Equal(++sequence, row.Sequence);
            balance += row.Amount;
            Assert.Equal(balance, row.BalanceAfter);
        }
        Assert.Equal(9.99599988m, balance);
        var persisted = await db.VirtualKeyGroups.AsNoTracking().SingleAsync(g => g.Id == group.Id, ct);
        Assert.Equal(balance, persisted.Balance);
        Assert.Equal(0.00400012m, persisted.LifetimeSpent);
        Assert.Equal(3, (await funding.ReadStateAsync(scope, ct))!.WalletSequence);

        // Exercise the same ledger projection used by the Admin refund service.
        persisted.Balance += 0.001m;
        db.ChangeTracker.Clear();
        db.VirtualKeyGroups.Update(persisted);
        db.VirtualKeyGroupTransactions.Add(new VirtualKeyGroupTransaction
        {
            VirtualKeyGroupId = group.Id, TransactionType = TransactionType.Refund, ReferenceType = ReferenceType.Manual,
            ReferenceId = debit.TransactionId.ToString(System.Globalization.CultureInfo.InvariantCulture),
            Description = "correction", BalanceAfter = persisted.Balance, Amount = 0.001m
        });
        await db.SaveChangesAsync(ct);
        var refund = Assert.Single((await funding.ReadPostingsAsync(scope, 16, null, 10, ct))!.Items);
        Assert.Equal("usageRefund", refund.Origin);
        Assert.Equal(debit.TransactionId.ToString(System.Globalization.CultureInfo.InvariantCulture), refund.ReferenceId);
        Assert.Equal(0.001m, refund.Amount);
        Assert.Equal("correction", refund.Reason);
    }
}
