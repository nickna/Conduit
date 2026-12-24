# Import models and review prices

A new database starts with an empty catalog. Admin downloads the
[public manifest](https://oss.conduit.im/catalog/v1/manifest.json) and selected
provider files over HTTPS only when you request a catalog check or import.
The [catalog client](../../Shared/ConduitLLM.Configuration/ModelCatalogs/ModelCatalogClient.cs)
keeps provider credentials, local prices and model identifiers on your server.
Startup and Gateway billing use local records. You can also add models and
prices manually on an offline installation.

## First import

1. In WebAdmin, open **Models → Check for catalog updates**. Choose **Models
   and pricing**. All providers start selected, so clear any you do not need.
2. Choose **Preview changes**. Review the provider and exact, case-sensitive
   model identifier on each row. Different providers can price the same model
   differently.
3. Check the proposed USD rates against the provider's terms. Token and
   embedding rates are per million tokens. Audio rates are per minute or per
   thousand characters.
4. Review the **Selected** filter before choosing **Apply selected changes**.
   Bulk controls affect all matching pages. Filtering alone leaves earlier
   selections in place.
5. Check the effective price in **Model Pricing**, then [configure credentials,
   a mapping and a funded key](../configuration.md#configure-your-first-chat-route)
   before sending traffic.

For later updates, **Model Pricing → Check for pricing updates** defaults to
pricing for existing identifiers only. **Models only** leaves prices untouched.
Imports preserve manually configured capabilities and keep local records when
a later catalog omits them.

## Edit a price manually

Open **Models → Edit Pricing** and choose the provider identifier, or use
**Model Pricing → Edit** on the price itself. Review **Associated Models**
before saving because several identifiers can share a price. Enter `0` for
an explicit zero embedding or audio rate. Clearing an optional rate removes
the override. Unchanged rates retain their stored precision.

## Which prices change?

| Preview action | Effect |
| --- | --- |
| `create` or `update` | WebAdmin preselects new prices and changes to unedited catalog rates. For a new identifier, select the model as well as its price. |
| `local` or `shared` | Requires individual approval in WebAdmin. The selected identifier switches to a separate catalog price. Rules, discounts, schedules and other links stay on the original price. |
| `free`, `dynamic` or `unavailable` | No new rate. Any existing price stays in place. Review it manually before routing traffic. |
| `unchanged` or `skip` | No price change to apply. Check the preview detail for missing model associations. |

Editing a catalog price makes it local. Prices that predate catalog tracking
also require approval. Check the **Conflicts** filter for model metadata that
needs manual review, such as an unknown tokenizer or multiple matching models.

## Admin API

Use [Admin authentication](README.md) for all three calls.
Send the JSON bodies with `Content-Type: application/json`.

1. Call `GET /v1/admin/model-catalogs/manifest`. Choose one or more distinct
   `providers[].id` strings. Each represents a catalog provider type, separate
   from the numeric ID of a configured provider instance.
2. Call `POST /v1/admin/model-catalogs/preview` with those IDs and a mode of
   `all`, `models` or `pricing`. The preview compares local and proposed values
   without writing. This example assumes the manifest lists `groq`.

   ```json
   {"providers":["groq"],"mode":"all"}
   ```

3. Review `items[].current`, `proposed` and `detail`. For each selected pair
   of `provider` and `identifier`, set at least one flag to `true`.
   - Set `model` only for a `modelAction` of `create` or `update`.
   - Set `price` only for a `priceAction` of `create`, `update`, `local` or
     `shared`. Selecting `local` or `shared` explicitly approves the switch.
     An existing identifier can receive a price with `"model":false`.
4. Call `POST /v1/admin/model-catalogs/apply` with the same providers and mode,
   the returned `token` and 1–10,000 distinct selections. This example assumes
   both actions are `create`. Replace the token and identifier from the preview.

   ```json
   {
     "providers": ["groq"],
     "mode": "all",
     "token": "<preview token>",
     "selections": [
       {"provider":"groq","identifier":"<exact identifier>","model":true,"price":true}
     ]
   }
   ```

Admin fetches the selected files again, verifies their hashes and rechecks the
preview before committing all selections together. Check `modelsCreated`,
`modelsUpdated`, `pricesCreated`, `pricesUpdated` and `skipped` in the result.
Model changes invalidate Gateway discovery. Price changes also invalidate billing
[caches](../operations/application-cache.md).

| HTTP status | Next step |
| --- | --- |
| 400 `invalid_catalog_request` | Check provider IDs, mode, flags and duplicate selections. |
| 409 `stale_catalog_preview` | The catalog or local records changed. Generate and review a new preview. |
| 502 `catalog_unavailable` | Check Admin's outbound HTTPS access and the catalog's availability and integrity. |

If the connection drops during apply, check local records and get a fresh
preview before deciding whether to submit more changes.

## Maintaining the catalog

The [catalog repository](https://github.com/nickna/oss.conduit.im) owns the v1
schema and publisher. Set `CONDUIT_TEST_CATALOG_ROOT` to a checkout's
`dist/catalog/v1` directory to test a published snapshot. The
[catalog client tests](../../Tests/ConduitLLM.Tests/Configuration/ModelCatalogs/ModelCatalogClientTests.cs)
use an offline fixture by default. The [import tests](../../Tests/ConduitLLM.Tests/Admin/Services/ModelCatalogServiceTests.cs)
need a disposable PostgreSQL server with database creation rights via `DATABASE_URL`.
