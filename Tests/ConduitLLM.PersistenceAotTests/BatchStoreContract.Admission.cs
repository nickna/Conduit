using ConduitLLM.Configuration.Entities;
using ConduitLLM.Persistence.Interfaces;
using Microsoft.Extensions.Options;
using Npgsql;

internal sealed partial class BatchStoreContract
{
    internal static IOptions<BatchAdmissionLimits> Limits => Options.Create(new BatchAdmissionLimits
    {
        MaxStoredBytesPerKey = 1_000, MaxFilesPerKey = 4, MaxOutstandingJobsPerKey = 2
    });

    private static BatchFile File(string id, int owner, BatchFilePurpose purpose = BatchFilePurpose.Input,
        long bytes = 123, string? objectKey = null, DateTime? created = null) => new()
    {
        Id = id, VirtualKeyId = owner, Purpose = purpose, ObjectKey = objectKey ?? $"private/{id}",
        FileName = $"{id}.jsonl", SizeBytes = bytes, CreatedAt = created ?? Created, ExpiresAt = DateTime.UtcNow.AddDays(30)
    };

    private Task<bool> TryAdmitAsync(string id, string input, int owner, int limit) =>
        store.TryCreateJobAsync(Job(id, input, owner), [Item(id, "A", 1), Item(id, "b", 2)], limit, token);

    private async Task FilteredPagesAsync()
    {
        var inputs = await store.ListFilesAsync(Owner, null, 10_001, true, true, token);
        Check(inputs.Single().Id == "new", "input filter hides tombstones, expired inputs and other owners");
        await store.CreateFileAsync(File("earliest", Owner, BatchFilePurpose.Output, created: Created.AddSeconds(-1)), token);
        var first = await store.ListFilesAsync(Owner, null, 2, true, false, token);
        Check(first.Select(f => f.Id).SequenceEqual(["earliest", "error"]), "ascending result page includes errors");
        var after = new BatchCursor(first[1].CreatedAt, first[1].Id);
        Check((await store.ListFilesAsync(Owner, after, 2, true, false, token)).Single().Id == "output",
            "ascending cursor breaks ties after filtering");
        Check((await store.ListFilesAsync(Owner, after, 2, false, false, token)).Single().Id == "earliest",
            "descending result cursor crosses timestamp boundary");
        Check((await store.ListFilesAsync(Owner, after, 2, true, null, token)).Select(f => f.Id).SequenceEqual(["new", "output"]),
            "unfiltered ascending cursor includes input");
        await RejectAsync<ArgumentOutOfRangeException>(() => store.ListFilesAsync(Owner, null, 10_002, false, null, token));
    }

    private async Task QuotasAsync()
    {
        const int owner = 51;
        var uploads = await RaceAsync(i => store.TryCreateFileAsync(File($"bytes-{i}", owner), 123, 4, token), files: true);
        Check(uploads.Count(ok => ok) == 1, "concurrent uploads cannot exceed the exact byte ceiling");
        var winner = (await store.ListFilesAsync(owner, null, 10, token)).Single();
        await UpdateOneAsync("""UPDATE "BatchFiles" SET "ExpiresAt" = now() - interval '1 hour' WHERE "VirtualKeyId" = 51""");
        Check(!await store.TryCreateFileAsync(File("fresh", owner), 245, 4, token), "expired retained bytes still count");
        Check(await store.TryDeleteFileAsync(owner, winner.Id, token), "release expired quota");
        Check(await store.TryCreateFileAsync(File("fresh", owner), 123, 1, token), "tombstone releases both quotas");
        Check(!await store.TryCreateFileAsync(File("too-many", owner), 1_000, 1, token), "caller file count cap");
        Check(!await store.TryCreateFileAsync(File("too-large", owner, bytes: 878), long.MaxValue, int.MaxValue, token),
            "caller cannot raise configured byte cap");
        await store.CreateFileAsync(File("exact", owner, bytes: 877), token);
        await RejectAsync<InvalidOperationException>(() => FileAsync("over-configured", owner));

        // Completion must remain possible after the last byte or file slot was used.
        await FileAsync("result-a", owner, BatchFilePurpose.Output);
        await FileAsync("error-a", owner, BatchFilePurpose.Error);
        await FileAsync("result-b", owner, BatchFilePurpose.Output);
        Check(await store.TryDeleteFileAsync(owner, "exact", token), "free bytes while retaining four files");
        Check(!await store.TryCreateFileAsync(File("too-many", owner), long.MaxValue, int.MaxValue, token),
            "configured count includes results and errors");
        Check(await store.TryDeleteFileAsync(owner, "result-b", token), "free one file slot");
        Check(!await store.TryCreateFileAsync(File("too-large", owner, bytes: 632), long.MaxValue, int.MaxValue, token),
            "retained result and error bytes count toward later uploads");

        var jobs = await RaceAsync(i => TryAdmitAsync($"limited-{i}", "fresh", owner, 1));
        Check(jobs.Count(ok => ok) == 1, "concurrent admissions cannot exceed the outstanding job ceiling");
        Check((await store.ListJobsAsync(owner, null, 10, token)).Count == 1, "rejected jobs left no rows");
        Check(await TryAdmitAsync("last-slot", "fresh", owner, int.MaxValue), "configured second job slot");
        Check(!await TryAdmitAsync("over-limit", "fresh", owner, int.MaxValue), "caller cannot raise configured job cap");
        await RejectAsync<InvalidOperationException>(() => AdmitAsync("over-default", "fresh", owner));
        Check(await store.TryCreateFileAsync(File("independent", 52), 123, 1, token), "independent owner file budget");
        Check(await TryAdmitAsync("independent", "independent", 52, 1), "independent owner job budget");
    }

