# Admin and Gateway dependency boundaries

For a rejected dependency, check the [project edges](../../scripts/architecture/project-edges.json),
then the [MSBuild checks](../../scripts/architecture/dependency-boundaries.targets).
A permitted project reference can bring in a forbidden transitive package.
The checks include unused and `PrivateAssets` dependencies.

## Choose the owning project

Check the [compiling project](../architecture/README.md#which-project-compiles-it)
before adding a reference. Some types retain an older namespace.

| Change | Where it belongs |
| --- | --- |
| Message contract | [Contracts](../../Shared/ConduitLLM.Contracts/) owns transport-neutral interfaces and shared messages such as credential events. Some [domain events](../../Shared/ConduitLLM.Core/Events/) compile in Core. Put transport implementation in Messaging.Wolverine. |
| Persisted type or query | Persistence.Abstractions owns entities, repository contracts and shared metadata. Keep this project and Contracts independent of storage, messaging, protocol and execution implementations. |
| Execution code | Keep EF Core, Npgsql and build tools out of Core, Providers, Functions and Tokenization. Request data through [named persistence operations](../architecture/persistence.md) that return materialized values. |
| Registration | Persistence.Composition combines EF with Core or Providers for services such as PostgreSQL locks and caches. Referencing it from Core would create a cycle. |
| Runtime adapters | Gateway owns SignalR and tokenization. Both hosts use S3 media, Wolverine and Functions. The standalone migrator owns schema changes. |

For example, Providers reads routing policy through
[`IModelRoutePolicyReader`](../../Shared/ConduitLLM.Persistence.Abstractions/Interfaces/IModelRoutePolicyReader.cs).
Configuration implements the [EF reader](../../Shared/ConduitLLM.Configuration/Repositories/EfModelRoutePolicyReader.cs)
and [Persistence.Composition](../../Shared/ConduitLLM.Persistence.Composition/PersistenceServiceCollectionExtensions.cs)
registers it.

## Check the build profile

Runtime publishes exclude EF Design, MSBuild tasks and runtime code
generation. Set `ConduitEfTooling=true` only for [EF tooling](../../scripts/migrations/README.md)
and `ConduitWolverineCodegen=true` only for [Wolverine generation](wolverine-static-code-generation.md).

Both `ConduitAotAudit=true` and `PublishAot=true` select
[`CONDUIT_NATIVE_AOT`](../../Directory.Build.props). The audit runs analyzers.
Only a native publish exercises the linker. Both profiles omit the optional
SignalR MessagePack client protocol. The Redis backplane still uses MessagePack
internally. Admin can include framework SignalR Core, Common and JSON assemblies
before trimming, while Gateway client-protocol and backplane adapters are excluded.

Choosing typed Npgsql stores for [Gateway](gateway-native-aot-feature-matrix.md)
and [Admin](native-aot-admin-feature-matrix.md) leaves EF dependencies in the hosts.

## Verify a change

Run the [graph checker](../../scripts/architecture/dependency_graph.py)
from the repository root. Restore each profile in turn because the profiles
share intermediate paths. Avoid concurrent restores or builds in the same checkout.

```powershell
python scripts/architecture/dependency_graph.py --profile jit --restore --output artifacts/dependencies/jit.json
python scripts/architecture/dependency_graph.py --profile audit --restore --output artifacts/dependencies/audit.json
python scripts/architecture/dependency_graph.py --profile native --rid linux-x64 --restore --output artifacts/dependencies/native.json
python -m unittest discover -s scripts/architecture -p 'test_*.py'
```

Compare the failing project's `references` and `directPackages` with
`resolvedProjects` and `resolvedPackages` to trace transitive dependencies.
The MSBuild guards also check files before trimming and after publishing.
For compiler and linker warnings, follow the
[native publish checks](native-publish-evidence.md).
