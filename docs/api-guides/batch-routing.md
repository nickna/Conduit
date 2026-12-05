# Batch routing

Conduit selects one upstream account for a whole [chat input file](batch-files.md). Upload alone never starts a job. The [Batches API and worker](batch-jobs.md) support OpenAI, Groq and DeepInfra. Production dispatch requires an opted-in route and a [batch spend reservation](batch-billing.md).

## Enable an instance

Run the release migrator before upgrading the Gateway. The `FreezeBatchRoute` migration adds the account fingerprint and output limits. Reconcile any older jobs missing these fields manually. Conduit cannot safely infer their original settings.

Batch execution defaults to off. On each Gateway replica, enable individual provider IDs and list the exact upstream model IDs that the account supports. Check availability with the provider. For example, this Compose override enables one model on instance 17.

```yaml
services:
  api:
    environment:
      BatchRouting__Providers__17__Enabled: "true"
      BatchRouting__Providers__17__Models__0: "gpt-4.1-mini"
```

Use successive model indexes for additional models. Replace 17 with the database provider ID. Set the same environment variables directly when running outside Compose. Restart replicas after changing environment variables.

The mapping also needs active standard token pricing with positive input and output rates and `SupportsBatchProcessing` enabled. An explicit `BatchProcessingMultiplier` must be strictly between zero and one. With no explicit multiplier, Conduit starts at 0.50 for OpenAI and Groq and 0.80 for DeepInfra. Verify these defaults against your account's agreement. A configured reasoning rate uses reported reasoning tokens. Tiered prices are ineligible. Configuring a discount alone never enables execution.

## Admission

Conduit checks file ownership and authorizes the file's alias against the submitting virtual key. Candidates need an enabled mapping, association, provider and usable credential. The model and completion window must qualify for the provider's chat batch endpoint. Every line must fit the same route, including its declared capabilities, output limits and rewritten byte limits.

The ordinary chat route policy, priority and circuit health apply. For cost scoring, Conduit sums the estimated uncached prompt cost and bounded output cost across all rows and choices, then applies each candidate's batch multiplier. This estimate only ranks routes. With `Routing.Chat.Enabled=false`, only the lowest eligible mapping ID can run and its circuit must be available. Batches do not use chat session affinity. If no route qualifies, admission fails without sending any row to synchronous inference.

## Operating an admitted job

The job and its request IDs are stored together before dispatch. The job retains the alias, mapping, provider, upstream model, endpoint, window, token limits and pricing snapshot. That snapshot includes cache rates and provider cost settings. Groq uses the ordinary input rate as the base for cached batch input to avoid a second discount. Worker preparation passes the bounded requests and saved rates to accounting. Results restore the caller's alias in structured model fields and leave generated text intact.

Turn off the instance's **batch** setting to stop new admissions while existing jobs drain. Keep the underlying provider and credential enabled. Changing route preferences, prices or primary credentials cannot switch an existing job.

Each upstream operation reloads the original credential and checks the provider, account group, service URL and account headers. Removing or disabling that credential, or changing the account binding, blocks the operation. Restore access to the original account or reconcile the job. There is no automatic credential failover.

**Rotate a secret in place only within the same upstream account.** The job stores a credential reference and an endpoint fingerprint. A replacement secret for a different account with identical settings cannot be detected locally. Create a separate credential for a different account and retain the old one until outstanding jobs finish.
