# ADR 0010. Keep caller-owned Gateway pricing graphs

Decision recorded on 2026-12-04 for
[#1768](https://github.com/nickna/Conduit/issues/1768).

## Decision

Keep rebuilding a private `ModelCost` on each managed lookup. Even with eight
models per price, reconstruction accounted for less than 0.86% of request
allocations, 0.08% of elapsed time and an estimated 0.06% of Gateway CPU.

PostgreSQL stores the authoritative price. Admin edits mutable entities.
FusionCache retains a detached snapshot
and each caller owns its returned model, associations and related objects.
Sharing those mutable objects would let one caller change another's bill.
A new read-only type would require a second mapping for every pricing field,
ownership rules for nested data and tests across the Admin, Gateway and native
contracts. The native scalar profile stays separate.

Before profiling we set a local screening rule. Consider a prototype if avoiding
reconstruction could repeatedly save at least **5% of mean request time,
Gateway CPU or allocated bytes** on a representative path. This is an
engineering threshold for investigating a new model. It grants no release
waiver. None of the measured paths reached it.

## Evidence

[Earlier native comparisons](../../evidence/dotnet11-qualification/dotnet11-phase2-native-cache-v2.json)
found slower isolated .NET 11 pricing reads on both architectures. The
[request measurements](../../evidence/dotnet11-qualification/dotnet11-phase4-pricing.json)
address how much a different ownership model could save. See the
[runner and counter definitions](../../scripts/qualification/Pricing/README.md).

We instrumented a disposable copy of `624c18312` on Windows x64, SDK 11.0.100,
runtime 11.0.0 with Server GC, PostgreSQL 16.15 and Redis 7.4.2. The managed
HTTP pipeline called a loopback provider. Each graph had three fresh
Gateway processes. Each process ran chat JSON, standard SSE and Responses JSON,
rotating the order, with four concurrent requests, 80 warmups and 300 measured requests per
path. All 5,400 measured requests passed. Including first calls and warmups,
each graph settled 3,423 logs at 0.00007500 each. Logs, ledger debits and
lifetime spend all reached 0.25672500 and the group retained 99.74327500.

Each path averaged **two pricing reads per request**. Each row covers 5,400
reads after warmup. We measured the first request separately. It exercised
the PostgreSQL loader once for each fresh database.

| Models per price | Local | Redis | Joined or rechecked | Loader | Copy bytes per request |
| ---: | ---: | ---: | ---: | ---: | ---: |
| 1 | 4,309 (79.8%) | 336 (6.2%) | 755 (14.0%) | 0 (0.0%) | 1,968 |
| 8 | 4,249 (78.7%) | 329 (6.1%) | 822 (15.2%) | 0 (0.0%) | 7,680 |

Medians of three window means show request costs alongside individual reads.

| Models | Path | Completion ms/request | CPU ms/request | KiB/request | µs/lookup | Copy µs/lookup |
| ---: | --- | ---: | ---: | ---: | ---: | ---: |
| 1 | chat-json | 29.3 | 16.61 | 889.3 | 197.9 | 4.9 |
| 1 | standard-sse | 169.9 | 42.97 | 1010.7 | 665.0 | 4.0 |
| 1 | responses-json | 20.0 | 13.39 | 875.0 | 135.7 | 1.4 |
| 8 | chat-json | 25.4 | 16.25 | 901.9 | 190.7 | 7.4 |
| 8 | standard-sse | 175.8 | 32.08 | 1024.8 | 847.2 | 6.0 |
| 8 | responses-json | 22.1 | 13.59 | 881.1 | 146.7 | 7.0 |

The following are the **largest shares across the nine windows per graph**.
Time compares summed copy spans to summed end-to-end durations. Allocation
uses thread-local counters around synchronous reconstruction and process
bytes across each window. CPU estimates multiply sequential replay CPU per
copy by observed calls and divide by Gateway CPU. Instrumentation, tiering,
background work and overlapping waits affect these ratios. They describe
a controlled workload and cannot predict a production speedup.

| Models | Request time | Gateway CPU estimate | Gateway allocations |
| ---: | ---: | ---: | ---: |
| 1 | 0.0402% | 0.0125% | 0.2209% |
| 8 | 0.0798% | 0.0559% | 0.8581% |

Sequential replay below reports the median of three per-process means as
**wall µs / process CPU µs / managed bytes per call**. Each stage was measured
independently. Warm reads retain normal expiry. Redis reads bypass only local
payload reads in the replay scope. The adapter reads the same bytes without
decoding. The direct loader includes EF materialization.

| Operation | One model | Eight models |
| --- | ---: | ---: |
| Warm lookup | 3.14 / 26.88 / 3707 | 4.46 / 46.88 / 6564 |
| Redis lookup | 560.68 / 656.25 / 13513 | 674.72 / 677.08 / 32576 |
| Redis adapter read | 474.39 / 302.08 / 3675 | 552.85 / 260.42 / 12775 |
| Generation check | 0.61 / 7.19 / 608 | 0.60 / 8.13 / 608 |
| PostgreSQL loader | 1503.40 / 1062.50 / 105401 | 1864.29 / 1312.50 / 130036 |
| Rebuild caller graph | 0.27 / 0.41 / 984 | 1.23 / 1.75 / 3841 |
| Build cache snapshot | 0.40 / 0.94 / 880 | 1.55 / 2.42 / 3570 |
| Encode envelope | 6.63 / 10.00 / 2942 | 18.18 / 25.00 / 12030 |
| Decode envelope | 4.75 / 6.25 / 3410 | 21.81 / 31.25 / 10457 |

Reconstruction can account for a large fraction of a local hit's allocations.
The complete request spends much more elsewhere. A shared object would still
need freshness checks, distributed reads and invalidation.

## When to revisit

Reprofile if larger graphs, more lookups, a different request mix or a target
host profile suggests the threshold is reachable. After managed qualification,
compare any prototype in matched native x64 and ARM64 runs. Require identical
decimal charges, effective and expiry boundaries, missing-price activation,
isolated edits, concurrent invalidation, cancellation and recovery across
outages, reconnects and restarts. Preserve [ADR 0007](0007-fusion-cache.md),
wire and stored contracts and Native AOT support.

Routing needs its own profile. Pool EF contexts only after measuring setup
cost and testing state isolation. Use [ADR 0009](0009-staged-native-persistence-refactor.md)
for narrower projections or adapters when a query warrants them. Move linked
sources when ownership causes concrete build or maintenance problems.
Revisit Runtime Async or HTTP retry policy only with workload evidence and
protection against repeating billable provider actions.
