# Gateway NativeAOT feature matrix

Production runs [managed .NET](../architecture/persistence.md). Before sending
traffic to a canary, inspect `GET /health/runtime-capabilities` on each
replica. Check `included_features` and `excluded_features` against the
[Gateway declarations](../../Services/ConduitLLM.Gateway/Program.Endpoints.cs)
and confirm these three fields in the same response.

```json
{
  "runtime_mode": "native-aot",
  "persistence_status": "typed-npgsql-selected-runtime-slices",
  "signal_r_protocols": ["json"]
}
```

A healthy replica can still lack an endpoint or worker. Check the
[Admin limits](native-aot-admin-feature-matrix.md) separately and follow the
[canary procedure](native-aot-canary.md) before considering promotion.

## Supported workflows and limits

| Area | Native coverage | Limits |
| --- | --- | --- |
| Access | Virtual-key authentication, global and per-key IP rules, forwarded headers and Redis rate limiting. | The Redis virtual-key authentication cache is excluded. |
| Model selection | [List and retrieve models](../../Services/ConduitLLM.Gateway/Features/Discovery/ModelsEndpoints.cs) under `/v1/models` and read `/v1/conduit/models/{modelId}/metadata`. | The [discovery catalog](../../Services/ConduitLLM.Gateway/Features/Discovery/DiscoveryEndpoints.cs) at `/v1/conduit/discovery/models` and `/v1/conduit/discovery/models/{model}/parameters` returns `501 not_implemented` with valid credentials and `401` without them. |
| Chat | OpenAI-compatible HTTP and SSE, translated provider errors and upstream cancellation. | Provider-specific features need their own process coverage. |
| Functions | Discover function metadata and parameters, execute configured Exa searches or stateless inline MCP tools, and read owned executions by ID. Non-streaming agentic chat covers a configured Exa search followed by a final LLM reply. | No execution-list HTTP, stateful or agentic MCP, other inline providers, agentic streaming, parallel or dependent calls, or provider-hosted tool pricing. |
| Responses | The [accounting probe](../../Tests/ConduitLLM.GatewayNativeAotTests/NativeResponsesAccountingProbe.cs) checks text output, rejection of unsupported output and accounting for provider calls. | A rejected response can still carry a charge. The probe checks the ledger, balance and unresolved reservation. |
| Batch files | The [batch probe](../../Tests/ConduitLLM.GatewayNativeAotTests/NativeBatchFileProbe.cs) uploads private input, downloads across replicas, deletes the file and checks anonymous denial. | The probe checks rejection of a synchronous-only mapping. Qualify batch inference separately. |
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

**Use disposable Linux x64 infrastructure.** The probe changes application
data and temporarily modifies migration history. Billing-audit shutdown
uses Linux SIGTERM. Follow the [native workflow](../../.github/workflows/native-aot.yml)
for the complete setup. After the [native publish](native-publish-evidence.md#compiler-and-linker-checks),
prepare the following inputs in a private shell.

- Set `DATABASE_URL` and `REDIS_URL`. The [two-host smoke test](../../scripts/test/wolverine-two-host-smoke.ps1)
  uses `psql` for assertions. Both scripts run the standalone migrator.
- Pre-create separate private media and batch buckets. The [parity script](../../scripts/aot/gateway-native-parity.ps1)
  reads `CONDUIT_S3_ENDPOINT`, `CONDUIT_S3_ACCESS_KEY_ID`,
  `CONDUIT_S3_SECRET_ACCESS_KEY`, `CONDUIT_S3_BUCKET_NAME` and
  `BatchFiles__BucketName`. Its health path defaults to MinIO. For S3Mock,
  CI uses `-S3HealthPath /favicon.ico` and disables S3 CORS auto-configuration.

```powershell
pwsh -NoProfile -File scripts/test/wolverine-two-host-smoke.ps1 -Configuration Release -NativeArtifactDirectory artifacts/native-aot
pwsh -NoProfile -File scripts/aot/gateway-native-parity.ps1 -ArtifactDirectory artifacts/native-aot
```

The [process fixtures](../../Tests/ConduitLLM.GatewayNativeAotTests/README.md)
exercise one Admin and two Gateways with a separate HTTP provider. Inspect
cross-host message delivery and persisted outcomes. The graceful shutdown
probe verifies a final billing-audit flush on each Gateway. Admin shares
the writer but has no equivalent HTTP enqueue case in this probe.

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
