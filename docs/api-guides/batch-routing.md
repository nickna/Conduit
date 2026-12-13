# Batch routing

Conduit selects one upstream account for a whole [chat input file](batch-files.md). Upload alone never starts a job. The [Batches API and worker](batch-jobs.md) support OpenAI, Groq and DeepInfra. Production dispatch requires an opted-in route and a [batch spend reservation](batch-billing.md).

## Enable an instance

Run the release migrator before upgrading the Gateway. The `FreezeBatchRoute` migration adds the account fingerprint and output limits. Reconcile any older jobs missing these fields manually. Conduit cannot safely infer their original settings.

Batch execution defaults to off. In WebAdmin, edit an individual OpenAI, Groq or DeepInfra provider under **LLM Providers**. Set **New batch submissions** to **Enable listed models** and enter the exact upstream model IDs supported on that account. Saving applies to new admissions on that instance. **Stop new batches** drains existing jobs while synchronous traffic continues. Leave the credential and underlying provider enabled.

**Use deployment settings** preserves environment-based configuration. A deployment entry limits what the editor can enable. A disabled entry blocks admission, and an enabled entry restricts admission to its own model allowlist. With no deployment entry, the database opt-in and its explicit model list suffice. Operators using the Admin API can PATCH the provider’s settings map with `batch_admission` (`inherit`, `enabled` or `disabled`) and `batch_models` (comma- or newline-separated exact IDs). Preserve other provider settings when updating the map.

For example, this Compose override allows one model on instance 17.

```yaml
services:
  api:
    environment:
      BatchRouting__Providers__17__Enabled: "true"
      BatchRouting__Providers__17__Models__0: "gpt-4.1-mini"
```

Use successive model indexes for additional models. Replace 17 with the database provider ID. Set the same environment variables directly when running outside Compose. Restart replicas after changing environment variables.

The mapping also needs active standard token pricing with positive input and output rates and `SupportsBatchProcessing` enabled. An explicit `BatchProcessingMultiplier` must be strictly between zero and one. With no explicit multiplier, Conduit starts at 0.50 for OpenAI and Groq and 0.80 for DeepInfra. In the model cost editor, leave the override empty to select the default for each associated provider. An explicit multiplier can use up to four decimal places and applies to every associated mapping. Batch token rates in USD per million must be below 100,000,000 with at most ten decimal places. The preview uses those configured rates. For a lossless archive, download `/v1/admin/model-costs/export/json` or `/v1/admin/model-costs/export/csv` directly. Both preserve the full decimal precision, including optional cache and reasoning rates. Browser previews and locally generated downloads use JavaScript numbers. WebAdmin rejects CSV rates whose amount would change when sent as JSON. For those rates, use the native export format with `POST /v1/admin/model-costs/import/csv` or `/import/json` under the same model-costs route. The native CSV importer also accepts older files without a reasoning column. Verify the defaults against your account's agreement. A configured reasoning rate uses reported reasoning tokens. Tiered prices are ineligible. Configuring a discount alone never enables execution.

## Admission

Conduit checks file ownership and authorizes the file's alias against the submitting virtual key. Candidates need an enabled mapping, association, provider and usable credential. The model and completion window must qualify for the provider's chat batch endpoint. Every line must fit the same route, including its declared capabilities, output limits and rewritten byte limits.

The ordinary chat route policy, priority and circuit health apply. For cost scoring, Conduit sums the estimated uncached prompt cost and bounded output cost across all rows and choices, then applies each candidate's batch multiplier. This estimate only ranks routes. With `Routing.Chat.Enabled=false`, only the lowest eligible mapping ID can run and its circuit must be available. Batches do not use chat session affinity. If no route qualifies, admission fails without sending any row to synchronous inference.

## Change chat and batch routing defaults

`GET /v1/admin/routing-configurations/routing/defaults` returns the effective
global policy. A `PUT` to the same path replaces the policy and emergency
switch in one transaction. Gateway reloads both after the commit. Enabled
alias policies override the global scoring and affinity settings.

For a switch-only change, use `PUT /v1/admin/global-settings/by-key` with
`{"key":"Routing.Chat.Enabled","value":"false"}`. A missing or unparseable
switch retains the enabled default. Editing `Routing.Defaults` alone leaves
the switch unchanged, even if a legacy document contains `chatRoutingEnabled`.

Both editors validate the Balanced strategy, numeric ranges and positive
weight total. Omitted fields use built-in defaults. An invalid stored policy
falls back as a whole, so a malformed field cannot leave partially applied
weights. Correct it with a valid policy or use `{}` for the built-in defaults.

## Operating an admitted job

The job and its request IDs are stored together before dispatch. The job retains the alias, mapping, provider, upstream model, endpoint, window, token limits and pricing snapshot. That snapshot includes cache rates and provider cost settings. Groq uses the ordinary input rate as the base for cached batch input to avoid a second discount. Worker preparation passes the bounded requests and saved rates to accounting. Results restore the caller's alias in structured model fields and leave generated text intact.

Turn off the instance's **batch** setting to stop new admissions while existing jobs drain. Keep the underlying provider and credential enabled. Changing route preferences, prices or primary credentials cannot switch an existing job.

Each upstream operation reloads the original credential and checks the provider, account group, service URL and account headers. Removing or disabling that credential, or changing the account binding, blocks the operation. Restore access to the original account or reconcile the job. There is no automatic credential failover.

**Rotate a secret in place only within the same upstream account.** The job stores a credential reference and an endpoint fingerprint. A replacement secret for a different account with identical settings cannot be detected locally. Create a separate credential for a different account and retain the old one until outstanding jobs finish.
