# Durable async media dispatch

Use this guide for a missing or stalled image or video task. If the provider
may already have run, [reconcile its outcome](indeterminate-media-tasks.md).
If generation finished and the callback is missing, [inspect its receipt](webhook-delivery.md#recovery-and-retention).

## Trace the original task

Gateway returns HTTP 202 after [submission](../../Shared/ConduitLLM.Messaging.Wolverine/MediaTaskSubmission.cs)
commits the `AsyncTasks` row and Wolverine's outgoing command in one
PostgreSQL transaction. **A lost response can still mean the task was
accepted.** Task claims protect against duplicate command delivery. A new
HTTP submission can create a second billable task.

1. Recover the original task ID from the response or server diagnostic.
   Check [`GET /v1/conduit/tasks/{taskId}`](../../Services/ConduitLLM.Gateway/Features/Tasks/TasksEndpoints.cs)
   with the owning virtual key. The Admin task list only shows indeterminate
   work. Keep keys and stored request payloads out of incident logs.
2. Check `media_task_acceptances` in the `ConduitLLM.Media.Dispatch` meter
   by `task_type` and `outcome`. For `commit_unconfirmed`, verify whether
   PostgreSQL committed the task before considering another submission.
   If you cannot establish the outcome, stop and investigate.
3. For `accepted` or `dispatch_deferred`, inspect the Wolverine outgoing and
   dead-letter counts. Wolverine can deliver a committed envelope after a
   restart. A `notification_failed` outcome leaves acceptance intact.

## Verify a subscription charge

Gateway saves the admitted subscription in `AsyncTasks.Metadata` under
`subscriptionTierV1`. Each worker reuses that snapshot, even after a plan
change or command reconstruction. Older tasks without a snapshot keep their
original billing behavior. A malformed snapshot blocks provider dispatch.

Before opening subscription admissions, verify a positive estimate for every
enabled image and video variant. Configure media pricing such as `PerImage`
with a positive base rate or `PerVideo` with a positive rate for each supported
resolution and duration. Standard token pricing gives a zero estimate for
these requests. The worker rejects them before invoking the provider, even
on Free, which pays the full configured price.

The worker reserves the discounted estimate before dispatch. Once the provider
completes, the worker commits the actual pre-discount `baseCustomerPrice` in
task metadata and the discounted spend intent in one PostgreSQL transaction
before file delivery. A partial batch is priced from its actual output.

For an interruption or unconfirmed commit, compare the original task's
`baseCustomerPrice` and subscription with its pending spend and ledger debit.
A committed intent can still be awaiting delivery in the Wolverine outbox.
If the commit acknowledgment is lost, the worker retains the positive Redis
reservation until settlement or its normal expiry. Expiry alone is not proof
that the debit failed. Verify the outbox and ledger before resolving the
incident. Recovering the original files preserves that price and creates
no new debit. Do not regenerate the output or submit another charge.

## Automatic recovery

The [Gateway worker](../../Services/ConduitLLM.Gateway/Services/MediaTaskLeaseRecoveryService.cs)
runs at startup and every minute. [Each pass](../../Shared/ConduitLLM.Messaging.Wolverine/MediaTaskRecovery.cs)
locks up to 100 eligible rows, skipping locked, archived and terminal tasks.
It considers expired processing leases and pending tasks untouched for over
two minutes with no future retry scheduled.

Check `media_task_dispatch_recoveries` by `outcome`.

| Outcome | What happened | Operator action |
| --- | --- | --- |
| `redispatched` | Neither provider marker exists. Recovery commits the pending state and replacement command together without consuming a provider retry. | Follow the original ID. Verify completion and a single debit for billable work. |
| `indeterminate` | A provider start or completion marker exists. Automatic retries stop. | [Verify the provider outcome](indeterminate-media-tasks.md) before any new attempt. Never clear a marker based on age. |
| `blocked` | The saved request or authorization metadata cannot reconstruct the command. State and ownership stay unchanged. | Look for `Dispatch recovery blocked` in the task error. Recover the complete original information from a trusted source or cancel the task if it cannot be recovered. |

Blocked rows move to the back of the scan and are rechecked when eligible.
A worker needs the current lease to mark provider start. A stale worker
cannot overwrite the replacement's result or release its reservation claim.

[Cancellation](../../Shared/ConduitLLM.Messaging.Wolverine/MediaTaskTerminalWriter.cs)
before provider start releases unspent reservation attempts after commit.
An unfinished invocation becomes indeterminate even if the worker is still
unwinding. Neither outcome triggers automatic replay.

## Deployment and verification

Run the [release migrator](deployment/migration-deployment-strategy.md) and
provision Wolverine storage in the application database. The message-store
connection needs access to `AsyncTasks`. In-memory transport cannot accept
durable submissions. After handler changes, [regenerate and verify the adapters](wolverine-static-code-generation.md).

Upgrade all media workers before accepting subscription-priced jobs.
Older workers ignore the subscription snapshot. Before rolling back to
those workers, pause admissions and drain tasks carrying a snapshot.

The [media dispatch and function transport CI job](../../.github/workflows/ci.yml)
includes this focused check. Run it from the repository root with Docker
available. It uses disposable PostgreSQL and a fake provider.

```powershell
dotnet test Tests/ConduitLLM.IntegrationTests -c Release --filter 'Component=MediaDispatch'
```

The [acceptance](../../Tests/ConduitLLM.IntegrationTests/Tests/MediaDurableAcceptanceTests.cs)
and [recovery tests](../../Tests/ConduitLLM.IntegrationTests/Tests/MediaDurableRecoveryTests.cs)
exercise process interruption, failed dispatch, cancellation and lease
recovery. Check task state, provider calls and billing together.
