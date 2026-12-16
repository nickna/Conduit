# NativeAOT image, benchmark, and canary runbook

**Production promotion is blocked.** The [promotion policy](../../deploy/native-canary/promotion-policy.json)
lists the outstanding requirements. The [persistence decision](../architecture/persistence.md)
keeps production on JIT. Review the [Admin](native-aot-admin-feature-matrix.md)
and [Gateway](gateway-native-aot-feature-matrix.md) contracts before choosing
a native workload. Healthy replicas can still lack required endpoints and workers.

The [release workflow](../../.github/workflows/release.yml) publishes immutable
candidate tags and leaves the ordinary managed release independent.

```text
ghcr.io/nickna/conduit-admin-native:<version>-candidate-<run_id>-<run_attempt>
ghcr.io/nickna/conduit-http-native:<version>-candidate-<run_id>-<run_attempt>
```

Native candidates never advance `latest` or `beta`. Changing the production
runtime requires a reviewed successor to the persistence decision and completion
of the [NativeAOT acceptance criteria](https://github.com/nickna/Conduit/issues/1368).

## Image contract

The [Admin](../../Services/ConduitLLM.Admin/Dockerfile.native) and
[Gateway](../../Services/ConduitLLM.Gateway/Dockerfile.native) native images
target `linux/amd64` only. They start the native executable directly as a
non-root user and use a separate native health probe. Debug symbols stay in
the Docker `symbols` target. Release candidates require image scans, SBOM and
provenance attestations.

Build and verify local images from the repository root on Linux x64.

```powershell
docker build --file Services/ConduitLLM.Admin/Dockerfile.native --tag conduit-admin-native:local --build-arg TARGETARCH=amd64 .
./scripts/aot/verify-native-image.ps1 -Image conduit-admin-native:local -Service admin

docker build --file Services/ConduitLLM.Gateway/Dockerfile.native --tag conduit-http-native:local --build-arg TARGETARCH=amd64 .
./scripts/aot/verify-native-image.ps1 -Image conduit-http-native:local -Service http
```

Local builds can verify the entrypoint. For a benchmark, [verify the
digest-pinned image](native-publish-evidence.md#packaged-image-verification)
and retain the full output. Repeat native checks on the target revision after
any SDK, runtime or base image change. Managed ARM64 results cover only managed
images.

## Reproducible comparison

Prepare an isolated staging database with the standalone release migrator.
Seed credentials, settings and model mappings. Gateway runs incur ordinary
request accounting, so allow enough budget and rate-limit capacity for
warm-up and measurement.

Use an idle Linux x64 Docker host. Pull both JIT and native images by digest
before starting. Use matching OCI source revisions, configuration, PostgreSQL,
Redis, Wolverine and deterministic provider fixtures. The collector starts
both variants in `Wait` mode and measures cold readiness at `/health/ready`.
Pass the published [workload probe](../../Tests/ConduitLLM.GatewayNativeAotTests/README.md)
executable or managed DLL through `-WorkloadProbePath`.

### Connect the fixture

For containerized services, pass an existing local bridge as `-DockerNetwork`.
Use direct container endpoints for PostgreSQL and Redis. Seed the provider
and credential base URLs with the provider container name and internal port.
The collector verifies the bridge identity and host attachment without
modifying the network. The workload probe still reaches the applications
on host loopback. Use separate host-published addresses for the migrator,
seed tool and accounting observers outside Docker.

A `network-binding` failure means the network identity or attachment failed
validation. If Docker Desktop connections time out, check for
`host.docker.internal` in the stored provider URLs. Selecting a bridge
leaves stored URLs unchanged. Use a fresh fixture with direct endpoints,
record the changed transport and preserve the failed fixture, counters,
balances and unresolved reservations.

### Prepare workloads and credentials

Store a private JSON workload configuration for each required workload. Common
fields are `workload`, `baseUrl`, `requests`, `concurrency`, `warmupRequests` and
`timeoutSeconds`. Admin adds `settingKey` and `expectedValue`. Each Gateway file
adds `model`, `prompt`, `expectedContent`, `expectedPromptTokens` and
`expectedCompletionTokens`. Use exactly one `admin-setting-read` file for Admin,
and one `gateway-chat-nonstream` plus one `gateway-chat-sse` file for Gateway.
The collector replaces only `baseUrl` with its owned container's loopback origin.
The driver checks exact Admin values or provider content and usage through full
response completion, including SSE's terminal event and EOF.

Set `CONDUIT_NATIVE_BENCHMARK_API_KEY` to the Admin master key for Admin
or an existing virtual key for Gateway. Do not put credentials
in workload JSON. The collector gives the key to its private child process and
uses an owned temporary Docker environment file for container secrets. For Admin,
it also installs that key as the container backend master key. A Gateway virtual
key is never installed as a backend master key.

Use optional `-ContainerEnvironmentPath` for an existing private Docker environment
file with application configuration and backend credentials. Use UTF-8 NAME=value
entries without quotes or duplicate names, up to 64 KiB. Both variants receive
identical settings. The collector owns the PostgreSQL/Redis URLs, Wait-mode startup,
Wolverine provisioning setting and its container port. These values override file entries. Never include `CONDUIT_NATIVE_BENCHMARK_API_KEY` in this file.

Store the following credential-free metadata in the file passed as
`-EnvironmentEvidencePath`.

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

Set the image variables to the exact registry references including their
`@sha256:` digests. The following commands assume a containerized fixture
and both `packaging` directories from [Admin and Gateway image verification](native-publish-evidence.md#packaged-image-verification).
Set the appropriate benchmark key before running each command.

```powershell
./scripts/aot/measure-native-container.ps1 `
  -Service admin `
  -DockerNetwork $fixtureNetwork `
  -JitImage $adminJitImageByDigest `
  -NativeImage $adminImageByDigest `
  -DatabaseUrl $fixtureDatabaseUrl `
  -RedisUrl $fixtureRedisUrl `
  -WorkloadProbePath $publishedProbe `
  -WorkloadConfigurationPaths /secure/benchmark/admin-setting-read.json `
  -EnvironmentEvidencePath /secure/benchmark/environment.json `
  -ContainerEnvironmentPath /secure/benchmark/runtime.env `
  -PairedRuns 5 `
  -NativePackagingDirectory artifacts/native-image/admin/packaging `
  -OutputPath artifacts/native-benchmark/admin.json
```

```powershell
./scripts/aot/measure-native-container.ps1 `
  -Service gateway `
  -DockerNetwork $fixtureNetwork `
  -JitImage $gatewayJitImageByDigest `
  -NativeImage $gatewayImageByDigest `
  -DatabaseUrl $fixtureDatabaseUrl `
  -RedisUrl $fixtureRedisUrl `
  -WorkloadProbePath $publishedProbe `
  -WorkloadConfigurationPaths $jsonConfiguration, $sseConfiguration `
  -EnvironmentEvidencePath /secure/benchmark/environment.json `
  -ContainerEnvironmentPath /secure/benchmark/runtime.env `
  -PairedRuns 5 `
  -NativePackagingDirectory artifacts/native-image/gateway/packaging `
  -OutputPath artifacts/native-benchmark/gateway.json
```

The [collector](../../scripts/aot/measure-native-container.ps1) discards one
warm-up pair, then records an odd number of pairs from five through 21.
It alternates JIT and native order, retains the raw samples and computes
medians. The schema-4 report separates image size, compressed pull size,
cold readiness and memory from each workload's throughput and full-response
p50, p95 and p99 latency.

The collector checks that the native image, payload and build match the
retained package. For a multi-platform JIT image, it requires exactly one
Linux/amd64 manifest. Both variants run by immutable local image ID.
After measurement the collector checks container identity and requires
a graceful exit with code zero within `-ShutdownTimeoutSeconds` (default 30).
A forced shutdown fails the attempt.

Check request logs and spend settlement independently in PostgreSQL and
Redis. Verify preflight writes while the host is running. Preserve all
unresolved reservations even when the host shuts down cleanly.

### Preserve attempts and investigate failures

Retain the public report, `<OutputPath>.attempts` and the entire image
packaging directory. Each collection takes an exclusive writer lock,
updates `latest.json` and records its own `attempt.json`. Successful
collection also preserves `benchmark.json` and publishes the report
atomically. A failed rerun can leave the prior public report intact while
disqualifying it from promotion.

For a failed run, keep `diagnostics.json` with `attempt.json`. Inspect
`phase` and `reason` for the primary failure and `runtime`, `sampleKind` and
`pair` for the affected sample. Check `ownedContainerCleanup` and
`privateFileCleanup` separately. A `verification-failed` result means
absence could not be confirmed. Keep private paths, credentials and child
output out of shared diagnostics.

For separate client diagnostics, invoke the published probe with
`--benchmark-workload-diagnostics <configuration.json> <new-sidecar.json>`.
Use a fresh file and verify the exit status, stdout report and sidecar.
A failed warm-up can write a diagnostic without a report. Interruptions can
leave partial files. Never substitute diagnostic runs for the original
uninstrumented measurements.

The sidecar records client events and runtime snapshots for warm-up and
measurement. For SSE, timestamps mark completed reads. The probe continues
through EOF and validates the full response even after `[DONE]`. Join server
spans by trace ID and parent span ID. Request offsets use `stopwatchFrequency`
and CPU and GC ticks use `runtimeTickFrequency`. Client monotonic offsets and
server UTC times have different origins.

## Promotion gate

Opening the [policy](../../deploy/native-canary/promotion-policy.json) requires
a separate production decision. Populate a copy of the
[canary evidence template](../../deploy/native-canary/evidence.template.json)
from deployment and monitoring data. Record the [accepted timeline](#accepted-qualification-window-and-archived-evidence)
and evaluate it with the benchmark.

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

The gate requires at least a 10% image reduction, 20% cold-readiness reduction, 15%
idle-memory reduction, no throughput loss, no more than 5% p99 regression, error
rate at or below 0.1%, 24 consecutive healthy monitoring windows, full feature
coverage, and tested automatic and manual rollback. Admin must complete its seven-day
soak before a Gateway canary starts. Gateway then completes its own seven-day soak
with every row declared supported in the [Gateway matrix](gateway-native-aot-feature-matrix.md) passing.
The evaluator also requires at least five digest-pinned zero-failure benchmark pairs,
matching source revisions, host and backing-service metadata, every raw common and
workload measurement, and a linux-x64 native publish baseline from the measured image
build. Dashboard and alert links, critical-vulnerability review and verified
SBOM/provenance attestations remain mandatory. It independently recalculates medians
and comparison percentages and rejects incomplete reports or changed request counts,
concurrency, warm-ups, deadlines and input fingerprints. Throughput and p99 thresholds
apply to each workload separately. Claimed soak hours cannot exceed recorded timestamps.

## Accepted qualification window and archived evidence

Start from the [qualification template](../../deploy/native-canary/qualification.template.json).
A pending record always holds promotion. An accepted schema-1 record contains its kind
`conduit-native-benchmark-qualification`, a nonzero lowercase GUID in N format as
`qualificationId`, `status: "accepted"`, UTC `windowStartedAt` and `windowEndsAt`,
and exactly `admin` and `gateway` entries in `services`. The Gateway entry can
remain null while only Admin evidence has been accepted. Include the following fields in each accepted
service entry.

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

Hash the original bytes before reformatting JSON and use lowercase digests.
For latest selection, the successful and acknowledged latest attempt IDs must be
identical. Record acceptance after both the selected collection and canary have
completed. All timestamps must use UTC with `Z` or `+00:00`.

Choose the evidence window explicitly during review. It must cover the selected
collection, canary and acceptance times, and evaluation must occur inside it.
Gateway requires both services' evidence in that same window, with Admin's
acceptance recorded before the Gateway canary starts. The actual ordered
168-hour soaks and any gap between them determine the required coverage. A later Admin collection attempt also
invalidates the prior Admin acknowledgment used for Gateway qualification.
Extend or replace a window only through a new review of the retained evidence.

The committed `historicalEvidencePolicy` is `latest-only`. A reviewed policy may
explicitly select `approved-archive` while preserving every other promotion gate.
For a historical service entry, set `selection` to `historical`, identify the
successful archived attempt in `attemptId` and `reportSha256`, and acknowledge the
current failed attempt in `latestAttemptId` and `latestAttemptSha256`. The failed
attempt must follow the selected success, lie inside the accepted window and
complete before acceptance. The evaluator reads the selected GUID's immutable
`benchmark.json` directly. `BenchmarkPath` remains the public output path locating
its `.attempts` directory, even if a failed publication left that public file
malformed or obstructed. Supplying an archive path or a legacy inspection copy
does not establish approval.

A running attempt, active writer, subsequent attempt or changed acknowledgment
always holds promotion, including under the archive policy. The evaluator uses
bounded strict JSON, checks the original report, canary and qualification hashes,
then replays those records and the policy after OCI validation. It checks window
expiry again before returning its decision. The acceptance record documents a
reviewer's decision. Verify that identity independently. No production qualification, soak or rollback is claimed by
the repository's synthetic contract tests.

The [collector tests](../../scripts/aot/test-native-benchmark-collector.ps1)
cover failed reruns, concurrent writers and atomic publication. The
[promotion tests](../../scripts/aot/test-native-promotion.ps1) cover archive
approval, expired windows and changed attempt or report identities.

## Canary procedure

1. Record the JIT release digest and database schema version. Run the migrator before
   either application starts. The canary must never mutate the schema.
2. Start the corresponding JIT image and native candidate digest side-by-side with
   the same configuration and backing services. Use the [Compose harness](../../deploy/native-canary/compose.yml)
   for local or staging checks. Use the production orchestrator's equivalent security
   and availability controls for the actual canary. All four harness cohorts use
   `CONDUIT_MIGRATION_MODE=Wait` so readiness verifies the schema version without
   applying migrations.
3. Exercise contracts against JIT first, then shadow safe/read-only traffic to native.
   Do not mirror writes unless the workload supplies idempotency and isolates effects.
4. Route 1% of eligible traffic to Admin native. Advance through 5%, 25%, 50%, and
   100% only after the required healthy windows at each step. Start Gateway only
   after Admin's full soak is accepted.
5. Store benchmark JSON, candidate/JIT digests, dashboard and alert links, feature
   results, alert history, rollback evidence, complete attempt directories and
   the accepted qualification record together. A nonzero result from the evaluator
   holds promotion.

## Dashboard and alerts

Split panels by service, runtime (`jit` or `native-aot`), candidate digest,
deployment and route where applicable. Monitor replica health and restarts,
rollout percentage, candidate age, request volume, error rates and latency
percentiles. Include resource usage, database pool pressure, queue depth,
streaming disconnects and storage failures. Compare each policy threshold
with the JIT cohort.

Page the release owner and automatically set native traffic weight to zero
when any of the following conditions occur.

- Native readiness fails twice in succession or the service enters a crash loop.
- The five-minute error ratio exceeds 0.1% or rises more than 0.05 percentage points above JIT.
- Native p99 exceeds JIT by 5% for three consecutive five-minute windows.
- PostgreSQL, Redis or Wolverine errors or dead letters exceed the JIT rate.
- A supported contract, authentication, storage, streaming or provider check fails.
- Memory grows for 30 minutes without stabilizing or CPU or memory exceeds JIT by 20% for 15 minutes.
- A critical security finding or contract mismatch appears.

Keep alerts and traffic controls available when native replicas are unresponsive.
Operators can stop a rollout for any unexplained divergence.

## Rollback and rehearsal

Automatic rollback sets native traffic weight to zero, keeps the healthy JIT cohort
at the recorded digest, and pages the release owner. Manual rollback performs the
same traffic change and scales native replicas to zero. Redeploy the recorded
JIT digest if needed. Never run a down migration. Database changes follow the existing
expand/contract policy so the corresponding JIT image remains compatible.

Rehearse both paths before accepting a soak. Inject a failing native
readiness check and verify automatic removal, then manually restore the recorded JIT
digest and run health, OpenAPI/contract, PostgreSQL, Redis, and Wolverine smoke tests.
Record timestamps, alert IDs, traffic-controller events, digests, and test results in
the evidence JSON. The repository provides the procedure and gate, but does not claim
that a production rollback or soak has occurred.

Keep building and testing JIT images throughout the first complete native release
cycle. Native can become the default only after the policy is open, both ordered
soaks pass, rollback evidence is accepted, and all acceptance criteria are met.
