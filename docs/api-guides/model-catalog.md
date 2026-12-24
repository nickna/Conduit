# Import models and review prices

Conduit starts with an empty catalog on a new database. Upgrades preserve installed
models, prices and links. Deployment, startup and Gateway billing use no public
catalog downloads. PostgreSQL remains authoritative for billing.

## First import

1. In WebAdmin open **Models** and choose **Check for catalog updates**.
2. Choose **Models and pricing**, select the providers to import and click
   **Preview changes**. Provider selection uses the provider type and exact
   case-sensitive identifier. Different providers can charge different amounts for
   the same model.
3. Review each selection and the USD rates and units. Use **Apply selected changes**.
   For a new identifier, selecting its price requires also selecting the model.
4. Configure provider credentials and mappings separately. Check the effective
   price for each route before sending traffic. You can also add models and prices
   manually, including on networks without outbound HTTPS.

For later updates, **Model Pricing → Check for pricing updates** defaults to prices
for existing identifiers only. **Models only** leaves prices untouched. Model
updates preserve manual capabilities. The importer never deletes a model or
price just because a later release omits it.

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

New prices and changes to previously imported, unmodified rates are selected
by default. All existing prices on upgrade are local until an administrator
explicitly adopts a catalog price. An edit to a managed price also makes it local.
Bulk selection cannot replace a local or shared price. Selecting one individually
links only that identifier to a separate catalog price. The original cost record,
including schedules, discounts, rules and any other links, stays intact.

Only entries with a supported positive rate supply billable pricing. Free,
dynamic and unavailable entries create no cost record and leave existing prices
active. Review those cases manually. Token rates are per million, embedding rates
are per million embedding tokens, and audio rates use minutes or thousands of
characters. Verify vendor terms before relying on a snapshot.

## Admin API

All three operations use the Admin master key policy. The Admin service needs
outbound HTTPS access to [oss.conduit.im](https://oss.conduit.im/catalog/v1/manifest.json)
when the administrator uses this workflow. It sends no credentials, local prices
or model identifiers to the public site. The site receives requests for the
manifest and selected provider files.

| Method and path | Purpose |
| --- | --- |
| `GET /v1/admin/model-catalogs/manifest` | List supported providers and catalog version |
| `POST /v1/admin/model-catalogs/preview` | Compare the selected files with local records without writing |
| `POST /v1/admin/model-catalogs/apply` | Recheck the preview and commit the selected changes atomically |

These operations replace the former one-step bundled import. For example,
preview a provider using the following JSON body. Modes are `all`, `models`
and `pricing`.

```json
{"providers":["groq"],"mode":"all"}
```

Send the same providers and mode, the returned token and at least one reviewed
selection to apply. Include each provider and identifier pair at most once.
Set at least one flag to `true` per selection.

| Flag | When you can set it to `true` |
| --- | --- |
| `model` | `modelAction` is `create` or `update`. |
| `price` | `priceAction` is `create`, `update`, `local` or `shared`. For `local` or `shared`, this explicitly approves switching that identifier to a separate catalog price. |

Leave `model` false for unchanged models and `price` false for free, dynamic or
unavailable prices. If `modelAction` is `create`, importing the first price requires both flags.
An existing identifier can receive its first price with `"model":false`.
To apply only a model change and leave pricing untouched, use the following
body with the token and exact identifier from the preview.

```json
{
  "providers": ["groq"],
  "mode": "all",
  "token": "<preview token>",
  "selections": [
    {"provider":"groq","identifier":"<exact identifier>","model":true,"price":false}
  ]
}
```

A 400 response indicates an invalid selection, 409 requires a new preview,
and 502 indicates that the server could not download or verify the catalog.
No changes commit on these failures. Applying a preview refetches the selected
documents and verifies their SHA-256 hashes. With the PostgreSQL transport,
the import saves a Gateway cache invalidation event in the same transaction.
Model-only changes invalidate discovery. Price changes also invalidate billing.

## Maintaining the catalog

Sources, schemas, refresh adapters, and the PowerShell publisher live in
[oss.conduit.im](https://github.com/nickna/oss.conduit.im). Catalog releases
can ship independently of Conduit within the v1 schema. To test a local website
checkout, set `CONDUIT_TEST_CATALOG_ROOT` to its `dist/catalog/v1` directory
and run the model catalog tests. The database tests require a disposable
PostgreSQL server with database creation privileges via `DATABASE_URL`.
Without a website checkout the tests use a small offline fixture.
