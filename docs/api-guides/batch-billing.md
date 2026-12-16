# Batch billing and reconciliation

A [batch job](batch-jobs.md) can finish while its charge still needs review. In WebAdmin,
check both the provider outcome and the settlement. For admission controls and alert
triage, see [Operate batch inference](../operations/batch-rollout.md).

## What is held and billed

1. **Admission** freezes the prices and checks that the original virtual key group can
   afford the entire file. Funds remain available until the worker reserves them, so
   concurrent submissions can pass this check and later fail before inference.
2. **Reservation** covers the sum of row maxima rounded upward to eight decimals. Text
   uses the projected request body's UTF-8 byte count as a prompt-token allowance,
   subject to the model input limit. The calculation covers every choice, bounded output
   and the highest applicable cache and reasoning rates. Images require an explicit model
   input limit. A request whose cost cannot be bounded is ineligible.
3. **Dispatch** rechecks the key, group, hold and available balance before creating the
   upstream job. A queued hold must still be valid. A started hold survives ordinary
   expiry. A definite failure before upstream creation releases the hold. An uncertain
   submission requires [operator recovery](#operator-recovery).
4. **Settlement** prices reported usage at the frozen rates. Groq charges cached batch
   reads at the regular batch input rate. Separate reasoning rates require reasoning usage.
   Where configured, a trusted final provider charge receives the frozen markup once.
   Estimates cannot establish the final charge.

Each confirmed row has one request log with its batch ID, custom ID and billing request ID.
The worker rounds charges to eight decimals, with midpoints away from zero, then sums them.
The original group receives a single ledger receipt keyed by the batch billing request ID,
even after key reassignment. Retries reuse the billing timestamp. Ledger confirmation retires
the unused hold. This path applies in every synchronous billing admission mode.

Cancellation, failure and expiry can leave billable rows. Explicitly unbilled rows can settle
at zero. Incomplete, conflicting or over-budget evidence delays the debit. The worker records
confirmed rows and asks Redis to raise the hold if the confirmed subtotal exceeds it.
Only a successful update ensures the hold covers that subtotal. If the worker records
`batch_hold_unverified`, review the error and [inspect the live Redis receipt](#inspect-the-hold).
The previous hold may be too small. Settlement retries never restart inference.

## Monitoring in WebAdmin

Open **Batch jobs** and select **Only jobs needing attention** to find overdue work, uncertain
submissions and settlement exceptions across all statuses. Filter by time, instance, model
alias or original key. The amounts answer different questions.

| Field | Meaning |
| --- | --- |
| Reserved maximum | Recorded reservation. Use `inspect` below for the live Redis hold. |
| Confirmed cost | Sum of the logged row charges so far. |
| Actual cost | Amount settled against the original billing group. |
| Estimated savings | Estimated standard cost of the same rows at frozen rates minus the actual charge. |

The API sends USD as strings with eight fractional digits. A `null` comparison means the
estimate is unavailable. Check for missing usage, incomplete settlement or a provider charge
without a comparable standard quote. A zero amount is a valid monetary value.

The [Admin contract](../../Services/ConduitLLM.Admin/openapi-admin.json) defines the
deployment-wide `/v1/admin/batches` operations. Use a master credential for API access.
WebAdmin checks site-admin access and forwards the operator's audit identity. Requesting
cancellation returns 202 while outstanding or 409 for a terminal job. A suspended job stays
suspended. Admin streams retained `input`, `output` and `error` files directly and returns
404 for absent, expired or deleted files.

## Operator recovery

Run the Gateway's [local accounting command](../../Services/ConduitLLM.Gateway/Features/Batches/BatchAccountingCommand.cs)
from the published directory as an authorized billing operator. It uses deployment credentials
without starting an HTTP listener. Native deployments use the same arguments with the native
executable. Replace `41` with the original virtual key ID and `batch_example` with the local job ID.

### Inspect the hold

```sh
dotnet ConduitLLM.Gateway.dll batch-accounting inspect 41 batch_example
```

Compare the original group, Redis receipt, live hold, confirmed charges, upstream IDs and
settlement with the manifest lines, outcomes and request logs. A missing, conflicting or
unavailable receipt leaves the held amount unknown. Never clear a hold to force a retry.

### Attach a verified upstream job

After a lost create response, locate the job on the original provider account. If the
provider cannot determine what happened, keep the hold in place. When a matching job exists,
`attach` verifies its original input file before resuming polling.

```sh
dotnet ConduitLLM.Gateway.dll batch-accounting attach 41 batch_example provider_job_id operator_name "Verified original upload on provider invoice 112"
```

### Resolve uncertain charges

Use `resolve` for a terminal job with uncertain accounting or a verified non-invocation.
Compare the manifest, provider statement, local logs and any partial files. A saved provider
job ID and terminal status remain usable after file expiry.

Supply the **total for the whole batch**, including confirmed charges. List only rows needing
evidence. Valid outcomes are `succeeded`, `failed`, `cancelled` and `expired`. If every row
already has a confirmed cost and only the over-reservation total needs approval, use an empty
array. This `approved-plan.json` example adds 0.05 USD on line 2 to 0.20 USD already confirmed.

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

For a verified non-invocation, first stop any worker that could issue the original create.
Confirm with the provider that no job exists and rule out in-flight submissions. Only then
set `NoInvocation` to `true`, `Total` to zero and `Rows` to an empty array. Missing output
alone is insufficient.

```sh
dotnet ConduitLLM.Gateway.dll batch-accounting resolve approved-plan.json
```

Keep the approved plan and supporting evidence under your audit policy. Omit secrets and
prompt text. The command checks every row and records the plan digest, actor, execution
identity and approval time. After interruption, replay the **same plan**. The command rejects
changes to the pinned plan or conflicts with confirmed outcomes, charges or ledger amounts.
Use your audited ledger adjustment process for discrepancies with confirmed charges.

Deleting the original key or group during billing returns 409. Retained request logs also
protect their referenced key and billing group after settlement. You can still disable the key.
