# Batch chat requests

Upload a JSONL file, submit it once, then download the results with the same virtual key.
The Gateway keeps files and jobs private to that key. A file or job ID belonging to a
different key returns 404, even as a pagination cursor. Operators can inspect jobs through the
[Admin API and WebAdmin](batch-billing.md#monitoring-in-webadmin).

Replace `my-chat-alias` with an alias that has
[batch inference enabled](../operations/batch-rollout.md). Set `CONDUIT_URL` to the Gateway
root and `CONDUIT_VIRTUAL_KEY` to the owning key. The examples use the
[OpenAI Python SDK](../../tools/openapi/sdk-smoke/requirements.txt).

## Upload a file

Send one multipart `file` with `purpose=batch` to `POST /v1/files`. Upload validates and
stores the original bytes without running inference.

```python
import json
import os
from openai import OpenAI

client = OpenAI(
    base_url=os.environ["CONDUIT_URL"].rstrip("/") + "/v1",
    api_key=os.environ["CONDUIT_VIRTUAL_KEY"],
)
row = {
    "custom_id": "review-1",
    "method": "POST",
    "url": "/v1/chat/completions",
    "body": {
        "model": "my-chat-alias",
        "messages": [{"role": "user", "content": "Summarize this review. Easy to use but slow."}],
        "max_completion_tokens": 128,
    },
}
data = (json.dumps(row) + "\n").encode("utf-8")
file_id = client.files.create(file=("reviews.jsonl", data), purpose="batch").id
print(file_id)
```

- Use one UTF-8 JSON object per line. Each `custom_id` must be a unique nonblank string
  of at most 2,048 UTF-8 bytes after decoding. Invalid rows include a line number in the error.
- Use the same alias spelling on every line. Batch admission uses the same
  [alias comparison](../../scripts/migrations/README.md#check-model-mapping-aliases-before-upgrading)
  as chat and preserves the submitted spelling in the job and results.
- Use the exact method and URL shown above. Requests must be non-streaming.
  Automatic agentic execution and configured functions are unavailable.
  Provider file IDs are rejected. Any inline content must also qualify for batch pricing.
- The Gateway accepts up to 50,000 rows and 200,000,000 bytes. Deployment limits can be
  lower. The rewritten file must also fit one provider's limits. A size violation returns
  413 and a per-key file, storage or job quota violation returns 429.

## Submit once and retrieve results

**Save the file ID before creating the job.** The example uses that ID to build a stable
`Idempotency-Key` for `POST /v1/batches`. After a timeout, retry the following block with
the original ID. Uploading another copy would produce a different key and could incur
a second charge.

```python
import time

job = client.batches.create(
    input_file_id=file_id,
    endpoint="/v1/chat/completions",
    completion_window="24h",
    extra_headers={"Idempotency-Key": "reviews-" + file_id},
)
print(job.id)
while job.status in {"validating", "in_progress", "finalizing", "cancelling"}:
    if job.errors and any(e.code == "reconciliation_required" for e in job.errors.data):
        raise RuntimeError(f"Ask the operator to reconcile {job.id}. Do not resubmit.")
    time.sleep(30)
    job = client.batches.retrieve(job.id)

for result_id, path in [(job.output_file_id, "output.jsonl"), (job.error_file_id, "errors.jsonl")]:
    if result_id:
        with client.files.with_streaming_response.content(result_id) as response:
            response.stream_to_file(path)
print(job.status, job.request_counts, job.errors)
```

All supported adapters accept `24h`. Groq accepts whole hours from `24h` through `168h` and
whole days from `1d` through `7d`. The Gateway checks the entire file, selects one account
and saves the job and row IDs before acknowledging admission. If no route qualifies,
no row runs synchronously. Admission checks the balance. The worker still needs to
[reserve funds](batch-billing.md) before dispatch.

The optional idempotency key accepts 1–255 visible ASCII characters per virtual key.
A different file ID, endpoint, window or metadata with the same key returns 409.
Metadata order is immaterial. Each accepted request without a key creates a separate job.
Metadata goes upstream, so omit secrets. You may supply up to 16 string pairs with keys
up to 64 characters and values up to 512.

## Cancel, inspect and clean up

- Request cancellation with `client.batches.cancel(job.id)`. Keep polling until terminal
  because completion can race cancellation. A depleted balance blocks new jobs but allows
  authenticated reads, cancellation and exact replays.
- Check both result files even after failure, cancellation or expiry. Match rows by
  `custom_id`. Completed work can incur charges on any terminal outcome. If the status
  stays `in_progress` or `cancelling` with `reconciliation_required`, give the operator
  the local job ID for [recovery](batch-billing.md#operator-recovery). Do not resubmit.
- Inspect metadata with `client.files.retrieve(file_id)`. Download files before `expires_at`.
  Expired files disappear from public reads even when an active job retains them.
  `client.files.delete(file_id)` returns 409 while a job needs the file.
- To resume listing jobs or files, pass the previous page's `last_id` as `after`.
  Filter files by `purpose=batch` for inputs or `purpose=batch_output` for results and errors.
  See the [Gateway contract](../../Services/ConduitLLM.Gateway/openapi-gateway.json)
  for the Files and Batches routes and pagination limits.
