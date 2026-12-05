# Private batch files

The Gateway Files API accepts chat batch inputs under a Conduit virtual key. Upload validates and stores the original bytes. It makes no inference calls. Public job submission, routing and billing are later steps in [the batch rollout](https://github.com/nickna/Conduit/issues/1795).

## Use the OpenAI SDK

Set `CONDUIT_URL` to the Gateway root and `CONDUIT_VIRTUAL_KEY` to the owning key.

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
        "messages": [{"role": "user", "content": "Summarize this review."}],
        "max_completion_tokens": 128,
    },
}
data = (json.dumps(row) + "\n").encode()
file = client.files.create(file=("reviews.jsonl", data), purpose="batch")
print(client.files.retrieve(file.id))
for item in client.files.list(purpose="batch", limit=100):
    print(item.id, item.bytes)
assert client.files.content(file.id).read() == data
client.files.delete(file.id)
```

| Route | Behavior |
| --- | --- |
| `POST /v1/files` | Accepts one multipart `file` and `purpose=batch` in either order. Returns a processed file after validation and durable admission. |
| `GET /v1/files` | Lists this key's files, newest first. Supports `order=asc` or `desc`, `limit` from 1 through 10,000, `after` with a local file ID, and `purpose=batch` or `batch_output`. |
| `GET /v1/files/{file_id}` | Returns metadata and Unix timestamps, including expiry. |
| `GET /v1/files/{file_id}/content` | Streams the bytes through the authenticated Gateway. Output and error files both use `batch_output`. |
| `DELETE /v1/files/{file_id}` | Hides the file before purging the object. Returns 409 when a job still needs it. |

Another key's file ID, including a pagination cursor, returns 404. Expired files disappear from public reads even when an active job retains them. Local IDs and provider file IDs are independent.

Each UTF-8 JSONL line must contain a unique nonblank string `custom_id`, `POST`, the exact chat path and a valid non-streaming chat request. Use one model alias per file. Supply file content inline because provider file IDs have no verified virtual-key owner. Automatic agentic execution and configured function execution are unavailable. Invalid rows return a line number. Size limits return 413 and per-key admission limits return 429.

## Configure private storage

Provision a **dedicated private S3-compatible bucket** for this deployment. Block anonymous access, keep the bucket off public media domains and grant the Gateway list, read, write and delete access. Reserve the `batch-files/` prefix for Conduit. The orphan collector removes unregistered objects there. Use the same database and bucket on every replica. Avoid independent lifecycle expiry that could remove active job inputs. If bucket versioning is enabled, configure noncurrent version retention separately.

Set `BATCH_FILES_BUCKET` in Compose or `BatchFiles__BucketName` in the Gateway environment. Leaving it blank disables uploads with HTTP 503. The Gateway rejects reuse of its media bucket. With S3 media enabled the batch client inherits the connection settings. For independent credentials or deployments using in-memory media, supply `BatchFiles__S3__ServiceUrl`, `Region`, `AccessKey`, `SecretKey` and `ForcePathStyle` under the same `BatchFiles__S3__` prefix as needed. Use HTTPS for remote storage.

| Gateway setting under `BatchFiles__` | Default | Compose override |
| --- | ---: | --- |
| `MaxFileBytes` | 200,000,000 | `BATCH_FILES_MAX_BYTES` |
| `MaxLineBytes` | 4,194,304 | `BATCH_FILES_MAX_LINE_BYTES` |
| `MaxStoredBytesPerKey` | 1,000,000,000 | `BATCH_FILES_MAX_STORED_BYTES_PER_KEY` |
| `MaxFilesPerKey` | 100 | `BATCH_FILES_MAX_FILES_PER_KEY` |
| `MaxOutstandingJobsPerKey` | 20 | `BATCH_FILES_MAX_JOBS_PER_KEY` |
| `RetentionDays` | 30 | `BATCH_FILES_RETENTION_DAYS` |
| `CleanupIntervalMinutes` | 60 | Set on the Gateway |
| `OrphanGraceMinutes` | 120 | Set on the Gateway |

The Gateway caps files at 50,000 requests and 200,000,000 bytes. Allow an additional 1 MiB of multipart overhead at reverse proxies. The [nginx example](../../nginx/gateway-sse.conf) sets this limit and disables buffering and caching for Files. Keep request and response body capture disabled on this route in upstream logging and tracing systems.

Provide private temporary disk space for one file per concurrent upload. The Gateway stages the original bytes in a temporary file, validates one line at a time, and streams the file to private storage. It retains fixed-size hashes for duplicate detection. The per-key quota covers admitted files across replicas. It excludes temporary transfers. Server-generated results can finish even at quota and count against subsequent input admission. Outstanding jobs include unsettled work.

Cleanup retries failed deletes. It checks active references before expiring a file and reserves an orphan's storage key in the database before deleting it. This prevents a delayed upload from publishing a reference to an object that cleanup removed.

At submission, workers must use `BatchJsonlProcessor.RewriteAsync` with the selected provider and model, staging the rewritten bytes separately. Discard partial output and manifest data on failure. The processor applies the provider mapping, bounds output tokens and checks the final encoded sizes and provider capabilities. Publish or dispatch only after the entire rewrite succeeds.

## Verify bounded memory

After a Release build, run the full-size rewrite in isolation. This PowerShell example gives the .NET test host a 96 MiB managed heap limit, expressed in hexadecimal. The fixture generates 50,000 rows totaling 200,000,000 bytes on a forward-only stream and discards rewritten bytes as they arrive. It checks that earlier requests can be collected and reports the live managed heap at the final row. The limit applies to managed memory and excludes native allocations and temporary disk space.

```powershell
dotnet test Tests/ConduitLLM.Tests -c Release --no-build `
  --environment DOTNET_GCHeapHardLimit=6000000 `
  --filter FullyQualifiedName~Full_size_forward_only_rewrite_releases_prior_prompts `
  --logger "console;verbosity=detailed"
```
