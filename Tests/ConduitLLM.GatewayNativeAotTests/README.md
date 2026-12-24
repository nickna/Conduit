# Native Gateway process fixtures

[This executable](Program.cs) drives one published Admin and two published
Gateways against a loopback HTTP provider. Use the managed tests for quick
feedback on the fixtures. Use the Linux process run to verify the published
hosts, cross-replica behavior, persistence and shutdown.

## Check a fixture locally

Run from the repository root in PowerShell 7. The
[integration project](../ConduitLLM.IntegrationTests/ConduitLLM.IntegrationTests.csproj)
links fixture sources into xUnit. For example, check workload validation and
reporting with a local HTTP listener and no provider credentials.

```powershell
dotnet test Tests/ConduitLLM.IntegrationTests --filter 'FullyQualifiedName~NativeBenchmarkWorkloadProbeTests'
```

For a different change, replace the class name in the filter. See the
[integration guide](../ConduitLLM.IntegrationTests/README.md) for Docker
and disposable service overrides.

| Change | Test classes | Dependency |
| --- | --- | --- |
| Provider requests, tool calls and replies | `NativeFunctionProviderTests`, `NativeAgenticProviderTests`, `NativeMcpFunctionProviderTests` | Loopback HTTP |
| Seeding, rollback and ownership checks | `NativeFunctionFixturePersistenceParityTests` | PostgreSQL and Redis via the [shared fixture](../ConduitLLM.IntegrationTests/Infrastructure/PostgresLockTestContainerFixture.cs) |
| Credential protection and cache cleanup | `FunctionCredentialFixtureTests`, `NativeFunctionFixtureRedisCleanupTests` | Redis |

## Run the published hosts

**Use disposable infrastructure.** The script runs migrations, temporarily
changes migration history and leaves some rows for inspection. Keep both
the services and the provider private. The shutdown check requires Linux
SIGTERM.

