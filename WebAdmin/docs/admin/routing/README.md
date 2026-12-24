# Configure and verify chat routing

WebAdmin lets you choose which providers can serve an alias, adjust the
default scoring policy and inspect a decision. Start with a [working chat
route](../../../../docs/configuration.md#configure-your-first-chat-route).
You can investigate an existing request without starting another paid call.

## Give an alias a second route

1. In **LLM Providers**, check the credentials for the second provider.
   Record its ID. Two instances can share a provider type.
2. In [**Model Mappings**](../../../src/app/model-mappings/page.tsx), find the
   existing alias. Choose **Add Mapping** and select the same canonical model.
   Set **Model Alias** to the exact alias your clients use, such as `support-chat`.
3. Under **Provider Configuration**, select the model identifier and second
   provider. If the provider is missing, check the [available configurations](../../../src/hooks/useModelAssociations.ts)
   and the model's association with that provider type. Check the identifier's
   [price](../../../../docs/api-guides/model-catalog.md) before enabling traffic.
4. The [creation form](../../../src/components/modelmappings/CreateModelMappingModal.tsx)
   starts at priority 100 and sends weight 1. Review **Enabled** before
   choosing **Create Mapping**. Check both entries in the table. A disabled
   mapping still reserves its alias on that provider.

Use [Bulk Import](../../BULK_MAPPING_FEATURE.md) when the provider model IDs
are the aliases you want. Use individual mappings to give different upstream
identifiers the same client-facing alias.

## Adjust the selection policy

Open [**Settings → Structured routing defaults**](../../../src/app/settings/page.tsx).
Record the current values before editing. **Save routing defaults** updates the
switch and the complete default policy together. An enabled [alias policy](../../../../docs/routing.md#turning-routing-off-and-configuring-it)
overrides the default scoring and affinity settings. Use the Admin API for
individual alias policies.

| Control | Effect |
| --- | --- |
| **Chat routing enabled** | Enables Balanced scoring. Turning it off selects only the configured mapping with the lowest ID and removes cross-mapping fallback. |
| **Cost weight**, **Speed weight**, **Quality weight** | Each accepts 0–1. At least one must be positive. Higher cost weight favors a lower estimated price. |
| **Cache affinity** | Lets a session reuse a successful mapping. **Affinity TTL (seconds)** accepts 1–86400. **Max affinity penalty** sets the allowed score gap from 0 to 1. |
| **Mapping priority**, **Mapping weight** | Stored with the defaults. Saving here leaves existing mappings unchanged. |

To tune one route, edit the mapping from the table. [**Balanced score weight**](../../../src/app/model-mappings/edit/%5Bid%5D/page.tsx)
multiplies its score by 0.1–2. Lower **Priority** breaks ties. For example, if
two mappings score 0.70 and 0.30, even priority 1 on the second mapping
leaves it behind the first. See [how Gateway ranks candidates](../../../../docs/routing.md#how-candidates-are-scored).

## Check which route ran

Open **Core Management → Request Logs** and choose **View request details**
for the request. Compare these [detail fields](../../../src/components/analytics/RequestLogDetailsDrawer.tsx).

- **Decision reason** and **Affinity used** explain the initial selection.
  Check for an alias policy or session reuse if changing defaults had no effect.
- **Provider ID** and **Provider mapping ID** identify the recorded route.
  Check **Failovers** before attributing the result to the initial selection.
  A streaming request cannot switch routes after the first provider chunk.
- If a route disappears, check **Provider Errors**, the provider's enabled
  credentials and the [mapping circuit](../../../../docs/routing.md#failover-and-circuit-breaking).
  If settings look stale across replicas, follow [global settings reloads](../../../../docs/configuration.md#global-settings-reload-requests).

The settings page has no rule simulator, geographic filters or ordered fallback
chains. Changing weights cannot enforce a geographic restriction. Limit the
eligible mappings to providers that meet the deployment's requirements.
