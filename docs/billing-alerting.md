# Billing correctness alerting

Grafana watches for billing failures during real requests and for pricing
problems before traffic arrives. Only the request logs, provider evidence and
ledger can establish what a customer actually owes.

The [managed Admin leader](../Services/ConduitLLM.Admin/Features/ModelCosts/ModelCostServiceCollectionExtensions.cs)
runs the [cost canary](../Services/ConduitLLM.Admin/Features/ModelCosts/ModelCostCanaryHostedService.cs)
for each enabled mapping whose provider and model–provider type association
are also enabled. It validates pricing and calculates the cost of synthetic
positive usage without calling a provider or debiting a group. A pass covers
that sample. Other [pricing rules](architecture/pricing-rules.md), Gateway
routing and actual settlement still need separate verification.

## Configuration

| Service | Setting | Behavior |
| --- | --- | --- |
| Admin | `BillingCostCanary__Enabled=true` | Starts checks immediately on the elected worker. NativeAOT Admin omits the worker. |
| Admin | `BillingCostCanary__IntervalMinutes=5` | Delay after each pass, in minutes. Valid range is 1–1440. |
| Grafana | `CONDUIT_ALERT_WEBHOOK_URL` | Optional receiver URL for the [`conduit-oncall` webhook and policy](../grafana/provisioning/alerting/contact-points.yml). |

[Compose](../docker-compose.yml) forwards these settings. Without a webhook URL
the [Grafana entrypoint](../grafana/conduit-entrypoint.sh) skips provisioning
the contact point and policy. Rules still run. Check the active notification
policy in Grafana before relying on delivery.

[Verify both scrape jobs](monitoring.md#metrics-and-tracing) and confirm that
`conduit_billing_cost_canary_active_models` matches the expected mapping count.
Keep the interval, run time and scrape delay comfortably below the 15-minute
staleness threshold, or adjust the rule with the interval.

## Alerts

The [Grafana rules](../grafana/provisioning/alerting/billing-alerting-rules.yml)
evaluate every minute. The first three alerts check for any increase over
five minutes and treat missing data as OK. **Both canary rules alert on
missing data.** Check Admin scraping and leader logs before changing prices.

| Alert | Trigger | First check |
| --- | --- | --- |
| Billing Revenue Loss Event | `conduit_billing_revenue_loss_dollars_total` increases | Group by `event_type` and `reason`. This counter counts events, despite the currency in its name. |
| Unexpected Zero-Cost Billing | `conduit_billing_zero_cost_total` increases | Inspect `model` and `reason`, then check the request's audit events. A count needn't represent a distinct request. |
| Token Counting Degraded to Character Heuristic | `conduit_token_count_estimates_total{fidelity="character_heuristic"}` increases | Look for `Failed to load encoding` on the affected host. |
| Model Cost Canary Failed | `max(conduit_billing_cost_canary_failed_models) > 0` | Distinguish a worker failure from a mapping failure using [the checks below](#response). |
| Model Cost Canary Stale | `time() - max(conduit_billing_cost_canary_last_run_timestamp_seconds) > 900` for one minute | Check the enabled setting, Admin profile, worker election and last run. |

## Token-count fidelity metric

The [token counter](../Shared/ConduitLLM.Core/Metrics/TokenCountingMetrics.cs)
labels estimates by `fidelity`. Expect `exact` for the model's own vocabulary
and `approximate_vocabulary` for a substitute vocabulary or a conservative
estimate when image dimensions are unknown. Remote image URLs can raise the
approximate share.

`character_heuristic` means vocabulary data was unavailable and the estimate
fell back to characters divided by four. Reservations and fallback billing
may be affected. Restore access to the encoding data, check that this series
stops increasing under traffic and compare affected estimates with provider usage.

## Response

### Canary failure

1. Check `conduit_billing_cost_canary_checks_total{status="failure",reason="run_error"}`
   for an increase and inspect Admin logs for `Model cost canary run could not complete`.
   The worker updates its last-run timestamp even after a failed or partial run.
   Check the number of mappings examined before trusting a fresh timestamp.
2. For a mapping failure, find `ModelCostCanaryFailed` in `BillingAuditEvents`.
   Read `mappingId`, `modelCostId`, `pricingModel` and `reason` from `MetadataJson`.
   If audit persistence failed, use the Admin error log. A model alias can identify
   multiple mappings.
3. Verify that the mapping should be active. For `missing_cost` or
   `inactive_or_expired_cost`, check the associated cost and its validity dates.
   For `invalid_configuration` or `zero_cost`, validate the pricing rules against
   the [synthetic sample](../Tests/ConduitLLM.Tests/Admin/Services/ModelCostCanaryHostedServiceTests.cs).
   Confirm the intended price before changing it. For `calculation_error` or
   `unexpected_error`, inspect the underlying exception.
4. After a [mapping or price change](operations/application-cache.md#mapping-and-price-changes),
   confirm the next pass covers the expected mappings, reports zero failures
   and clears the alert. Check `conduit_billing_cost_canary_status` for value
   `1` on the current `model` and `model_cost_id` labels.

### Live request failure

Match each request to its audit and ledger entries before making corrections.
The [Gateway billing policy](../Services/ConduitLLM.Gateway/Middleware/BillingPolicyHandler.cs)
distinguishes trusted zero cost (`ConfiguredZeroCost`) and no billable usage
(`ZeroCostSkipped`) from `UnpricedUsage` and `ToolUsageMissingCostConfig`.
Investigate missing prices and document any unresolved amount.

If a stream had a parent spend reservation, [inspect its hold](operations/indeterminate-streaming-usage.md#inspect-a-hold).
For an uncertain media outcome, [reconcile the original task](operations/indeterminate-media-tasks.md).
Preserve operation and idempotency keys. Retrying a request to reproduce an
alert can incur a second charge.

## Financial precision and historical reconciliation

The [eight-decimal migration](../Shared/ConduitLLM.Configuration/Migrations/20261011192146_PreserveEightDecimalFinancialAmounts.cs)
widened `numeric(10,6)` to `numeric(12,8)` and `numeric(18,6)` to `numeric(20,8)`
for request costs, spend history, billing and pricing audit costs, ledger amounts
and ledger balances. Group balances and function execution costs already stored
eight fractional digits. Keep the wider columns on application rollback.
Reverting the schema rounds new rows to six digits.

- Record the migration cutover time. Compare fully settled windows written
  under the new schema at eight digits. Existing reconciliation thresholds still apply.
- Earlier rows retain their six-digit rounding. Treat mixed windows with
  delayed writes or pending spend as historical too. Verify discrepancies
  against execution amounts or provider evidence. Preserve historical rows
  and record verified adjustments as separate audited ledger entries.
- If a rounded debit conflicts on replay, retain the pending claim and original
  idempotency key. Follow [legacy ledger recovery](operations/legacy-ledger-replay-recovery.md)
  to verify the committed debit. A new key can charge the customer twice.
