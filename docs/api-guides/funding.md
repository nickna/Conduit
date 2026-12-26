# Wallet funding and posting export

Use this [Admin API](../../Services/ConduitLLM.Admin/openapi-admin.json) for a service that
owns prepaid funding. Gateway owns authorization, reservations, usage charges and usage refunds.
The wallet service must deliver a durable, ordered outbox and reconcile postings. This change
does not enroll any customer, import prior payments or enable a checkout flow.

## Deployment and enrollment

1. Apply `20261224000000_AddFundingAndPostingExport` via the [standalone migrator](../operations/deployment/migration-deployment-strategy.md)
   before starting these hosts. Verify the schema probe on **every** Admin and Gateway instance.
   Only enroll after all instances enforce the new binding rules. Both Gateway persistence
   adapters share the PostgreSQL posting trigger. The additional admission lookup also runs
   for unbound keys on new work.
2. On Admin set `CONDUIT_FUNDING_SERVICE_ID` (1–50 characters), `CONDUIT_FUNDING_ENVIRONMENT`
   (1–100) and a separate high-entropy `CONDUIT_FUNDING_SERVICE_KEY` (32–512 bearer token
   characters). IDs use case-sensitive ASCII letters, digits, dots, underscores and hyphens.
   Keep this credential in the server secret store. Use HTTPS and send only
   `Authorization: Bearer <service credential>`. Master and ephemeral Admin keys cannot
   authorize these operations. The funding credential grants no ordinary Admin access.
3. Point both hosts at the same PostgreSQL database and primary Redis deployment.
   Set Gateway `BillingAdmission__Mode=Enforce`. Verify Redis supports read-only scripts
   (`EVAL_RO` and `GET` on all five pending and reservation keys, Redis 7+).
4. Begin with one verified, isolated zero-balance group. For an existing group, block new work,
   drain outstanding reservations and settlements, and reconcile the two ledgers. Verify
   the group ID and unique external owner against the wallet record. Register a binding
   through a privileged database session, substituting verified values for these example IDs.

```sql
BEGIN;
INSERT INTO "FundingBindings"
    ("VirtualKeyGroupId", "ExternalGroupId", "BindingId", "BindingVersion",
     "WalletId", "Environment", "ServiceId")
VALUES (42, 'owner-42', 'binding-42', 1, 'wallet-42', 'test', 'wallet-worker')
RETURNING "OpeningBalance", "OpeningSequence", "WalletSequence", "HealthSequence";
-- Verify the checkpoint against the paused wallet before committing.
COMMIT;
```

Registration locks the group, rejects ambiguous or mismatched owners and captures the opening
balance in USD and the latest posting sequence. Check the returned values before accepting the
binding. After a lost registration response, verify the existing row against the complete
intended identity. Never retarget a binding or replay historical credit into an opening balance.
Only postings after the opening checkpoint are exported. Old database IDs cannot establish
historical commit order. The binding starts paused with both wallet and health sequences at zero.

Enrolled groups retain their identity, postings and receipts. Direct Admin adjustments, group
deletion, ownership changes and key moves into or out of a bound group are blocked. Disable keys
on closure and preserve the binding for corrections. A schema downgrade refuses to drop an
enrolled ledger. Pause admission and roll back only to hosts supporting this schema and its
admission policy. A pre-migration binary is unsafe for a bound wallet.

## Enforce conduit.im subscriptions

Keep wallet admission paused and key issuance closed during rollout. Install the
web policy endpoint and upgrade Admin, every media worker and every batch worker
before accepting queued work priced by a new Gateway. Verify positive media
estimates using the [media pricing prerequisites](../operations/durable-media-dispatch.md).

Gateway stores `subscriptionDiscountPctV1` in the frozen `BatchJobs.PricingJson`
for new subscription batches. Use an Admin build that reads this field for the
entire retention period, including during rollback. Older strict readers reject
the snapshot and lose the standard cost and savings comparison even after a
batch settles. Before rollout, verify a retained discounted job in Admin and
keep a compatible rollback build. Do not rewrite historical pricing or resettle
jobs to restore a report.

