# EF query inventory tests

Use this [managed runner](Program.cs) when changing the
[EF inventory analyzer](../../tools/ConduitLLM.EfQueryInventory/) or the
collector's resume checks. It uses real EF Core and Npgsql assemblies without
starting a database. For a full inventory, follow the
[collection procedure](../../docs/operations/ef-semantic-query-inventory.md).

## Check query classification

Run from the repository root in PowerShell 7 with the [selected SDK](../../global.json).
The runner builds the analyzer and needs an existing managed Gateway build
for its references. Build Gateway first and pass that output directory as
the single argument after `--`.

```powershell
dotnet build Services/ConduitLLM.Gateway -c Debug
dotnet run --project Tests/ConduitLLM.EfQueryInventoryTests -c Debug --no-launch-profile -- Services/ConduitLLM.Gateway/bin/Debug/net11.0
```

- If a .NET or ASP.NET Core 11 reference pack is missing, check that
  `DOTNET_ROOT` points to the SDK installation containing `packs/`.
- With no argument the runner starts with Gateway's Debug output and prefers
  any existing Release assemblies for Configuration, Persistence.Abstractions
  and Contracts under `Shared/`, regardless of age. Pass an explicit directory
  to keep references from one build.
- A failure returns a nonzero exit code. Inspect the assertions, source
  hashes and diagnostics in `bin/Debug/net11.0/contract-results.json`
  under this project.

Roslyn compiles [query examples](Fixtures/SemanticCases.cs) and
[generated code](Fixtures/GeneratedQueries.g.cs) with and without
`CONDUIT_NATIVE_AOT`. The checks cover source locations, query roots,
dependencies, cancellation, raw SQL, mutations and calls that should be
ignored. Two production sources also pin the expected behavior.

- [DiscoveryModelProjector](../../Shared/ConduitLLM.Persistence.Composition/Services/DiscoveryModelProjector.cs)
  must preserve the terminal query and its navigation includes.
- [EfFunctionDiscoveryRuntimeStore](../../Shared/ConduitLLM.Configuration/Repositories/EfFunctionDiscoveryRuntimeStore.cs)
  has four distinct terminal branches in the managed build. The native
  compilation excludes them.

These counts describe source call sites. Use runtime tests to measure SQL
commands or verify a published binary.

## Check resume integrity

Run the [resume tests](ResumeContracts.ps1) after the Debug run above.
The script locates the analyzer in the Debug build and feeds synthetic
captures to the [collector](../../scripts/aot/collect-ef-query-inventory.ps1).

```powershell
pwsh -NoProfile -File Tests/ConduitLLM.EfQueryInventoryTests/ResumeContracts.ps1
```

An unchanged capture must pass. Changes to SARIF, compiler inputs, assembly
references or command output, and missing or altered seals, must fail before
the collector starts a child process. An independent guard prevents service
builds if that validation regresses.

Each run saves `resume-contract-results.json` and private startup logs under
`bin/resume-contracts-<id>/` in this project. If you pass `-OutputDirectory`,
choose a path that does not yet exist. See the
[record and integrity checks](../../docs/operations/ef-semantic-query-inventory.md#records-and-integrity-checks)
for the evidence that the collector verifies.
