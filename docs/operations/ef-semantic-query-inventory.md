# Compiler inventory of EF query callsites

Use the [inventory collector](../../scripts/aot/collect-ef-query-inventory.ps1)
to compare how the compiler resolves EF operations in the managed and native
Admin and Gateway builds. The [analyzer](../../tools/ConduitLLM.EfQueryInventory/)
records symbols and source locations. Runtime coverage requires the
[PostgreSQL parity tests and native probes](../architecture/persistence.md).

## Collecting evidence

Use PowerShell 7 with Git and the repository’s .NET SDK. Choose a new output
directory for every capture. No database connection is required.

```powershell
pwsh -NoProfile -File scripts/aot/collect-ef-query-inventory.ps1 `
  -SourceRevision HEAD `
  -ArtifactDirectory artifacts/ef-query-inventory/my-fresh-capture `
  -CommandTimeoutSeconds 300
```

The default run extracts four separate copies from one `git archive` of
the requested commit. Uncommitted service changes are excluded. The tool
build uses its own source copy, so you can inspect a committed service tree
with a local analyzer. Output stays private to the current user. The host
must allow the collector to set directory permissions.

The collector builds Admin and Gateway in Release mode with `PublishAot=false`,
then with `PublishAot=true` and the `CONDUIT_NATIVE_AOT` symbol.
`-NativeRuntime` selects `win-x64` or `linux-x64`. This compiler pass stops
before the native linker and does not enable experimental EF tooling.

To inspect just the managed Admin graph, run the following command.

```powershell
pwsh -NoProfile -File scripts/aot/collect-ef-query-inventory.ps1 `
  -Profiles normal -Services admin `
  -ArtifactDirectory artifacts/ef-query-inventory/admin-release
```

`-AnalyzerAssemblyPath` skips the tool build, copies the supplied DLL
and records its hash. Its source identity remains `UNKNOWN`. Prefer the
default build for results intended for review.

If the compiler succeeded but diagnostic reconciliation failed, use
`-Resume -ArtifactDirectory <prior-capture>` with the same profiles, services
and runtime identifier. Resume verifies original hashes before reusing any
compiler result. A failed build, missing capture seals or changed compiler
arguments require a new directory.

## Records and integrity checks

The collector pins the bounded process and private-path helpers in
[measure-native-container.ps1](../../scripts/aot/measure-native-container.ps1).
Changing that file requires review and an updated pin. The collector records
both the original helper hash and the hash after setting the working directory.

An isolated `CustomAfterMicrosoftCommonTargets` import injects the analyzer.
Normal builds omit it. For each project the collector retains the compiler
inputs and the original SARIF file, including these diagnostics.

| ID | Meaning |
|---|---|
| `CEQ0000` | One compilation sentinel, including syntax-tree checksums, defines, and reference identities |
| `CEQ0001` | A resolved callsite with exact target, original and reduced method symbols, assembly, caller, span, source checksum, root evidence, and expression dependencies |
| `CEQ0002` | Query-shaped names in inactive preprocessor text without bound symbols |

Check the original command logs and SARIF if collection fails. The
collector rejects analyzer errors, failed builds, missing or duplicate
compilation sentinels, missing projects, inconsistent compiler inputs and
source files that differ from the Git archive. Generated syntax trees can
exist solely in memory and retain their compiler checksums. The collector
seals inputs, references, SARIF and command output before reconciling the
diagnostics. Changing them invalidates a resumed capture.

`inventory.json` is the inspectable aggregate. `graphs/<profile>-<service>/inventory.json`
contains a reconciled graph. Per-project `compiler-inputs.b64` and
`diagnostics.sarif` remain beside it. `commands/<stage>/` retains stdout, stderr,
arguments, working directory, exit code, elapsed time, and process-join receipts.
The versioned JSON shape is described by
[the inventory schema](../../scripts/aot/ef-query-inventory.schema.json).

## Reading the result

`status=captured` means the requested compiler graphs reconciled. A per-graph
`complete=true` has that same limited meaning. The top-level runtime reachability
remains `UNKNOWN`, and complete runtime query scope, native publication, and
native repository-suite qualification remain false. A failed collection retains
its stage and private original evidence and exits unsuccessfully.

Read classifications alongside each call's root and expression dependencies.
Calls to in-memory helpers can resemble EF queries. A root marked `unknown`
needs further review, even on an `ef.sync-enumeration` record. ADO.NET
execution includes recognized `DbCommand` calls, excluding simple
`GetDbConnection` access. The analyzer can miss implicit enumeration, unlisted
APIs such as `Enumerable.ToLookup`, runtime-generated expressions and callbacks.

The conditional exclusion ledger includes matching names from files outside
the compilation. Comments and strings can match. These entries and inactive
preprocessor observations do not count as resolved calls.

Comparisons across profiles should use source-relative project and file identity,
span, exact symbol, and classification. Shared projects appear in both service
graphs, so adding all graph counts double-counts those compiler callsites.
Preserve the original receipts when deduplicating and verify any runtime
claim with the relevant PostgreSQL workload.

See the [analyzer tests](../../Tests/ConduitLLM.EfQueryInventoryTests/README.md)
and [resume checks](../../Tests/ConduitLLM.EfQueryInventoryTests/ResumeContracts.ps1)
when changing how the collector records, verifies or resumes a capture.
