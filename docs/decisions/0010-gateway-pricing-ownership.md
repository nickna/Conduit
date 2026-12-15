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

## When to revisit

Reprofile if larger graphs, more lookups, a different request mix or a target
host profile suggests the threshold is reachable. After managed qualification,
compare any prototype in matched native x64 and ARM64 runs. Require identical
decimal charges, effective and expiry boundaries, missing-price activation,
isolated edits, concurrent invalidation, cancellation and recovery across
outages, reconnects and restarts. Preserve [cache freshness and isolation](../operations/application-cache.md#fusioncache-freshness-and-failure-behavior),
wire and stored contracts and Native AOT support.

Routing needs its own profile. Pool EF contexts only after measuring setup
cost and testing state isolation. Use [the persistence contract](../architecture/persistence.md)
for narrower projections or adapters when a query warrants them. Move linked
sources when ownership causes concrete build or maintenance problems.
Revisit Runtime Async or HTTP retry policy only with workload evidence and
protection against repeating billable provider actions.
