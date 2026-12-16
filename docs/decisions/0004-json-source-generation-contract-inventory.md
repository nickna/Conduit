# ADR 0004. Generate JSON metadata for service contracts

Admin and Gateway disable reflection-based JSON serialization in managed
and native builds. Explicit `JsonSerializerContext` declarations let the
compiler generate metadata for the types a service can read or write.
This keeps contract discovery predictable when trimming assemblies.

## Adding a type

1. Add the concrete root and any closed generic wrappers to the owning
   context. Look in [Admin](../../Services/ConduitLLM.Admin/Serialization/),
   [Gateway](../../Services/ConduitLLM.Gateway/Serialization/),
   [Core](../../Shared/ConduitLLM.Core/Serialization/) or
   [Providers](../../Shared/ConduitLLM.Providers/Serialization/) for existing
   contracts. Use `JsonElement` for arbitrary JSON. An `object` property alone
   cannot describe every runtime type to the generator.
2. Preserve the serializer options of each boundary. Admin HTTP uses
   camelCase and Gateway HTTP uses snake_case. Use closed generic enum
   converters. Check the existing enum representation, property names,
   null handling and explicit JSON attributes before changing a shared type.
3. Test the actual producer and consumer. For example, Wolverine's configured
   transport and direct calls to the generated context can use different
   naming policies. For Redis and persisted messages, check that old and
   new readers can consume each other's payloads during a rolling deployment.
4. If an HTTP shape changes, [regenerate and validate the API contracts](../api-guides/openapi-maintenance.md#maintaining-documentation).

## Verification

The [serialization suite](../../Tests/ConduitLLM.SerializationTests/) disables
reflection in its own executable. It exercises endpoint metadata, routed
messages, SignalR, streaming, provider and cache fixtures. Run from the root.

```powershell
dotnet test Tests/ConduitLLM.SerializationTests/ConduitLLM.SerializationTests.csproj -c Release
node --test scripts/ci/json-contract-policy.test.mjs
```

Exercise new runtime values in the relevant [published native process](../operations/native-publish-evidence.md)
before expanding the supported workload. Metadata coverage alone cannot
verify execution of a provider request.
