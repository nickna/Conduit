# Gateway pricing measurements

This lab supports [ADR 0010](../../../docs/decisions/0010-gateway-pricing-ownership.md).
Use PowerShell 7, Git, tar, Docker with Linux containers, and the SDKs pinned by
the application and the historical .NET 10 load client. Run in a clean shell
without deployment settings. Reserve loopback ports 25468, 26468, 28068 and
28069. Choose a new output directory outside the repository.

```powershell
pwsh -File scripts/qualification/Pricing/run.ps1 -Work (Join-Path $env:TEMP pricing-lab) -Revision 624c18312786c65bac58a774a1b2279588daed0b
pwsh -File scripts/qualification/Pricing/summarize.ps1 evidence/dotnet11-qualification/dotnet11-phase4-pricing.json
```

The runner exports the selected commit, inserts counters into that **disposable
copy only**, publishes Release binaries and starts disposable PostgreSQL and
Redis containers on loopback. The local provider supplies synthetic usage. The
Gateway accepts probe commands through files in the run directory. Keep this
directory private and never deploy its binaries. The runner stops its own
processes and containers. Keep the output for individual HTTP traces, logs,
drain receipts and binary identities. The portable report is `pricing.json`.

## What the counters mean

- Each graph uses a fresh database and Redis. One routed model has one price.
  The larger fixture adds seven distinct related models and identifiers to
  that price. Three fresh Gateway/provider pairs share the stores for each
  graph. The first chat per process is separate so the first run includes
  a cold database load and later runs can reuse Redis.
- Rotate chat JSON, standard SSE and Responses JSON across runs. Each case
  uses 80 warmups, then 300 measured requests at concurrency four with the
  qualification client. The provider fixture specifies ten 32-character
  chunks and a 2 ms gap. Protocol validation includes content and usage.
  The read-only drain must pass while the Gateway is alive. It checks known
  spend queues and exact persisted totals, including warmups and first calls.
  Redis hold reconciliation and failure recovery belong to release qualification.
- Window totals are Gateway process CPU, managed allocations, elapsed time
  and end working set. They include client startup wait, observer overhead,
  JIT, GC and background work in the Gateway. The provider, client, database
  and Redis run separately. Divide CPU and bytes by successful requests.
  Use the client's mean validated completion time for latency shares.
- Each group sums elapsed microseconds and synchronous copy bytes. `local`
  means the initial in-memory read succeeded, `redis` means the pricing
  envelope was decoded, and `loader` means this call ran the repository
  loader. `joined` covers initial local misses that needed neither a decode
  nor a load, including coalesced fills and local rechecks. Keep these
  separate. The fixture expects two completed pricing reads per request
  in aggregate. It does not infer a production cache hit distribution.
- Lookup time includes generation checks, cache coordination, any adapter
  reads, decoding, loading and reconstruction through the copy. The final
  validity check follows the timer. `redisReadUs` includes the asynchronous
  adapter and network wait, including tag reads. Generation also uses its
  own Redis connection. `loaderUs` includes EF materialization. Timings can
  overlap across callers. Subtracting these stages cannot isolate wire time.
- After HTTP and settlement, replay sequential operations in the same
  process. Each batch warms up for the smaller of 1,000 calls or one fifth
  of the batch. `warm` allows normal expiry. Only the replay scope then
  bypasses payload L1 for `redis`. The direct adapter batch verifies the
  captured key returns the same bytes before reading it. Other batches
  exercise the generation check, actual repository, snapshot creation,
  reconstruction, and generated JSON on that envelope. Report process CPU,
  allocations and wall time per operation. These include background work,
  instrumentation and tiering. They are separate experiments and cannot be
  added to estimate a request.
- Copy time share divides the sum of timed `ToDomain()` spans by the sum of
  request durations. Copy allocation share divides thread-local bytes
  inside that synchronous method by process allocations. For CPU, multiply
  the same run's isolated copy CPU per call by observed calls, then divide
  by Gateway CPU in the window. This is an estimate. It cannot capture all
  indirect GC effects or guarantee the speedup of a replacement.

The 5% screening rule in ADR 0010 applies to this architecture decision only.
Keep these Windows lab measurements separate from the matched Linux release
comparisons and their allocation and performance gates.