Apply these settings on **every** Gateway.

* Set `BillingAdmission__Mode=Enforce` and `BillingAdmission__RequireSubscriptionPolicy=true`.
* Set `CONDUIT_BILLING_POLICY_BASE_URL` to the direct HTTPS web origin without a path.
  Redirects are refused. HTTP is accepted only on loopback for isolated tests.
* Share a fresh `CONDUIT_BILLING_POLICY_KEY` with the web service, using 32–512
  random bearer characters. Keep it separate from Admin, backend and funding
  credentials. Set the web service's `CONDUIT_FUNDING_ENVIRONMENT` to the exact
  enrolled environment.

Either policy setting activates enforcement even if the explicit guard is false.
Keep the guard enabled so losing both settings fails closed. Installations without
this integration leave both settings **unset** and the guard off. Unbound groups
keep their existing behavior.

Use one shared Redis 7+ primary with `maxmemory-policy noeviction`, adequate headroom,
and script access for both pending reads and sliding-window writes. Monitor eviction
and command failures. Losing counters can reset an allowance. The subscription window
is shared across keys and replicas and survives tier changes within the same minute.
Operator key and group limits still apply independently. Review legacy key limits
before opening traffic so stale per-key caps do not restrict an upgraded plan.

| Plan | Customer usage discount | Requests per rolling minute |
| --- | ---: | ---: |
| Free | 0% | 60 |
| Pro | 10% | 300 |
| Enterprise | 25% | 2,000 |

For new bound work Gateway reads `GET /api/internal/billing-policy/{groupId}` with
the dedicated bearer credential and a two-second timeout. It requires a non-cacheable
version 1 response matching the live environment, group, binding ID and version,
external owner and exact plan values. Enter the undiscounted customer rates in
ModelCost. Gateway applies the admitted discount once. Polling, cancellation and
recognized idempotent replays need no fresh policy.

Check a synthetic bound group before enabling key issuance. Across two keys the
61st Free submission within a minute must return 429 with `Retry-After` and
`X-RateLimit-Scope: subscription:rpm`. Upgrading to Pro grants the additional
allowance immediately. Unavailable or inconsistent policy, pending spend or rate
storage must block new work with 503 even if the general limiter fails open.
Insufficient available funds return 402. To roll back, pause enrollment and
admission, drain accepted work and keep the guard enabled on all serving instances.

## Deliver a wallet operation

All paths below are relative to `/v1/admin/virtual-key-groups/{id}`. Use JSON. Send money and
64-bit integers as canonical base-10 **strings**. One USD is 100,000,000 units and a cent is
1,000,000. A funding amount must be nonzero with magnitude at most 9,999,999,999,999,999,999
units. The resulting balance and lifetime credits must also fit PostgreSQL numeric(19,8).

`POST /funding-operations` accepts this example for a $10 purchase.

```json
{
  "bindingId": "binding-42",
  "bindingVersion": "1",
  "externalGroupId": "owner-42",
  "operationId": "im:test:ledger-123",
  "walletSequence": "1",
  "currency": "USD",
  "amountUnits": "1000000000",
  "reason": "purchase",
  "sourceReference": "payment-123",
  "correlationId": "checkout-123"
}
```

Use a globally unique, immutable operation ID of 1–92 ASCII letters, digits, colons,
underscores, hyphens or dots. Avoid dot segments. Keep source references within 100 characters
and correlation IDs within 128. Supply opaque record IDs without personal data or secrets.
Use positive units for `purchase` and `restoration`, negative for `reversal`, and either sign
for an authorized `support` adjustment. Keep the operator and supporting evidence at the source.
A reversal can create debt. It does not increase lifetime usage or qualify for a usage refund.

