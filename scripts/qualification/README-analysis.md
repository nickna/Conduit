# Replay Gateway measurements and reconcile spend

Use these Python tools from the repository root to check artifacts from
[managed runtime qualification](README.md). They use the standard library,
read local evidence and write reports. They never change balances or release
reservations. Keep the original files intact. For Admin results use the
[Admin replay procedure](AdminCache/README.txt).

## Replay a focused comparison

Use the **original ZIP** for a streaming block and the JSON index cited by
its [study](../../evidence/dotnet11-qualification/managed-release.md).
The example uses the [streaming results index](../../evidence/dotnet11-qualification/dotnet11-streaming-results.json).
Use Python 3.11 or later for `hashlib.file_digest`.

```powershell
$archive = Read-Host 'Path to the original streaming block ZIP'
python scripts/qualification/replay_stream.py $archive `
  --index evidence/dotnet11-qualification/dotnet11-streaming-results.json
```

[Replay](replay_stream.py) requires exactly one matching ZIP digest in
`nativeBlocks`. If it cannot find one, verify the download and index before
proceeding. Repacking the files changes the digest. Replay checks the
published copies, workload, financial results and control ratios. When the
index includes a `review`, it checks the recorded limits and measurements
too. A reproduced failure remains a failure. Apply the
[decision rule](../../docs/operations/dotnet11-streaming-qualification.md#decision-rule)
across all blocks.

### Index a new streaming block

For a new `stream-control` or `stream-comparison` ZIP, check its SHA-256
against the workflow artifact digest. Confirm the run, attempt, block,
processor, workload, metric and revisions against the job and its receipts.
Keep the published study index unchanged.

1. Create a separate JSON file with a `nativeBlocks` array. Copy the entire
   `stream-control.json` object from the ZIP into the array once. If the
   job failed before writing it, investigate the incomplete block.
2. Add three fields to that object. Set `digest` to `sha256:` followed by
   the lowercase ZIP hash. Set `sourceBindingsSha256` and
   `harnessBindingsSha256` to the lowercase SHA-256 hashes of the original
   `source-bindings.json` and `harness-source-bindings.json` bytes respectively,
   without prefixes.
3. For `threads`, also set `outerCpuComponentsMilliseconds` to the result
   of [thread_cpu.analyze](thread_cpu.py) with the extracted `measure`
   directory as a Python `Path`, its parsed `manifest.json` and `components=True`.
4. Review `summarySha256` against `summary.json`, each debit against its
   financial receipt and both control directions against the decision rule.
   Run the replay command above with `--index` pointing to the new file.
   A local index checks reproducibility. It cannot independently establish
   artifact provenance or grant performance acceptance.

## Summarize a full run

For an extracted `main` run, select the directory containing `configuration.json`.
Check the primary and expanded core profiles separately. Use new output
filenames. The explicit catalog paths let you replay a run on a different
machine without changing its recorded configuration.

```powershell
$run = Read-Host 'Path to the extracted main run'
python scripts/qualification/summarize.py --directory "$run/measure" `
  --configuration "$run/configuration.json" --catalog "$run/measure/catalog.source.json" `
  --output "$run/summary-replay.json"

python scripts/qualification/summarize.py --directory "$run/core-measure" `
  --configuration "$run/core-configuration.json" --catalog "$run/core-measure/catalog.source.json" `
  --output "$run/core-summary-replay.json"
