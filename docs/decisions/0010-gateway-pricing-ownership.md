# ADR 0010. Give each Gateway caller a private price

Accepted on 2026-12-04 · [#1768](https://github.com/nickna/Conduit/issues/1768)

## Decision

PostgreSQL holds the authoritative price. Admin edits mutable `ModelCost`
entities. Gateway callers can share a cached snapshot, but each caller must
own the price object it receives. Sharing a mutable association or nested
model could let one request change another request's bill.

[FusionModelCostReader](../../Shared/ConduitLLM.Core/Services/FusionModelCostReader.cs)
rebuilds each cached price with [`CostCacheSnapshot.ToDomain()`](../../Shared/ConduitLLM.Core/Caching/CostCacheSnapshot.cs).
This also recreates associations, models, series and the references back to
the caller's price. When caching is disabled or bypassed, the reader can
return the current repository result directly.

[Gateway registration](../../Services/ConduitLLM.Gateway/Extensions/BillingServicesExtensions.cs)
selects one of two profiles. Each uses separate cache keys.

| Profile | What the billing reader caches | Regression tests |
| --- | --- | --- |
| Managed | Complete prices by ID or model identifier. The [next scheduled change](../../Shared/ConduitLLM.Configuration/Services/ModelCostReader.cs) limits the lifetime of a price or a missing result. | [Isolation and transitions](../../Tests/ConduitLLM.Tests/Core/Caching/FusionPricingCacheTests.cs) |
| NativeAOT | Scalar prices found by ID, including zero prices. Missing prices and model identifier lookups go directly to the store. | [Native cache behavior](../../Tests/ConduitLLM.Tests/Core/Caching/NativeModelCostCacheTests.cs) |

## Evidence

[Native benchmarks](../../evidence/dotnet11-qualification/dotnet11-phase2-native-cache-v2.json)
showed slower lookups on .NET 11 for both x64 and ARM64. Those timings could
not isolate the cost of rebuilding a price. The [managed Windows study](../../evidence/dotnet11-qualification/dotnet11-phase4-pricing.json)
measured copying across 5,400 chat, streaming chat and Responses requests
with one or eight models per price. Copying accounted for less than
**0.86% of Gateway allocations, 0.08% of summed request durations and an
estimated 0.06% of Gateway CPU**. See the [measurement method](../../scripts/qualification/Pricing/README.md#what-the-counters-mean).

An immutable alternative would require a second mapping for every price
field and ownership rules for nested data. The measured cost of copying
did not justify that complexity.

## When to revisit

Reprofile if the request mix, graph size, lookup frequency or target host
changes. Consider a prototype if avoiding reconstruction could repeatedly
save **at least 5% of mean request time, Gateway CPU or allocated bytes** on a
representative path. This threshold only guides investigation. The
[release checks](../operations/dotnet11-managed-qualification.md) still apply.

Verify identical decimal charges, activation and expiry (including a missing
price becoming active), mutation isolation, cancellation and
[cache invalidation and recovery](../operations/application-cache.md#fusioncache-freshness-and-failure-behavior)
under concurrent edits, outages, reconnects and restarts. Preserve wire
and stored formats. After managed qualification, compare matched native
x64 and ARM64 runs.
