# Batch billing and reconciliation

Batch admission checks whether the original virtual key group can afford the whole file. That check does not reserve money. The worker atomically reserves the maximum when it prepares the file, then rechecks the key, group, hold and available balance before remote creation. Concurrent submissions can therefore pass admission and later fail before inference. Batch billing remains mandatory in every synchronous billing admission mode.

## Before enabling a provider

Run the release migrator and upgrade every Gateway replica before enabling batch submissions. Older replicas cannot see batch holds when admitting ordinary spend. Use the same PostgreSQL database and durable Redis on every Gateway. Protect Redis receipts and pending spend with persistence, backups and a no-eviction policy. Keep the database and Redis consistent when restoring backups. Losing a receipt requires investigation. Never clear a hold to force a retry.

Review the model's [routing and pricing settings](batch-routing.md). Defaults reflect the [OpenAI Batch guide](https://developers.openai.com/api/docs/guides/batch), [Groq Batch guide](https://console.groq.com/docs/batch) and [DeepInfra Batch guide](https://docs.deepinfra.com/batch/introduction). Prices freeze at admission. Enabling a provider previously staged for routing now permits real charges.

## What is held and billed

- For text, the reservation uses the projected request body's UTF-8 byte count as a conservative prompt-token allowance, subject to a configured model input limit. It covers each choice, the output token limit sent upstream, and the most expensive applicable cache and reasoning rates. Images require an explicit model input limit. Audio, file inputs, hosted search and unsupported premium options cannot be admitted with an unbounded price.
- Each row maximum rounds upward to eight decimals. The worker reserves their sum against the original group, alongside ordinary pending spend. Queued holds must still be valid when dispatch starts. Started holds survive the ordinary reservation expiry window. A definite failure before remote creation releases any hold, even when the worker had recorded its start marker.
- Settlement uses reported usage and the frozen prices. Where configured, a trusted final provider charge uses the frozen markup exactly once. Provider estimates never substitute for final evidence. Groq batch cache reads use the same rate as ordinary batch input. Independently priced reasoning requires corresponding usage evidence.
- Each confirmed row gets one request log with its local batch ID, custom ID and billing request ID. The charge rounds to eight decimals, with midpoint values rounded away from zero. The worker sums those exact amounts. The original group gets one idempotent ledger receipt under the batch billing request ID. Retries reuse the pinned billing timestamp. The unused hold retires after ledger confirmation. A later key reassignment cannot redirect the charge.
- On cancellation, failure or expiry, confirmed billable rows still count. An explicitly unbilled row can settle at zero. Incomplete, conflicting or over-budget evidence keeps the job in reconciliation. Confirmed row costs remain recorded and the hold covers at least the original bound or confirmed subtotal. The final debit waits for an authoritative total. Successful synchronous requests keep their existing billing path.

## Operator recovery

The Gateway's local `batch-accounting` command uses deployment credentials and does not start the HTTP listener. Limit access to authorized billing operators. The commands below assume the published Gateway assembly is in the working directory. Use the equivalent arguments with the native executable in a NativeAOT deployment.

```sh
dotnet ConduitLLM.Gateway.dll batch-accounting inspect 41 batch_example
dotnet ConduitLLM.Gateway.dll batch-accounting attach 41 batch_example provider_job_id operator_name "Verified original upload on provider invoice 112"
dotnet ConduitLLM.Gateway.dll batch-accounting resolve approved-plan.json
```

`inspect` prints the original group, reserved maximum, current Redis receipt and held amount, confirmed charge, upstream identifiers, settlement and audit information, followed by manifest lines, outcomes and log IDs. A missing, conflicting or unavailable receipt has no verified held amount. For an ambiguous submission, first find the job on the pinned account. `attach` verifies the upstream job and original file before polling resumes. Keep the hold in place when the provider cannot determine what happened.

Use `resolve` for a terminal job with uncertain accounting or a verified non-invocation. A saved provider job ID and terminal status remain usable even if the upstream files have expired. Compare the manifest, provider statement, local logs and any partial files. Supply the exact **total for the whole batch**, including previously confirmed charges. List any lines whose outcomes or costs need evidence. Valid outcome strings are `succeeded`, `failed`, `cancelled` and `expired`. Decisions cannot contradict a confirmed outcome or calculated charge. An empty list is sufficient to approve an over-reservation total when all rows already have confirmed costs. The following example approves a total of 0.25 USD after confirming 0.05 USD for line 2 and 0.20 USD across the other lines.

```json
{
  "JobId": "batch_example",
  "VirtualKeyId": 41,
  "Actor": "operator_name",
  "Evidence": "Matched provider statement 112 to the original account and file.",
  "Total": 0.25,
  "NoInvocation": false,
  "Rows": [{ "Line": 2, "Outcome": "expired", "Cost": 0.05 }]
}
```

To close an ambiguous submission without a charge, stop any worker that could still issue the original create and rule out in-flight submissions with the provider. After verifying that no invocation occurred, set `NoInvocation` to true, `Total` to zero and `Rows` to an empty array. An absence of output alone is insufficient.

Deleting the original key or group while a job needs billing returns HTTP 409. Retained request logs also protect their referenced key and billing group after settlement. A key can still be disabled. For a discrepancy with a charge already confirmed in the manifest or ledger, preserve the original records and use your audited ledger adjustment process.

Keep the approved plan and provider evidence under your audit retention policy. Avoid secrets or prompt text in the evidence note. Before writing any correction, the command checks the complete manifest and pins the plan digest, actor, execution identity and approval time. After interruption, replay that same plan. A different plan or a conflicting ledger amount is rejected.
