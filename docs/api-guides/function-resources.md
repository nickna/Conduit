# Execute a function directly

Use the Gateway to call a configured function without a model turn. For
model-selected tools, see [functions in chat](agentic-workflows.md).

## Find a function

Use a [Gateway virtual key](README.md#using-the-api) with a funded group and
[access to the configuration](agentic-workflows.md#grant-access).

1. Call `GET /v1/conduit/discovery/functions`. Choose an enabled configuration
   from `functions` and keep its integer `id`. The list only includes functions
   allowed for this key.
2. Read its `parameter_schema` or call
   `GET /v1/conduit/discovery/functions/{functionConfigurationId}/parameters`
   for the schema and optional `example_request`. A fresh lookup returns `404`
   for a missing, disabled or inaccessible configuration.

After an administrator disables a function, cached discovery results can
still list it and the parameter lookup can return `200` until the cache
refreshes. A new execution checks the current configuration and rejects a
disabled function with `400 invalid_request`.

Admin accepts `providerSettings` and `parameterSchema` as JSON objects.
Validate inputs in your application. Given a usable schema, the
[Gateway validator](../../Shared/ConduitLLM.Functions/Services/FunctionParameterValidationService.cs)
checks that fields listed in `required` are present and checks types declared
under `optional`.

## Run a search

Send `POST /v1/conduit/functions/execute` with `Content-Type: application/json`.
Replace `7` with your Exa search configuration ID. This call can incur a charge.
For safe retries, generate a unique operation ID before sending the request and
include it as `Idempotency-Key: <operation-id>`. Save the ID and original body.

```json
{
  "function_configuration_id": 7,
  "parameters": { "query": "PostgreSQL release notes" },
  "metadata": { "source": "release-review" }
}
```

Gateway checks function access before dispatch and reserves the estimated
cost against the group balance. A denied configuration returns
`403 function_not_allowed`. For `402 insufficient_balance`, fund the group
before retrying with the same key.

## Inspect an execution

Save the execution UUID from the response `id` or `Function-Execution-Id`
header. Call `GET /v1/conduit/functions/executions/{executionId}` with the
original virtual key. An unknown ID or an execution owned by a different key
returns `404`.

Check `status` even on HTTP `200`. A `failed` execution can still incur a charge.
In the [Gateway response](../../Services/ConduitLLM.Gateway/openapi-gateway.json),
`function_id` identifies the configuration. The structured `input` includes
`parameters` and any supplied `metadata`. Read `output` on success and
`error` on failure. When available, `duration_ms` is an integer and
`cost` reports `estimated`, `actual`, `currency` and a provider-specific `breakdown`.

Operators can use [Admin](../../Services/ConduitLLM.Admin/openapi-admin.json)
at `GET /v1/admin/function-executions/{id}`. Admin uses camelCase for fields
and states (for example, `durationMs` and `timedOut` in place of `duration_ms`
and `timed_out`). Its `admin` object adds key, retry, lease, webhook and progress
details.

## Assigning and checking function prices

In WebAdmin open **Functions → Cost Management → Create Cost**. Choose a provider,
select the matching configurations under **Assigned functions**, and enter a
rate. A price with no assignments cannot apply to an execution. **Effective
price by function** checks the current selection after saving. A different
price can win if it has higher priority or a later effective date at the same
priority. A non-negative cost reported by the provider takes precedence over
the calculated amount.

For example, to configure a flat rate for Exa search configuration 7, send
this JSON to `POST /v1/admin/function-costs` with the actual configuration ID.

```json
{
  "costName": "Search",
  "providerType": "exa",
  "purpose": "search",
  "pricingModel": "flatRate",
  "costPerExecution": 0.002,
  "functionConfigurationIds": [7],
  "isActive": true
}
```

| Pricing model | Admin rate field | Unit |
| --- | --- | --- |
| `flatRate` | `costPerExecution` | USD per execution |
| `perResult` | `costPerResult` | USD per result |
| `perToken` | `costPerToken` | USD per token |
| `timeBased` | `costPerMinute` | USD per minute |
| `tiered` | `tieredPricing` | Result tiers with `minThreshold`, `maxThreshold` and `costPerUnit` |
| `hybrid` | `pricingConfiguration` | Provider-specific JSON for Exa, Tavily or Perplexity |

Scalar rates accept zero and up to eight decimal places. For a price saved by
an older editor with a missing rate, review the amount and unit before setting
the rate and assigning it. Existing JSON values are never automatically
converted into billable rates.

Use `PATCH /v1/admin/function-costs/{id}` with `application/merge-patch+json`.
Omitting `functionConfigurationIds` preserves assignments. An array replaces
them and `[]` removes all assignments. Changing the pricing model requires a
new rate for that model. Check the current selection using
`GET /v1/admin/function-costs/configuration/{functionConfigurationId}`. A 404
means there is no eligible price. This lookup does not execute a function.

## Manage functions in WebAdmin

Select **Functions → Configurations → Create Configuration**. WebAdmin reads
the supported clients and their requirements from
`GET /v1/admin/function-configurations/providers`. Gateway waits for the provider
result even when an older configuration carries the asynchronous setting.

Under **Functions → Credentials**, Exa and Tavily require an API key. A
credential scoped to one matching configuration takes precedence over a
provider-wide credential. For MCP, enter the server URL on the configuration,
then add a credential scoped to that server. Leave the token blank on creation
for an open MCP server. Existing global MCP credentials no longer apply.
Replace each with a scoped credential before relying on that server.
Editing a credential with a blank secret preserves the stored value. To
change its scope, create and verify a replacement before removing the old one.

When editing provider settings or a parameter schema, removing a property
sends a merge-patch null for that property. Clearing the editor removes
all previously displayed properties.

### Test and recover a function call

In WebAdmin, **Functions → Configurations → Test** runs the selected function
with the WebAdmin virtual key. A test can incur a provider charge. Grant the
key access before testing. For MCP, use **Test MCP tools in Chat** and select
the configuration in Chat.

WebAdmin generates an idempotency key if the **Advanced** field is blank.
When a test times out or conflicts, keep the recovery key and execution ID.
**Check status** performs a read without submitting the function again.
If Gateway returned no ID, locate the original request in **Functions →
Executions** and enter its ID. WebAdmin retains unresolved identifiers in the
current tab when browser storage is available. Copy them before closing the tab.
**Start a new test** prepares a separate request that can incur another charge.

### Deletion and execution cleanup

**Functions → Configurations → Delete** previews the scoped credentials,
price associations, executions and call audits linked to that configuration.
Admin refuses to delete configurations with execution or call history.
Use **Disable configuration** to stop new calls and retain history.
Confirming deletion on an unused configuration removes its scoped credentials
and pricing links. Deleting a credential separately also requires confirmation.

Under **Functions → Executions**, choose a configuration or terminal state
before selecting **Cleanup Old**. With no filter, the scope covers all
configurations. Enter a positive whole number of days, review the scope,
cutoff and affected count, then confirm permanent deletion. Pending, running,
leased and scheduled-for-retry executions are excluded.

The Admin preview uses `GET /v1/admin/function-executions/cleanup` with
`olderThanDays` and optional `functionConfigurationId` and `state`. When
confirming, send the same query to `DELETE` on that path and include the
returned UTC `cutoff` and `affectedCount` as `expectedCount`. A changed
count returns HTTP 409 and rolls back the deletion. Refresh and preview again.

## Retrying an execution

**Reuse the original virtual key, idempotency key and request body.** Supply
one `Idempotency-Key` header with a nonblank, case-sensitive value of 1–200
characters. Changing either key or omitting the header creates an independent
operation that can repeat side effects and charges. Gateway checks current
function permissions before replay.

Gateway [claims the operation](../../Shared/ConduitLLM.Functions/Services/FunctionExecutionService.Idempotency.cs)
in PostgreSQL before dispatch. It compares the configuration ID, parameters
and metadata on retry. Property order in JSON objects is irrelevant at any
depth. Array order and scalar values matter. Keep metadata stable across attempts.

| Response | Next step |
| --- | --- |
| `Idempotency-Replayed: true` | Use the stored outcome and execution ID. A definitive provider error can also replay. |
| `409 idempotency_in_progress` | Wait three seconds (`Retry-After: 3`), then repeat the original POST. |
| `409 idempotency_conflict` | Compare the body with the original request. Restore the original inputs to recover that result. |
| `409 idempotency_outcome_unknown` | Stop retrying and reconcile with the operator. Gateway blocks another dispatch for this claim. |
| `503 idempotency_unavailable` or `503 billing_unavailable` | Retry the same POST and key once service recovers. A saved result can still need settlement. |

Idempotency errors with an execution ID include `Function-Execution-Id` and
the lookup URL in `Location`. GET only reads the record. Repeating the
original POST can resume pending settlement without repeating a completed
provider call. Replay works across Gateway instances and restarts, even if
the original debit depleted the balance. Settlement uses the execution ID
to prevent duplicate debits.

A disconnect does not cancel a claimed request. Gateway applies a server-side
deadline. Unfinished claims can become uncertain after a crash. Claims have no
automatic expiry or reassignment. An unused claim can be released if billing
admission fails before dispatch.

### Provider transport retries and uncertain charges

Exa and Tavily execution and credential checks use POST. Their HTTP clients
automatically retry only GET, HEAD and OPTIONS. Credential verification itself
can incur a search charge. MCP uses a separate transport. Configure the final
endpoint URL for all three providers. Their transports disable automatic
redirects because HTTP 307 and 308 can resend a POST.

The `Idempotency-Key` protects Conduit retries and billing. Exa and Tavily do not
receive it. A provider can charge for a call even if its response never
arrives. A failed execution or zero local cost cannot rule out a remote charge.
Before repeating an unkeyed request or starting a new operation, reconcile
the execution ID, time and inputs with provider usage and request records.
For a direct call with an [unresolved spend hold](../operations/indeterminate-streaming-usage.md#inspect-a-hold),
look up the [reservation](../../Services/ConduitLLM.Gateway/Features/Functions/FunctionExecutionBilling.cs)
by `function-execution:` followed by the execution UUID without hyphens.
