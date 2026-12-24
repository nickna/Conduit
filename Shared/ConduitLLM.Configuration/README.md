# ConduitLLM.Configuration

Gateway and Admin use this project's managed EF Core adapters for PostgreSQL.
[ConduitDbContext](Data/ConfigurationDbContext.cs) maps the schema. Many
[entities and contracts](../ConduitLLM.Persistence.Abstractions/) still use
the `ConduitLLM.Configuration` namespace. Check the [owning project](../../docs/architecture/README.md#which-project-compiles-it)
before adding a reference.

| Task | Start here |
| --- | --- |
| Configure a deployment | Follow the [environment guide](../../docs/configuration.md#deploy-time-configuration-the-environment). Check what Compose passes to each host. |
| Change a provider, mapping, price or access rule | Use Admin or WebAdmin. Trace the [write, event and next read](../../docs/architecture/README.md#follow-a-change). |
| Change a database operation | Compare [repository implementations and tests](Repositories/README.md) and check the [dependency boundaries](../../docs/operations/aot-dependency-boundaries.md). |
| Change a table or investigate readiness | Follow the [schema workflow](Data/README.md) and [deployment procedure](../../docs/operations/deployment/migration-deployment-strategy.md). |

## Which implementation runs?

[Admin](../../Services/ConduitLLM.Admin/Extensions/ConfigurationExtensions.cs)
calls `AddRepositories`. [Managed Gateway](../../Services/ConduitLLM.Gateway/Program.CoreServices.cs)
calls `AddGatewayRepositories`. The [registrations](Extensions/ServiceCollectionExtensions.cs)
give Gateway read access to mappings and prices while Admin also gets the
management interfaces. [Persistence.Composition](../ConduitLLM.Persistence.Composition/PersistenceServiceCollectionExtensions.cs)
wires shared services and cache decorators.

NativeAOT canaries use [typed Npgsql adapters](../ConduitLLM.Persistence.Npgsql/)
for selected operations. For [batch transactions](../../docs/architecture/persistence.md#batch-transactions),
the [project file](ConduitLLM.Configuration.csproj) links the same admission,
claim and settlement SQL into the managed build.