Every new funding operation atomically advances the wallet sequence by one, appends a group
posting, saves the receipt and pauses admission. The wallet sequence and binding are the
write precondition. The mutable group's ETag is unnecessary. Concurrent usage changes only
the posting sequence. A 200 response contains the original operation, group, transaction ID,
posting sequence, balance after posting in units and posting time.

After an ambiguous outcome, read `GET /funding-operations/{operationId}` or repeat the
identical POST. Replays preserve the original receipt even after later settlement. A different
payload or wrong sequence returns 409. An invisible binding or unknown receipt returns 404.
Check identity before treating a 404 as a missing receipt. Stop on identity or sequence conflicts.
Use bounded backoff on transient failures. Never mint a replacement ID to recover a timeout.

## Export a bounded statement

Read `GET /postings?limit=100` for the first page. The response contains the binding, currency,
`through`, `nextAfter`, `hasMore` and `data`. Save the first `through` value. While `hasMore`
is true request `GET /postings?after={nextAfter}&through={through}&limit=100`.
The range excludes `after` and includes `through`. The default and maximum limit are 100.
After the last page, omit `through` for the next export and resume at the committed cursor.
Ranges before enrollment or beyond the committed sequence fail. The server rejects gaps.

Each row includes a gap-free per-group sequence, transaction ID, signed amount, balance after,
origin, actor and time. Funding rows carry the operation ID, wallet sequence, source in
`referenceId`, reason and correlation ID. Usage preserves the available idempotency key in
`usageReference`, reference ID and UTC billing window. An aggregate posting can cover many
requests. A `usageRefund` links to the original debit through `originalTransactionId`.
Investigate unrecognized credits before advancing a wallet checkpoint.

Verify the binding and currency, successive sequences and running balance. Import each transaction
once. Match funding against the wallet's own record without adding a second credit. Commit the
cursor with the imported rows. On any unexplained difference, pause and reconcile the account.

## Observe balances and renew admission

`GET /balance-snapshot` returns posted and opening balances, posting and opening sequences,
current wallet and health sequences, admission deadline and observation time. The posted
balance is authoritative at its posting sequence. Pending spend is a separate Redis observation
including reservations. Only `pendingStatus: "observed"` carries usable `pendingUnits`.
`changed` means the PostgreSQL state changed around the read. `unavailable` indicates an
unavailable or invalid sample. Retry either status before displaying available funds.
Redis and PostgreSQL do not provide an atomic joint snapshot.

After all known funding and pending reversals have settled, use `POST /funding-health` with
the current wallet sequence and next health sequence. This example pauses immediately.

```json
{
  "bindingId": "binding-42",
  "bindingVersion": "1",
  "externalGroupId": "owner-42",
  "walletSequence": "1",
  "healthSequence": "1",
  "admissionUntil": null
}
```

To renew, supply an absolute UTC timestamp in `admissionUntil` within the next 60 seconds
of the PostgreSQL clock. A shorter operational deadline can be selected by the wallet worker.
After an uncertain health update, read the snapshot before advancing the sequence.
A stale heartbeat cannot resume a newer pause or refresh a lease after another transfer.
Stop renewing on drift or lost contact. The lease bounds new admissions during an outage.
Already accepted work continues to settle. Expired health, missing enforcement and unknown
pending spend block new work at the balance filter. Positive available funds remain subject
to the Gateway's ordinary pricing, quota and reservation checks.

## Verification

Use a disposable PostgreSQL database with database creation rights for the release migration
tests. Run `./scripts/test/test-dotnet.ps1 -Filter 'FullyQualifiedName~Funding'` with
`DATABASE_URL` set. Check for skipped database tests. See the
[HTTP cases](../../Tests/ConduitLLM.Tests/Admin/Endpoints/FundingEndpointsTests.cs),
[mixed-writer replay tests](../../Tests/ConduitLLM.Tests/Configuration/Migrations/FundingLedgerTests.cs)
and [migration tests](../../Tests/ConduitLLM.Tests/Configuration/Migrations/FundingExportMigrationTests.cs).
