# ConduitLLM.Functions

This project runs function providers, validates inputs and calculates costs.
For HTTP requests and recovery, see [direct execution](../../docs/api-guides/function-resources.md).
For tools called during chat, see [agentic workflows](../../docs/api-guides/agentic-workflows.md).

## Find the implementation

| Change | Start here |
| --- | --- |
| Add or change a provider | [FunctionClientFactory](Services/FunctionClientFactory.cs) creates [Exa](Providers/Exa/), [Tavily](Providers/Tavily/) and [MCP](Providers/Mcp/) clients. Check the [client contract](Interfaces/IFunctionClient.cs) and [provider JSON context](Serialization/FunctionProviderJsonContext.cs). |
| Change function settings or credentials | [Admin](../../Services/ConduitLLM.Admin/Features/Functions/) writes configurations, credentials and costs. [Gateway](../../Services/ConduitLLM.Gateway/Features/Functions/FunctionServicesExtensions.cs) registers the services that read configurations, calculate costs and execute functions. |
| Change storage | [Persistence.Abstractions](../ConduitLLM.Persistence.Abstractions/Functions/) owns entities, enums and repository interfaces under their original namespaces. Preserve [type forwarding](ContractTypeForwarders.cs) and follow the [EF and Npgsql parity rules](../../docs/architecture/persistence.md#example-from-gateway-functions). |

Use the integer configuration ID for grants, pricing and execution. Multiple
configurations can share a provider type and have different settings.

## Credentials and tool discovery

Check [CredentialSelector](Services/CredentialSelector.cs) when changing how
a configuration selects a provider credential.

Selection prefers an enabled credential for the current configuration. Exa and Tavily can fall back to an enabled provider-global credential. MCP requires a credential scoped to the server, even for an open server with an empty token. Within each scope, a primary credential takes precedence. See the [setup and recovery guide](../../docs/api-guides/function-resources.md#manage-functions-in-webadmin).

The [Admin endpoints](../../Services/ConduitLLM.Admin/Features/Functions/FunctionCredentialsEndpoints.cs)
protect configuration-scoped secrets before storage. Direct repository callers
must use the [protector](Security/IFunctionCredentialProtector.cs) themselves.

[Chat tool discovery](../ConduitLLM.Core/Services/FunctionDiscoveryService.cs)
passes the stored schema to the model for fixed tools. For MCP it lists server
tools and maps each exposed name to a configuration ID and the original tool
name. The [MCP client](Providers/Mcp/McpFunctionClient.cs) checks the tool
allowlist again at execution. In [provider settings](Providers/Mcp/McpServerSettings.cs),
`allowedTools` is case-sensitive. An empty list exposes no tools. Omitting it
permits all advertised tools. Invalid settings can fall back to that default.

## Parameter schemas

To update an existing [Exa search](Providers/Exa/ExaClient.cs) configuration,
send `PATCH /v1/admin/function-configurations/{id}` with an Admin key and
`Content-Type: application/merge-patch+json`. This example accepts `numResults`
from 1 to 10. Gateway enforces that range only for new direct executions.
[Agentic chat](../ConduitLLM.Core/Services/AgenticOrchestrationService.cs)
passes tool arguments directly to the execution service and bypasses this check.

```json
{
  "parameterSchema": {
    "required": ["query"],
    "optional": {
      "query": { "type": "string" },
      "numResults": { "type": "number", "min": 1, "max": 10 },
      "type": { "type": "select", "options": ["auto", "neural"] }
    },
    "example": { "query": "solar energy", "numResults": 3, "type": "auto" }
  }
}
```

[Merge patch](../../Services/ConduitLLM.Admin/Serialization/MergePatch.cs)
merges objects recursively, replaces arrays and removes members set to `null`.
Read the result back to check for retained fields.

To create a configuration, send `POST /v1/admin/function-configurations` as
`application/json`. Include the same `parameterSchema` object and the
[required fields](DTOs/CreateFunctionConfigurationRequest.cs). For this example,
supply a `configurationName` and use `"providerType": "exa"` and
`"purpose": "search"`. The [Admin API](../../Services/ConduitLLM.Admin/openapi-admin.json)
expects these enum values as strings. Use the returned integer `id` for grants.

The [Admin writer](../../Services/ConduitLLM.Admin/Features/Functions/FunctionConfigurationWriter.cs)
publishes `FunctionConfigurationChanged` after saving. The
[shared handler](../ConduitLLM.Core/Consumers/FunctionConfigurationCacheInvalidationHandler.cs)
invalidates [chat tool discovery](../../docs/architecture/README.md#function-configuration).

### What Gateway checks

For a new direct execution, [Gateway](../../Services/ConduitLLM.Gateway/Features/Functions/FunctionsEndpoints.cs)
returns `400` on a [validation](Services/FunctionParameterValidationService.cs)
error before provider dispatch.

- `required` checks presence only. Put type rules in `optional` even for
  required names. Here an absent `query` and a null `query` fail different
  checks. Undeclared fields pass through this validator.
- `string` and `boolean` require matching types. `select` requires a string
  and checks the supplied `options` case-sensitively. `number` uses inclusive
  `min` and `max` and compares decimal digits within the finite double range.
  Send Exa's `numResults` as a JSON integer. The validator accepts a
  fractional value such as `3.5` within the example's range. For that JSON
  input, [integer conversion](Utilities/JsonElementConverter.cs) fails and
  the adapter silently [omits the field](Providers/Exa/Models/ExaSearchRequest.cs)
  from the request to Exa.
- `array` and `object` check the outer shape. Use a CLR array, `IList`,
  `JsonArray` or a `JsonElement` array for lists. Materialize other sequences
  first. For objects, use a string-keyed dictionary, `JsonObject` or a
  `JsonElement` object. The validator ignores nested `properties`, `itemType`,
  `maxItems` and string `pattern`, and leaves submitted values unchanged.
- A missing schema skips validation. A schema parsing failure produces a
  warning and leaves validation to the provider. A malformed field rule can
  produce a warning for that field while retaining errors on other fields.

### Verify discovery without running a provider

1. With the intended Gateway virtual key, call
   `GET /v1/conduit/discovery/functions?purpose=Search&providerType=Exa`.
   The [catalog](../../Services/ConduitLLM.Gateway/Features/Discovery/DiscoveryEndpoints.cs)
   includes enabled configurations granted to that key. Unparseable filter
   text is ignored.
2. Use the selected `id` in `GET /v1/conduit/discovery/functions/{functionConfigurationId}/parameters`.
   Compare `parameter_schema` and `example_request` with the saved schema and
   its top-level `example`. For `404`, check the ID, enabled state and
   [key grants](../../WebAdmin/docs/VIRTUAL-KEY-MANAGEMENT.md#function-access).
3. [WebAdmin's test dialog](../../WebAdmin/src/components/functions/TestFunctionModal.tsx)
   checks the WebAdmin key's grants and fills in the example unless the
   user has already edited the parameters. It checks that the input is a JSON object.
   Submitting the test can incur a charge.

## Direct execution

For `POST /v1/conduit/functions/execute`, follow the request across four steps.

1. [Admission](../../Services/ConduitLLM.Gateway/Features/Functions/FunctionExecutionAdmissionFilter.cs)
   checks for an existing claim when the caller supplies `Idempotency-Key`.
   Gateway checks the virtual key's grants even on replay. For keyed requests
   the [execution service](Services/FunctionExecutionService.Idempotency.cs)
   claims the operation in PostgreSQL and compares its fingerprint.
2. For new work, [FunctionExecutionService](Services/FunctionExecutionService.cs)
   estimates cost, [reserves funds](../../Services/ConduitLLM.Gateway/Features/Functions/FunctionExecutionBilling.cs)
   and writes a `Running` execution. It rechecks access before dispatch and
   marks invocation started before calling the client. Both stored execution
   modes await the provider inline. `Asynchronous` does not enqueue work.
3. The client derives usage from the response. The service calculates actual
   cost, updates the execution and settles the reservation. The
   [runtime writer](../ConduitLLM.Persistence.Abstractions/Interfaces/IFunctionExecutionRuntimeWriter.cs)
   increments `Version`. A false update result indicates a missing or stale
   row. Reload the record before attempting a correction.
4. Gateway records direct costs and settlement status for request accounting.
   Agentic calls use the enclosing chat reservation. If the provider outcome
   or final write is uncertain, preserve the execution identity and follow
   [the retry rules](../../docs/api-guides/function-resources.md#retrying-an-execution).
   Exa and Tavily execution and credential-check POSTs can incur charges even
   when a response is lost. [Transport retries](../../docs/api-guides/function-resources.md#provider-transport-retries-and-uncertain-charges)
   exclude those POSTs.

### Pricing

Use [WebAdmin or the Admin API](../../docs/api-guides/function-resources.md#assigning-and-checking-function-prices)
to save a price with its configuration assignments and check which price is
effective without running the function.

[Gateway's reader](Services/StoreBackedFunctionCostService.cs) caches the
[eligible cost](../ConduitLLM.Configuration/Repositories/EfFunctionPricingRuntimeStore.cs)
for a configuration. Active mappings select active, effective, unexpired
prices by highest priority and then most recent effective date. When changing
a pricing model, check both [estimation](Services/FunctionCostCalculationService.Estimation.cs)
and [actual cost](Services/FunctionCostCalculationService.cs). Exa and Tavily
require a price for estimation. MCP can fall back to zero when pricing is
unavailable. Configure a cost mapping for billable MCP tools.

## Verify a change

Run focused tests from the repository root.

```powershell
dotnet test Tests/ConduitLLM.Tests --filter 'FullyQualifiedName~FunctionParameterValidationServiceTests|FullyQualifiedName~FunctionDiscoveryRuntimeStoreTests|FullyQualifiedName~FunctionExecutionServiceRuntimeStoreTests'
```

For schema changes, cover missing names, wrong types and boundary values
in the [validator tests](../../Tests/ConduitLLM.Tests/Functions/Services/FunctionParameterValidationServiceTests.cs)
and check the [test dialog](../../WebAdmin/src/components/functions/TestFunctionModal.test.tsx)
with and without grants. For claim or billing changes, exercise
[concurrent replay](../../Tests/ConduitLLM.IntegrationTests/Tests/FunctionIdempotencyPersistenceParityTests.cs)
with [disposable test infrastructure](../../Tests/README.md).
