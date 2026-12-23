# ADR 0004. Generate JSON metadata for service contracts

Accepted · [#1357](https://github.com/nickna/Conduit/issues/1357) and
[#1370](https://github.com/nickna/Conduit/issues/1370)

## Decision

Admin and Gateway disable `System.Text.Json` reflection by default in managed
and NativeAOT builds. Register each contract in the `JsonSerializerContext`
used by its producer and consumer. This keeps the required types available
after trimming and exposes missing registrations during managed testing.

**Generated metadata describes the types. The serializer at each boundary
determines the wire format.** For example, [Wolverine](../../Shared/ConduitLLM.Core/Serialization/CoreMessagingJsonContext.cs)
uses camelCase on the live transport. Direct calls through
`CoreMessagingJsonContext.Default` keep PascalCase for persisted payloads.
Both preserve numeric enums and explicit property names.

## Adding a type

1. Find the serializer used by the caller. [Admin HTTP](../../Services/ConduitLLM.Admin/Serialization/AdminJsonOptions.cs)
   uses camelCase and accepts case-insensitive property names.
   [Gateway HTTP](../../Services/ConduitLLM.Gateway/Options/GatewayJsonOptions.cs)
   uses snake_case, omits nulls and expects JSON numbers. Preserve explicit
   attributes and existing converters. Use `JsonStringEnumConverter<TEnum>`
   for string enums.
2. Register the concrete root and each closed generic wrapper. For example,
   [Admin responses](../../Services/ConduitLLM.Admin/Serialization/AdminHttpResponseJsonContext.cs)
   register both `VirtualKeyDto` and `PagedResult<VirtualKeyDto>`. The
   [application cache](../../Shared/ConduitLLM.Core/Caching/ApplicationCacheJsonContext.cs)
   registers `CostLookupResult` and `FusionCacheDistributedEntry<CostLookupResult>`.
3. Exercise the concrete values carried by `object` members. The generator
   cannot infer all runtime types from `object`. Use `JsonElement` for
   arbitrary JSON.
4. For HTTP changes, [regenerate and verify the contracts and clients](../api-guides/openapi-maintenance.md#maintaining-documentation).
   For queued messages and stored values, check that old and new readers
   can consume each other's payloads during a rolling deployment.

## Verification

Run from the repository root.

```powershell
dotnet test Tests/ConduitLLM.SerializationTests -c Debug
node --test scripts/ci/json-contract-policy.test.mjs
```

The [policy test](../../scripts/ci/json-contract-policy.test.mjs) verifies that
both hosts and the test executable disable reflection by default. It scans
`Services` and `Shared` for reflection resolvers and non-generic enum converters.

Test the [advertised HTTP types](../../Tests/ConduitLLM.SerializationTests/GeneratedHttpContractGraphTests.cs)
and the actual payload. The [wire tests](../../Tests/ConduitLLM.SerializationTests/WireBoundaryContractTests.cs)
cover routed messages, SignalR and streaming. The [compatibility fixtures](../../Tests/ConduitLLM.SerializationTests/SourceGeneratedJsonCompatibilityTests.cs)
include Admin pages and Redis entries.

For a new [provider contract](../../Tests/ConduitLLM.SerializationTests/ProviderContractInventoryTests.cs),
exercise the request in a [published native process](../operations/native-publish-evidence.md)
before expanding native support.
