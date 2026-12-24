# Reconcile unresolved provider usage and pricing

Use this procedure for streaming or nonstreaming chat when Gateway cannot
establish the total charge. **Keep the original billing request ID. Never
replay provider or function work to discover its cost.** For a batch job,
use [batch recovery](../api-guides/batch-billing.md#operator-recovery).

## Inspect a hold

1. Match the billing request ID, owning virtual key and billing group to the
   request audit. Chat and Responses set `x-request-id` from the billing ID.
   An error handler can supply a trace ID instead. Confirm the ID against the
   [accounting record](../../Services/ConduitLLM.Gateway/Usage/RequestAccountingContext.cs).
2. In restricted operator tooling, use
   [`IBatchSpendUpdateService`](../../Shared/ConduitLLM.Persistence.Abstractions/Configuration/Interfaces/IBatchSpendUpdateService.cs).
   Call `GetSpendReservationReconciliationAsync(virtualKeyId, reservationId)`
   with the original billing ID as `reservationId`. This is an internal
   service operation. For a group inventory, inspect the Redis hash
   `spend_reservations_indeterminate:group:{groupId}` by request ID and filter
   for `resolved=false`. Use the typed amounts when calculating cost.
3. Check `VirtualKeyId`, `BillingWindowStartUtc`, `Reason`, `KnownAmount`,
   `HeldAmount` and `Resolved`. A resolved record retains the disposition,
   provider amount, actor and note. Verify it against the ledger before
   closing the incident.
4. If there is no record, verify the key and group before proceeding. A
   [legacy hold](#verify-ownership-of-legacy-holds) can lack an owner. If
   [finalization](../../Services/ConduitLLM.Gateway/Middleware/UsageTrackingMiddleware.Reservations.cs)
   logged a critical persistence failure, restore Redis and reconstruct the
   evidence before resolving anything. A request admitted without a parent
   reservation can still bill known spend, but has no hold to reconcile.

Started holds and reconciliation records have no automatic expiry. Back up
Redis with the pending spend queue, including reservation ownership, original
bounds and recovery evidence. Never delete a hold to clear an alert.

## When usage is incomplete

Gateway records actual provider starts and preserves completed work across
cancellation, HTTP errors and failed server-sent event writes. Cancellation
before a future call adds no invocation. If no provider work began, Gateway
can release the unstarted reservation.

- **Streaming.** Later cumulative usage and hosted-tool snapshots replace
  earlier ones. A finish reason can precede revised usage. The stream must
  finish and dispose successfully before usage is complete.
- **Nonstreaming.** A missing report on any call leaves the request unresolved.
  The bounded estimator can cover a single call where supported. A final
  conversation or combined response cannot establish missing multi-call usage.
- **Partial pricing.** Gateway prices each call and hosted tool independently.
  Check function metadata for a null `llmCost` or `providerToolCost` and
  partial values in `knownLlmCost` or `knownProviderToolCost`. The request
  log retains known cost. Client summaries omit unverified totals.

For a reservation of **0.25 USD**, priced calls of 0.05, tools of 0.03
and functions of 0.05 queue **0.13 USD** once. Gateway holds the remaining
**0.12 USD** while another call is unresolved. The hold measures reserved
funds. It cannot establish what the provider actually charged.

## Resolve the outstanding amount

Match provider evidence to the original invocation and applicable price.
Exclude **all** provider, hosted-tool and function costs already in
`KnownAmount`. If the missing call in the example costs 0.04 USD, supply
0.04. The final amount is 0.17 USD.

Use the [reconciliation service](../../Shared/ConduitLLM.Configuration/Services/BatchSpendUpdateService.Reconciliation.cs)
through restricted tooling. Call
`ReconcileSpendReservationAsync(virtualKeyId, reservationId, providerAmount, disposition, auditActor, auditNote)`.
Record the accountable operator and a reference to the evidence.

| Disposition | `providerAmount` |
| --- | --- |
| `AuthoritativeProviderCost` | Only the confirmed outstanding amount. |
| `ProviderCostWaived` | Zero. An authorized operator documents why the missing cost cannot be established and waives that portion. |

On `Settled`, Redis queues the confirmed additional amount in the original
billing window, releases the remaining hold and records the settled total
and disposition atomically. Verify the resolved record and the ledger after
the normal spend flush. Retain the record for audit and replay.

If confirmation is lost, repeat only the identical audited operation.
`AlreadySettled` confirms the previous result. For `Conflict` or `Missing`,
stop and recheck ownership, audit fields and current known spend. A concurrent
update can change the amount still outstanding. Never submit the full original
request cost to resolve a partial charge.

## Verify ownership of legacy holds

Drain older writers before enforcing ownership. Inventory outstanding holds.
Ordinary lifecycle operations reject missing owners, even when a sibling
virtual key belongs to the same group. Verify the original key and request
against independent request, provider or ledger evidence. Leave unverified
started holds in place. Unstarted holds can expire through normal cleanup.

Only after verification, call
[`RecoverLegacySpendReservationOwnerAsync`](../../Shared/ConduitLLM.Configuration/Services/BatchSpendUpdateService.Ownership.cs)
with `virtualKeyId`, `reservationId`, `auditActor` and `auditNote`. This
binds the owner without charging, extending expiry or changing the amount.

- `Recovered` binds the owner. `AlreadyRecovered` confirms the same key,
  actor and note. Identical evidence can restore a missing owner while
  preserving the first observation time.
- `Missing` means no recoverable record was found. `Conflict` protects an
  existing owner, a different reconciliation identity or conflicting evidence.
  Never relabel an existing owner.

The Redis hashes `spend_reservation_owners:group:{groupId}`,
`spend_reservation_owner_recovery:group:{groupId}` and
`spend_reservation_bounds:group:{groupId}` preserve ownership, recovery audit
and original maximum respectively. Reserve replay requires the same owner
and numeric maximum even after partial settlement. Ownership recovery cannot
restore a missing original bound. Complete existing accounting through normal
settlement or audited reconciliation without inventing a bound.