1. [Publish for Linux x64](../../docs/operations/native-publish-evidence.md#compiler-and-linker-checks)
   from the revision under test. Under `artifacts/native-aot/runtime/`,
   the script expects hosts in `admin/` and `gateway/`. It prefers the
   published probe in `probe/` over the managed Release build. Republish
   into a fresh directory after editing the probe to avoid stale binaries.
2. Follow the [process gate setup](../../docs/operations/gateway-native-aot-feature-matrix.md#native-process-gate)
   for PostgreSQL, Redis and **two separate private S3 buckets** for media
   and batch input. Schema startup needs permission to create and drop
   disposable databases. The default loopback ports are 15100–15106.
3. Run the [parity script](../../scripts/aot/gateway-native-parity.ps1)
   from the repository root.

```powershell
pwsh -NoProfile -File scripts/aot/gateway-native-parity.ps1 -ArtifactDirectory artifacts/native-aot
```

The script builds the managed helpers, including the
[schema and credential utility](../ConduitLLM.SchemaStartupFixtures/README.md).
Use `-NoBuild` only with the necessary Release outputs already present.
[Native CI](../../.github/workflows/native-aot.yml) also runs a separate
[two-host Wolverine check](../../scripts/test/wolverine-two-host-smoke.ps1).

## Trace a failure

Start with the failed phase and the process logs under
`artifacts/native-aot/reports/gateway-parity-<PID>/`. Keep logs private.
The script passes connection details and credentials between processes.
In particular, `--proxy-routes` emits connection strings with credentials.

The script seeds fixtures, starts the provider and dependency proxies and
runs the probe in several modes. Both the default run and individual checks
assume the hosts, environment and fixtures already exist. For example,
`--batch-files` needs both `CONDUIT_NATIVE_GATEWAY_URL` and
`CONDUIT_NATIVE_GATEWAY_SECONDARY_URL` pointing to seeded Gateways.

| Symptom | Where to look | Expected behavior |
| --- | --- | --- |
| Unexpected route or capability | [Admin profile](NativeAdminRuntimeProfileProbe.cs) and [main probe](Program.cs) | Check the advertised capabilities and the actual supported and excluded routes against the [Admin](../../docs/operations/native-aot-admin-feature-matrix.md) and [Gateway](../../docs/operations/gateway-native-aot-feature-matrix.md) matrices. |
| Readiness fails to recover | [Startup](../../scripts/aot/schema-startup-native-parity.ps1) and [dependency recovery](NativeDependencyRecoveryProbe.cs) | PostgreSQL loss makes all three hosts unready. Redis loss affects both Gateways. Restoring traffic must restore readiness without a restart. |
| Batch file access | [Batch files](NativeBatchFileProbe.cs) | A private upload is readable across replicas. Anonymous access fails, deletion works and a synchronous-only mapping rejects batch admission. |
| Streaming, media or SignalR | [Main probe](Program.cs), [provider](NativeProviderStub.cs) and [hub client](NativeSignalRClient.cs) | Check chat and SSE, cancellation, persisted tasks, S3 media and cross-host Redis delivery. Webhook checks cover subscriptions and denial of client broadcasts. Native server notification delivery remains untested here. |
| Stale settings | [`--global-settings-cache-convergence`](NativeGlobalSettingsCacheConvergenceProbe.cs) before [`--admin-global-settings`](NativeAdminGlobalSettingProbe.cs) | Start without `Agentic.MinIterations` and `Agentic.MaxIterations`. Both Gateways go from a maximum of 5 to 7 after an Admin write. A direct SQL edit to 9 stays invisible until reload. Deletion and reload restore 5. |
| IP rules or conditional requests | [`--admin-ip-filters`](NativeAdminIpFilterProbe.cs) | Compare ETags and HTTP results with SQL. The control client binds `127.0.0.1` and the candidate binds `127.0.0.2`. Only the test Admin disables private-IP bypass. |

### Verify provider calls and charges

- [`--function-execution`](NativeFunctionExecutionProbe.cs) checks direct Exa
  requests, failures and reads from the opposite replica. Check ownership,
  provider call counts and persisted results together. Rejected preflight
  requests and reads must leave spend unchanged across flush intervals.
- [Agentic chat](NativeFunctionExecutionProbe.Agentic.cs) exercises a
  nonstreaming Exa tool call and final model reply. The separate
  [MCP check](NativeFunctionExecutionProbe.Mcp.cs) uses the
  [stateless loopback server](NativeMcpProviderStub.cs) and `native_search`.
  It does not exercise legacy sessions, streaming or agentic MCP.
- The [function fixture](NativeFunctionFixture.cs) prices an execution at
  `0.12500001`. Compare function costs and group balances at eight decimal
  places and request logs, spend history and ledger entries at six.
- [`--responses-accounting`](NativeResponsesAccountingProbe.cs) runs separately
  with a fresh key and group. Text succeeds. Unsupported rich content and
  tool output return 502 after provider work. All three calls must record
  known usage and charges exactly once. Only the tool case keeps an unresolved
  hold in Redis. `store:true` must fail before dispatch or billing.

### Check shutdown and cleanup

The [billing audit check](NativeBillingAuditLifecycleProbe.cs) first verifies
a timer flush on each quiet Gateway. After other workloads, each Gateway must
flush a marker on its timer, queue one more event and receive SIGTERM within
three seconds of the observed marker flush. Check for one event in each final
flush and six owned events in SQL. A racing timer flush fails the check.
This covers graceful Gateway shutdown. It leaves abrupt termination and
Admin enqueue behavior untested.

Wait for the script to exit. A successful probe can still be followed by a
cleanup failure. The script stops producers before final cleanup and checks
fixture ownership. [Redis cleanup](NativeFunctionFixtureRedisCleanup.cs)
removes only the function owner's keys and key families before deleting SQL
rows. A Redis failure preserves SQL ownership for retry. Keep that state
intact while investigating.

## Run a workload against an existing fixture

Use `--benchmark-workload <configuration.json>` for `admin-setting-read`,
`gateway-chat-nonstream` or `gateway-chat-sse`. Follow the
[workload and credential guide](../../docs/operations/native-aot-canary.md#prepare-workloads-and-credentials)
for the exact fields. Supply the key through `CONDUIT_NATIVE_BENCHMARK_API_KEY`
only. The probe creates no fixtures. Use a deterministic local provider
because chat requests can incur charges against a live mapping.

The probe rejects missing, duplicate or unknown fields before sending HTTP.
It caps configuration at 64 KiB, responses at 1 MiB and the run at 15 minutes.
Latency includes validation through the complete response, including `[DONE]`
and EOF for SSE.

- A failed warm-up or caller cancellation produces no report.
- Measured failures appear in the schema-2 JSON report and cause a nonzero exit.
  Compare requested, executed and completed counts before interpreting latency
  percentiles or throughput.
- The process run saves small correctness samples as `<workload>.benchmark.json`.
  Use the [canary procedure](../../docs/operations/native-aot-canary.md#reproducible-comparison)
  for performance comparisons. Collect
  [diagnostics](../../docs/operations/native-aot-canary.md#preserve-attempts-and-investigate-failures)
  separately with `--benchmark-workload-diagnostics <configuration.json> <new-sidecar.json>`.
