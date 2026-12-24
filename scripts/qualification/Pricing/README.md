# Measure the cost of rebuilding Gateway prices

Use this lab to revisit [ADR 0010](../../../docs/decisions/0010-gateway-pricing-ownership.md).
Start by replaying the [retained Windows measurements](../../../evidence/dotnet11-qualification/dotnet11-phase4-pricing.json).
Keep them separate from the [managed Linux qualification runs](../README.md).

## Replay the report

From the repository root, check the version of the `pwsh` executable you
will use for both replay and collection. The retained report passes with
PowerShell **7.6.11**. Replay needs no running services.

```powershell
pwsh -NoProfile -Command '$PSVersionTable.PSVersion'
pwsh -NoProfile -File scripts/qualification/Pricing/summarize.ps1 -Evidence evidence/dotnet11-qualification/dotnet11-phase4-pricing.json
```

The [summary script](summarize.ps1) validates six runs and prints 18 HTTP
windows plus the median of three sequential batch means for each model count.
It checks request counts, pricing calls, replay stages and exact settlement.

If the unchanged report fails with `Incomplete settlement`, check the shell
before investigating the counters. In PowerShell 7.7.0, casting the stored
string `"0.08557500"` to `[decimal]` produced a slightly different value
during verification. Retry the same file with 7.6.11. Keep the evidence and
exact comparison intact. For a new run, also check each `drain.json` against
the expected request count, log cost, ledger debit, spend and balance.

## Collect new measurements

Use an isolated host with Git, tar, Docker for Linux containers and the
selected revision's toolchains. The retained run used SDK 11.0.100 for
Gateway and 10.0.404 for the load client. Reserve loopback ports 25468,
26468, 28068 and 28069. Start in a clean shell without deployment settings.
A new private work directory outside the checkout will contain synthetic
credentials, process logs and an instrumented Gateway. **Never deploy it.**

```powershell
$work = Join-Path ([IO.Path]::GetTempPath()) ("pricing-" + [guid]::NewGuid().ToString('N'))
pwsh -NoProfile -File scripts/qualification/Pricing/run.ps1 -Work $work -Revision 624c18312786c65bac58a774a1b2279588daed0b
```

The [runner](run.ps1) archives the selected commit and
[instruments](instrument.ps1) only the extracted copy. The instrumenter
requires each source fragment to match once. If a different revision fails
that check, review the changed lookup path before interpreting results.

[Measurement](measure.ps1) uses a loopback provider and disposable PostgreSQL
and Redis containers. The Gateway reads probe commands from files in the
run directory. The script stops its processes and containers. Keep the
per-run traces, logs and drain receipts under `g1/` and `g8/`. The runner
writes `pricing.json` with binary identities and results, then summarizes it.

## What the counters mean

Each price has one or eight associated models, with one routed model.
Each graph starts with fresh stores. Three successive Gateway and provider
pairs share those stores. The first chat in each process is separate so the
first run checks a database load and later runs can reuse Redis.

- **HTTP windows.** Each run rotates chat JSON, standard SSE and Responses
  JSON. Each case uses 80 warmups and 300 measured requests at concurrency
  four. Expect 600 completed pricing reads per window. The read-only drain
  includes first calls and warmups while Gateway is alive. Hold reconciliation
  and recovery belong to release qualification.
- **Lookup sources.** `local` means an initial in-memory hit. `loader` means
  the repository ran. `redis` means the probe decoded a pricing envelope.
  `joined` covers remaining misses, including coalesced fills and local
  rechecks. The mix is specific to this fixture.
- **Elapsed time.** `lookupUs` runs from the generation check through
  `ToDomain()` before the final validity check. `redisReadUs` includes adapter
  and network waits, including tag reads. `loaderUs` includes EF materialization.
  Concurrent and nested timings overlap. Subtraction cannot isolate wire time.
- **Replay.** After settlement the [probe](PricingProbe.cs.txt) runs sequential
  batches in the same process, with up to 1,000 warmups per batch. `warm`
  allows normal expiry. `redis` bypasses local payload reads in the replay
  scope. The direct adapter checks the captured bytes. Other batches isolate
  generation, repository loads, snapshots, copies and JSON conversion.
  Their per-operation values cannot be added to predict a request.

The HTTP window includes client startup wait, Gateway background work, JIT,
GC and instrumentation. CPU and allocation totals cover the Gateway process.
The summary divides those totals by successful requests. Interpret the copy
shares separately.

| Share | Calculation |
| --- | --- |
| Time | Summed synchronous `ToDomain()` durations divided by summed validated request durations |
| Allocations | Thread-local copy bytes divided by Gateway process allocations |
| Estimated CPU | Same-run replay CPU per copy times observed copies, divided by Gateway CPU |

The CPU estimate cannot predict indirect GC savings. The
[5% threshold](../../../docs/decisions/0010-gateway-pricing-ownership.md#when-to-revisit)
guides further investigation only.