    private async Task LegacyRouteAsync()
    {
        // Old rows lack all three values. They must remain readable for reconciliation,
        // while a partially written route must fail at the database boundary too.
        try
        {
            await UpdateOneAsync("""UPDATE "BatchJobs" SET "AccountFingerprint" = NULL WHERE "Id" = 'second'""");
            throw new InvalidOperationException("The database accepted a partial route snapshot.");
        }
        catch (PostgresException e) when (e.SqlState == PostgresErrorCodes.CheckViolation &&
                                          e.ConstraintName == "CK_BatchJobs_RouteSnapshot") { }
        await UpdateOneAsync("""
            UPDATE "BatchJobs" SET "AccountFingerprint" = NULL, "MaximumOutputTokens" = NULL,
                "DefaultOutputTokens" = NULL WHERE "Id" = 'second'
            """);
        Check(await store.GetJobAsync(Owner, "second", token) is
            { AccountFingerprint: null, MaximumOutputTokens: null, DefaultOutputTokens: null },
            "legacy route is readable without inventing admission policy");
    }

    private async Task OrphansAsync()
    {
        const int owner = 53;
        Check((await store.TombstoneOrphansAsync([], token)).Count == 0, "empty cleanup page");
        var keys = Enumerable.Range(0, 496).Select(i => $"private/orphan-{i}")
            .Concat(["private/input", "private/new", "private/orphan", "private/orphan"]).ToArray();
        await RejectAsync<ArgumentOutOfRangeException>(() => store.TombstoneOrphansAsync([.. keys, "overflow"], token));
        await RejectAsync<ArgumentException>(() => store.TombstoneOrphansAsync(["private/invalid-page", " "], token));
        Check(!await store.IsObjectDeletedAsync("private/invalid-page", token), "validate before reserving any object");
        var expected = keys.Where(key => key != "private/new").ToHashSet(StringComparer.Ordinal);
        var safe = await store.TombstoneOrphansAsync(keys, token);
        Check(safe.Count == expected.Count && expected.SetEquals(safe),
            "full cleanup page includes new and existing tombstones once, excluding live objects");
        var retry = await store.TombstoneOrphansAsync(["private/new", "private/orphan"], token);
        Check(retry.Single() == "private/orphan", "retry interrupted physical deletion without returning unrelated keys");
        await RejectAsync<InvalidOperationException>(() => FileAsync("orphan", owner));
        await RejectAsync<InvalidOperationException>(() => store.CreateFileAsync(File("input", owner, objectKey: "private/different"), token));
        await RejectAsync<InvalidOperationException>(() => store.CreateFileAsync(File("other-id", owner, objectKey: "private/new"), token));

        // Simulate a publisher that was still running when the orphan grace period elapsed.
        // Whichever insert wins must permanently exclude the opposite outcome.
        var race = await RaceAsync(async i =>
        {
            if (i != 0)
            {
                string[] overlapping = ["private/racing", "private/race-a", "private/race-b", "private/new"];
                if (i % 2 == 0) Array.Reverse(overlapping);
                var purge = await store.TombstoneOrphansAsync(overlapping, token);
                Check(purge.Contains("private/race-a") && purge.Contains("private/race-b") && !purge.Contains("private/new"),
                    "overlapping cleanup pages preserve registered objects");
                return purge.Contains("private/racing");
            }
            try { return await store.TryCreateFileAsync(File("racing", owner), 123, 1, token); }
            catch (InvalidOperationException) { return false; }
        }, files: true);
        var published = race[0];
        Check(race.Skip(1).All(purge => purge != published), "cleanup and publication are mutually exclusive");
        Check((await store.GetFileAsync(owner, "racing", token) is not null) == published, "publication result is durable");
        Check(await store.IsObjectDeletedAsync("private/racing", token) != published, "cleanup result is durable");
    }
}
