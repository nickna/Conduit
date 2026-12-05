# Batch jobs

**Rollout status.** An explicitly enabled route can submit billable work. The worker requires a durable group reservation before it can create an upstream job. Provider instances still default to off. See [batch billing and reconciliation](batch-billing.md) before enabling a route.

Run the release migrator through `ProtectBatchBilling`. Configure [private files](batch-files.md), [provider routing](batch-routing.md) and durable Redis consistently on all replicas.

Operators can inspect jobs, compare charges and request cancellation from [Batch jobs in WebAdmin](batch-billing.md#monitoring-in-webadmin).

The [rollout runbook](../operations/batch-rollout.md) lists supported model windows and provides a runnable, resumable SDK canary and a tested admission drain.

## API

Use the virtual key that owns the file. A different key cannot see the job, use it as a cursor, cancel it or download its results. A depleted balance blocks new jobs. It still permits authenticated reads, cancellation and exact replays.

| Route | Behavior |
| --- | --- |
| `POST /v1/batches` | Validate the complete input and persist a job and manifest before acknowledging admission. |
| `GET /v1/batches` | List newest first. Use `limit` from 1 to 100 (default 20) and pass the previous page's `last_id` as `after`. |
| `GET /v1/batches/{id}` | Return status, timestamps, request counts, errors and available local file IDs. |
| `POST /v1/batches/{id}/cancel` | Request cancellation. An upstream job can finish while cancellation is pending. Poll until terminal. |

The following SDK example assumes an enabled deployment and an uploaded file. Save a unique operation key before the first attempt and reuse it after timeouts.

```python
import time

job = client.batches.create(
    input_file_id=file.id,
    endpoint="/v1/chat/completions",
    completion_window="24h",
    metadata={"run": "reviews-2026-12-04"},
    extra_headers={"Idempotency-Key": "reviews-2026-12-04-attempt-1"},
)
while job.status in {"validating", "in_progress", "finalizing", "cancelling"}:
    if job.errors and any(e.code == "reconciliation_required" for e in job.errors.data):
        raise RuntimeError(f"Ask the operator to reconcile {job.id} before submitting more work.")
    time.sleep(30)
    job = client.batches.retrieve(job.id)

for file_id, path in [(job.output_file_id, "output.jsonl"), (job.error_file_id, "errors.jsonl")]:
    if file_id:
        with client.files.with_streaming_response.content(file_id) as response:
            response.stream_to_file(path)
print(job.status, job.request_counts, job.errors)
```

The optional idempotency key accepts 1–255 visible ASCII characters and is scoped to the virtual key. Reusing it with different input, endpoint, window or metadata returns 409. Metadata ordering is immaterial. Without a key each accepted POST is independent. Metadata travels upstream, so omit sensitive data. Supply up to 16 string pairs with keys up to 64 characters and values up to 512.

Always inspect both result files, including after failure, expiry or cancellation. Match rows by `custom_id`. A successful row can incur a charge on any terminal outcome. Missing or conflicting evidence can leave accounting suspended for operator review. An unresolved upstream job stays `in_progress` or `cancelling` with a `reconciliation_required` error until an operator intervenes.

## Dispatch and recovery

PostgreSQL schedules the next action and fences each write with a renewable claim. The Gateway stages the rewritten input on private temporary disk, requests a hold and saves the uploaded file ID. Only the worker that commits the transition to `Submitting` can issue a billable create. Rate limits and provider cooldowns are shared across replicas by provider instance.

If that worker disappears, the next worker resumes a known job ID. With an unknown ID it suspends dispatch and reports a reconciliation error. **Do not submit a replacement on timeout.** Check the pinned provider account for the original upload. The local [operator recovery command](batch-billing.md#operator-recovery) verifies a candidate job against the exact upstream input file and resumes polling under a new claim. There is no public attachment endpoint. An inconclusive lookup leaves the job suspended and the hold unresolved.

Terminal processing scans the available files and inline errors, records replayable item evidence, then publishes private output and error references in one database checkpoint. Interrupted staging can leave private orphan objects for the Files sweeper. Allow temporary disk for the input rewrite or the staged results and both local result files. Settlement resumes separately and never restarts inference.

After confirmed settlement the worker deletes known upstream files on providers that support deletion. Set Gateway `BatchWorker__ProviderRetentionHours` to delay deletion from local completion (default 0), or `BatchWorker__DeleteProviderFiles=false` to leave expiry to the provider. Provider expiry may be earlier. Unresolved jobs retain their evidence. A crash before an upload ID is saved can leave an unreferenced upstream file subject to provider retention. Local file retention is configured separately.
