# One provider snapshot per managed chat route

The [first tiering trial](dotnet11-tiered-pgo-matrix.md) improved early
streaming CPU but lost throughput on JSON after other traffic. The two JSON
cases each issued a median of eight monitored SELECTs per validated request
in that trial on both targets. To reproduce the count, subtract the two
`conduit_db_query_executions_total` samples for SELECTs bracketing each
expanded case, divide by 1,000 and take the median of five runs on that host.

## What the new read guarantees

Previously, managed chat loaded a provider including credentials, then
counted and fetched the credentials again. For one route with one page
of credentials, this required three database commands. Rotation between
commands could combine settings from one moment with keys from another.

The [new build](https://github.com/nickna/Conduit/commit/aa77c9b3d0bf3834a0657e046908819582873b91)
uses the existing [request-time snapshot contract](../../Shared/ConduitLLM.Persistence.Abstractions/Interfaces/IProviderRuntimeSelectionReader.cs).
The [EF implementation](../../Shared/ConduitLLM.Configuration/Repositories/ProviderRepository.cs)
uses a single untracked query even if collection includes normally split.
It fetches the current provider and all its keys for each route, including
disabled keys. No result is cached or taken from the model mapping.

* Provider status and keys reflect the same database statement. A change
  committed after that read can affect the next selection. It cannot revoke
  a credential already selected by a request in flight.
* The [factory](../../Shared/ConduitLLM.Providers/DatabaseAwareLLMClientFactory.cs)
  still skips missing or disabled providers, rejects a provider without an
  enabled key, prefers primary keys and breaks ties by ID. Decryption, client
  construction, failover and spend accounting keep their existing paths.
* An explicitly supplied reader wins, including the native Npgsql reader.
  The built-in [provider service](../../Shared/ConduitLLM.Configuration/ProviderService.cs)
  offers the EF reader only with its two built-in repositories using the same
  context factory. Other services can opt in through the optional interface.
  Replaced repositories, derived services and separate stores retain their
  existing policy by default. Management and non-chat lookups are unchanged.

The [selection tests](../../Tests/ConduitLLM.Tests/Providers/ProviderRuntimeSelectionTests.cs)
exercise overrides and ordering. The [database tests](../../Tests/ConduitLLM.IntegrationTests/Tests/ProviderPersistenceParityTests.RuntimeSelection.cs)
check one command, owned graphs, rotation, cancellation and deletion with
both adapters, including a provider with 105 keys. See the
[database review](../../docs/operations/dotnet11-database-compatibility.md)
and [release decision](managed-release.md) for the tested scope.

## Sustained local Chat JSON

The [local measurements](provider-selection-local.json) cover two opposite
launch orders on Linux x64 under WSL2. Each process served 400 warmups and
seven consecutive windows of 1,000 validated requests. Below are medians of
the final three windows per process, after 4,400 prior calls. Each cell gives
the forward and reverse order results. CPU covers the Gateway process.

| Build | CPU ms per call | Calls/s | Completion p50 ms |
| --- | --- | --- | --- |
| Corrected .NET 10 | 5.24 / 5.36 | 355 / 351 | 10.46 / 10.79 |
| .NET 11 with dynamic PGO off | 7.48 / 5.77 | 254 / 338 | 11.55 / 10.91 |
| Same setting with one provider read | 5.50 / 5.25 | 347 / 370 | 10.63 / 9.90 |

All 44,400 requests including warmups validated. Each isolated store
drained and settled exactly 0.55500000 USD. The local result supports a
native retest. It has no identical-copy controls. Other tests used separate
cores on this shared host. The forward order was particularly variable.

To reproduce, use the [local setup](dotnet11-tiered-pgo-local.md) with
corrected .NET 10 in `fixed-gateway`, the earlier .NET 11 publication with
dynamic PGO disabled in `candidate-gateway`, and the new publication in
`parse`. Take only `chat-json` from the [original catalog](../../scripts/qualification/phase0-catalog.json).
Set `profile` to `lateChat`, `warmupRequests` to 400 and `requests` to
1,000. Keep concurrency four. Run the catalog with seven plain windows
on four cores (8–11 here) in table order and then reverse order, using a
new output directory per process. Compute process CPU from tick deltas,
rate from client elapsed time and p50 from fully validated completion times.
An initial attempt with 4,400 warmups in one batch failed client bounds
before timing. Keep it excluded.