```

[Summarization](summarize.py) checks source, SDK, runtime and architecture
bindings, manifests, client and provider observations, warmups and observer
windows. Exit code 2 indicates an evidence error. On exit 0, compare each
report with its original `summary.json` or `core-summary.json`. The local
`profileDirectoryScope` can differ. `collectionValidated` covers evidence
integrity. In the primary `main` summary, expect `allWorkloadsPassed=false`.
Check `runs[].kind` for exactly one `known-legacy-failure` per repetition
on the legacy `responses-json` case and no `failed` entries. The expanded
core summary must have `allWorkloadsPassed=true`.

| Measurement | How to read it |
| --- | --- |
| Requests | Count validated completions separately from cancellations and failures. A provider completion followed by a Gateway 502 cannot count as successful throughput. |
| Payload identity | Match `logicalCaseId` across providers. `caseId` identifies artifacts. A request marker may recur in a different `providerInstanceId`. Billing IDs must stay unique across the financial profiles. |
| Timing | Compare runs with their matching control on the same host. Use the median and range of paired ratios. Never pool request quantiles across runs or profiles. |
| Tails | Default comparisons need five pairs. Each run needs 100 observations for p95 and 1,000 for p99. Smaller samples remain descriptive, especially for [pressure](Pressure/PHASE2.md). |
| Streaming | First content, first provider chunk, first awaited flush and full validation are different events. A role event may flush before content. Histogram deltas give counts and means, without a per-request tail distribution. |
| Process cost | The Gateway window excludes separate warmups but includes background work, observer overhead and waits for the client. CPU and sampled peak working set describe the process. |

The default throughput floor is 95% of control. Completion latency allows
the larger of 5% or 2 ms, applied to each pair before taking the median.
The CPU allowance is 5% and the peak memory allowance is 10%. These are
diagnostic limits. Neither a passing ratio nor a validated collection
grants release approval.

### Missing allocation results

The [observer](ObserverV2/) records Server GC mode and configuration.
.NET 10.0.15 Server GC can omit allocations from retired heaps. For every
affected window, including a positive delta, `allocationEvidence.valid` is
false. Keep the raw lifetime counters. Leave per-request bytes, allocation
ratios and their budgets unavailable. Negative deltas outside that known
case fail validation. Older samples without GC metadata cannot establish
a valid comparison. Use a [separate calibrated measurement](Allocation/README.md)
for managed bytes.

## Reconcile the complete database history

Include **every profile** that wrote to the same database in execution
order, with warmups. For the `main` candidate use the same `$run` as above.

```powershell
python scripts/qualification/reconcile.py --snapshot "$run/accounting/candidate/snapshot.json" `
  --directory "$run/measure" --directory "$run/core-measure" `
  --expectation "$run/candidate-financial-expectation.json" `
  --output "$run/candidate-financial-replay.json"
```

For the fixed control replace `candidate` with `fixed` in all three paths.
For the legacy control replace `candidate` with `legacy` in the snapshot,
expectation and output paths and omit `--directory "$run/core-measure"`.
Use the [runner's](run-runtime-matrix.ps1) expectation file unchanged.
It binds the cohort, source revision, ordered
manifest hashes and `knownResponsesFailure` flag. The expanded profile
starts with the primary profile's cumulative log counts.

1. **Check live drain receipts.** Before shutdown the [drain probe](Drain/)
   checks cumulative logs, ledger, spend, balance and known PostgreSQL spend
   queues while the consumer is running. Inspect `knownPersistedSpendDrain`
   in the summary. Redis pending counts and a clean shutdown alone cannot
   establish settlement.
2. **Check the snapshot.** [Reconciliation](reconcile.py) validates exact
   decimal amounts, spend units of `0.00000001`, log counts, token and cost
   combinations, ledger continuity, idempotency, credits and reservations.
   Some logs lack a billing ID, so compare whole cohorts with the expected
   counts and amounts. SQL and Redis reads occur separately. The snapshot
   cannot attest to queue drain and reports `messagingDrainQualified=false`.
3. **Inspect remaining holds.** Before usage arrives, compare persisted
   token estimates with fixture rates, Redis settlement records and
   reservation bounds. After usage, require disconnect and usage evidence,
   known spend and the exact unresolved hold. A remaining hold keeps
   `fullyReconciled` false even if the financial checks pass.

Exit 0 means the financial invariants passed. On exit 2, inspect
`failedChecks` or `evidenceError`. The main legacy control must reproduce
one known Responses failure per repetition and a missing charge of
`0.00007500` per failure. Its recorded spend must still balance, with only
`noCompletedProviderWithoutKnownCharge` failing. Keep that control
unqualified. Other failures require investigation.

## Test the analysis tools

Run the offline regression cases for the Gateway, streaming controls,
processor selection and Admin comparisons without provisioning services.

```powershell
python -m unittest discover -s scripts/qualification -p 'test_*.py' -q
python -m unittest discover -s scripts/qualification/AdminCache -p 'test_*.py' -q
```
