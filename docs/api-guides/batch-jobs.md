# Batch chat requests

Use one virtual key to upload requests, submit a job and download its results. On the
Gateway, another key's job or file ID returns 404, even as a pagination cursor.
**Submitting a job can incur charges.** An upload alone runs no inference.

Use the [Gateway setup](README.md#using-the-api) for `CONDUIT_URL` and
`CONDUIT_VIRTUAL_KEY`. Install the [Python SDK version used in CI](../../tools/openapi/sdk-smoke/requirements.txt)
and run the examples in order. Replace `your-chat-alias` with an alias that has
[batch inference enabled](../operations/batch-rollout.md).

## Upload a file

`POST /v1/files` takes one multipart `file` and `purpose=batch`. The Gateway checks
the JSONL structure and chat requests, then stores the original bytes.

```python
import json
import os
import time
from openai import OpenAI

client = OpenAI(
    base_url=os.environ["CONDUIT_URL"].rstrip("/") + "/v1",
    api_key=os.environ["CONDUIT_VIRTUAL_KEY"],
    max_retries=0,
)
row = {
    "custom_id": "review-1",
    "method": "POST",
    "url": "/v1/chat/completions",
    "body": {
        "model": "your-chat-alias",
        "messages": [{"role": "user", "content": "Summarize this review. Easy to use but slow."}],
        "max_completion_tokens": 128,
    },
}
data = (json.dumps(row) + "\n").encode("utf-8")
file_id = client.files.create(file=("reviews.jsonl", data), purpose="batch").id
print(file_id)
```

- Use one UTF-8 JSON object per line. Each `custom_id` must be unique, nonblank and
  at most 2,048 UTF-8 bytes after decoding. Row errors include a line number.
- Keep the method, URL and alias spelling identical across rows. Use non-streaming
  chat without automatic tool execution, configured functions or provider file IDs.
  Supply at most one of `max_completion_tokens` and `max_tokens`.
- Files can contain up to 50,000 requests and 200,000,000 bytes. The default line limit
  is 4 MiB. Check [deployment limits](../../.env.example) for your instance.
  Size violations return 413 and per-key file, storage or job quota violations return 429.

## Submit once

**Save the file ID before calling `POST /v1/batches`.** If the call times out, repeat
only this block with the original file ID and key. Uploading another copy changes the
ID and can lead to a second charge.

```python
job = client.batches.create(
    input_file_id=file_id,
    endpoint="/v1/chat/completions",
    completion_window="24h",
    extra_headers={"Idempotency-Key": "reviews-" + file_id},
)
print(job.id)
```

The optional `Idempotency-Key` accepts 1–255 visible ASCII characters per virtual key.
Reusing it with a different file ID, endpoint, window or metadata returns 409.
Metadata order is immaterial. Each accepted request without a key creates a new job.
Upstream providers receive metadata, so omit secrets. Use at most 16 string pairs
with nonblank keys up to 64 characters and values up to 512.

The Gateway checks whether **one provider account can run the entire file**.
The rewritten file must fit the [adapter limits](../../Shared/ConduitLLM.Providers/Batches/BatchProviderCatalog.cs)
and each row must have a [bounded cost](batch-billing.md#what-is-held-and-billed).
For example, `image_url` parts need a model input limit. Audio, video and file parts
can pass upload validation but fail batch pricing. All adapters accept `24h`. Groq
accepts whole hours from `24h` through `168h` and whole days from `1d` through `7d`.

Insufficient funds at admission return 402. If the balance runs out later, the worker
can still fail before dispatch. Reads, cancellation and exact replays remain available
with the owning key. The Gateway never falls back to synchronous chat.

## Retrieve results

Save the local job ID. To resume after an interruption, start with
`job = client.batches.retrieve(saved_job_id)`. To request cancellation, call
`client.batches.cancel(job.id)` and keep polling. Completion can race cancellation.

```python
while job.status in {"validating", "in_progress", "finalizing", "cancelling"}:
    if job.errors and any(e.code == "reconciliation_required" for e in job.errors.data):
        raise RuntimeError(f"Ask the operator to reconcile {job.id}. Do not resubmit.")
    time.sleep(30)
    job = client.batches.retrieve(job.id)

print(job.status, job.request_counts, job.errors)
for result_id, path in [(job.output_file_id, "output.jsonl"), (job.error_file_id, "errors.jsonl")]:
    if result_id:
        with client.files.with_streaming_response.content(result_id) as response:
            response.stream_to_file(path)
```

Check `job.errors` and both files for every terminal status, including `failed`,
`cancelled` and `expired`. A `completed` job can contain failed rows. Match each result
by `custom_id` and read its `response.body` or `error`. Completed work can incur charges
on any outcome. For `reconciliation_required`, give the operator the local job ID for
[recovery](batch-billing.md#operator-recovery). Do not resubmit.

## Inspect and clean up

Use `client.files.retrieve(file_id)` to check each file's `expires_at` before downloading.
Expired files disappear from public reads even when a job retains them.
`client.files.delete(file_id)` returns 409 while a job needs the file.

For [Files and Batches lists](../../Services/ConduitLLM.Gateway/openapi-gateway.json),
pass the previous page's `last_id` as `after`. Filter files by `purpose=batch` for inputs
or `purpose=batch_output` for results and errors.
