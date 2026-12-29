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

**Model Pricing → View Details** and **Models → View Pricing** show the same
rates and units. For media, check the base rate and any resolution or quality
multipliers. Token tiers depend on input context. Rules-based pricing requires
a positive default rate for unmatched requests. The visual and JSON editors
share the same draft. Correct malformed rules in the JSON editor before saving.

## Configure MiniMax

Use the provider origin without a version suffix. The credential check calls
[GET /v1/models](https://platform.minimax.io/docs/api-reference/models/openai/list-models)
without generating a completion. This lists OpenAI-compatible identifiers.
Confirm media access and [applicable rates](https://platform.minimax.io/docs/pricing/overview)
separately. Set cache-read prices per million tokens. MiniMax includes cache
hits in prompt totals, and Conduit separates them for billing.

For `MiniMax-M4` and `MiniMax-M3.1-Flash`, map the public alias to the exact
provider model. Both streaming and regular calls use
[Chat Completions](https://platform.minimax.io/docs/api-reference/text-openai-api).
The gateway caps generation at the enforced reservation and requests upstream
stream usage even when the caller omits `stream_options.include_usage`.
The caller's option still controls whether it receives a usage event.

The final report must distinguish input from output and place cache hits within
the input count. Streams also require the `[DONE]` marker. A total alone cannot
price both token types. Investigate incomplete or inconsistent reports using
the [provider usage procedure](../operations/indeterminate-streaming-usage.md).
Never replay a request to reconstruct its charge.

For [v1 text-to-video](https://platform.minimax.io/docs/api-reference/video-generation-t2v),
configure per-video prices for each supported resolution and duration.

| Provider model | Price keys |
| --- | --- |
| `T2V-01`, `T2V-01-Director` | `720p_6` |
| `MiniMax-Hailuo-02`, `MiniMax-Hailuo-2.3` | `768p_6`, `768p_10`, `1080p_6` |

Specify `size` and `duration` in the request. The adapter rejects incompatible
combinations before submission. Keep old aliases disabled until the destination
and price are verified. A literal `video-01` identifier cannot select a rate.

### Check list prices on a July rehearsal copy

The [isolated catalog fixture](../../scripts/migrations/legacy-july/tests/minimax-catalog.sql)
uses the international pay-as-you-go rates checked on 2026-12-26. Recheck the
[price list](https://platform.minimax.io/docs/pricing/overview) and the applicable
account terms before choosing customer prices. The fixture keeps historical aliases
disabled except for an exact existing `image-01` destination. It creates new chat
and video routes under their provider names.

Use a second disposable clone named `group_app` of the verified
[converted database](../../scripts/migrations/legacy-july/README.md). Keep the
original checkpoint database untouched for rollback. Remove all real credentials
and user tokens from the application clone. With the hosts stopped, point every
disabled provider at `http://127.0.0.1:57374`, replace each key with a random
synthetic value prefixed by `fixture-`, and clear credential overrides. Use a
single MiniMax provider and key. The fixture checks these conditions before
writing. Run it once through psql with `-X -v ON_ERROR_STOP=1`. Keep the
application on a dedicated Redis instance with a loopback-only provider stub.

For an end-to-end price check, create a synthetic group named
`Catalog qualification` with a $10 opening and a new key. Send the following
six successful requests once each. Supply 1,000 prompt tokens and 100 output
tokens in the stub's chat usage. The 400 cache hits in each cached case are
part of the 1,000 prompt tokens.

| Request | Unit price in USD | Expected charge in USD |
| --- | --- | --- |
| MiniMax-M4, regular and cached | 0.80 input, 3.10 output, 0.05 cache read per million tokens | 0.00111000 and 0.00081000 |
| MiniMax-M3.1-Flash, regular and cached | 0.15 input, 0.60 output, 0.015 cache read per million tokens | 0.00021000 and 0.00015600 |
| image-01 | 0.0035 per image | 0.00350000 |
| T2V-01 | 0.43 per 720p six-second clip | 0.43000000 |

After all spend and media events drain, run the [settlement check](../../scripts/migrations/legacy-july/tests/check-minimax-billing.sql).
It compares each request, the signed postings and the final group balance. If
settlement is delayed, repeat only the read-only check. Repeating a generation
may incur an additional debit.

## Exchange prices by CSV

1. Use **Model Pricing → Export CSV** on the installation you plan to update.
   Keep all columns, including **Pricing Model**, **Pricing Configuration**,
   **Association IDs** and the audio rates. IDs refer to this installation.
   The names in **Associated Model Aliases** are provider identifiers for these
   IDs, including identifiers without a routing alias.
2. Edit the prices in the CSV and review the assignment IDs. Use a new cost name
   to create a price. Matching names replace the editable price fields and
   assignments. A blank optional rate clears the override. Moving an identifier
   to a different price changes billing for every route that uses it. Existing
   effective and expiry dates stay in place.
3. Choose **Import CSV**, check the preview, then import. Each price needs at
   least one identifier. WebAdmin checks the names against the current catalog
   and rejects conflicting assignments. Check the reported successes and errors
   before retrying failed rows. Each price is saved independently.

Legacy WebAdmin CSV files support standard chat rates only and require
unambiguous mapping aliases. WebAdmin blocks numeric values that would lose
precision in the browser. For those prices use a decimal-aware client with
the Admin JSON API. Read the paginated `GET /v1/admin/model-costs` response
and send complete price rows as `CreateModelCostDto` objects to
`POST /v1/admin/model-costs/import?snapshot=true`, the same operation WebAdmin
uses for complete CSV rows.
Omitting `snapshot` keeps the merge behavior for older callers.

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

A successful apply confirms that Admin committed the changes. Gateway can
still display or charge the previous rate. With PostgreSQL messaging, Gateway
processes invalidation events asynchronously. Model changes invalidate
discovery and price changes also invalidate billing caches. The `InMemory`
transport used in development and CI keeps events in the Admin process, so
a separate Gateway never receives them.

If discovery caching and pricing are enabled, repeat
`GET /v1/conduit/discovery/models` to check the displayed rate. Discovery
reads prices independently of the billing cache.
To verify billing, [check event delivery and the effective price](../operations/application-cache.md#mapping-and-price-changes)
for the selected mapping.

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
