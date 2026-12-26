# Reconcile an indeterminate media task

An image or video task marked `indeterminate` may already have incurred a
provider charge. [Automatic recovery](durable-media-dispatch.md#automatic-recovery)
stops. **Keep the original task ID and verify the provider outcome before
retrying.** A new generation can charge again.

## Detection

Grafana's **Indeterminate Media Task** alert tracks `media_task_indeterminate_total`.
Check `source` for lease recovery, cancellation or an exception.

Use [managed Admin](../../Services/ConduitLLM.Admin/Endpoints/TasksEndpoints.cs)
with `X-Master-Key` and `MasterKeyPolicy`. Start with this read.

```http
GET /v1/admin/tasks?state=indeterminate&page=1&pageSize=50
```

This list only supports `indeterminate`. It omits private requests and task
metadata. Check `reconciliationOutcome` and `reconciliationDispatchId`
before acting. If recovery is already `accepted`, track that dispatch.

## Provider reconciliation

Match the task ID, owning virtual key ID, provider instance, model alias,
provider model and operation ID with the provider's records. Some historical
tasks and providers lack a captured operation ID. Confirm the exact operation
and ownership independently. A timestamp alone is insufficient.

| Evidence | Decision |
| --- | --- |
| Unknown, still running or ambiguous | Leave the task indeterminate and escalate. |
| Success with verified output | [Import the original media](#recover-confirmed-provider-success-without-charge). |
| Confirmed non-execution | [Request a retry](#retry-after-confirmed-non-execution) only if a new generation is authorized. |
| Definitive failure, or confirmed success with unrecoverable output | [Close without charging](#close-as-failed-without-charge) and document the provider outcome. |

Use `POST /v1/admin/tasks/{taskId}/resolve` with `Content-Type: application/json`
and **one** of the bodies below. Replace example values. Reference the
incident in `reason`. Keep credentials, prompts and signed URLs out of the
audit text, logs and tickets. Never edit `AsyncTasks` directly.

Resolution itself creates no customer debit or refund. An unwinding worker
releases its own unspent reservation claim. Handle any retrospective billing
correction separately with audited, idempotent accounting.

### MiniMax delivery failure after generation

If the provider completed the operation and private media storage failed,
the task stays indeterminate for recovery. Check the existing request cost
and group posting by the original task ID. Generation was already metered.
A retry with a provider completion timestamp is rejected with HTTP 409.

Obtain fresh links to the original files independently through the provider.
The application does not retain MiniMax download links for this purpose.
Use `completed_no_charge` to import verified output without another debit.
This disposition describes the recovery operation only. If the originals
are unavailable, document the failed delivery and arrange any required
accounting adjustment separately before closing with `failed_no_charge`.
Neither resolution reverses an existing charge.

## Recover confirmed provider success without charge

Supply a new, nonempty UUID as `dispatchId`. Obtain one distinct public HTTPS
URL for each image in the confirmed output, or one for a video (up to ten
URLs). For example, if MiniMax returned one image from a request for three,
supply only that original image when the worker recorded one result on
the completed invocation. Without that record, recovery requires the full
requested count. If the counts disagree, investigate before proceeding.
Never add replacement images to fill a partial batch. The
[download policy](../../Shared/ConduitLLM.Core/Utilities/MediaRecoveryDestination.cs)
requires port 443 and excludes credentials, fragments, local or private
addresses and redirects. [Media validation](../../Shared/ConduitLLM.Core/Utilities/RecoveryMediaValidation.cs)
rejects malformed or empty files, images over 20 MiB and videos over 500 MiB.

```json
{
  "resolution": "completed_no_charge",
  "dispatchId": "7c030ad5-7767-474c-842c-f70b74e5948c",
  "virtualKeyId": 42,
  "providerId": 3,
  "model": "original-model-alias",
  "providerModelId": "original-provider-model",
  "providerOperationId": "original-provider-operation",
  "evidence": "Provider incident ABC-123 confirms output ownership and success",
  "reason": "Recover original output at Conduit's expense",
  "resultUrls": ["https://provider.example/original-output.png"],
  "providerCost": 0.75
}
```

Omit `providerCost` if unknown. [Acceptance](../../Shared/ConduitLLM.Messaging.Wolverine/MediaTaskReconciliationStore.cs)
reserves the task and commits the recovery command together. HTTP 202 means
the [worker](../../Services/ConduitLLM.Gateway/EventHandlers/IndeterminateMediaTaskRecoveryRequestedHandler.cs)
can import the original files without invoking generation again.

- **Lost response.** Reuse the same `dispatchId` and identical body, including
  URL order. HTTP 409 indicates conflicting evidence or a competing decision.
  Inspect the current state before proceeding.
- **Accepted.** The task stays indeterminate during import. Verify completion,
  usable stored media and the [original callback](webhook-delivery.md#recovery-and-retention)
  if configured. Check `media_task_reconciliations_total{outcome="completed"}`
  and `media_task_provider_cost_written_off_total` for positive known cost.
- **Blocked.** Validation or storage failed. Confirm `reconciliationOutcome=blocked`
  and `Recovery blocked` in the error. Correct the cause and use a **new**
  dispatch ID for the revised evidence. Old blocked commands cannot run.
  If recovery is impossible, document the failed delivery and write-off
  and close without charge. Never regenerate a confirmed success.

## Retry after confirmed non-execution

```json
{
  "resolution": "retry",
  "reason": "Provider incident ABC-123 confirms the operation was never accepted"
}
```

Only image and video generation tasks below their retry limit qualify.
A successful new generation is billed normally. Admin assigns the retry
`dispatchId` and returns HTTP 202. Do not supply a dispatch or provider
operation ID. A second HTTP request creates a fresh dispatch ID, so check
the audit and task state after a lost response before taking further action.

Track the returned ID and `media_task_operator_retries_total`. Gateway
returns the task to pending and publishes the saved request. Verify its
terminal state through [Gateway task status](durable-media-dispatch.md#trace-the-original-task).

## Close as failed without charge

```json
{
  "resolution": "failed_no_charge",
  "reason": "Provider incident ABC-123 confirms a terminal failure",
  "providerOperationId": "original-provider-operation"
}
```

`providerOperationId` is optional. HTTP 204 marks the task failed and
non-retryable. Verify the lifecycle update and audit record. If the provider
succeeded but delivery failed, record both facts and the cost write-off.
