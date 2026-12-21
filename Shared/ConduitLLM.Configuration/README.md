# ConduitLLM.Configuration

This project implements the managed EF Core path to PostgreSQL for Gateway
and Admin. [ConduitDbContext](Data/ConfigurationDbContext.cs) maps the shared
schema. [Repositories](Repositories/README.md) and [services](Services/)
implement the data operations used by the hosts.

## Choose where to make a change

| Change | Starting point |
| --- | --- |
| Environment variables or infrastructure settings | Check the [configuration guide](../../docs/configuration.md), [environment template](../../.env.example) and [Compose service environment](../../docker-compose.yml). Keep secrets out of source control. |
| Provider credentials, mappings, prices or access rules | Use the Admin API or WebAdmin. Trace the owning writer, change event and cached Gateway read in the [feature map](../../docs/architecture/README.md). |
| A new persistence operation | Define the operation in [Persistence.Abstractions](../ConduitLLM.Persistence.Abstractions/). Implement the managed adapter here and wire it in [Persistence.Composition](../ConduitLLM.Persistence.Composition/). |
| A native operation | Check the relevant host profile and test the [typed Npgsql adapter](../ConduitLLM.Persistence.Npgsql/) against the same PostgreSQL contract. See [persistence and schema ownership](../../docs/architecture/persistence.md). |

Check [dependency boundaries](../../docs/operations/aot-dependency-boundaries.md)
before adding references. Some types retain a `ConduitLLM.Configuration`
namespace after moving to another project. Core, Providers and Functions
consume persistence contracts without taking a dependency on EF Core.

## Changing the schema

Follow the [EF tooling guide](../../scripts/migrations/README.md) to add and
validate a migration. Update `ConduitSchemaVersion.Current` in
[SchemaVersionProbe.cs](Data/SchemaVersionProbe.cs) to the full migration ID.
Test the release and rollback versions against the migrated database.

The [standalone migrator](../../tools/ConduitLLM.Migrator/MigrationRunner.cs)
applies migrations, attempts to seed defaults and provisions Wolverine storage.
Gateway and Admin check the schema in the default `Wait` mode. See the
[migration infrastructure](Data/README.md) for locking and readiness and the
[deployment procedure](../../docs/operations/deployment/migration-deployment-strategy.md)
for rollout and recovery.
