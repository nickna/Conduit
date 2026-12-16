# Admin and Gateway dependency boundaries

If a build reports a rejected dependency, first check the
[allowed project references](../../scripts/architecture/project-edges.json)
and the [MSBuild package and publish checks](../../scripts/architecture/dependency-boundaries.targets).
A direct reference can be valid while a transitive NuGet package violates the
boundary. Even unused packages and `PrivateAssets` dependencies can trigger the check.

## Choose the owning project

- Keep messages and domain events in Contracts. Persistence.Abstractions owns
  persisted types, repository interfaces and generated metadata shared by callers
  and adapters. These projects must stay independent of storage, execution,
  messaging and protocol implementations.
- Keep EF Core, Npgsql and build tools out of Core, Providers, Functions and
  Tokenization. Use named [persistence operations](../architecture/persistence.md)
  that return materialized values. For example, Providers reads a route policy
  through `IModelRoutePolicyReader` and Configuration implements the EF reader.
- Put service registration that combines EF with Core or Providers in
  Persistence.Composition. This includes PostgreSQL locks and host registration
  of caches backed by EF. A reference from Core back to that project creates a cycle.
- Register adapters in the host. Gateway owns SignalR and tokenization. Both
  hosts use the S3 media adapter, Wolverine and Functions. Admin uses Functions
  for credential testing. The standalone migrator owns schema changes.

Some types keep their original namespace for compatibility. Use the
[ownership map](../architecture/README.md#which-project-compiles-it)
to find the assembly that compiles a type.

## Check the build profile

Normal runtime publishes exclude EF Design, MSBuild tasks and runtime code
generation. Set `ConduitEfTooling=true` only for EF tooling and
`ConduitWolverineCodegen=true` only for [Wolverine generation](wolverine-static-code-generation.md).

`ConduitAotAudit=true` selects native features for analyzer checks.
`PublishAot=true` invokes native compilation. Both profiles omit the optional
SignalR MessagePack client protocol. The Redis backplane still uses MessagePack
internally. Admin can include ASP.NET framework SignalR Core, Common and JSON
assemblies before trimming, but the Gateway client protocol and backplane
adapters are excluded.

Selecting typed Npgsql stores does not remove EF from the hosts. Check the
[Gateway](gateway-native-aot-feature-matrix.md) and
[Admin](native-aot-admin-feature-matrix.md) profiles before depending on a
particular operation.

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

Inspect the failing project's `resolvedPackages` and direct references.
The MSBuild guards also check files before trimming and after publishing.
For compiler and linker warnings, follow the
[native publish checks](native-publish-evidence.md).
