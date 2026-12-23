# Recover a historical batch-spend replay

Use this procedure when a Redis processing claim conflicts with a committed
ledger debit rounded to six decimal places. This concerns the spend flusher.
For an inference job, see [batch billing recovery](../api-guides/batch-billing.md#operator-recovery).

**Keep the processing claim and its `batch-spend:<claim-id>` key intact.**
The same six-decimal debit can come from several eight-decimal adjustments.
Current balances, rounded totals and the pending claim alone cannot prove
the original amount.

## Verify the original operation

1. Obtain the original adjustment payload with the exact amount, claim ID,
   group and billing window. Obtain independent evidence linking that operation
   to the committed ledger row before claim acknowledgement. If either is
   missing, leave the claim pending for investigation.
2. Read the matching `VirtualKeyGroupTransactions` row. Record its ID,
   idempotency key, group, transaction and reference types, reference ID,
   nullable billing window, creation time, stored amount and balance after.
   Confirm an active system batch debit with no prior original-amount evidence.
3. Confirm the positive original amount has at most eight decimal places,
   differs from the stored amount and rounds to it at six places. Record the
   incident reference and operator. The migration that added `OriginalAmount`
   leaves historical rows unverified. New idempotent writes retain the exact
   unsigned amount in `numeric(20,8)`.

## Record the bounded approval

This step **writes evidence to one ledger row**. Review the
[approval script](../../scripts/db/approve-legacy-ledger-replay.sql) and use
a trusted PostgreSQL operator connection. For this example, set
`PGSERVICE` to a verified connection profile and keep credentials out of
the command line. Run from the repository root and replace every example
value with the verified snapshot. Use an empty billing-window string for
SQL NULL.

```powershell
if (-not $env:PGSERVICE) { throw "Select the verified PostgreSQL service first" }
psql -X --set=ON_ERROR_STOP=1 `
  --set=ledger_id=123 --set=group_id=7 `
  --set=idempotency_key=batch-spend:verified-claim --set=reference_id=verified-claim `
  --set=transaction_type=2 --set=reference_type=3 `
  --set=billing_window_start_utc=2026-10-01T12:00:00Z `
  --set=created_at_utc=2026-10-01T12:01:02.123456Z `
  --set=balance_after=99.875000 --set=stored_amount=0.125000 `
  --set=original_amount=0.12500001 --set=verified_by=operator-identity `
  --set=evidence_reference=incident-1607-verified-original-operation `
  --file=scripts/db/approve-legacy-ledger-replay.sql
if ($LASTEXITCODE -ne 0) { throw "Check approval status before proceeding" }
```

The script locks the row, checks the complete snapshot and writes only
`OriginalAmount`, `OriginalAmountVerifiedBy`, `OriginalAmountEvidence` and
`OriginalAmountVerifiedAtUtc`. Changed data or conflicting evidence aborts
the transaction. After a lost confirmation, an identical approval preserves
the first actor, evidence and timestamp.

## Verify acknowledgement

Let the normal flusher retry the original claim. EF and typed Npgsql stores
recognize the approved adjustment as already applied (`Applied = false`).
Any different amount still conflicts, even if it rounds to the same value.

Verify one ledger row, the approval audit, unchanged `Amount`, `BalanceAfter`
and group balance and spend, and removal of the original processing claim.
Keep the independent evidence with the incident.
