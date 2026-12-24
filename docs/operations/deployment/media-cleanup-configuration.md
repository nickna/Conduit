# Media cleanup

**Start in dry-run mode.** Gateway stores generated media. Managed Admin
runs scheduled cleanup under a [PostgreSQL lock](../distributed-locks.md).
Check **Media cleanup status** in WebAdmin, or use the
[Admin endpoints](../../../Services/ConduitLLM.Admin/Features/MediaLifecycle/MediaEndpoints.cs)
with `X-Master-Key`. Start with `GET /v1/admin/media-cleanup-jobs/status`.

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
   are ignored. Replacing one with 365 activates a deletion policy. Read
   the effective policy before [changing the override](#pause-or-change-cleanup).

**Recent access** protects eligible active files only when the policy enables
it. Direct requests to a CDN or public bucket bypass the media API and leave
`MediaRecord.LastAccessedAt` unchanged. Review `RecentAccessWindowDays`
before enabling retention, quota eviction or manual pruning.

**Virtual-key deletion** requires permanent removal of all the key's media,
including soft-deleted objects. If dry-run mode, budget exhaustion or a
storage failure prevents cleanup, key deletion stops.

## Manual cleanup

Deploy Admin before WebAdmin. The manual cleanup endpoints accept
`expectedDryRun` and return HTTP 409 if the effective mode differs from
the reviewed mode. Older Admin versions ignore this parameter.

In **Media Assets → Cleanup Tools**, verify the mode and review the scope
before starting a dry run or confirming live deletion. If WebAdmin cannot
verify the mode, close and reopen the dialog. The age preview applies only
to pruning. Live reconciliation can permanently remove untracked objects
throughout storage. Check the result counts, including failures, before
deciding whether further action is needed.

New retention policies start active. A policy must stay active while it is
assigned to a group or is the default. Before deactivating it, select another
active default if needed and move all assigned groups to active policies.
To delete a non-default policy, choose an active replacement
and move each assigned group first. Reassignment immediately changes the
group's retention and quota rules, even if you later cancel deletion.

## Enable scheduled deletion safely

1. Set `MediaLifecycle__Enabled=true` and `MediaLifecycle__DryRunMode=true`.
   Set `MediaLifecycle__TestVirtualKeyGroups__0` to a test group ID, adding
   `__1`, `__2` and so on as needed. Verify the exact group list in WebAdmin.
   Reconciliation skips the entire bucket while this filter is active because
   untracked objects have no known group.
2. Confirm S3, Redis and each phase's outcome. Avoid forced manual cleanup
   and [individual deletes](../../../Services/ConduitLLM.Admin/Features/MediaLifecycle/AdminMediaService.cs).
   A forced operation bypasses dry-run mode. An individual delete can be
   permanent when soft deletion is off.
3. Compare the [dry-run counters](../../../Services/ConduitLLM.Admin/Metrics/AdminMediaCleanupMetrics.cs)
   by `cleanup_type` before and after the cycle. Actual deleted files and
   freed bytes should stay at zero. Resolve storage, budget and database
   failures before proceeding.
4. For extra review, set `MediaLifecycle__RequireManualApprovalForLargeBatches=true`.
   Inspect scheduled scopes above `LargeBatchThreshold` in WebAdmin or
   `GET /v1/admin/media-cleanup-jobs/approvals`. Approving triggers a fresh
   cleanup evaluation immediately. The worker rechecks eligibility under
   the lock and excludes objects newer than the approval cutoff. Unused
   approvals expire after `LargeBatchApprovalExpirationHours`.
5. Once the scope is authorized, set `MediaLifecycle__DryRunMode=false`
   for the test groups and observe a full cycle. Before expanding, restore
   dry-run mode, remove **every** test group entry and review the full
   scope, including reconciliation. Verify the test warning disappears
   before enabling deletion across all groups.

| Counter | Projected effect |
| --- | --- |
| `conduit_admin_media_cleanup_dry_run_files_total` | Permanent deletions |
| `conduit_admin_media_cleanup_dry_run_bytes_total` | Storage freed |
| `conduit_admin_media_cleanup_dry_run_records_total` | Records marked for soft deletion |

## Pause or change cleanup

- To pause scheduled cycles, send `{"enabled":false}` to
  `POST /v1/admin/media-cleanup-jobs/enabled`. Check the same path with
  `GET`. An active cycle can continue. The [runtime toggle](../../../Services/ConduitLLM.Admin/Features/MediaLifecycle/MediaCleanupStatusService.cs)
  falls back to the deployment setting on a read error. For a sustained
  stop, set `MediaLifecycle__Enabled=false` across Admin replicas and
  redeploy. A runtime toggle cannot start a disabled scheduler.
- A pause does not block manual actions. Avoid approving batches during
  a pause. Verify the effective settings on all replicas before resuming.
- To remove the simple retention override, send `{"retentionDays":null}`
  to `POST /v1/admin/media-cleanup-jobs/simple-retention`. This restores
  policy-based retention. Verify the effective setting with `GET` and
  review a dry run before allowing further deletions.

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
