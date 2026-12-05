# Qualify and roll out batch inference

Keep each production provider's batch admission disabled until its own live evidence is reviewed. Start with OpenAI. Qualify Groq and DeepInfra independently on their respective accounts. The official SDK can exercise every adapter in CI without sending requests to a vendor. That establishes compatibility and recovery behavior. Only the live check can establish account access, actual usage and agreed charges.

See the [qualification record](batch-qualification.md) for measured capacity, reproducible checks and outstanding deployment evidence.

## What this release accepts

All three adapters accept non-streaming `POST /v1/chat/completions` rows for one virtual-key-visible alias per file. Each provider instance has its own upstream model allowlist. Limits apply to the rewritten provider file as well as to the local upload.

| Provider | Eligible models in Conduit | Completion window | Maximum provider input | Default batch price relative to standard |
| --- | --- | --- | ---: | ---: |
| [OpenAI](https://developers.openai.com/api/docs/guides/batch) | Explicitly listed models with batch access on the pinned account | `24h` | 200,000,000 bytes | 50% |
| [Groq](https://console.groq.com/docs/batch) | Listed and account-enabled members of `openai/gpt-oss-20b`, `openai/gpt-oss-120b`, `llama-3.3-70b-versatile`, `llama-3.1-8b-instant` | Whole hours from `24h` to `168h`, or `1d` through `7d` | 100,000,000 bytes | 50% |
| [DeepInfra](https://docs.deepinfra.com/batch/introduction) | Explicitly listed, batch-eligible chat models on the pinned account | `24h` | 200,000,000 bytes | 80% |

The local limit is 50,000 rows and 200,000,000 bytes. Check provider terms, model access and token quotas on the intended account. Match the price settings to the agreed rates. Configured cache, reasoning, markup or provider-reported charges can affect individual rows. See [routing and price overrides](../api-guides/batch-routing.md), [private storage and retention](../api-guides/batch-files.md), [cancellation and partial results](../api-guides/batch-jobs.md) and [holds and settlement](../api-guides/batch-billing.md).

## Release checks

1. Run the release migrator. Upgrade all Gateway replicas before allowing batch spend. Confirm PostgreSQL, durable no-eviction Redis and a dedicated private batch bucket are shared across replicas. Check bucket access policies on the actual deployment. Keep request/response body logging off.
2. Run the repository's **Contracts and official SDK clients**, private storage/capacity, billing recovery, WebAdmin and NativeAOT checks for the candidate revision. The contracts job regenerates both OpenAPI specs and the corresponding WebAdmin clients twice and checks for drift. The native parity job needs a pre-created, separate private bucket in `BatchFiles__BucketName` or `-BatchBucketName`.
3. On an isolated test deployment, enable a single provider instance and model alias at a time. Use a dedicated funded virtual key group with an appropriately small balance. Keep its mapping, account and rates unchanged while the canary runs. Confirm no other enabled mapping can serve the alias. Do not copy customer data or deployment secrets into test artifacts.
4. Run the live check below. In WebAdmin, find the local job, confirm the instance, status, item counts, reserved amount, settled charge and comparison. Verify an authorized file download and cancellation on the dedicated fixture. Record the tested WebAdmin version and operator outcome. If standard cost is unavailable, record why. A failed, ambiguous or unreconciled canary blocks rollout of that instance.
5. Exercise the admission drain below before opening the production allowlist. Expand only the verified instance/model pair. Review queue age, overdue polls, provider errors, holds and unsettled jobs before expanding further. The [monitoring guide](batch-monitoring.md) lists the alert thresholds and explains how to recognize stale readings.

## One-row live check with the official Python SDK

Use a JIT Admin host for the routing preflight. Supply service roots without a trailing `/v1` and inject `CONDUIT_URL`, `CONDUIT_ADMIN_URL`, `CONDUIT_VIRTUAL_KEY` and `CONDUIT_MASTER_KEY` through the operator's secret manager. Use HTTPS outside loopback. The script checks that exactly one enabled mapping serves the alias and verifies the actual job's provider. Supply rates from the approved account rate card, in USD per million tokens after discounts and any markup. For a canary with cached input or separately priced reasoning, supply `--cache-rate` or `--reasoning-rate` as applicable.

```sh
python -m pip install -r tools/openapi/sdk-smoke/requirements.txt
python tools/batch/qualify.py prepare --provider OpenAI --instance "$INSTANCE" --alias "$ALIAS"
# Save input_file_id as INPUT_FILE_ID. Confirm upstream_model against the approved rate card.
python tools/batch/qualify.py run --provider OpenAI --instance "$INSTANCE" --alias "$ALIAS" \
  --input-file-id "$INPUT_FILE_ID" --upstream-model "$UPSTREAM_MODEL" \
  --input-rate "$BATCH_INPUT_RATE" --output-rate "$BATCH_OUTPUT_RATE" \
  --allow-billable
```

`prepare` uploads one fixed text row. `run` verifies the bytes and submits it with an output cap of 16 tokens. It polls the Gateway and Admin, correlates the result by custom ID, and compares the rounded expected cost from reported usage to both the confirmed and the settled amount. The sanitized success report contains the local batch ID, rates, usage and charges. Save it and the candidate revision with the reviewed release evidence. Use the same commands with `Groq` or `DeepInfra` and their own instance, alias, file and rates. A timeout is inconclusive. Rerun with the **same input file ID**, which replays the same idempotency key. If evidence expires or reconciliation is required, inspect the original local job and its ledger receipt. Never create a second file to retry a billable submission.

## Drain and recover

1. In WebAdmin open **LLM Providers**, edit the affected instance and set **New batch submissions** to **Stop new batches**. Save. Keep the provider, original credential, mapping, storage, workers and Redis available. With environment-only rollout, switch the instance's batch setting off consistently on every replica.
2. With an isolated alias, a new create with a fresh operation key must return a route error. On a shared alias another eligible provider may accept it. Scope the drain to every applicable mapping if admission must stop for the whole alias. Confirm ordinary synchronous inference still succeeds.
3. List and poll an existing job with its owner key or through **Batch jobs**. Cancellation is optional and can race completion. Expect local output/error files, one row log per confirmed outcome, one ledger settlement and release of the remaining hold. A drain alone never cancels an existing job.
4. For stalls inspect the last durable state and the pinned account. A lost create response may represent an executed job. Preserve the hold, avoid synchronous fallback or a second create, and use the [accounting recovery procedure](../api-guides/batch-billing.md#operator-recovery) with verified provider evidence. Restore normal admission only after reconciliation and a fresh canary review. Keep the upgraded schema while jobs or holds remain.
