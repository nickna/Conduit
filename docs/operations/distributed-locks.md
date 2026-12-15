# PostgreSQL distributed locks

Gateway and Admin use [session advisory locks](../../Shared/ConduitLLM.Persistence.Composition/Services/PostgresDistributedLockProvider.cs)
to keep replicas from starting the same operation concurrently. Each holder
keeps a dedicated PostgreSQL connection until its work stops. Redis leader
election and the [migration lock](deployment/migration-deployment-strategy.md)
are separate mechanisms.

## Investigate a skipped or stalled operation

1. Check `conduit_distributed_lock_acquisitions_total` by `operation` and
   `outcome`. A `busy` result means another holder owns that key. Scheduled
   media cleanup and metadata sync skip the run, manual metadata sync returns
   HTTP 409, and budget alerts skip that threshold. Permanent media deletion
   and restore require ownership. Discovery warming skips a busy key but can
   proceed without coordination if the lock service is unavailable.
2. For `error` or sustained wait times, check database connectivity and pool
   capacity. Even an immediate lock attempt must obtain a connection first.
   Each process can use up to **32 sessions per lock connection string** in
   addition to its [application pool](postgresql-connection-configuration.md#pool-ownership).
   Connection and command timeouts are five seconds.
3. Compare the [wait, hold, loss and release metrics](../../Shared/ConduitLLM.Core/Metrics/DistributedLockMetrics.cs)
   with the job logs and current database sessions. An idle pooled connection
   can outlive a lock. This read-only query distinguishes holders from idle
   sessions and waiters.

```sql
SELECT a.pid, a.state, a.wait_event, l.granted
FROM pg_stat_activity AS a
LEFT JOIN pg_locks AS l ON l.pid = a.pid AND l.locktype = 'advisory'
WHERE a.application_name = 'conduit-distributed-lock';
```

A granted lock has `granted = true`, a waiter has `false`, and a session with
no advisory lock has `NULL`. Media cleanup has a 30-minute cancellation
deadline and metadata sync has 15 minutes. Cancellation asks callers to stop.
A healthy session stays locked while work that ignores cancellation finishes.

**Do not terminate a database session to drain a job.** Session loss cancels
further work asynchronously. A storage request or notification already in
flight may still finish. If a lock is lost or release fails, confirm the
operation's terminal state and check for completed side effects before retrying.

## Change lock implementations or roll back

Use a full drain when crossing between expiring leases and session ownership.
Even with the same [numeric key](../../Shared/ConduitLLM.Core/Services/PostgresLockIdentity.cs),
an older worker may continue after its lease expires.

1. Retain the previous images. On every replica, pause media and metadata
   schedules, manual cleanup, hard deletes, restores, virtual-key deletion,
   manual sync, budget alert producers and startup warming.
2. Wait for requests, jobs and warmers to finish. If a worker cannot stop,
   keep triggers paused and verify the owning process has exited. An empty
   lock query alone cannot establish completion.
3. Replace both hosts across the cluster. Verify a single canary operation
   completes and a second instance respects contention on the same key.
   Check that canceled jobs stop before the next batch, locks release and
   the pool has capacity before restoring the paused triggers.
4. If work overlaps or ownership is lost, keep triggers paused, repeat the
   drain and restore the previous images.

## Validate in isolation

The [lock workflow](../../.github/workflows/distributed-lock.yml) runs real
PostgreSQL and Redis integration tests plus managed and NativeAOT builds of
the [lock probe](../../tools/ConduitLLM.LockProbe/Program.cs). Use disposable
services only. The tests deliberately interrupt database sessions.

With Docker available, run the integration suite from the repository root.
Leave `CONDUIT_LOCK_TEST_POSTGRES` and `CONDUIT_LOCK_TEST_REDIS` unset to
let the [fixture](../../Tests/ConduitLLM.IntegrationTests/Infrastructure/PostgresLockTestContainerFixture.cs)
create both containers.

```sh
dotnet test Tests/ConduitLLM.IntegrationTests -c Release --filter 'Component=DistributedLock'
```
