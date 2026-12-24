# Application cache probe

Use this [executable](Program.cs) to check FusionCache behavior with
[JSON reflection disabled](ConduitLLM.CacheProbe.csproj). For live cache
policy, invalidation and rollback, see [cache operations](../../docs/operations/application-cache.md).

## Run without services

Start at the repository root in PowerShell 7 with the [.NET SDK](../../global.json).
Use a fresh session with all three `CONDUIT_CACHE_PROBE_*` variables unset.

```powershell
dotnet run --project tools/ConduitLLM.CacheProbe -c Release
dotnet run --project tools/ConduitLLM.CacheProbe -c Release --no-build -- mappings
```

The first command runs `all`. The second reuses that build and selects one
mode. Look for exit code zero and the final line below. A pass covers only
the selected mode and configured stores.

```text
PASS production application-cache graph with JSON reflection disabled
```

| Mode | What it checks |
| --- | --- |
| [discovery](DiscoveryDomainProbe.cs) | Priced and unpriced results stay separate. Invalidation removes the priced result. |
| [functions](FunctionDomainProbe.cs) | Function IDs share a cache key across order and duplicates. Each caller owns its tool schema. The fixture enables function discovery. |
| [mappings](MappingDomainProbe.cs) | Routing, pricing and model capabilities survive copying. Invalidation forces a reload. |
| [pricing](PricingDomainProbe.cs) | A caller can mutate a price or rule without affecting other callers. Repricing changes the next read. |
| [compose](CompositionProbe.cs) | Admin and Gateway registrations share a namespace and preserve the host's distributed store. Redis adds cross-host tag invalidation. |

Each of the first four modes checks that 32 concurrent misses trigger a
single load. `compose` also checks serialization and metric labels.

## Read from Redis in a fresh process

Use a dedicated, disposable Redis instance. In a separate terminal, this
example starts one on loopback with [Docker](../../scripts/README.md#start-a-local-stack).
Stop it with Ctrl+C after the checks.

```powershell
docker run --rm -p 127.0.0.1:16396:6379 redis:7.4-alpine
```

After Redis is ready, run the pair in the original PowerShell session.
Keep the same endpoint and environment for both processes. Generate a fresh
environment for each new pair. Generation metadata persists after payloads
expire. Never flush a shared Redis instance.

```powershell
$env:CONDUIT_CACHE_PROBE_REDIS = '127.0.0.1:16396'
$env:CONDUIT_CACHE_PROBE_ENVIRONMENT = "probe-$([guid]::NewGuid().ToString('N'))"
dotnet run --project tools/ConduitLLM.CacheProbe -c Release --no-build -- discovery-write
if ($LASTEXITCODE) { throw 'Cache write failed' }
dotnet run --project tools/ConduitLLM.CacheProbe -c Release --no-build -- discovery-read
```

The reader must find the complete Redis (L2) value without invoking a loader.
It then invalidates the entry. Repeat with `functions-write` and `functions-read`
or `mappings-write` and `mappings-read`. Leave `CONDUIT_CACHE_PROBE_ENVIRONMENT`
unset for ordinary runs so they get a fresh namespace.

## Diagnose pricing and database failures

Two probe assertions predate the current pricing reader.

- **Redis restart.** `pricing-write` passes, then `pricing-read` fails with
  `Healthy L2 must not load.` The [fixture](PricingDomainProbe.cs) lacks
  `IModelCostScheduleReader`, so the [pricing reader](../../Shared/ConduitLLM.Core/Services/FusionModelCostReader.cs)
  calls the underlying service directly for the missing model identifier.
  The fixture rejects that call. Use the [pricing tests](../../Tests/ConduitLLM.Tests/Core/Caching/FusionPricingCacheTests.cs)
  for scheduled misses, expiry and independent Redis reads.
- **PostgreSQL baseline.** A managed `all` run with `CONDUIT_CACHE_PROBE_POSTGRES`
  set to an Npgsql connection string runs [the EF baseline](DatabaseBaseline.cs).
  Use an **empty disposable database**. It creates tables and seeds a
  `cache-probe` mapping. Discovery and mapping each expect one cold query
  and zero on local hits. The probe fails at
  `FusionCache billing cold: expected 2 queries, got 1.` The [current repository](../../Shared/ConduitLLM.Configuration/Repositories/ModelCostRepository.cs)
  fetches candidates in one query. Later database checks, including Redis
  reads after restart, never run after this failure.

## Test durable recovery

The xUnit suite reads [different settings](../../Tests/ConduitLLM.Tests/README_TEST_DATABASE_SETUP.md#postgresql-and-redis).
Set `CONDUIT_CACHE_TEST_REDIS` to a single non-TLS Redis endpoint on a
private network such as `127.0.0.1:16396` above. Set `CONDUIT_CACHE_TEST_POSTGRES`
to an Npgsql connection string for a disposable instance with database
creation and removal rights. The distributed test skips if either is missing.
Two pricing tests also skip without Redis.

```powershell
./scripts/test/test-dotnet.ps1 -Filter 'FullyQualifiedName~FusionPricingCacheTests|FullyQualifiedName~DistributedDiscoveryCacheTests'
```

[DistributedDiscoveryCacheTests](../../Tests/ConduitLLM.Tests/Core/Caching/DistributedDiscoveryCacheTests.cs)
disconnects Redis through a proxy, updates a price through Admin and checks
that PostgreSQL retains a scheduled retry. Both replacement Gateways must
converge after the original message succeeds. The test also checks missed
backplane notifications and duplicate events. Use
`FullyQualifiedName~Core.Caching` to run the [full cache suite](../../Tests/ConduitLLM.Tests/Core/Caching/).

## Publish the native probe

On Windows x64 with NativeAOT build tools, run the published executable
directly. Supply the same modes as above without the `dotnet run` separator.

```powershell
dotnet publish tools/ConduitLLM.CacheProbe -c Release -r win-x64 -p:PublishAot=true -p:ConduitAotAudit=true -m:1 -nr:false -o artifacts/cache-probe/native
./artifacts/cache-probe/native/ConduitLLM.CacheProbe.exe
```

The [native build](../../Directory.Build.props) excludes the EF baseline.
Use the [published host checks](../../docs/operations/native-publish-evidence.md)
to verify the actual services. See [Conduit tools](../README.md) for related
health and recovery checks.
