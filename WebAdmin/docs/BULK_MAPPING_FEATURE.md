# Import model mappings in bulk

Use **Model Mappings → Bulk Import** to map several models to one provider
instance. Start with [models and prices in the catalog](../../docs/api-guides/model-catalog.md#first-import)
and a configured account under **LLM Providers**.

WebAdmin reads the catalog for the provider **type** and previews each
mapping for the selected provider **ID**. This preview cannot confirm
that the upstream account can use each model.

The [provider list](../../Services/ConduitLLM.Admin/Features/Models/ModelDtoMappings.cs)
includes a model only if it has an enabled identifier for that provider type.
Admin prefers an enabled primary identifier and breaks ties by lowest
association ID. If the primary is disabled, an enabled secondary can still
appear in the preview.

## Choose the aliases

The [import hook](../src/hooks/useModelMappingsApi.ts) uses the provider model ID
as both the client alias and the upstream identifier, falling back to the model
name if the ID is missing. **Model ID** in the table is the catalog record ID.
Use **Add Mapping** for a custom alias such as `support-chat` or to
[add another route to an existing alias](admin/routing/README.md#give-an-alias-a-second-route).

## Review and create

1. Open [**Bulk Import**](../src/components/modelmappings/BulkMappingModal.tsx)
   and choose the instance under **Select Provider**. If the model list
   stays empty, check the catalog for that provider type. An empty result
   skips the preview request.
2. Inspect the capability icons, context limits and status. Hover over a
   conflict badge to read its reason.

   | Status | Action |
   | --- | --- |
   | **Available** | Selected automatically. Use **Select None** to start with a smaller set. |
   | **Exists** | Inspect the current mapping, including disabled entries. Import skips it. |
   | **Unavailable** | Check for a missing or ambiguous model identifier, invalid input or a missing preview result. These rows cannot be selected. |

3. Review **Default Priority** and **Enable by default** before submitting.
   On first open the priority is 50 and new mappings are enabled. Closing
   and reopening the dialog keeps both settings but clears the provider
   and model selection. Priority 0 is valid. Clearing the field restores
   50. Each new mapping has weight 1. Turn off
   **Enable by default** to check prices and access before serving traffic.
4. Check the selected count and choose **Create … Mappings** once. The
   completion notification reports counts. Review the refreshed
   [Model Mappings table](../src/app/model-mappings/page.tsx) for the results.

## Resolve a partial import

Preview reserves nothing. Another operator can create a mapping before
you submit. A failed item leaves successful creations in place. If the
request times out or only some mappings appear, refresh the table, preview
the same provider again and select only the missing rows.

The [Admin client](../src/lib/admin-api/services/FetchModelMappingsService.ts)
posts to `/v1/admin/model-provider-mappings/bulk/preview` and then
`/v1/admin/model-provider-mappings/bulk`. [Admin](../../Services/ConduitLLM.Admin/Features/ModelMappings/AdminModelProviderMappingService.cs)
resolves identifiers again at creation and returns separate `created`,
`existing` and `failed` collections. Failure indices refer to the submitted
selection. A NUL character in an alias or provider model ID produces a
per-item `Validation` error.

For changes to selection or error reporting, check the [dialog tests](../src/components/modelmappings/BulkMappingModal.test.tsx)
and [preview and creation tests](../src/hooks/useModelMappingsApi.test.tsx).
