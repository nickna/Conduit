# Monitor batch inference

Gateways expose batch metrics on `/metrics`. The provisioned Grafana rules use the existing Prometheus datasource. Use the [batch rollout and recovery runbook](batch-rollout.md) to pause admission, inspect affected jobs and reconcile charges.

| Metric | Signal | Default alert |
| --- | --- | --- |
| `conduit_batch_queue_oldest_seconds` | Age since admission of the oldest job still in the ready state. An empty queue reports zero. | Over 15 minutes for 5 minutes |
| `conduit_batch_stalled_polls` | Polling jobs more than five minutes past their next action without a live worker lease. Future polls, including backoff, are excluded. | Positive for 5 minutes |
| `conduit_batch_provider_failures_total{provider,kind}` | Observed upstream failures by provider type and failure class, including ambiguous creates and failed terminal jobs. | More than two events per provider in 10 minutes |
| `conduit_batch_item_outcomes_total{provider,outcome}` | New durable row outcomes acknowledged to the observing process. Replayed rows do not increment it. | More than nine observed failures or expirations per provider in 10 minutes |
| `conduit_batch_held_dollars` | Current batch-only funds held in Redis across the original billing groups of unsettled jobs. Includes active and retained holds. | Over $1,000 for 30 minutes |
| `conduit_batch_unresolved_settlements` | Jobs needing operator reconciliation and terminal jobs still awaiting settlement five minutes after completion. | Positive for 5 minutes |
| `conduit_batch_snapshot_timestamp_seconds{source}` | Last successful collection for `jobs` or `funds`. | A source has no sample newer than 3 minutes for 2 minutes |

One elected Gateway samples the durable queue every minute. Fleet queries select the instance with the latest fresh timestamp for the relevant source. Worker events are process counters. Apply `increase` within each instance before summing by provider. A crash after a durable write but before a scrape can lose an observed event. For exact item counts use the retained manifest and Admin batch details.

Held funds use Redis integer currency units. A job can retain more than its original reservation when confirmed charges exceed the bound. A released or settled receipt contributes zero. The funds gauge can lag an admission or settlement by one collection interval. Unreachable stores and a missing total for an already-reserved group invalidate that sample. Failed reads preserve the last good value and its timestamp. Investigate a stale-source alert before relying on the last gauge reading.

Tune the dollar threshold to the deployment's exposure limit and the event thresholds to its normal batch volume. A high hold total alone can be normal while many jobs run. Use the Admin attention filter for the affected jobs and the reconciliation CLI for pinned receipts, confirmed row charges and ledger evidence. Never release a hold solely because an alert fired.
