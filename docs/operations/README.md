# Conduit operations

For a live incident, start with [service health and logs](../monitoring.md)
and the symptom below. For planned work, jump to [deployment](#deploy-a-release),
[routine operations](#operate-the-services) or [validation](#validate-a-change).

## Troubleshoot an incident

Capture the service version, UTC interval and affected operation IDs.
Keep credentials and raw payloads out of incident records. If a provider
may have accepted work, reconcile the original operation before retrying.

| Symptom | First check |
| --- | --- |
| An API fails readiness after migration | Compare [applied and expected schema versions](deployment/migration-deployment-strategy.md#troubleshooting-and-retries). For conflicting function parents, use the [read-only queries](function-inverse-relationship-migration.md#identify-conflicts). |
| A release stopped during image promotion | Freeze dispatches and [inspect the promotion ledger](ci-validation.md#release-recovery). |
| A request is rate limited or a key is disabled | Identify the [rejecting limit](rate-limiting.md#diagnose-a-rejection) or [inspect provider errors](provider-key-auto-disable.md#inspecting-errors) before changing credentials. |
| A price, mapping or setting looks stale | Check [cache invalidation](application-cache.md#mapping-and-price-changes) and [settings reloads](../configuration.md#global-settings-reload-requests). |
| Scheduled work stalls or skips a run | Inspect [PostgreSQL locks](distributed-locks.md) and [message throughput](messaging-throughput.md). |
| A stream ended with missing usage or an open hold | [Inspect the hold](indeterminate-streaming-usage.md#inspect-a-hold) and confirm the original owner and charge. |
| An old ledger debit conflicts with a pending claim | [Verify the original debit](legacy-ledger-replay-recovery.md) before considering an approval. |
| A batch has no confirmed result or charge | Check [job state and settlement](../api-guides/batch-billing.md#operator-recovery). |
| An image or video task stopped | Check [automatic recovery](durable-media-dispatch.md#automatic-recovery) and [reconcile an unknown provider outcome](indeterminate-media-tasks.md). |
| A callback never arrived | [Inspect delivery receipts](webhook-delivery.md#recovery-and-retention) before replaying. |

## Deploy a release

Managed images serve production. **Even a beta tag runs the production
migrator.** A schema change can make older APIs unready before new images
are available.

1. Review [version and CI requirements](../Versioning.md#prepare-a-release).
   Check [PostgreSQL pools](postgresql-connection-configuration.md),
   [Redis connectivity](redis-connection-configuration.md) and the
   [migration history](deployment/migration-deployment-strategy.md#before-tagging).
2. Follow the [managed rollout and rollback procedure](dotnet11-managed-qualification.md#managed-rollout-and-rollback-procedure)
   for recovery images, backups, draining and cutover. Include [batch jobs](batch-rollout.md#drain-and-recover)
   where enabled.
3. Verify the [release sequence](deployment/migration-deployment-strategy.md#release-sequence)
   and deploy Admin, Gateway and WebAdmin together by digest. For the API
   contract reset, run the [beta checks](contract-beta.md) on the deployed set.

## Operate the services

| Task | Guides |
| --- | --- |
| Control traffic and spending | [Routing and failover](../routing.md) · [Rate limiting](rate-limiting.md) · [Billing alerts](../billing-alerting.md) |
| Run batch inference | [Private storage and routing](batch-rollout.md) · [Submission](../api-guides/batch-jobs.md) · [Billing](../api-guides/batch-billing.md) |
| Run media jobs | [Durable dispatch](durable-media-dispatch.md) · [Webhooks](webhook-delivery.md) · [Cleanup and retention](deployment/media-cleanup-configuration.md) |

## Validate a change

- **CI and dependencies** — [Reproduce a failure](ci-validation.md#reproduce-a-failed-check),
  [review updates](dependency-updates.md), [verify npm overrides](npm-lockfile-overrides.md)
  or [regenerate Wolverine handlers](wolverine-static-code-generation.md).
- **Managed .NET** — [Qualify images](dotnet11-managed-qualification.md),
  [check PostgreSQL compatibility](dotnet11-database-compatibility.md)
  and [measure Gateway performance](dotnet11-streaming-qualification.md).
- **NativeAOT canaries** — Check supported [Gateway](gateway-native-aot-feature-matrix.md)
  and [Admin](native-aot-admin-feature-matrix.md) operations, [dependency boundaries](aot-dependency-boundaries.md)
  and the [EF query inventory](ef-semantic-query-inventory.md). Verify
  [published images](native-publish-evidence.md) before the [canary](native-aot-canary.md).
