# Qualify a NativeAOT canary

**Production promotion is blocked.** Use the [managed rollout](dotnet11-managed-qualification.md#managed-rollout-and-rollback-procedure)
for production. The [promotion policy](../../deploy/native-canary/promotion-policy.json)
lists missing workload support and evidence. A [new production decision](../architecture/persistence.md)
and the [NativeAOT acceptance criteria](https://github.com/nickna/Conduit/issues/1368)
must be addressed before changing the default runtime.

| Step | What to check |
| --- | --- |
| 1. Select a workload | Check the [Admin](native-aot-admin-feature-matrix.md) or [Gateway](gateway-native-aot-feature-matrix.md) matrix and `GET /health/runtime-capabilities` on each replica. Readiness alone cannot establish route or worker coverage. |
| 2. Verify the build | Run the [native process gate](gateway-native-aot-feature-matrix.md#native-process-gate) and retain [packaging and runtime evidence](native-publish-evidence.md#packaged-image-verification) for the candidate digest. |
| 3. [Measure both runtimes](#reproducible-comparison) | Match source revisions, dependencies and workloads. Preserve failed attempts and verify settlement independently. |
| 4. [Rehearse rollout and rollback](#canary-procedure) | Qualify Admin first. Accept its soak before starting the Gateway canary. |
| 5. [Evaluate promotion](#promotion-gate) | Check each service against the policy and the accepted evidence window. A passing test fixture cannot establish a production soak. |

## Image contract

The [release workflow](../../.github/workflows/release.yml) publishes Linux
amd64 candidates independently of the managed images. Native tags never
advance `latest` or `beta`.

```text
ghcr.io/nickna/conduit-admin-native:<version>-candidate-<run_id>-<run_attempt>
ghcr.io/nickna/conduit-http-native:<version>-candidate-<run_id>-<run_attempt>
```

Use [local builds](native-publish-evidence.md#image-build-and-source) for
entrypoint checks. For qualification, pull the managed (JIT) and native
images by registry digest on the target architecture. Repeat checks after
an SDK, runtime or base image change. Managed ARM64 results cover only managed images.

## Reproducible comparison

Use an idle Linux x64 Docker host and an isolated staging fixture. Apply
the [standalone migrator](deployment/migration-deployment-strategy.md) and
seed settings, credentials and model mappings for a deterministic provider.
Gateway accounts for every request. Allow enough budget and rate-limit
capacity for warm-ups as well as measurements. Both runtimes must use the
same configuration, PostgreSQL, Redis and Wolverine.

### Connect the fixture

For containerized dependencies, pass an existing local bridge as
`-DockerNetwork`. Use container names and internal ports for PostgreSQL,
Redis and the stored provider and credential base URLs. Use separate
host-published addresses for migration, seeding and accounting checks.
The probe reaches the applications on host loopback.

A `network-binding` failure means the collector could not verify the bridge
or host attachment. Selecting a bridge leaves stored URLs unchanged. For Docker
Desktop timeouts, check for `host.docker.internal` in provider URLs. Preserve
the failed fixture, counters, balances and unresolved reservations before
testing direct endpoints on a fresh fixture.

### Prepare workloads and credentials

Pass the published [workload probe](../../Tests/ConduitLLM.GatewayNativeAotTests/README.md)
executable or managed DLL as `-WorkloadProbePath`. Prepare one private JSON file
per workload. Each needs `workload`, `baseUrl` (an HTTP or HTTPS origin),
`requests`, `concurrency`, `warmupRequests` and `timeoutSeconds`. The collector
replaces only `baseUrl` with its container's loopback origin.

| Service | Required workload files | Additional fields in each file |
| --- | --- | --- |
| Admin | `admin-setting-read` | `settingKey`, `expectedValue` |
| Gateway | `gateway-chat-nonstream` and `gateway-chat-sse` | `model`, `prompt`, `expectedContent`, `expectedPromptTokens`, `expectedCompletionTokens` |

Set `CONDUIT_NATIVE_BENCHMARK_API_KEY` privately before **each** service run.
Admin needs a fixture master key which the collector also sets on the
container. Gateway needs an existing virtual key. Keep the key out of workload
JSON and the optional `-ContainerEnvironmentPath` file. That private file
accepts up to 64 KiB of UTF-8 `NAME=value` entries without quotes or duplicate
names. The collector sets both connection URLs, `Wait` startup, Wolverine
provisioning and the container port for both variants.

Supply measured, credential-free metadata in `-EnvironmentEvidencePath`.
Use a real `providerFixtureId` for Gateway. If you use `not-applicable` for
Admin, supply a separate Gateway metadata file before the second run.

```json
{
  "schemaVersion": 1,
  "environmentId": "<staging-host-and-run-identifier>",
  "host": {
    "os": "linux",
    "architecture": "x64",
    "cpu": "<CPU model>",
    "logicalProcessors": 8,
    "memoryBytes": 17179869184,
    "dockerVersion": "<measured version>",
    "kernelVersion": "<measured version>"
  },
  "backingServices": {
    "postgresqlVersion": "<measured version>",
    "redisVersion": "<measured version>",
    "wolverineVersion": "<application package version>",
    "configurationId": "<configuration identifier without secrets>",
    "providerFixtureId": "<Gateway deterministic provider identifier or not-applicable for Admin>"
  }
}
```

### Measure each service

Run the following from the repository root. Set the image variables to
full references including `@sha256:` digests. Supply fixture URLs reachable
from the containers and the retained packaging directories. Omit the network
or environment file entries if unused.

```powershell
$common = @{
    DockerNetwork = $fixtureNetwork
    DatabaseUrl = $fixtureDatabaseUrl
    RedisUrl = $fixtureRedisUrl
    WorkloadProbePath = $publishedProbe
    EnvironmentEvidencePath = '/secure/benchmark/environment.json'
    ContainerEnvironmentPath = '/secure/benchmark/runtime.env'
    PairedRuns = 5
}

# Use the Admin fixture master key for this run.
./scripts/aot/measure-native-container.ps1 @common -Service admin `
  -JitImage $adminJitImageByDigest -NativeImage $adminImageByDigest `
  -WorkloadConfigurationPaths /secure/benchmark/admin-setting-read.json `
  -NativePackagingDirectory artifacts/native-image/admin/packaging `
  -OutputPath artifacts/native-benchmark/admin.json
```

Switch to the Gateway virtual key. Set `$jsonConfiguration` and
`$sseConfiguration` to the two Gateway files. Update `$common.EnvironmentEvidencePath`
and `$common.ContainerEnvironmentPath` if the fixture uses service-specific files.

```powershell
./scripts/aot/measure-native-container.ps1 @common -Service gateway `
  -JitImage $gatewayJitImageByDigest -NativeImage $gatewayImageByDigest `
  -WorkloadConfigurationPaths $jsonConfiguration, $sseConfiguration `
  -NativePackagingDirectory artifacts/native-image/gateway/packaging `
  -OutputPath artifacts/native-benchmark/gateway.json
```

The [collector](../../scripts/aot/measure-native-container.ps1) verifies
the package and selects one Linux/amd64 manifest per image. It runs by local
image ID, discards a warm-up pair and alternates JIT and native order over
5 to 21 pairs (odd counts only). It times cold `/health/ready`, checks the
Admin value or full Gateway content and usage through EOF, and requires a
graceful exit with code zero within `-ShutdownTimeoutSeconds` (default 30).
The schema-4 report retains raw samples and medians for size, compressed
pull size, readiness, memory, throughput and p50/p95/p99 latency.

Check preflight writes while the host is alive. Independently verify request
logs, PostgreSQL spend and Redis holds. Preserve unresolved reservations
even after a clean shutdown.

### Preserve attempts and investigate failures

Keep the public report, `<OutputPath>.attempts` and the full image evidence.
Each collection takes an exclusive writer lock, updates `latest.json` and
writes `attempt.json`. Success preserves `benchmark.json` before atomic
publication. A failed rerun can disqualify a still-visible public report.

Inspect `diagnostics.json` for `phase`, `reason`, `runtime`, `sampleKind` and
`pair`. Check `ownedContainerCleanup` and `privateFileCleanup` separately.
`verification-failed` means cleanup could not be confirmed. Keep private
paths, credentials and child output out of shared reports.

For a separate diagnostic run, invoke the published probe with
`--benchmark-workload-diagnostics <configuration.json> <new-sidecar.json>`.
Check exit status, stdout and sidecar. Warm-up failure may leave only a
diagnostic. Keep uninstrumented measurements for the gate. For SSE, read
timestamps mark completed reads through EOF after `[DONE]`. Match server
spans by trace ID and parent span ID. Convert request offsets with
`stopwatchFrequency` and CPU/GC ticks with `runtimeTickFrequency`.

## Canary procedure

Use an isolated rehearsal environment while promotion remains blocked.

1. Record the JIT digest and database schema version. Migrate before starting
   either host. Run both at the same configuration and schema with
   `CONDUIT_MIGRATION_MODE=Wait` and Wolverine auto-provisioning disabled.
   The [Compose harness](../../deploy/native-canary/compose.yml) provides
   `admin` and `gateway` profiles for staging. Keep production traffic controls
   independent of the canary.
2. Exercise contracts against JIT first. Shadow only safe reads. Mirror a
   write only if it is idempotent and its effects are isolated.
3. [Rehearse both rollback paths](#rollback-and-rehearsal). Route 1% of eligible
   Admin traffic to native. Advance through 5%, 25%, 50% and 100% only after
   24 consecutive healthy monitoring windows at each step.
4. Complete at least 168 hours of Admin soak and record acceptance before
   starting Gateway. Repeat the sequence and a separate 168-hour soak for
   Gateway. Verify every supported workflow in the relevant matrix.
5. Populate a copy of the [canary evidence template](../../deploy/native-canary/evidence.template.json)
   for each service. Retain digests, full attempt and packaging directories,
   dashboard and alert links, test results, rollback evidence and the
   [accepted qualification window](#accepted-qualification-window-and-archived-evidence)
   together.

## Dashboard and alerts

Split panels by service, runtime (`jit` or `native-aot`), digest, deployment
and route. Compare health, restarts, rollout weight, candidate age, request
volume, errors, latency, CPU, memory, database pool pressure, queue depth,
stream disconnects and storage failures with JIT.

Page the release owner and automatically set native traffic to zero on any
of these signals.

- Two consecutive readiness failures or a crash loop.
- Five-minute error ratio above 0.1% or more than 0.05 percentage points above JIT.
- p99 more than 5% above JIT for three consecutive five-minute windows.
- PostgreSQL, Redis or Wolverine errors or dead letters above the JIT rate.
- Any supported contract, authentication, storage, streaming or provider check fails.
- Memory grows for 30 minutes without stabilizing, or CPU or memory exceeds JIT by 20% for 15 minutes.
- A critical security finding or contract mismatch.

## Rollback and rehearsal

Keep the healthy JIT cohort at the recorded digest. Automatic rollback
sets native traffic to zero and pages the release owner. For manual rollback,
make the same traffic change, scale native replicas to zero and restore
the recorded JIT digest if needed. Never run a down migration.

In staging, inject a native readiness failure and verify automatic traffic
removal and paging. Rehearse manual rollback separately. Verify readiness,
HTTP contracts, PostgreSQL, Redis and Wolverine after each rehearsal. Record timestamps, alert IDs, traffic-controller events,
digests and results. Keep building and testing JIT throughout the first
complete native release cycle.

## Promotion gate

The [evaluator](../../scripts/aot/evaluate-native-promotion.ps1) checks the
[policy](../../deploy/native-canary/promotion-policy.json) and recalculates
medians from the paired samples. Each service needs at least five
zero-failure pairs with matching inputs, revisions and digest-bound
Linux x64 publish evidence. Keep request counts, concurrency, warm-ups,
deadlines and input fingerprints identical across variants. The evaluator
checks the retained raw samples against the declared workload settings.

| Measure | Required result against JIT |
| --- | --- |
| Image size, cold readiness time, idle memory | Reductions of at least 10%, 20% and 15% respectively |
| Each workload | No throughput loss and at most 5% p99 regression |
| Canary | Error rate at most 0.1%, full feature coverage, matching public and stored contracts, verified monitoring and rollback |
| Candidate | No unresolved critical vulnerabilities, verified SBOM and provenance |

```powershell
./scripts/aot/evaluate-native-promotion.ps1 `
  -Service admin `
  -BenchmarkPath artifacts/native-benchmark/admin.json `
  -NativePackagingDirectory artifacts/native-image/admin/packaging `
  -CanaryEvidencePath artifacts/native-canary/admin-evidence.json `
  -QualificationEvidencePath artifacts/native-canary/qualification.json

./scripts/aot/evaluate-native-promotion.ps1 `
  -Service gateway `
  -BenchmarkPath artifacts/native-benchmark/gateway.json `
  -NativePackagingDirectory artifacts/native-image/gateway/packaging `
  -CanaryEvidencePath artifacts/native-canary/gateway-evidence.json `
  -AdminCanaryEvidencePath artifacts/native-canary/admin-evidence.json `
  -AdminBenchmarkPath artifacts/native-benchmark/admin.json `
  -QualificationEvidencePath artifacts/native-canary/qualification.json
```

A blocked policy or a failed requirement holds promotion. `-ReportOnly` can
return a zero exit code for a hold. Check the decision and keep the default
gating behavior for qualification.

## Accepted qualification window and archived evidence

Start from a copy of the [qualification template](../../deploy/native-canary/qualification.template.json).
A pending record always holds promotion. Supply a nonzero lowercase GUID
in N format as `qualificationId` and UTC `windowStartedAt` and `windowEndsAt`.
An accepted record sets `status` to `accepted` and contains both service keys.
Leave `services.gateway` null during Admin qualification. Each accepted
entry has this shape.

```json
{
  "selection": "latest",
  "attemptId": "<successful attempt GUID in N format>",
  "reportSha256": "<original benchmark file SHA-256>",
  "canaryEvidenceSha256": "<original canary evidence file SHA-256>",
  "latestAttemptId": "<acknowledged latest attempt GUID in N format>",
  "latestAttemptSha256": "<original acknowledged attempt.json SHA-256>",
  "acceptedAt": "<UTC time when this service's evidence was accepted>",
  "acceptedBy": "<reviewer identity>"
}
```

Hash the original bytes using lowercase SHA-256. For `latest` selection,
the successful and latest attempt IDs must match. Verify reviewer identity
independently. All timestamps must use UTC with `Z` or `+00:00`. Record
acceptance after collection and soak. The window must contain collection,
soak, acceptance and evaluation. Gateway qualification requires both services
in the same window, including the gap between soaks. Review retained evidence
again before extending or replacing the window.

The current policy requires `latest-only`. Only a reviewed `approved-archive`
policy allows `selection: historical`. In that case identify the successful
archived report and acknowledge the later failed attempt inside the window
before acceptance. Keep `-BenchmarkPath` pointing to the public output.
The evaluator locates the immutable `benchmark.json` under its `.attempts`
directory. A running writer, subsequent attempt (including Admin), changed
evidence or expired window holds promotion. See the [collector tests](../../scripts/aot/test-native-benchmark-collector.ps1)
and [promotion tests](../../scripts/aot/test-native-promotion.ps1) for
failure cases.
