# Gateway NativeAOT feature matrix

Use `GET /health/runtime-capabilities` on each replica to determine which
profile is running. A native Gateway reports `runtime_mode: native-aot`,
`persistence_status: typed-npgsql-selected-runtime-slices` and JSON as its
only SignalR client protocol. See the [feature declarations](../../Services/ConduitLLM.Gateway/Program.Endpoints.cs)
for the exact included and excluded labels. The [Admin profile](native-aot-admin-feature-matrix.md)
has a separate management boundary.

Production uses the [managed JIT runtime](../architecture/persistence.md).
Run the [native process gate](#native-process-gate) before relying on an
operation in a candidate. Promotion has [separate requirements](native-aot-canary.md).

## Supported workflows and limits

| Area | Native coverage | Limits |
| --- | --- | --- |
| Access | Virtual-key authentication, global and per-key IP rules, forwarded headers and Redis rate limiting. | The Redis virtual-key authentication cache is excluded. |
| Model selection | List and retrieve models under `/v1/models` and read `/v1/conduit/models/{modelId}/metadata` using the typed routing graph. | Authenticated requests to `/v1/conduit/discovery/models` and its model parameter route return `501 not_implemented`. Requests without credentials return `401`. |
| Chat | OpenAI-compatible HTTP and SSE, translated provider errors and upstream cancellation. | Provider-specific features need their own process coverage. |
| Functions | Discover function metadata and parameters, execute configured Exa searches or stateless inline MCP tools, and read owned executions by ID. Non-streaming agentic chat covers a configured Exa search followed by a final LLM reply. | No execution-list HTTP, stateful or agentic MCP, other inline providers, agentic streaming, parallel or dependent calls, or provider-hosted tool pricing. |
| Billing | Model cost lookup, typed request log writes, spend settlement and batched billing-audit writes with a graceful shutdown drain. | Reconciliation, reporting, audit reads and retention require the managed runtime. An abrupt exit can interrupt an in-memory batch. |
| Tasks and media | Task state, claims, cancellation and recovery operations. Provider-generated images can pass through quota checks, S3-compatible storage and authenticated download across replicas. | A task transition or hub connection alone cannot demonstrate a complete audio or video provider workflow. |
| SignalR | JSON connections, cross-host delivery, webhook subscriptions, distributed limits and public ephemeral-key subscriptions. | Native clients cannot negotiate MessagePack. The Redis backplane still uses MessagePack internally. |
| Operations | PostgreSQL and Wolverine startup, global settings reloads, dependency readiness, Prometheus metrics and telemetry. | Readiness covers only the services registered in this profile. |

The [native registrations](../../Services/ConduitLLM.Gateway/Extensions/NativeRuntimePersistenceExtensions.cs)
select typed Npgsql stores for specific operations. EF-backed request-log
reporting and retention, function audit, billing reconciliation, pricing
rule audit and discovery cache warming are omitted. Request-time writes
and pricing calculations remain available.

## Native process gate

Run on **Linux with disposable infrastructure**. The probe seeds application
data and temporarily modifies migration history. The billing-audit lifecycle
test needs Linux SIGTERM. Use the [native workflow](../../.github/workflows/native-aot.yml)
for the complete setup, including the [native publish](native-publish-evidence.md),
standalone migrator, PostgreSQL, Redis, S3-compatible storage and separate
private media and batch buckets. Supply the endpoints and credentials expected
by the [parity script](../../scripts/aot/gateway-native-parity.ps1).
The default S3 health path targets MinIO. CI passes `-S3HealthPath /favicon.ico`
for S3Mock.

```powershell
./scripts/aot/gateway-native-parity.ps1 -ArtifactDirectory artifacts/native-aot
./scripts/test/wolverine-two-host-smoke.ps1 -Configuration Release -NativeArtifactDirectory artifacts/native-aot
```

The [process fixtures](../../Tests/ConduitLLM.GatewayNativeAotTests/README.md)
exercise one Admin and two Gateways with a separate HTTP provider. They verify
the runtime capabilities, cross-host behavior and persisted outcomes, including
bounded tests for Responses accounting and private batch files. The Wolverine
smoke test checks message delivery across hosts.

The readiness probe starts hosts in `Wait` mode on empty and prior schemas.
They must remain live and return `503` for readiness until the standalone
migrator finishes. A future migration or PostgreSQL outage must make all
three hosts unready. Redis loss affects Gateway readiness only. Each process
must recover to `200` without restarting.

The outage fixture interrupts traffic through loopback proxies. Use single
TCP endpoints without Redis Sentinel. The fixture rejects PostgreSQL
`VerifyFull` TLS because the proxy changes the host name. Keep direct access
for fixture setup, verification and cleanup.

## Dependency changes

- For EF changes, [regenerate the compiled model](native-publish-evidence.md#compiled-model)
  and run PostgreSQL parity and native probe tests. A generated model alone
  cannot demonstrate production EF query execution.
- Keep Wolverine's generated adapters, registry and bounded runtime metadata
  until the [two-host check](../../scripts/test/wolverine-two-host-smoke.ps1)
  passes without the corresponding directive.
- Adding the MessagePack client protocol requires generated resolvers for hub
  payloads and native protocol tests. See the [dependency checks](aot-dependency-boundaries.md).
- S3Mock covers the tested S3 workflows. Exercise additional vendor-specific
  behavior against the intended provider before relying on it.
