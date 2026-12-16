# Media cleanup

Gateway writes generated media. The managed Admin service owns scheduled cleanup
and uses a [PostgreSQL lock](../distributed-locks.md) to run one cycle at a
time across replicas. Check WebAdmin's **Media cleanup status** page or
`GET /v1/admin/media-cleanup-jobs/status` before allowing deletions.

## Configure storage and scheduling

- Set `CONDUIT_MEDIA_STORAGE_TYPE=S3` on **both APIs**. Check that the endpoint,
  region, bucket and access credentials resolve to the same storage. Use a
  dedicated bucket. Reconciliation can delete unrelated objects in it. The
  storage guard blocks cleanup when Admin uses in-memory storage with persisted
  media, but it cannot detect two different S3 buckets.
- Configure [Redis](../redis-connection-configuration.md) on Admin for a
  shared, persistent monthly deletion counter. The in-memory counter belongs
  to one process and resets on restart.
- [Service defaults](../../../Shared/ConduitLLM.Persistence.Abstractions/Configuration/Options/MediaLifecycleOptions.cs)
  leave scheduling disabled and dry-run mode enabled. See
  [`.env.example`](../../../.env.example) for storage examples and the
  `MediaLifecycle__` settings.

**Root Compose overrides those defaults.** The
[Admin service](../../../docker-compose.yml) enables a dry run every five
minutes for virtual key group `1`. Change the Admin environment map or use a
Compose override for these literal settings. Changing them only in `.env`
has no effect. Both Compose services forward `CONDUIT_S3_ACCESS_KEY` and
`CONDUIT_S3_SECRET_KEY`. The longer names in `.env.example` also work when
[passed directly to the services](../../../Shared/ConduitLLM.Media/MediaServiceCollectionExtensions.cs).

## Check what can be deleted

The [scheduler](../../../Services/ConduitLLM.Admin/Features/MediaLifecycle/MediaCleanupService.cs)
processes these phases in order.

1. **Purge** permanently removes soft-deleted objects after the assigned
   policy's grace period. Without an assigned policy, Admin uses the active
   default policy, then `MediaLifecycle__SoftDeleteGracePeriodDays`.
2. **Expiration** acts on explicit expiry timestamps. With soft delete enabled,
   expiration and retention hide records from normal lists, statistics and
   serving. Admins can restore them during the grace period. Storage charges
   continue until permanent deletion.
3. **Reconciliation** finds objects without a matching media record. It
   preserves objects younger than `MediaLifecycle__ReconciliationMinimumAgeHours`
   (48 hours by default) and objects with soft-deleted records.
4. **Quota eviction** permanently removes the oldest eligible objects until
   a group meets its byte and file limits. It counts active and soft-deleted
   files and can evict soft-deleted files during the grace period. A group's
   policy can reject uploads over quota with HTTP 429 or allow them pending
   eviction. Check the group's quota usage in WebAdmin. The overall storage
   breakdown lists only the 100 largest virtual keys.
5. **Retention** uses the group's balance and policy unless a global override
   is active. Check `GET /v1/admin/media-cleanup-jobs/simple-retention`.
   A `MediaCleanup.SimpleRetentionDays` value from 1 through 365 overrides
   both balance and recent-access protection for this phase. Invalid values
   are ignored. Replacing one with 365 activates a deletion policy. To clear
   it, send `{"retentionDays":null}` to the same endpoint with `POST`.

**Recent access** protects eligible active files only when the policy enables
it. Direct requests to a CDN or public bucket bypass the media API and leave
`MediaRecord.LastAccessedAt` unchanged. Review `RecentAccessWindowDays`
before enabling retention, quota eviction or manual pruning.

**Virtual-key deletion** requires permanent removal of all the key's media,
including soft-deleted objects. If dry-run mode, budget exhaustion or a
storage failure prevents cleanup, key deletion stops.

## Enable scheduled deletion safely

1. Set `MediaLifecycle__Enabled=true` and `MediaLifecycle__DryRunMode=true`.
   The runtime toggle can pause an enabled scheduler. It cannot start one
   disabled at deployment. Avoid forced manual cleanup and individual deletes
   during review. [Individual deletes](../../../Services/ConduitLLM.Admin/Features/MediaLifecycle/AdminMediaService.cs)
   can permanently remove objects even in dry-run mode if soft delete is off.
2. Confirm the S3 and Redis backends and each phase's outcome on the status page.
   Deleted files and freed bytes stay at zero during a dry run. For each
   `cleanup_type`, compare these cumulative [Prometheus counters](../../../Services/ConduitLLM.Admin/Metrics/AdminMediaCleanupMetrics.cs)
   before and after the run to see what would change. Use
   `conduit_admin_media_cleanup_dry_run_files_total` for permanent deletions,
   `conduit_admin_media_cleanup_dry_run_bytes_total` for bytes freed and
   `conduit_admin_media_cleanup_dry_run_records_total` for tombstones.
   Resolve storage, budget and database errors before proceeding.
3. Set `MediaLifecycle__TestVirtualKeyGroups__0` to a test group ID, adding
   `__1`, `__2` and so on as needed. Verify the exact group list in WebAdmin.
   This scopes the scheduled phases. Reconciliation skips the entire bucket
   because untracked objects have no known group.
4. For additional review, set `MediaLifecycle__RequireManualApprovalForLargeBatches=true`.
   Examine scopes above `LargeBatchThreshold` in WebAdmin or
   `GET /v1/admin/media-cleanup-jobs/approvals`. The worker checks eligibility
   again under the lock and excludes objects newer than the approval cutoff.
   Unused approvals expire after `LargeBatchApprovalExpirationHours`.
5. Set `MediaLifecycle__DryRunMode=false` for the test groups and observe a
   full cycle. Before expanding, restore dry-run mode, remove **every** test
   group entry and review the full scope, including reconciliation. Confirm
   the test warning disappears before enabling deletions for all groups.

## Control volume and investigate failures

Size `MonthlyDeleteBudget` for permanent purges, evictions, reconciliation and
emergency work. Soft deletion consumes no budget. The
[deletion engine](../../../Services/ConduitLLM.Admin/Features/MediaLifecycle/MediaDeletionEngine.cs)
reserves up to `BudgetReservationStride` objects per storage call. Keep
`BudgetFailureMode=FailClosed` to stop permanent deletes on counter failure.
`FailOpen` permits unaccounted deletes during an outage. Check provider
[pricing](https://developers.cloudflare.com/r2/pricing/) separately for R2
listing and other storage operations.

`CleanupPageSize` limits each database query. Purge, expiration, quota and
retention share `MaxRecordsPerRun`. A `Partial: record cap reached` result
leaves work for the next cycle. `MaxBatchSize` and `DelayBetweenBatchesMs`
control pacing. Admin retries throttling and timeouts with exponential
backoff and removes records only for confirmed storage deletions.

Monitor [cleanup metrics](../../../Services/ConduitLLM.Admin/Metrics/AdminMediaCleanupMetrics.cs)
for repeated failures, rising untracked bytes and pending approvals.
Admin publishes failure and budget threshold events to Gateway for
[health alerts](../../monitoring.md). Check the status page for the last
budget error and utilization against `BudgetAlertThresholdPercent`.
