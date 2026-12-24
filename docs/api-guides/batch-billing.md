# Batch billing and reconciliation

A [batch job](batch-jobs.md) can finish while its charge still needs review. Check
**Execution** and **Billing** separately. Use [Operate batch inference](../operations/batch-rollout.md)
to configure admission, investigate alerts or drain a route.

## Monitoring in WebAdmin

As a site administrator, open **Batch jobs**, select **Only jobs needing attention**
and choose **Apply filters**. Leave the job status unrestricted to include completed
jobs with unsettled charges. Filter by time, provider instance, model alias or original
virtual key. Open the job and check the recorded row outcomes and billing details.

| Billing field | Meaning |
| --- | --- |
| Reserved maximum | Recorded reservation. [Inspect the hold](#inspect-the-hold) for the current Redis amount. |
| Confirmed row charges | Sum of logged charges so far, which can cover only part of the file. |
| Actual settled cost | Final amount charged to the original billing group. |
| Estimated standard cost | Cost of the same usage at the standard rates saved at admission. |
| Estimated savings | Estimated standard cost minus actual settled cost. |

For API access, use a master credential with the [Admin API](../../Services/ConduitLLM.Admin/openapi-admin.json).
`GET /v1/admin/batches?needsAttention=true` lists jobs across the deployment.
`GET /v1/admin/batches/{id}` returns USD as strings with eight fractional digits.
Zero is a valid amount. If a comparison is unavailable, check `comparisonNote`.

Download retained `input`, `output` and `error` files from **Private files** or
`GET /v1/admin/batches/{id}/files/{kind}`. Absent, expired or deleted files return 404.
`POST /v1/admin/batches/{id}/cancel` returns 202 while cancellation is pending or 409
for a terminal job. Cancellation leaves a suspended job awaiting reconciliation.

## What is held and billed

1. **Admission** freezes the prices and checks that the original virtual key group can
   afford the entire file. Funds remain available until the worker reserves them, so
   concurrent submissions can pass this check and later fail before inference.
2. **Reservation** rounds each row maximum upward to eight decimals before summing.
   For text, the [estimator](../../Services/ConduitLLM.Gateway/Billing/ChatSpendEstimator.cs)
   uses the rewritten request body's UTF-8 byte count as a prompt-token allowance,
   capped at the model input limit. Images require the full model input limit.
   The calculation covers every choice, bounded output and the highest applicable cache
   and reasoning rates. A request whose cost cannot be bounded is ineligible.
3. **Dispatch** rechecks the key, group, hold and available balance before creating the
   upstream job. A queued hold must still be valid. A started hold survives ordinary
   expiry. A definite failure before upstream creation releases the hold. An uncertain
   submission requires [operator recovery](#operator-recovery).
4. **Settlement** [prices reported usage](../../Shared/ConduitLLM.Core/Services/CostCalculationService.Batch.cs)
   at frozen rates. Groq uses the batch input rate for cached reads. Separately priced
   reasoning requires a reported count for nonzero output. Where configured, a trusted
   final provider charge takes precedence and receives the frozen markup once.

Each confirmed row has one request log with its batch ID, custom ID and billing request ID.
The worker rounds charges to eight decimals, with midpoints away from zero, then sums them.
The original group receives a single ledger receipt keyed by the batch billing request ID,
even after key reassignment. Retries reuse the billing timestamp. Ledger confirmation retires
the unused hold. These rules apply in every synchronous billing admission mode.

Cancellation, failure and expiry can leave billable rows. Explicitly unbilled rows can
settle at zero. Missing usage, conflicting evidence or a charge above the reservation
delays the debit. The worker records confirmed rows and asks Redis to raise the hold
if the subtotal exceeds it. For `batch_hold_unverified`, [inspect the live Redis receipt](#inspect-the-hold).
The previous hold may be too small. Settlement retries never restart inference.

Deleting the original key or group during billing returns 409. Retained request logs also
protect their referenced key and billing group after settlement. You can still disable the key.

## Operator recovery

Run the Gateway's [local accounting command](../../Services/ConduitLLM.Gateway/Features/Batches/BatchAccountingCommand.cs)
from the published directory as an authorized billing operator. It uses deployment credentials
without starting an HTTP listener. Native deployments use the same arguments with the native
executable. Replace `41` with the original virtual key ID and `batch_example` with the local job ID.

### Inspect the hold

```sh
dotnet ConduitLLM.Gateway.dll batch-accounting inspect 41 batch_example
```

The first JSON record identifies the job, original group, provider account, receipt and
settlement. The remaining records show each line's outcome, usage presence, cost and log ID.
A missing, conflicting or unavailable receipt leaves the held amount unknown. Never clear
a hold to force a retry or submit a replacement job to recover results.

| Evidence | Action |
| --- | --- |
| Execution is suspended and the original provider job exists | [Attach the job](#attach-a-verified-upstream-job) to resume polling. |
| The job is terminal and settlement needs reconciliation | [Resolve uncertain charges](#resolve-uncertain-charges). |
| The provider confirms that no invocation occurred | Follow the [non-invocation checks](#resolve-uncertain-charges) before releasing the hold. |
| The provider cannot confirm the outcome | Preserve the evidence and hold until the provider can verify the submission. |

### Attach a verified upstream job

Locate the job on the original provider account. `attach` verifies its ID and uploaded
input file, plus the endpoint and completion window when the provider reports them.

```sh
dotnet ConduitLLM.Gateway.dll batch-accounting attach 41 batch_example provider_job_id operator_name "Verified original upload on provider invoice 112"
```

After a successful attachment, monitor the original job in WebAdmin.

### Resolve uncertain charges

Compare the manifest, provider statement, local logs and any partial files. A saved provider
job ID and terminal status remain usable after file expiry.

Supply the **total for the whole batch**, including confirmed charges. Use nonnegative USD
numbers with up to eight decimal places. List only rows needing evidence, identified by
their original line numbers. Valid outcomes are `succeeded`, `failed`, `cancelled` and
`expired`. If all costs are confirmed and only a total above the reservation needs approval,
use an empty array. This `approved-plan.json` adds 0.05 USD on line 2 to 0.20 USD already confirmed.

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

### Verify settlement and the ledger

1. Run [`inspect`](#inspect-the-hold) again. In the first record, check that `Settlement`
   is `Settled`, `SettledAmount` equals the approved total and `Receipt.HeldAmount` is
   zero. Record the original `GroupId` and `BillingRequestId`.
2. Read the ledger separately through Admin with
   `GET /v1/admin/virtual-key-groups/{GroupId}/transactions?page=1&pageSize=100`.
   [Read every page](admin-contract-migration.md#read-every-page) and match
   `data[].referenceId` to `BillingRequestId`.
3. For an invoked batch, expect `Receipt.State` to be `settled` and one matching
   transaction. Compare its `amount` to `SettledAmount` as decimal USD, including
   zero. A positive charge has `transactionType` set to `debit`. For `NoInvocation`,
   expect `Receipt.State` to be `released` and no matching debit.

Investigate discrepancies through your audited adjustment process before closing the case.
