# Unshipped migration drafts

EF never discovered these three drafts. They lacked migration and context
metadata and had no designers. The [archived sources](https://github.com/nickna/Conduit/tree/7c8f7819bae3fde0b2f0a9c44e45b0782231a923/Shared/ConduitLLM.Configuration/Migrations/Archive)
are available for comparison if an operator applied a draft independently.

| Draft | Why it stays out of the migration inventory |
| --- | --- |
| `20251119003000_SeedExaParameterSchema` | Updating every Exa configuration would overwrite operator-defined parameter schemas. |
| `20260319000000_RemoveUnusedCacheConfigurationTables` | Dropping `CacheConfigurations` and `CacheConfigurationAudits` would delete deployed data. The application tolerates the tables. |
| `20260720020000_RemoveLLMCompletionCacheSetting` | The application no longer needs `LLM.Caching.Enabled`. Existing databases can keep that setting. |

If a deployment differs, compare its schema, data and `__EFMigrationsHistory`
with the [EF inventory](../../../../scripts/migrations/README.md#validate-migrations).
Document the differences before reconciling them. Never add the historical IDs
to EF history or reactivate the drafts. Ship any cleanup as a new forward
migration with upgrade tests and an explicit policy for operator data.

The [inventory tests](../../../../scripts/migrations/test-migration-inventory.ps1)
cover missing designers and unrecognized timestamped sources. See
[issue #1455](https://github.com/nickna/Conduit/issues/1455) for the decision.
